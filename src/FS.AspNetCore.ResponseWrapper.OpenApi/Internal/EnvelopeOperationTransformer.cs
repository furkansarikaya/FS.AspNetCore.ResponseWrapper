using System.Globalization;
using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Endpoints;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Internal;

/// <summary>
/// Rewrites the responses of a wrapped operation: 2xx bodies become <c>ApiResponseOf{T}</c>, declared error responses
/// become <c>ApiErrorResponse</c> (or problem details), and a 500 is added when none is declared.
/// Runs only while a document is generated; nothing here is on the request path of the API itself.
/// </summary>
internal sealed class EnvelopeOperationTransformer : IOpenApiOperationTransformer
{
    private const string Json = "application/json";
    private const string ProblemJson = "application/problem+json";

    public static readonly EnvelopeOperationTransformer Instance = new();

    private EnvelopeOperationTransformer()
    {
    }

    public async Task TransformAsync(
        OpenApiOperation operation,
        OpenApiOperationTransformerContext context,
        CancellationToken cancellationToken)
    {
        var services = context.ApplicationServices;
        var wrapper = services.GetRequiredService<IOptions<ResponseWrapperOptions>>().Value;
        if (operation.Responses is null || context.Document is null)
        {
            return;
        }

        var wrapped = IsWrapped(context.Description, wrapper);
        var returnType = ResponseBodies.ReturnType(context.Description.ActionDescriptor);
        if (returnType == typeof(Errors.Result) && (!wrapped || !wrapper.WrapSuccessResponses))
        {
            DocumentNoContent(operation.Responses);
        }

        if (!wrapped)
        {
            return;
        }

        var json = services.GetRequiredService<IOptions<HttpJsonOptions>>().Value.SerializerOptions;
        var scope = new Scope(
            context,
            wrapper,
            services.GetRequiredService<IOptionsMonitor<OpenApiOptions>>().Get(context.DocumentName),
            json,
            DocumentComponents.For(context.Document, json),
            cancellationToken);

        foreach (var (key, value) in operation.Responses)
        {
            if (value is not OpenApiResponse response
                || !int.TryParse(key, NumberStyles.None, CultureInfo.InvariantCulture, out var status))
            {
                continue;
            }

            if (status is >= 200 and < 300 && wrapper.WrapSuccessResponses)
            {
                if (status != StatusCodes.Status204NoContent && response.Content is not { Count: > 0 } && returnType == typeof(Errors.Result))
                {
                    // Result.Success() is written as an envelope with null data; the generator sees no body at all.
                    response.Content = new Dictionary<string, IOpenApiMediaType>(StringComparer.Ordinal)
                    {
                        [Json] = new OpenApiMediaType { Schema = scope.Components.SuccessEnvelope("Void", DocumentComponents.NoData()) },
                    };
                }
                else if (status == StatusCodes.Status200OK && response.Content is not { Count: > 0 } && returnType == typeof(IResult))
                {
                    // An IResult declares no value type: a value it carries is written as envelope data of any type.
                    response.Content = new Dictionary<string, IOpenApiMediaType>(StringComparer.Ordinal)
                    {
                        [Json] = new OpenApiMediaType { Schema = scope.Components.SuccessEnvelope("Object", DocumentComponents.AnyData()) },
                    };
                }
                else
                {
                    await WrapSuccessAsync(response, status, scope);
                }
            }
            else if (status >= 400 && wrapper.WrapErrorResponses)
            {
                if (wrapper.ErrorFormat == ErrorResponseFormat.ProblemDetails
                    && ResponseBodies.IsErrorData(ResponseType(context.Description, status)))
                {
                    // ProblemDetails has no place for an error result's own body: the runtime writes it unchanged.
                    continue;
                }

                foreach (var media in response.Content?.Values ?? [])
                {
                    scope.Components.Replaced(media.Schema);
                }

                response.Content = await ErrorContentAsync(status, scope);
            }
        }

        var settings = services.GetRequiredService<IOptions<ResponseWrapperOpenApiOptions>>().Value;
        if (wrapper.WrapErrorResponses && settings.DocumentServerError && !operation.Responses.ContainsKey("500"))
        {
            operation.Responses["500"] = new OpenApiResponse
            {
                Description = EnvelopeTexts.InternalServerError,
                Content = await ErrorContentAsync(StatusCodes.Status500InternalServerError, scope),
            };
        }
    }

