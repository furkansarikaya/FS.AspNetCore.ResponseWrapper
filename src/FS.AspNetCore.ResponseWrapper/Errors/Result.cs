using System.Collections.Immutable;
using System.Diagnostics.CodeAnalysis;
using System.Reflection;
using FS.AspNetCore.ResponseWrapper.Endpoints;
using FS.AspNetCore.ResponseWrapper.Internal;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Metadata;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Infrastructure;

namespace FS.AspNetCore.ResponseWrapper.Errors;

/// <summary>
/// Outcome of an operation that returns a value: either a value or an <see cref="Errors.Error"/>, without throwing.
/// Returned from an MVC action or a minimal API endpoint (with or without <c>.WithResponseWrapper()</c>) it becomes
/// the response envelope: success → <c>data</c>; failure → error response with the status of the error.
/// </summary>
/// <remarks>
/// Instances are immutable; every <c>With*</c> method returns a new instance. Envelope fields set with
/// <c>With*</c> take precedence over <c>IResponseContext</c> and over <c>IHas*</c> on the value.
/// For OpenAPI, endpoints returning it declare a 200 response of <typeparamref name="T"/> and carry
/// <see cref="ResponseWrapperEndpointMetadata"/>; OpenAPI integrations wrap that type in the envelope.
/// Writing it requires <c>services.AddResponseWrapper()</c>.
/// </remarks>
/// <typeparam name="T">Type of the value.</typeparam>
[SuppressMessage("Design", "CA1000:Do not declare static members on generic types",
    Justification = "Result<T>.Success/Failure is the conventional factory shape of the Result pattern.")]
public sealed class Result<T> : IResultEnvelope, IResult, IConvertToActionResult, IEndpointMetadataProvider
{
    private readonly T? _value;
    private readonly Error? _error;
    private readonly EnvelopeOverrides _overrides;

    private Result(T? value, Error? error, EnvelopeOverrides overrides)
    {
        _value = value;
        _error = error;
        _overrides = overrides;
    }

    /// <summary>Whether the operation succeeded.</summary>
    [MemberNotNullWhen(false, nameof(_error))]
    public bool IsSuccess => _error is null;

    /// <summary>Whether the operation failed.</summary>
    public bool IsFailure => !IsSuccess;

    /// <summary>The value of a successful result.</summary>
    /// <exception cref="InvalidOperationException">The result is a failure.</exception>
    public T Value => IsSuccess
        ? _value!
        : throw new InvalidOperationException("A failed result has no value. Check IsSuccess or use Match.");

    /// <summary>The error of a failed result.</summary>
    /// <exception cref="InvalidOperationException">The result is a success.</exception>
    public Error Error => _error ?? throw new InvalidOperationException("A successful result has no error. Check IsFailure or use Match.");

    /// <summary>Envelope <c>message</c> set with <see cref="WithMessage"/>.</summary>
    public string? Message => _overrides.Message;

    /// <summary>Envelope <c>statusCode</c> set with <see cref="WithStatusCode"/>.</summary>
    public string? StatusCode => _overrides.StatusCode;

    /// <summary>Entries added to <c>metadata.additional</c> with <see cref="WithMetadata"/>.</summary>
    public IReadOnlyDictionary<string, object?> Metadata => _overrides.Metadata;

    /// <summary>HTTP status of a successful response set with <see cref="WithHttpStatus"/>; <c>null</c> means 200.</summary>
    public int? HttpStatus => _overrides.HttpStatus;

    bool IResultEnvelope.HasValue => true;

    object? IResultEnvelope.Value => _value;

    Type IResultEnvelope.ValueType => typeof(T);

    Error? IResultEnvelope.Error => _error;

    EnvelopeOverrides IResultEnvelope.Overrides => _overrides;

    /// <summary>Creates a successful result.</summary>
    public static Result<T> Success(T value) => new(value, null, EnvelopeOverrides.None);

    /// <summary>Creates a failed result.</summary>
    public static Result<T> Failure(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result<T>(default, error, EnvelopeOverrides.None);
    }

