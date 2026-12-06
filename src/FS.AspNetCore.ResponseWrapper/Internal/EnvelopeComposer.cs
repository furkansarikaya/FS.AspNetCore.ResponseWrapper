using System.Collections.Concurrent;
using System.Reflection;
using FS.AspNetCore.ResponseWrapper.Context;
using FS.AspNetCore.ResponseWrapper.Extensibility;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace FS.AspNetCore.ResponseWrapper.Internal;

/// <summary>
/// Builds the <see cref="ApiResponse{T}"/> envelope for any host (MVC filter, minimal API filter, exception handler).
/// Per-type work (generic construction, enricher dispatch) is compiled once and cached; nothing here
/// rebuilds or strips the user's object.
/// </summary>
internal sealed class EnvelopeComposer(
    IOptions<ResponseWrapperOptions> options,
    ResponseMetadataBuilder metadataBuilder,
    PaginationResolver paginationResolver,
    ILogger<EnvelopeComposer> logger)
{
    private static readonly MethodInfo CreatePlanMethod =
        typeof(EnvelopeComposer).GetMethod(nameof(CreatePlan), BindingFlags.NonPublic | BindingFlags.Static)!;

    private readonly ResponseWrapperOptions _options = options.Value;
    private readonly ConcurrentDictionary<Type, TypePlan> _plans = new();
    private IResponseEnricher[]? _enrichers;

    private IResponseEnricher[] Enrichers => _enrichers ??= [.. _options.ResponseEnrichers.OrderBy(e => e.Order)];

    /// <summary>Whether <paramref name="value"/> is already an <see cref="ApiResponse{T}"/>.</summary>
    public bool IsEnvelope(object value) => GetPlan(value.GetType()).IsEnvelope;

    public async Task<object> ComposeSuccessAsync(object value, HttpContext httpContext)
    {
        var responseContext = httpContext.RequestServices.GetService<IResponseContext>();
        var data = ApplyTransformers(value, httpContext);

        PaginationMetadata? pagination = null;
        if (_options.EnablePaginationMetadata && paginationResolver.TryResolve(data, out var pageData, out var pageMetadata))
        {
            data = pageData;
            pagination = pageMetadata;
        }

        var parts = new EnvelopeParts(
            Data: data,
            Success: true,
            Message: responseContext?.Message ?? (value as IHasMessage)?.Message,
            StatusCode: responseContext?.StatusCode ?? (value as IHasStatusCode)?.StatusCode,
            Errors: null,
            Metadata: await metadataBuilder.BuildAsync(
                httpContext,
                (value as IHasMetadata)?.Metadata,
                responseContext,
                responseContext?.Pagination ?? pagination));

        var plan = GetPlan(data.GetType());
        var envelope = plan.Create(parts);
        await plan.Enrich(envelope, Enrichers, httpContext, logger);

        (responseContext as ResponseContext)?.Complete();
        Log.Wrapped(logger, parts.Metadata.RequestId ?? string.Empty, plan.DataTypeName);
        return envelope;
    }

    private object ApplyTransformers(object data, HttpContext httpContext)
    {
        foreach (var transformer in _options.ResponseTransformers)
        {
            if (transformer.CanTransform(data.GetType()))
            {
                data = transformer.Transform(data, httpContext);
            }
        }

        return data;
    }

    private TypePlan GetPlan(Type dataType) =>
        _plans.GetOrAdd(dataType, static type =>
            type.IsGenericType && type.GetGenericTypeDefinition() == typeof(ApiResponse<>)
                ? TypePlan.ForEnvelope(type)
                : CreatePlanMethod.MakeGenericMethod(type).CreateDelegate<Func<TypePlan>>()());

    private static TypePlan CreatePlan<T>() => new(
        typeof(T).Name,
        IsEnvelope: false,
        Create: static parts => new ApiResponse<T>
        {
            Data = (T)parts.Data!,
            Success = parts.Success,
            Message = parts.Message,
            StatusCode = parts.StatusCode,
            Errors = parts.Errors,
            Metadata = parts.Metadata,
        },
        Enrich: static (envelope, enrichers, httpContext, logger) =>
            RunEnrichersAsync((ApiResponse<T>)envelope, enrichers, httpContext, logger));

    private static async Task RunEnrichersAsync<T>(
        ApiResponse<T> envelope,
        IResponseEnricher[] enrichers,
        HttpContext httpContext,
        ILogger logger)
    {
        foreach (var enricher in enrichers)
        {
            try
            {
                await enricher.EnrichAsync(envelope, httpContext);
            }
            catch (Exception ex) when (!enricher.IsCritical && ex is not OperationCanceledException)
            {
                Log.EnricherFailed(logger, ex, enricher.GetType().Name);
            }
        }
    }

    internal sealed record EnvelopeParts(
        object? Data,
        bool Success,
        string? Message,
        string? StatusCode,
        List<string>? Errors,
        ResponseMetadata Metadata);

    private sealed record TypePlan(
        string DataTypeName,
        bool IsEnvelope,
        Func<EnvelopeParts, object> Create,
        Func<object, IResponseEnricher[], HttpContext, ILogger, Task> Enrich)
    {
        public static TypePlan ForEnvelope(Type type) => new(
            type.Name,
            IsEnvelope: true,
            Create: _ => throw new InvalidOperationException($"{type.Name} is already an envelope."),
            Enrich: static (_, _, _, _) => Task.CompletedTask);
    }
}