    /// <summary>The core rule plus the request-time exclusions the core helper leaves to integrations.</summary>
    private static bool IsWrapped(ApiDescription description, ResponseWrapperOptions options)
    {
        if (!ResponseWrapperEndpoints.IsWrapped(description.ActionDescriptor.EndpointMetadata, options))
        {
            return false;
        }

        var path = new PathString("/" + description.RelativePath);
        return !ResponseWrapperEndpoints.IsExcludedPath(path, options);
    }

    /// <summary>
    /// A <c>Result.Success()</c> that is not wrapped (<c>WrapSuccessResponses = false</c>, an endpoint the wrapper skips)
    /// has no body: the runtime answers 204, where the generator documented 200.
    /// </summary>
    private static void DocumentNoContent(OpenApiResponses responses)
    {
        if (responses.Remove("200") && !responses.ContainsKey("204"))
        {
            responses["204"] = new OpenApiResponse { Description = EnvelopeTexts.NoContent };
        }
    }

    private static async Task WrapSuccessAsync(OpenApiResponse response, int status, Scope scope)
    {
        var type = ResponseType(scope.Context.Description, status);
        if (type is null || response.Content is not { Count: > 0 } content || ResponseBodies.IsWrittenRaw(type)
            || scope.Wrapper.ExcludedTypes.Any(t => t.IsAssignableFrom(type)))
        {
            return;
        }

        var declared = content.TryGetValue(Json, out var json) ? json : content.Values.First();
        IOpenApiSchema data;
        string name;
        Type? ownEnvelope = null;
        if (ResponseWrapperEndpoints.GetPageItemType(type, scope.Wrapper) is { } itemType)
        {
            data = scope.Components.PageData(await scope.SchemaForAsync(itemType));
            name = "PageOf" + scope.SchemaName(itemType);
        }
        else if (ResponseBodies.EnvelopeDataOf(type) is { } envelopeData)
        {
            // An action that already returns the envelope (or a type derived from it) is written as-is: document its data like any other T.
            ownEnvelope = type;
            type = envelopeData;
            data = await scope.SchemaForAsync(type);
            name = scope.SchemaName(type, data);
        }
        else if (declared.Schema is { } schema)
        {
            data = schema;
            name = scope.SchemaName(type, schema);
        }
        else
        {
            return;
        }

        IOpenApiSchema envelope = scope.Components.SuccessEnvelope(name, data);
        if (ownEnvelope is not null)
        {
            envelope = await scope.OwnEnvelopeAsync(ownEnvelope, envelope);
        }

        foreach (var mediaType in content.Keys.ToArray())
        {
            scope.Components.Replaced(content[mediaType].Schema);
            if (ResponseBodies.IsPlainText(mediaType))
            {
                content.Remove(mediaType); // The envelope is an object: never written as text/plain.
            }
            else
            {
                content[mediaType] = new OpenApiMediaType { Schema = envelope };
            }
        }

        if (content.Count == 0)
        {
            content[Json] = new OpenApiMediaType { Schema = envelope };
        }
    }

    private static async Task<IDictionary<string, IOpenApiMediaType>> ErrorContentAsync(int status, Scope scope)
    {
        if (scope.Wrapper.ErrorFormat != ErrorResponseFormat.ProblemDetails)
        {
            return new Dictionary<string, IOpenApiMediaType>(StringComparer.Ordinal)
            {
                [Json] = new OpenApiMediaType { Schema = scope.Components.ErrorEnvelope() },
            };
        }

        var problem = await ProblemAsync(typeof(ProblemDetails), scope);

        // A validation failure (reported as 400, or 422 when remapped) writes errors as field -> messages; any other
        // error at those statuses (BadRequestException, BadRequest("message")) writes the messages as an array.
        if (status is 400 or 422)
        {
            problem = new OpenApiSchema { OneOf = [await ProblemAsync(typeof(HttpValidationProblemDetails), scope), problem] };
        }

        return new Dictionary<string, IOpenApiMediaType>(StringComparer.Ordinal)
        {
            [ProblemJson] = new OpenApiMediaType { Schema = problem },
        };
    }

    private static async Task<IOpenApiSchema> ProblemAsync(Type problemType, Scope scope)
    {
        var problem = await scope.SchemaForAsync(problemType);
        if (problem is OpenApiSchemaReference reference)
        {
            scope.Components.ExtendProblem(reference);
        }

        return problem;
    }

    private static Type? ResponseType(ApiDescription description, int status) =>
        description.SupportedResponseTypes
            .FirstOrDefault(r => r.StatusCode == status && r.Type is not null && r.Type != typeof(void))
            ?.Type;