    /// <summary>Wraps <paramref name="value"/> in a successful result.</summary>
    [SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "Success is the named alternate.")]
    public static implicit operator Result<T>(T value) => Success(value);

    /// <summary>Wraps <paramref name="error"/> in a failed result.</summary>
    [SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "Failure is the named alternate.")]
    public static implicit operator Result<T>(Error error) => Failure(error);

    /// <summary>Returns a copy whose envelope <c>message</c> is <paramref name="message"/>.</summary>
    public Result<T> WithMessage(string message) => With(_overrides with { Message = message });

    /// <summary>Returns a copy whose envelope <c>statusCode</c> is <paramref name="statusCode"/>.</summary>
    public Result<T> WithStatusCode(string statusCode) => With(_overrides with { StatusCode = statusCode });

    /// <summary>Returns a copy with <paramref name="key"/> set in <c>metadata.additional</c>.</summary>
    public Result<T> WithMetadata(string key, object? value)
    {
        ArgumentNullException.ThrowIfNull(key);
        return With(_overrides with { Metadata = _overrides.Metadata.SetItem(key, value) });
    }

    /// <summary>Returns a copy that responds with <paramref name="httpStatus"/> (2xx) instead of 200.</summary>
    /// <exception cref="InvalidOperationException">The result is a failure; its status comes from its error.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="httpStatus"/> is not 200–299.</exception>
    public Result<T> WithHttpStatus(int httpStatus)
    {
        EnvelopeOverrides.EnsureSuccessStatus(IsSuccess, httpStatus);
        return With(_overrides with { HttpStatus = httpStatus });
    }

    /// <summary>Returns <paramref name="onSuccess"/>(value) or <paramref name="onFailure"/>(error).</summary>
    public TOut Match<TOut>(Func<T, TOut> onSuccess, Func<Error, TOut> onFailure)
    {
        ArgumentNullException.ThrowIfNull(onSuccess);
        ArgumentNullException.ThrowIfNull(onFailure);
        return IsSuccess ? onSuccess(_value!) : onFailure(_error);
    }

    /// <summary>Transforms the value of a success; a failure is passed through. Envelope fields are kept.</summary>
    public Result<TOut> Map<TOut>(Func<T, TOut> map)
    {
        ArgumentNullException.ThrowIfNull(map);
        return IsSuccess
            ? Result<TOut>.Create(map(_value!), null, _overrides)
            : Result<TOut>.Create(default, _error, _overrides);
    }

    /// <summary>
    /// Chains an operation that can fail; a failure is passed through. Envelope fields set so far are carried
    /// into the next result; fields the next result sets win per field (metadata per key). <c>Message</c>,
    /// <c>StatusCode</c> and <c>HttpStatus</c> describe a success, so they carry over only when the next result succeeds.
    /// </summary>
    public Result<TOut> Bind<TOut>(Func<T, Result<TOut>> bind)
    {
        ArgumentNullException.ThrowIfNull(bind);
        return IsSuccess ? bind(_value!).After(_overrides) : Result<TOut>.Create(default, _error, _overrides);
    }

    /// <summary>Writes the envelope (or error response) when a minimal API endpoint returns this result.</summary>
    Task IResult.ExecuteAsync(HttpContext httpContext) => ResultResponseWriter.ExecuteAsync(httpContext, this);

    /// <summary>MVC actions: an <see cref="ObjectResult"/> the ResponseWrapper filter unwraps (content negotiation applies).</summary>
    IActionResult IConvertToActionResult.Convert() => new ObjectResult(this) { DeclaredType = typeof(Result<T>) };

    /// <summary>Declares a 200 <typeparamref name="T"/> response and marks the endpoint as wrapped.</summary>
    static void IEndpointMetadataProvider.PopulateMetadata(MethodInfo method, EndpointBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Metadata.Add(ResponseWrapperEndpointMetadata.Instance);
        builder.Metadata.Add(new ProducesResponseTypeMetadata(StatusCodes.Status200OK, typeof(T), ["application/json"]));
    }

    internal static Result<T> Create(T? value, Error? error, EnvelopeOverrides overrides) => new(value, error, overrides);

    /// <summary>This result with the envelope fields of the result it was bound from carried over.</summary>
    internal Result<T> After(EnvelopeOverrides previous) =>
        ReferenceEquals(previous, EnvelopeOverrides.None) ? this : With(previous.Then(_overrides, IsSuccess));

    private Result<T> With(EnvelopeOverrides overrides) => new(_value, _error, overrides);
}

