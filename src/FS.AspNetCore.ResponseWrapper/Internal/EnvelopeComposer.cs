using System.Collections.Concurrent;
using System.Reflection;
using FS.AspNetCore.ResponseWrapper.Context;
using FS.AspNetCore.ResponseWrapper.Errors;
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

    /// <summary>
    /// Whether a <c>Result</c> success value is written without an envelope: it already is one (by value, or by declared
    /// type so a <c>null</c> envelope is written as no content), or its declared (<paramref name="valueType"/>) or runtime
    /// type is in <see cref="ResponseWrapperOptions.ExcludedTypes"/>.
    /// </summary>
    public bool IsWrittenAsIs(object? value, Type valueType) =>
        GetPlan(valueType).IsEnvelope
        || RequestFilter.IsExcludedType(valueType, _options)
        || (value is not null && (IsEnvelope(value) || RequestFilter.IsExcludedType(value.GetType(), _options)));

    /// <summary>
    /// Composes a success envelope. Field precedence: <paramref name="overrides"/> (Result.With*) →
    /// <see cref="IResponseContext"/> → <c>IHas*</c> on the root value.
    /// </summary>
    /// <param name="value">The data; <c>null</c> for a <c>Result</c> without value.</param>
    /// <param name="httpContext">The current request.</param>
    /// <param name="overrides">Envelope fields set on a <c>Result</c>.</param>
    /// <param name="declaredType">Data type used when <paramref name="value"/> is <c>null</c>.</param>
    /// <param name="keepDeclaredType">
    /// Data type is <paramref name="declaredType"/> rather than the runtime type of <paramref name="value"/>
    /// (see <see cref="DeclaredTypeRule"/>), as long as no transformer or pagination replaced the value.
    /// </param>
    public async Task<object> ComposeSuccessAsync(
        object? value,
        HttpContext httpContext,
        EnvelopeOverrides? overrides = null,
        Type? declaredType = null,
        bool keepDeclaredType = false)
    {
        var responseContext = httpContext.RequestServices.GetService<IResponseContext>();
        var valueType = keepDeclaredType && declaredType is not null ? declaredType : value?.GetType();
        var data = value is null
            ? null
            : ApplyTransformers(value, value, valueType!, httpContext, ResponseTransformerStage.BeforePagination);

        PaginationMetadata? pagination = null;
        if (data is not null
            && _options.EnablePaginationMetadata
            && paginationResolver.TryResolve(data, out var pageData, out var pageMetadata))
        {
            data = pageData;
            pagination = pageMetadata;
        }

        if (data is not null)
        {
            data = ApplyTransformers(data, value, valueType!, httpContext, ResponseTransformerStage.AfterPagination);
        }

        var parts = new EnvelopeParts(
            Data: data,
            Success: true,
            Message: overrides?.Message ?? responseContext?.Message ?? (value as IHasMessage)?.Message,
            StatusCode: overrides?.StatusCode ?? responseContext?.StatusCode ?? (value as IHasStatusCode)?.StatusCode,
            Errors: null,
            ValidationErrors: null,
            Metadata: await metadataBuilder.BuildAsync(
                httpContext,
                (value as IHasMetadata)?.Metadata,
                responseContext,
                overrides?.Metadata,
                responseContext?.Pagination ?? pagination));

        var dataType = keepDeclaredType && declaredType is not null && data is not null && ReferenceEquals(data, value)
            ? declaredType
            : data?.GetType() ?? declaredType ?? typeof(object);
        var plan = GetPlan(dataType);
        var envelope = plan.Create(parts);
        await plan.Enrich(envelope, Enrichers, httpContext, logger);

        (responseContext as ResponseContext)?.Complete();
        ResponseTelemetry.RecordSuccess(httpContext, _options);
        Log.Wrapped(logger, parts.Metadata.RequestId ?? string.Empty, plan.DataTypeName);
        return envelope;
    }

    /// <summary>
    /// Composes an error envelope (<c>success: false</c>). Message and code come from <paramref name="error"/>
    /// unless <paramref name="overrides"/> sets them; <see cref="IResponseContext"/> describes the success outcome
    /// and is not applied. Enrichers and transformers do not run on errors.
    /// </summary>
    /// <param name="error">The error to write.</param>
    /// <param name="httpContext">The current request.</param>
    /// <param name="overrides">Envelope fields set on a failed <c>Result</c>.</param>
    /// <param name="data">Body of an MVC error result that is neither a message nor ProblemDetails; kept as <c>data</c>.</param>
    public async Task<object> ComposeErrorAsync(
        ErrorDescriptor error,
        HttpContext httpContext,
        EnvelopeOverrides? overrides = null,
        object? data = null)
    {
        var parts = new EnvelopeParts(
            Data: data,
            Success: false,
            Message: overrides?.Message ?? error.Message,
            StatusCode: overrides?.StatusCode ?? error.Code,
            Errors: [.. error.Errors],
            ValidationErrors: error.ValidationErrors,
            Metadata: await metadataBuilder.BuildAsync(httpContext, null, null, overrides?.Metadata, null));

        (httpContext.RequestServices.GetService<IResponseContext>() as ResponseContext)?.Complete();
        ResponseTelemetry.RecordError(httpContext, error, _options);
        return GetPlan(data?.GetType() ?? typeof(object)).Create(parts);
    }

    /// <summary>
    /// Runs the transformers of <paramref name="stage"/>. While the data is still the original <paramref name="value"/>
    /// its type is <paramref name="valueType"/> (the declared type when that one is kept); once replaced, the runtime type.
    /// </summary>
    private object ApplyTransformers(
        object data,
        object? value,
        Type valueType,
        HttpContext httpContext,
        ResponseTransformerStage stage)
    {
        foreach (var transformer in _options.ResponseTransformers)
        {
            if (transformer.Stage == stage && transformer.CanTransform(data.GetType()))
            {
                var dataType = ReferenceEquals(data, value) ? valueType : data.GetType();
                data = transformer.Transform(data, dataType, httpContext);
            }
        }

        return data;
    }

    private TypePlan GetPlan(Type dataType) =>
        _plans.GetOrAdd(dataType, static type =>
            IsApiResponse(type)
                ? TypePlan.ForEnvelope(type)
                : CreatePlanMethod.MakeGenericMethod(type).CreateDelegate<Func<TypePlan>>()());

    /// <summary>An <see cref="ApiResponse{T}"/> or a class derived from one (an application's own envelope type).</summary>
    private static bool IsApiResponse(Type type)
    {
        for (var current = type; current is not null; current = current.BaseType)
        {
            if (current.IsGenericType && current.GetGenericTypeDefinition() == typeof(ApiResponse<>))
            {
                return true;
            }
        }

        return false;
    }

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
            ValidationErrors = parts.ValidationErrors,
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
        IReadOnlyDictionary<string, string[]>? ValidationErrors,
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