    /// <summary>What one operation needs to describe schemas the way the generator does.</summary>
    private sealed class Scope(
        OpenApiOperationTransformerContext context,
        ResponseWrapperOptions wrapper,
        OpenApiOptions openApi,
        JsonSerializerOptions json,
        DocumentComponents components,
        CancellationToken cancellationToken)
    {
        public OpenApiOperationTransformerContext Context { get; } = context;

        public ResponseWrapperOptions Wrapper { get; } = wrapper;

        public DocumentComponents Components { get; } = components;

        /// <summary>
        /// A reference to the generator's component for <paramref name="type"/> (registered when the document lacks
        /// it), or the inline schema for types the generator does not componentize (arrays, primitives).
        /// </summary>
        public async Task<IOpenApiSchema> SchemaForAsync(Type type)
        {
            var id = ReferenceId(type);
            if (id is not null && Components.Has(id))
            {
                return Components.Reference(id);
            }

            var schema = await Context.GetOrCreateSchemaAsync(type, null, cancellationToken);
            if (id is null)
            {
                return schema;
            }

            Components.AddReferenced(id, schema);
            return Components.Reference(id);
        }

        /// <summary>
        /// The envelope of an application's own type derived from <c>ApiResponse&lt;T&gt;</c>: <paramref name="envelope"/>
        /// when the type adds no members, otherwise the type's component, <c>allOf</c> the envelope and the members it
        /// adds (described as the generator describes them).
        /// </summary>
        public async Task<IOpenApiSchema> OwnEnvelopeAsync(Type type, IOpenApiSchema envelope)
        {
            var own = ResponseBodies.OwnEnvelopeMembers(type, json);
            if (own.Count == 0)
            {
                return envelope;
            }

            var id = SchemaName(type);
            if (!Components.IsOwned(id))
            {
                var generated = await Context.GetOrCreateSchemaAsync(type, null, cancellationToken);
                var members = new OpenApiSchema
                {
                    Type = JsonSchemaType.Object,
                    Properties = new Dictionary<string, IOpenApiSchema>(StringComparer.Ordinal),
                };
                foreach (var member in own)
                {
                    if (generated.Properties?.TryGetValue(member, out var property) == true)
                    {
                        members.Properties[member] = property;
                    }

                    if (generated.Required?.Contains(member) == true)
                    {
                        (members.Required ??= new HashSet<string>(StringComparer.Ordinal)).Add(member);
                    }
                }

                Components.Own(id, new OpenApiSchema { AllOf = [envelope, members] });
            }

            return Components.Reference(id);
        }

        /// <summary>
        /// The name <c>T</c> contributes to <c>ApiResponseOf{T}</c>: the generator's component id when it has one,
        /// otherwise <c>ListOf{Item}</c>, <c>DictionaryOf{Value}</c>, <c>{Generic}Of{Arg}</c> or the type name.
        /// </summary>
        public string SchemaName(Type type, IOpenApiSchema? schema = null) =>
            (schema as OpenApiSchemaReference)?.Reference.Id ?? ReferenceId(type) ?? FallbackName(type);

        private string? ReferenceId(Type type) => openApi.CreateSchemaReferenceId(json.GetTypeInfo(type));

        private string FallbackName(Type type)
        {
            type = Nullable.GetUnderlyingType(type) ?? type;
            if (type.IsArray)
            {
                return "ListOf" + SchemaName(type.GetElementType()!);
            }

            if (type.IsGenericType)
            {
                var arguments = type.GetGenericArguments();
                if (Implements(type, typeof(IDictionary<,>)) || Implements(type, typeof(IReadOnlyDictionary<,>)))
                {
                    return "DictionaryOf" + SchemaName(arguments[1]);
                }

                if (arguments.Length == 1 && Implements(type, typeof(IEnumerable<>)))
                {
                    return "ListOf" + SchemaName(arguments[0]);
                }

                return type.Name[..type.Name.IndexOf('`', StringComparison.Ordinal)]
                    + "Of" + string.Join("And", arguments.Select(a => SchemaName(a)));
            }

            return type.Name;
        }

        private static bool Implements(Type type, Type genericInterface) =>
            (type.IsInterface && type.GetGenericTypeDefinition() == genericInterface)
            || type.GetInterfaces().Any(i => i.IsGenericType && i.GetGenericTypeDefinition() == genericInterface);
    }
}