/// <summary>
/// Outcome of an operation without a value: success or an <see cref="Errors.Error"/>, without throwing.
/// Returned from an MVC action or a minimal API endpoint, success becomes an envelope with <c>data: null</c>
/// (200 unless <see cref="WithHttpStatus"/>), failure an error response.
/// </summary>
/// <remarks>Writing it requires <c>services.AddResponseWrapper()</c>.</remarks>
public sealed class Result : IResultEnvelope, IResult, IConvertToActionResult, IEndpointMetadataProvider
{
    private static readonly Result SuccessInstance = new(null, EnvelopeOverrides.None);

    private readonly Error? _error;
    private readonly EnvelopeOverrides _overrides;

    private Result(Error? error, EnvelopeOverrides overrides)
    {
        _error = error;
        _overrides = overrides;
    }

    /// <summary>Whether the operation succeeded.</summary>
    [MemberNotNullWhen(false, nameof(_error))]
    public bool IsSuccess => _error is null;

    /// <summary>Whether the operation failed.</summary>
    public bool IsFailure => !IsSuccess;

    /// <summary>The error of a failed result.</summary>
    /// <exception cref="InvalidOperationException">The result is a success.</exception>
    public Error Error => _error ?? throw new InvalidOperationException("A successful result has no error. Check IsFailure or use Match.");

    /// <summary>Envelope <c>message</c> set with <see cref="WithMessage"/>.</summary>
    public string? Message => _overrides.Message;

    /// <summary>Envelope <c>statusCode</c> set with <see cref="WithStatusCode"/>.</summary>
    public string? StatusCode => _overrides.StatusCode;

    /// <summary>Entries added to <c>metadata.additional</c> with <see cref="WithMetadata"/>.</summary>
    public IReadOnlyDictionary<string, object?> Metadata => _overrides.Metadata;

    /// <summary>HTTP status of a successful response set with <see cref="WithHttpStatus"/>; <c>null</c> means 200.</summary>
    public int? HttpStatus => _overrides.HttpStatus;

    bool IResultEnvelope.HasValue => false;

    object? IResultEnvelope.Value => null;

    Type IResultEnvelope.ValueType => typeof(object);

    Error? IResultEnvelope.Error => _error;

    EnvelopeOverrides IResultEnvelope.Overrides => _overrides;

    /// <summary>Creates a successful result.</summary>
    public static Result Success() => SuccessInstance;

    /// <summary>Creates a failed result.</summary>
    public static Result Failure(Error error)
    {
        ArgumentNullException.ThrowIfNull(error);
        return new Result(error, EnvelopeOverrides.None);
    }

    /// <summary>Wraps <paramref name="error"/> in a failed result.</summary>
    [SuppressMessage("Usage", "CA2225:Operator overloads have named alternates", Justification = "Failure is the named alternate.")]
    public static implicit operator Result(Error error) => Failure(error);

    /// <summary>Returns a copy whose envelope <c>message</c> is <paramref name="message"/>.</summary>
    public Result WithMessage(string message) => With(_overrides with { Message = message });

    /// <summary>Returns a copy whose envelope <c>statusCode</c> is <paramref name="statusCode"/>.</summary>
    public Result WithStatusCode(string statusCode) => With(_overrides with { StatusCode = statusCode });

    /// <summary>Returns a copy with <paramref name="key"/> set in <c>metadata.additional</c>.</summary>
    public Result WithMetadata(string key, object? value)
    {
        ArgumentNullException.ThrowIfNull(key);
        return With(_overrides with { Metadata = _overrides.Metadata.SetItem(key, value) });
    }

    /// <summary>Returns a copy that responds with <paramref name="httpStatus"/> (2xx) instead of 200.</summary>
    /// <exception cref="InvalidOperationException">The result is a failure; its status comes from its error.</exception>
    /// <exception cref="ArgumentOutOfRangeException"><paramref name="httpStatus"/> is not 200–299.</exception>
    public Result WithHttpStatus(int httpStatus)
    {
        EnvelopeOverrides.EnsureSuccessStatus(IsSuccess, httpStatus);
        return With(_overrides with { HttpStatus = httpStatus });
    }

    /// <summary>Returns <paramref name="onSuccess"/>() or <paramref name="onFailure"/>(error).</summary>
    public TOut Match<TOut>(Func<TOut> onSuccess, Func<Error, TOut> onFailure)
    {
        ArgumentNullException.ThrowIfNull(onSuccess);
        ArgumentNullException.ThrowIfNull(onFailure);
        return IsSuccess ? onSuccess() : onFailure(_error);
    }

