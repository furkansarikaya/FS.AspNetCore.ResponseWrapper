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
        if (operation.Responses is null || context.Document is null || !IsWrapped(context.Description, wrapper))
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
                await WrapSuccessAsync(response, status, scope);
            }
            else if (status >= 400 && wrapper.WrapErrorResponses)
            {
                response.Content = await ErrorContentAsync(status, scope);
            }
        }

        var settings = services.GetRequiredService<IOptions<ResponseWrapperOpenApiOptions>>().Value;
        if (wrapper.WrapErrorResponses && settings.DocumentServerError && !operation.Responses.ContainsKey("500"))
        {
            operation.Responses["500"] = new OpenApiResponse
            {
                Description = "Internal Server Error",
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
        return !options.ExcludedPaths.Any(excluded => path.StartsWithSegments(excluded, StringComparison.OrdinalIgnoreCase));
    }

    private static async Task WrapSuccessAsync(OpenApiResponse response, int status, Scope scope)
    {
        var type = ResponseType(scope.Context.Description, status);
        if (type is null || response.Content is not { Count: > 0 } content || scope.Wrapper.ExcludedTypes.Any(t => t.IsAssignableFrom(type)))
        {
            return;
        }

        var declared = content.TryGetValue(Json, out var json) ? json : content.Values.First();
        IOpenApiSchema data;
        string name;
        if (ResponseWrapperEndpoints.GetPageItemType(type, scope.Wrapper) is { } itemType)
        {
            data = scope.Components.PageData(await scope.SchemaForAsync(itemType));
            name = "PageOf" + scope.SchemaName(itemType);
        }
        else if (type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ApiResponse<>))
        {
            // An action that already returns the envelope is written as-is: document its data like any other T.
            type = type.GetGenericArguments()[0];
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

        var envelope = scope.Components.SuccessEnvelope(name, data);
        foreach (var mediaType in content.Keys.ToArray())
        {
            content[mediaType] = new OpenApiMediaType { Schema = envelope };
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

        // Field errors are written for validation failures, which the runtime reports as 400 (422 when remapped).
        var problemType = status is 400 or 422 ? typeof(HttpValidationProblemDetails) : typeof(ProblemDetails);
        var problem = await scope.SchemaForAsync(problemType);
        if (problem is OpenApiSchemaReference reference)
        {
            scope.Components.ExtendProblem(reference);
        }

        return new Dictionary<string, IOpenApiMediaType>(StringComparer.Ordinal)
        {
            [ProblemJson] = new OpenApiMediaType { Schema = problem },
        };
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
