using FS.AspNetCore.ResponseWrapper.Internal;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.AspNetCore.Mvc.Infrastructure;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Filters;

/// <summary>
/// Global MVC result filter that replaces the value of a successful <see cref="ObjectResult"/> with its
/// <see cref="ApiResponse{T}"/> envelope. The result object itself is kept, so status code, headers
/// (for example <c>Location</c> of <c>CreatedAtAction</c>) and content negotiation behave as before.
/// </summary>
/// <remarks>
/// It is an always-run result filter so results produced before the action runs are seen too, and a
/// resource filter so request timing starts before model binding. Exceptions are not handled here;
/// the exception handler turns them into error envelopes.
/// </remarks>
internal sealed class ApiResponseWrapperFilter(
    IOptions<ResponseWrapperOptions> options,
    EnvelopeComposer composer,
    ResponseMetadataBuilder metadataBuilder) : IAsyncAlwaysRunResultFilter, IAsyncResourceFilter
{
    private readonly ResponseWrapperOptions _options = options.Value;

    public Task OnResourceExecutionAsync(ResourceExecutingContext context, ResourceExecutionDelegate next)
    {
        metadataBuilder.Track(context.HttpContext);
        return next();
    }

    public async Task OnResultExecutionAsync(ResultExecutingContext context, ResultExecutionDelegate next)
    {
        if (ShouldWrap(context) && context.Result is ObjectResult { Value: { } value } result)
        {
            var envelope = await composer.ComposeSuccessAsync(value, context.HttpContext);
            result.Value = envelope;
            result.DeclaredType = envelope.GetType();
        }

        await next();
    }

    private bool ShouldWrap(ResultExecutingContext context)
    {
        if (!_options.WrapSuccessResponses || context.Result is not ObjectResult { Value: { } value } result)
        {
            return false;
        }

        var statusCode = result.StatusCode ?? StatusCodes.Status200OK;
        if (statusCode >= StatusCodes.Status400BadRequest || value is ProblemDetails)
        {
            return false;
        }

        if (RequestFilter.IsExcluded(context.HttpContext, _options))
        {
            return false;
        }

        if (_options.WrapOnlyApiControllers
            && context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<IApiBehaviorMetadata>() is null)
        {
            return false;
        }

        if (composer.IsEnvelope(value) || IsExcludedType(result.GetType()) || IsExcludedType(value.GetType()))
        {
            return false;
        }

        return true;
    }

    private bool IsExcludedType(Type type)
    {
        foreach (var excluded in _options.ExcludedTypes)
        {
            if (excluded.IsAssignableFrom(type))
            {
                return true;
            }
        }

        return false;
    }
}
