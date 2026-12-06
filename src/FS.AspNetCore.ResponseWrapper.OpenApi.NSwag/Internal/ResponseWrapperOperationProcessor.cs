using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Endpoints;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Models;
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

namespace FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Internal;

/// <summary>
/// Rewrites the responses of operations that ResponseWrapper wraps at runtime so the document describes what the
/// client receives: success payloads become <c>ApiResponseOf{T}</c>, error responses the shared
/// <c>ApiErrorResponse</c> (or problem details). Decisions are made per operation, from the endpoint metadata
/// ApiExplorer exposes, with the core's own <see cref="ResponseWrapperEndpoints.IsWrapped(IEnumerable{object}, ResponseWrapperOptions)"/>.
/// Everything happens while the document is generated; nothing runs per request. Added only by
/// <c>settings.AddResponseWrapper(services)</c> on ASP.NET Core generator settings, so every context carries an
/// <c>ApiDescription</c>.
/// </summary>
internal sealed class ResponseWrapperOperationProcessor(IServiceProvider services) : IOperationProcessor
{
    private const string ProblemJson = "application/problem+json";

    public bool Process(OperationProcessorContext context)
    {
        ArgumentNullException.ThrowIfNull(context);

        var api = ((AspNetCoreOperationProcessorContext)context).ApiDescription;
        var wrapper = services.GetService<ResponseWrapperOptions>()
            ?? throw new InvalidOperationException(
                "ResponseWrapper services are not registered. Call services.AddResponseWrapper() before generating the document.");
        var addOn = services.GetService<IOptions<ResponseWrapperOpenApiOptions>>()?.Value ?? new ResponseWrapperOpenApiOptions();

        var operation = context.OperationDescription.Operation;
        var returnType = ResponseBodies.ReturnType(api.ActionDescriptor);
        var wrapped = ResponseWrapperEndpoints.IsWrapped(api.ActionDescriptor.EndpointMetadata ?? [], wrapper)
            && !IsExcludedPath(context.OperationDescription.Path, wrapper);
        if (returnType == typeof(Result) && (!wrapped || !wrapper.WrapSuccessResponses))
        {
            DocumentNoContent(context.Document, operation);
        }

        if (!wrapped)
        {
            return true;
        }

        var schemas = new EnvelopeSchemas(context.Document, context.SchemaResolver, NamingPolicy(api));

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
                    if (status != StatusCodes.Status204NoContent && returnType == typeof(Result))
                    {
                        // Result.Success() is written as an envelope with null data; the generator sees no body at all
                        // (or a binary one for an MVC action it cannot type).
                        response.Content.Clear();
                        response.Schema = EnvelopeSchemas.ReferenceTo(schemas.SuccessWithoutData());
                    }
                    else if (status == StatusCodes.Status200OK && returnType == typeof(IResult) && DeclaredType(api, status) is null)
                    {
                        // An IResult declares no value type (NSwag invents a binary body): a value it carries is written
                        // as envelope data of any type.
                        response.Content.Clear();
                        response.Schema = EnvelopeSchemas.ReferenceTo(schemas.SuccessWithAnyData());
                    }
                    else
                    {
                        WrapSuccess(context, api, wrapper, schemas, status, response, JsonOptions(api));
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
        OpenApiResponse response,
        JsonSerializerOptions json)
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
        var asIs = false;
        if (ResponseWrapperEndpoints.GetPageItemType(clrType, wrapper) is { } itemType)
        {
            var item = Generate(context, itemType);
            payload = schemas.Page(item);
            name = "PageOf" + SchemaNames.Of(item, context.Document, itemType);
        }
        else if (ResponseBodies.EnvelopeDataOf(clrType) is { } envelopeData)
        {
            // An action that already returns the envelope is written as-is: document its data like any other T.
            payload = Generate(context, envelopeData);
            name = SchemaNames.Of(payload, context.Document, envelopeData);
            asIs = true;
        }
        else
        {
            payload = original;
            name = SchemaNames.Of(original, context.Document, clrType);
        }

        ComponentPruner.Replaced(context.Document, original);
        var envelope = schemas.Success(payload, name);
        if (asIs)
        {
            envelope = schemas.Derived(original.ActualSchema, envelope, ResponseBodies.OwnEnvelopeMembers(clrType, json));
        }

        response.Schema = EnvelopeSchemas.ReferenceTo(envelope);
    }

    /// <summary>
    /// A <c>Result.Success()</c> that is not wrapped (<c>WrapSuccessResponses = false</c>, an endpoint the wrapper skips)
    /// has no body: the runtime answers 204, where the generator documented 200.
    /// </summary>
    private static void DocumentNoContent(OpenApiDocument document, OpenApiOperation operation)
    {
        if (operation.Responses.Remove("200", out var documented))
        {
            ComponentPruner.Replaced(document, documented.Schema);
            operation.Responses.TryAdd("204", new OpenApiResponse { Description = EnvelopeTexts.NoContent });
        }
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

    private static bool IsExcludedType(Type type, ResponseWrapperOptions options) =>
        options.ExcludedTypes.Any(excluded => excluded.IsAssignableFrom(type));

    private static bool IsExcludedPath(string path, ResponseWrapperOptions options)
    {
        var requestPath = new PathString(path.StartsWith('/') ? path : "/" + path);
        return ResponseWrapperEndpoints.IsExcludedPath(requestPath, options);
    }

    private JsonNamingPolicy? NamingPolicy(ApiDescription api) => JsonOptions(api).PropertyNamingPolicy;

    // The serializer options the runtime writes the response with: MVC's for controllers, the HTTP ones for minimal endpoints.
    private JsonSerializerOptions JsonOptions(ApiDescription api) =>
        api.ActionDescriptor is ControllerActionDescriptor
            ? services.GetRequiredService<IOptions<MvcJsonOptions>>().Value.JsonSerializerOptions
            : services.GetRequiredService<IOptions<HttpJsonOptions>>().Value.SerializerOptions;
}
