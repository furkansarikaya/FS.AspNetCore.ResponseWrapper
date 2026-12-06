using System.Globalization;
using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Endpoints;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;
using MvcJsonOptions = Microsoft.AspNetCore.Mvc.JsonOptions;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Internal;

/// <summary>
/// Rewrites the responses of wrapped operations so the document matches what ResponseWrapper serializes.
/// Runs at document generation only.
/// </summary>
internal sealed class ResponseWrapperOperationFilter(
    IOptions<ResponseWrapperOptions> wrapperOptions,
    IOptions<ResponseWrapperOpenApiOptions> openApiOptions,
    IOptions<SwaggerGenOptions> swaggerOptions,
    IOptions<MvcJsonOptions> mvcJson,
    IOptions<HttpJsonOptions> httpJson,
    IServiceProvider services) : IOperationFilter
{
    private const string JsonContentType = "application/json";
    private const string ProblemContentType = "application/problem+json";

    private readonly ResponseWrapperOptions _wrapper = wrapperOptions.Value;
    private readonly ResponseWrapperOpenApiOptions _openApi = openApiOptions.Value;

    /// <summary>
    /// The options Swashbuckle itself generates every schema with: MVC's <c>JsonOptions</c> when MVC is registered
    /// (<see cref="IControllerFactory"/>, as Swashbuckle checks), else the Minimal API ones. The envelope and the data
    /// inside it then never disagree within one document.
    /// </summary>
    private JsonSerializerOptions Json => services.GetService(typeof(IControllerFactory)) is not null
        ? mvcJson.Value.JsonSerializerOptions
        : httpJson.Value.SerializerOptions;

    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var api = context.ApiDescription;
        var wrapped = ResponseWrapperEndpoints.IsWrapped(api.ActionDescriptor.EndpointMetadata ?? [], _wrapper) && !IsExcludedPath(api);
        if (ResponseBodies.ReturnType(api.ActionDescriptor) == typeof(Errors.Result) && (!wrapped || !_wrapper.WrapSuccessResponses))
        {
            DocumentNoContent(operation);
        }

        if (!wrapped)
        {
            return;
        }

        var schemas = new EnvelopeSchemas(context.SchemaGenerator, context.SchemaRepository, Json.PropertyNamingPolicy);

        operation.Responses ??= [];
        if (_wrapper.WrapSuccessResponses)
        {
            WrapSuccess(operation, context, schemas);
        }

        if (_wrapper.WrapErrorResponses)
        {
            ReplaceErrors(operation, context, schemas);
        }
    }

    /// <summary>
    /// A <c>Result.Success()</c> that is not wrapped (<c>WrapSuccessResponses = false</c>, an endpoint the wrapper skips)
    /// has no body: the runtime answers 204, where the generator documented 200.
    /// </summary>
    private static void DocumentNoContent(OpenApiOperation operation)
    {
        if (operation.Responses?.Remove("200") == true)
        {
            operation.Responses.TryAdd("204", new OpenApiResponse { Description = EnvelopeTexts.NoContent });
        }
    }

    private void WrapSuccess(OpenApiOperation operation, OperationFilterContext context, EnvelopeSchemas schemas)
    {
        var returnType = ResponseBodies.ReturnType(context.ApiDescription.ActionDescriptor);
        if (returnType == typeof(Errors.Result))
        {
            // Result.Success() is written as an envelope with null data; the generator sees no body at all.
            foreach (var (key, value) in operation.Responses!.ToArray())
            {
                if (int.TryParse(key, CultureInfo.InvariantCulture, out var status) && status is >= 200 and < 300 and not 204
                    && value is OpenApiResponse { Content: not { Count: > 0 } } response)
                {
                    response.Content = new Dictionary<string, IOpenApiMediaType>
                    {
                        [JsonContentType] = new OpenApiMediaType { Schema = schemas.Success("ApiResponseOfVoid", EnvelopeSchemas.NoData()) },
                    };
                }
            }

            return;
        }

        if (returnType == typeof(IResult)
            && operation.Responses!.TryGetValue("200", out var untyped) && untyped is OpenApiResponse { Content: not { Count: > 0 } } anyResponse)
        {
            // An IResult declares no value type: a value it carries is written as envelope data of any type.
            anyResponse.Content = new Dictionary<string, IOpenApiMediaType>
            {
                [JsonContentType] = new OpenApiMediaType { Schema = schemas.Success("ApiResponseOfObject", EnvelopeSchemas.AnyData()) },
            };
        }

        foreach (var responseType in context.ApiDescription.SupportedResponseTypes)
        {
            var type = responseType.Type;
            if (responseType.StatusCode is < 200 or > 299
                || type is null || type == typeof(void)
                || ResponseBodies.IsWrittenRaw(type)
                || IsExcludedType(type)
                || operation.Responses?.TryGetValue(responseType.StatusCode.ToString(CultureInfo.InvariantCulture), out var response) is not true
                || response is not OpenApiResponse { Content: { Count: > 0 } content })
            {
                continue;
            }

            // An action that already returns the envelope is written as-is by the runtime: no page reshaping, and its
            // data is documented like any other T.
            var declaredType = type;
            var asIs = ResponseBodies.EnvelopeDataOf(type) is not null;
            if (ResponseBodies.EnvelopeDataOf(type) is { } envelopeData)
            {
                type = envelopeData;
            }

            IOpenApiSchema data;
            string id;
            if (!asIs && ResponseWrapperEndpoints.GetPageItemType(type, _wrapper) is { } itemType)
            {
                var item = context.SchemaGenerator.GenerateSchema(itemType, context.SchemaRepository);
                data = schemas.Page(item);
                id = "ApiResponseOfPageOf" + NameOf(itemType);
            }
            else
            {
                data = context.SchemaGenerator.GenerateSchema(type, context.SchemaRepository);
                id = "ApiResponseOf" + NameOf(type);
            }

            var envelope = schemas.Success(id, data);
            if (asIs)
            {
                envelope = schemas.Derived(
                    declaredType, envelope, ResponseBodies.OwnEnvelopeMembers(declaredType, Json));
            }

            foreach (var mediaType in content.Keys.ToArray())
            {
                EnvelopeSchemas.Replaced(context.SchemaRepository, content[mediaType].Schema);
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
                content[JsonContentType] = new OpenApiMediaType { Schema = envelope };
            }
        }
    }

    private void ReplaceErrors(OpenApiOperation operation, OperationFilterContext context, EnvelopeSchemas schemas)
    {
        var problemFormat = _wrapper.ErrorFormat == ErrorResponseFormat.ProblemDetails;
        foreach (var (key, value) in operation.Responses!.ToArray())
        {
            if (value is OpenApiResponse response && int.TryParse(key, CultureInfo.InvariantCulture, out var status) && status >= 400)
            {
                if (problemFormat && ResponseBodies.IsErrorData(DeclaredType(context.ApiDescription, status)))
                {
                    continue; // ProblemDetails has no place for an error result's own body: the runtime writes it unchanged.
                }

                foreach (var media in response.Content?.Values ?? [])
                {
                    EnvelopeSchemas.Replaced(context.SchemaRepository, media.Schema);
                }

                response.Content = ErrorContent(status, problemFormat, context, schemas);
            }
        }

        if (_openApi.DocumentServerError && !operation.Responses!.ContainsKey("500"))
        {
            operation.Responses.Add("500", new OpenApiResponse
            {
                Description = EnvelopeTexts.InternalServerError,
                Content = ErrorContent(500, problemFormat, context, schemas),
            });
        }
    }

    private static Dictionary<string, IOpenApiMediaType> ErrorContent(
        int status, bool problemFormat, OperationFilterContext context, EnvelopeSchemas schemas)
    {
        if (!problemFormat)
        {
            return new() { [JsonContentType] = new OpenApiMediaType { Schema = schemas.ErrorResponse() } };
        }

        var problem = Problem(typeof(ProblemDetails));

        // A validation failure (reported as 400, or 422 when remapped) writes errors as field -> messages; any other
        // error at those statuses (BadRequestException, BadRequest("message")) writes the messages as an array.
        if (status is 400 or 422)
        {
            problem = new OpenApiSchema { OneOf = [Problem(typeof(HttpValidationProblemDetails)), problem] };
        }

        return new() { [ProblemContentType] = new OpenApiMediaType { Schema = problem } };

        IOpenApiSchema Problem(Type type)
        {
            var schema = context.SchemaGenerator.GenerateSchema(type, context.SchemaRepository);
            schemas.AddProblemExtensions(schema);
            return schema;
        }
    }

    private static Type? DeclaredType(Microsoft.AspNetCore.Mvc.ApiExplorer.ApiDescription api, int status) =>
        api.SupportedResponseTypes.FirstOrDefault(r => r.StatusCode == status && r.Type is not null && r.Type != typeof(void))?.Type;

    // ExcludedPaths entries are request paths ("/health"): the runtime rule, ResponseWrapperEndpoints.IsExcludedPath.
    private bool IsExcludedPath(Microsoft.AspNetCore.Mvc.ApiExplorer.ApiDescription api)
    {
        var path = new PathString("/" + api.RelativePath?.Split('?')[0].TrimStart('/'));
        return ResponseWrapperEndpoints.IsExcludedPath(path, _wrapper);
    }

    private bool IsExcludedType(Type type) => _wrapper.ExcludedTypes.Any(excluded => excluded.IsAssignableFrom(type));

    // Same naming as the generator's own ids, with collections spelled out: List<UserDto> -> ListOfUserDto.
    private string NameOf(Type type)
    {
        type = Nullable.GetUnderlyingType(type) ?? type;
        if (DictionaryValueType(type) is { } value)
        {
            return "DictionaryOf" + NameOf(value);
        }

        if (EnumerableItemType(type) is { } item)
        {
            return "ListOf" + NameOf(item);
        }

        var id = swaggerOptions.Value.SchemaGeneratorOptions.SchemaIdSelector(type);
        return new string([.. id.Where(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_')]);
    }

    internal static Type? EnumerableItemType(Type type)
    {
        if (type == typeof(string))
        {
            return null;
        }

        if (type.IsArray)
        {
            return type.GetElementType();
        }

        return type.GetInterfaces().Append(type)
            .FirstOrDefault(i => i.IsGenericType && i.GetGenericTypeDefinition() == typeof(IEnumerable<>))
            ?.GetGenericArguments()[0];
    }

    private static Type? DictionaryValueType(Type type) =>
        type.GetInterfaces().Append(type)
            .FirstOrDefault(i => i.IsGenericType
                && i.GetGenericTypeDefinition() is var d
                && (d == typeof(IDictionary<,>) || d == typeof(IReadOnlyDictionary<,>)))
            ?.GetGenericArguments()[1];
}
