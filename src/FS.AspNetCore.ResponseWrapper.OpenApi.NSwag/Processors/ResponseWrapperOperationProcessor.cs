using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Endpoints;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Internal;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using Namotion.Reflection;
using NJsonSchema;
using NSwag;
using NSwag.Generation.AspNetCore;
using NSwag.Generation.Processors;
using NSwag.Generation.Processors.Contexts;
using MvcJsonOptions = Microsoft.AspNetCore.Mvc.JsonOptions;
using HttpJsonOptions = Microsoft.AspNetCore.Http.Json.JsonOptions;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Processors;

/// <summary>
/// Rewrites the responses of operations that ResponseWrapper wraps at runtime so the document describes what the
/// client receives: success payloads become <c>ApiResponseOf{T}</c>, error responses the shared
/// <c>ApiErrorResponse</c> (or problem details). Decisions are made per operation, from the endpoint metadata
/// ApiExplorer exposes, with the core's own <see cref="ResponseWrapperEndpoints.IsWrapped(IEnumerable{object}, ResponseWrapperOptions)"/>.
/// Everything happens while the document is generated; nothing runs per request.
/// </summary>
public sealed class ResponseWrapperOperationProcessor(IServiceProvider services) : IOperationProcessor
{
    private const string ProblemJson = "application/problem+json";

    /// <inheritdoc />
    public bool Process(OperationProcessorContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        if (context is not AspNetCoreOperationProcessorContext { ApiDescription: { } api })
        {
            return true;
        }

        var wrapper = services.GetService<ResponseWrapperOptions>()
            ?? throw new InvalidOperationException(
                "ResponseWrapper services are not registered. Call services.AddResponseWrapper() before generating the document.");
        var addOn = services.GetService<IOptions<ResponseWrapperOpenApiOptions>>()?.Value ?? new ResponseWrapperOpenApiOptions();

        if (!ResponseWrapperEndpoints.IsWrapped(api.ActionDescriptor.EndpointMetadata ?? [], wrapper)
            || IsExcludedPath(context.OperationDescription.Path, wrapper))
        {
            return true;
        }

        var schemas = new EnvelopeSchemas(context.Document, context.SchemaResolver, NamingPolicy(api));
        var operation = context.OperationDescription.Operation;

        foreach (var (key, response) in operation.Responses.ToList())
        {
            if (!int.TryParse(key, out var status))
            {
                continue;
            }

            if (status is >= 200 and < 300)
            {
                if (wrapper.WrapSuccessResponses)
                {
                    WrapSuccess(context, api, wrapper, schemas, status, response);
                }
            }
            else if (status >= 400 && wrapper.WrapErrorResponses)
            {
                UseErrorSchema(context, response, schemas, wrapper, status);
            }
        }

        if (addOn.DocumentServerError && wrapper.WrapErrorResponses && !operation.Responses.ContainsKey("500"))
        {
            var serverError = new OpenApiResponse { Description = "Internal Server Error" };
            UseErrorSchema(context, serverError, schemas, wrapper, 500);
            operation.Responses["500"] = serverError;
        }

        return true;
    }

    private static void WrapSuccess(
        OperationProcessorContext context,
        ApiDescription api,
        ResponseWrapperOptions wrapper,
        EnvelopeSchemas schemas,
        int status,
        OpenApiResponse response)
    {
        var original = response.Schema;
        if (original is null)
        {
            return;
        }

        // NSwag invents a body for responses ApiExplorer does not type (IActionResult); the runtime leaves those alone.
        var clrType = api.SupportedResponseTypes
            .FirstOrDefault(r => r.StatusCode == status && r.Type is not null && r.Type != typeof(void))?.Type;
        if (clrType is null || IsExcludedType(clrType, wrapper))
        {
            return;
        }

        JsonSchema payload;
        string name;
        if (ResponseWrapperEndpoints.GetPageItemType(clrType, wrapper) is { } itemType)
        {
            var item = Generate(context, itemType);
            payload = schemas.Page(item);
            name = "PageOf" + SchemaNames.Of(item, context.Document);
        }
        else if (IsEnvelope(clrType))
        {
            // An action that already returns the envelope is written as-is: document its data like any other T.
            payload = Generate(context, clrType.GetGenericArguments()[0]);
            name = SchemaNames.Of(payload, context.Document);
        }
        else
        {
            payload = original;
            name = SchemaNames.Of(original, context.Document);
        }

        response.Schema = EnvelopeSchemas.ReferenceTo(schemas.Success(payload, name));
    }

    private static JsonSchema Generate(OperationProcessorContext context, Type type) =>
        context.SchemaGenerator.GenerateWithReferenceAndNullability<JsonSchema>(
            type.ToContextualType(), false, context.SchemaResolver);

    private static void UseErrorSchema(
        OperationProcessorContext context, OpenApiResponse response, EnvelopeSchemas schemas, ResponseWrapperOptions wrapper, int status)
    {
        if (wrapper.ErrorFormat == ErrorResponseFormat.ProblemDetails)
        {
            // Field errors are written for validation failures, which the runtime reports as 400 (422 when remapped).
            var validation = status is 400 or 422;
            var problem = EnvelopeSchemas.ExtendProblem(
                Generate(context, validation ? typeof(HttpValidationProblemDetails) : typeof(ProblemDetails)), validation);
            response.Content.Clear();
            response.Content[ProblemJson] = new OpenApiMediaType { Schema = problem };
        }
        else
        {
            response.Schema = EnvelopeSchemas.ReferenceTo(schemas.Error());
        }
    }

    private static bool IsEnvelope(Type type) =>
        type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ApiResponse<>);

    private static bool IsExcludedType(Type type, ResponseWrapperOptions options) =>
        options.ExcludedTypes.Any(excluded => excluded.IsAssignableFrom(type));

    private static bool IsExcludedPath(string path, ResponseWrapperOptions options)
    {
        var requestPath = new PathString(path.StartsWith('/') ? path : "/" + path);
        return options.ExcludedPaths.Any(excluded => requestPath.StartsWithSegments(excluded, StringComparison.OrdinalIgnoreCase));
    }

    private JsonNamingPolicy? NamingPolicy(ApiDescription api) =>
        api.ActionDescriptor is ControllerActionDescriptor
            ? services.GetService<IOptions<MvcJsonOptions>>()?.Value.JsonSerializerOptions.PropertyNamingPolicy
            : services.GetService<IOptions<HttpJsonOptions>>()?.Value.SerializerOptions.PropertyNamingPolicy;
}
