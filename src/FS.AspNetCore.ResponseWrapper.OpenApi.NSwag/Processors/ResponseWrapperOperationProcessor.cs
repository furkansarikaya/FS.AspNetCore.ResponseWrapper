using System.Reflection;
using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Endpoints;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Internal;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.WebUtilities;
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
                    if (status != StatusCodes.Status204NoContent && ReturnsValuelessResult(api))
                    {
                        // Result.Success() is written as an envelope with null data; the generator sees no body at all
                        // (or a binary one for an MVC action it cannot type).
                        response.Content.Clear();
                        response.Schema = EnvelopeSchemas.ReferenceTo(schemas.SuccessWithoutData());
                    }
                    else
                    {
                        WrapSuccess(context, api, wrapper, schemas, status, response);
                    }

                    Describe(response, status);
                }
            }
            else if (status >= 400 && wrapper.WrapErrorResponses)
            {
                if (wrapper.ErrorFormat == ErrorResponseFormat.ProblemDetails && ResponseBodies.IsErrorData(DeclaredType(api, status)))
                {
                    continue; // ProblemDetails has no place for an error result's own body: the runtime writes it unchanged.
                }

                UseErrorSchema(context, response, schemas, wrapper, status);
                Describe(response, status);
            }
        }

        if (addOn.DocumentServerError && wrapper.WrapErrorResponses && !operation.Responses.ContainsKey("500"))
        {
            var serverError = new OpenApiResponse { Description = EnvelopeTexts.InternalServerError };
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
        var clrType = DeclaredType(api, status);
        if (clrType is null || ResponseBodies.IsWrittenRaw(clrType) || IsExcludedType(clrType, wrapper))
        {
            return;
        }

        JsonSchema payload;
        string name;
        if (ResponseWrapperEndpoints.GetPageItemType(clrType, wrapper) is { } itemType)
        {
            var item = Generate(context, itemType);
            payload = schemas.Page(item);
            name = "PageOf" + SchemaNames.Of(item, context.Document, itemType);
        }
        else if (EnvelopeDataOf(clrType) is { } envelopeData)
        {
            // An action that already returns the envelope is written as-is: document its data like any other T.
            payload = Generate(context, envelopeData);
            name = SchemaNames.Of(payload, context.Document, envelopeData);
        }
        else
        {
            payload = original;
            name = SchemaNames.Of(original, context.Document, clrType);
        }

        ComponentPruner.Replaced(context.Document, original);
        response.Schema = EnvelopeSchemas.ReferenceTo(schemas.Success(payload, name));
    }

    private static Type? DeclaredType(ApiDescription api, int status) =>
        api.SupportedResponseTypes.FirstOrDefault(r => r.StatusCode == status && r.Type is not null && r.Type != typeof(void))?.Type;

    // NSwag leaves a response without XML docs undescribed; the other OpenAPI add-ons use the status phrase.
    private static void Describe(OpenApiResponse response, int status)
    {
        if (string.IsNullOrEmpty(response.Description))
        {
            response.Description = ReasonPhrases.GetReasonPhrase(status);
        }
    }

    private static JsonSchema Generate(OperationProcessorContext context, Type type) =>
        context.SchemaGenerator.GenerateWithReferenceAndNullability<JsonSchema>(
            type.ToContextualType(), false, context.SchemaResolver);

    private static void UseErrorSchema(
        OperationProcessorContext context, OpenApiResponse response, EnvelopeSchemas schemas, ResponseWrapperOptions wrapper, int status)
    {
        if (wrapper.ErrorFormat == ErrorResponseFormat.ProblemDetails)
        {
            var problem = EnvelopeSchemas.ExtendProblem(Generate(context, typeof(ProblemDetails)), validation: false);

            // A validation failure (reported as 400, or 422 when remapped) writes errors as field -> messages; any other
            // error at those statuses (BadRequestException, BadRequest("message")) writes the messages as an array.
            if (status is 400 or 422)
            {
                var validation = EnvelopeSchemas.ExtendProblem(Generate(context, typeof(HttpValidationProblemDetails)), validation: true);
                problem = new JsonSchema { OneOf = { validation, problem } };
            }

            foreach (var media in response.Content.Values)
            {
                ComponentPruner.Replaced(context.Document, media.Schema);
            }

            response.Content.Clear();
            response.Content[ProblemJson] = new OpenApiMediaType { Schema = problem };
        }
        else
        {
            ComponentPruner.Replaced(context.Document, response.Schema);
            response.Schema = EnvelopeSchemas.ReferenceTo(schemas.Error());
        }
    }

    /// <summary>Whether the endpoint returns the non-generic <see cref="Result"/> (directly, or as a task of it).</summary>
    private static bool ReturnsValuelessResult(ApiDescription api)
    {
        var method = api.ActionDescriptor is ControllerActionDescriptor controller
            ? controller.MethodInfo
            : api.ActionDescriptor.EndpointMetadata?.OfType<MethodInfo>().FirstOrDefault();
        var type = method?.ReturnType;
        if (type is { IsGenericType: true } && type.GetGenericTypeDefinition() is var definition
            && (definition == typeof(Task<>) || definition == typeof(ValueTask<>)))
        {
            type = type.GetGenericArguments()[0];
        }

        return type == typeof(Result);
    }

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<Type, Type?> EnvelopeData = new();

    /// <summary>The <c>T</c> of <c>ApiResponse&lt;T&gt;</c> when <paramref name="type"/> is, or derives from, it; otherwise <see langword="null"/>.</summary>
    private static Type? EnvelopeDataOf(Type type) => EnvelopeData.GetOrAdd(type, static t =>
    {
        for (var current = t; current is not null; current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(ApiResponse<>))
            {
                return current.GetGenericArguments()[0];
            }
        }

        return null;
    });

    private static bool IsExcludedType(Type type, ResponseWrapperOptions options) =>
        options.ExcludedTypes.Any(excluded => excluded.IsAssignableFrom(type));

    private static bool IsExcludedPath(string path, ResponseWrapperOptions options)
    {
        var requestPath = new PathString(path.StartsWith('/') ? path : "/" + path);
        return ResponseWrapperEndpoints.IsExcludedPath(requestPath, options);
    }

    private JsonNamingPolicy? NamingPolicy(ApiDescription api) =>
        api.ActionDescriptor is ControllerActionDescriptor
            ? services.GetService<IOptions<MvcJsonOptions>>()?.Value.JsonSerializerOptions.PropertyNamingPolicy
            : services.GetService<IOptions<HttpJsonOptions>>()?.Value.SerializerOptions.PropertyNamingPolicy;
}