    /// <summary>Produces a value on success; a failure is passed through. Envelope fields are kept.</summary>
    public Result<TOut> Map<TOut>(Func<TOut> map)
    {
        ArgumentNullException.ThrowIfNull(map);
        return IsSuccess
            ? Result<TOut>.Create(map(), null, _overrides)
            : Result<TOut>.Create(default, _error, _overrides);
    }

    /// <summary>
    /// Chains an operation that can fail; a failure is passed through. Envelope fields set so far are carried
    /// into the next result; fields the next result sets win per field (metadata per key). <c>Message</c>,
    /// <c>StatusCode</c> and <c>HttpStatus</c> describe a success, so they carry over only when the next result succeeds.
    /// </summary>
    public Result Bind(Func<Result> bind)
    {
        ArgumentNullException.ThrowIfNull(bind);
        return IsSuccess ? bind().After(_overrides) : this;
    }

    /// <summary>
    /// Chains an operation that returns a value and can fail; a failure is passed through. Envelope fields set so far are carried
    /// into the next result; fields the next result sets win per field (metadata per key). <c>Message</c>,
    /// <c>StatusCode</c> and <c>HttpStatus</c> describe a success, so they carry over only when the next result succeeds.
    /// </summary>
    public Result<TOut> Bind<TOut>(Func<Result<TOut>> bind)
    {
        ArgumentNullException.ThrowIfNull(bind);
        return IsSuccess ? bind().After(_overrides) : Result<TOut>.Create(default, _error, _overrides);
    }

    /// <summary>Writes the envelope (or error response) when a minimal API endpoint returns this result.</summary>
    Task IResult.ExecuteAsync(HttpContext httpContext) => ResultResponseWriter.ExecuteAsync(httpContext, this);

    /// <summary>MVC actions: an <see cref="ObjectResult"/> the ResponseWrapper filter unwraps.</summary>
    IActionResult IConvertToActionResult.Convert() => new ObjectResult(this) { DeclaredType = typeof(Result) };

    /// <summary>Marks the endpoint as wrapped; the response has no data type to declare.</summary>
    static void IEndpointMetadataProvider.PopulateMetadata(MethodInfo method, EndpointBuilder builder)
    {
        ArgumentNullException.ThrowIfNull(builder);
        builder.Metadata.Add(ResponseWrapperEndpointMetadata.Instance);
    }

    /// <summary>This result with the envelope fields of the result it was bound from carried over.</summary>
    internal Result After(EnvelopeOverrides previous) =>
        ReferenceEquals(previous, EnvelopeOverrides.None) ? this : With(previous.Then(_overrides, IsSuccess));

    private Result With(EnvelopeOverrides overrides) => new(_error, overrides);
}

/// <summary>Read access to a <see cref="Result{T}"/> or <see cref="Result"/> without reflection.</summary>
internal interface IResultEnvelope
{
    bool HasValue { get; }

    object? Value { get; }

    Type ValueType { get; }

    Error? Error { get; }

    EnvelopeOverrides Overrides { get; }
}

/// <summary>Envelope fields set explicitly on a result; highest precedence when composing the envelope.</summary>
internal sealed record EnvelopeOverrides(
    string? Message,
    string? StatusCode,
    ImmutableDictionary<string, object?> Metadata,
    int? HttpStatus)
{
    public static readonly EnvelopeOverrides None = new(null, null, ImmutableDictionary<string, object?>.Empty, null);

    /// <summary>
    /// The fields of a result bound after this one: <paramref name="next"/> wins per field (metadata per key).
    /// Success fields (message, code, HTTP status) carry over only into a successful <paramref name="next"/>; a failure
    /// takes them from its error.
    /// </summary>
    public EnvelopeOverrides Then(EnvelopeOverrides next, bool nextSucceeded)
    {
        var metadata = Metadata.SetItems(next.Metadata);
        return nextSucceeded
            ? new EnvelopeOverrides(next.Message ?? Message, next.StatusCode ?? StatusCode, metadata, next.HttpStatus ?? HttpStatus)
            : next with { Metadata = metadata };
    }

    public static void EnsureSuccessStatus(bool isSuccess, int httpStatus)
    {
        if (!isSuccess)
        {
            throw new InvalidOperationException("A failed result takes its HTTP status from its error.");
        }

        ArgumentOutOfRangeException.ThrowIfLessThan(httpStatus, 200);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(httpStatus, 299);
    }
}
