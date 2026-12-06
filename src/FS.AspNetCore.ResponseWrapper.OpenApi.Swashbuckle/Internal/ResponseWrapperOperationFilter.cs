using System.Globalization;
using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Endpoints;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Extensions.Options;
using Microsoft.OpenApi;
using Swashbuckle.AspNetCore.SwaggerGen;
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
    IOptions<MvcJsonOptions> mvcJson) : IOperationFilter
{
    private const string JsonContentType = "application/json";
    private const string ProblemContentType = "application/problem+json";

    private readonly ResponseWrapperOptions _wrapper = wrapperOptions.Value;
    private readonly ResponseWrapperOpenApiOptions _openApi = openApiOptions.Value;

    public void Apply(OpenApiOperation operation, OperationFilterContext context)
    {
        var api = context.ApiDescription;
        if (!ResponseWrapperEndpoints.IsWrapped(api.ActionDescriptor.EndpointMetadata ?? [], _wrapper) || IsExcludedPath(api))
        {
            return;
        }

        // The policy Swashbuckle itself applies to every schema it generates (MVC JsonOptions), so the envelope and
        // the data inside it never disagree within one document.
        var schemas = new EnvelopeSchemas(
            context.SchemaGenerator, context.SchemaRepository, mvcJson.Value.JsonSerializerOptions.PropertyNamingPolicy);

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

    private void WrapSuccess(OpenApiOperation operation, OperationFilterContext context, EnvelopeSchemas schemas)
    {
        foreach (var responseType in context.ApiDescription.SupportedResponseTypes)
        {
            var type = responseType.Type;
            if (responseType.StatusCode is < 200 or > 299
                || type is null || type == typeof(void)
                || IsExcludedType(type)
                || operation.Responses?.TryGetValue(responseType.StatusCode.ToString(CultureInfo.InvariantCulture), out var response) is not true
                || response is not OpenApiResponse { Content: { Count: > 0 } content })
            {
                continue;
            }

            // An action that already returns the envelope is written as-is by the runtime: document its data like any other T.
            if (IsEnvelope(type))
            {
                type = type.GetGenericArguments()[0];
            }

            IOpenApiSchema data;
            string id;
            if (ResponseWrapperEndpoints.GetPageItemType(type, _wrapper) is { } itemType)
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
            foreach (var mediaType in content.Keys.ToArray())
            {
                content[mediaType] = new OpenApiMediaType { Schema = envelope };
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
                response.Content = ErrorContent(status, problemFormat, context, schemas);
            }
        }

        if (_openApi.DocumentServerError && !operation.Responses!.ContainsKey("500"))
        {
            operation.Responses.Add("500", new OpenApiResponse
            {
                Description = "Internal Server Error",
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

        var problem = context.SchemaGenerator.GenerateSchema(
            status is 400 or 422 ? typeof(HttpValidationProblemDetails) : typeof(ProblemDetails),
            context.SchemaRepository);
        schemas.AddProblemExtensions(problem);
        return new() { [ProblemContentType] = new OpenApiMediaType { Schema = problem } };
    }

    // ExcludedPaths entries are request paths ("/health"): whole segments, case-insensitive, like the runtime.
    private bool IsExcludedPath(Microsoft.AspNetCore.Mvc.ApiExplorer.ApiDescription api)
    {
        var path = new PathString("/" + api.RelativePath?.Split('?')[0].TrimStart('/'));
        return _wrapper.ExcludedPaths.Any(excluded => path.StartsWithSegments(excluded, StringComparison.OrdinalIgnoreCase));
    }

    private bool IsExcludedType(Type type) => _wrapper.ExcludedTypes.Any(excluded => excluded.IsAssignableFrom(type));

    private static bool IsEnvelope(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ApiResponse<>);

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
