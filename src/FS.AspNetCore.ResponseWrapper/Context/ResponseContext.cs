using FS.AspNetCore.ResponseWrapper.Internal;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.Extensions.Logging;

namespace FS.AspNetCore.ResponseWrapper.Context;

/// <summary>
/// Default scoped <see cref="IResponseContext"/>. Writes after completion are ignored so a late write
/// can never change a response that is already on its way to the client.
/// </summary>
internal sealed class ResponseContext(ILogger<ResponseContext> logger) : IResponseContext
{
    private readonly GuardedDictionary _metadata = new();
    private string? _message;
    private string? _statusCode;
    private PaginationMetadata? _pagination;

    public string? Message
    {
        get => _message;
        set { if (CanWrite(nameof(Message))) { _message = value; } }
    }

    public string? StatusCode
    {
        get => _statusCode;
        set { if (CanWrite(nameof(StatusCode))) { _statusCode = value; } }
    }

    public IDictionary<string, object?> Metadata => _metadata;

    public PaginationMetadata? Pagination
    {
        get => _pagination;
        set { if (CanWrite(nameof(Pagination))) { _pagination = value; } }
    }

    public bool IsCompleted { get; private set; }

    internal void Complete()
    {
        IsCompleted = true;
        _metadata.Frozen = true;
        _metadata.OnRejectedWrite = () => Log.LateResponseContextWrite(logger, nameof(Metadata));
    }

    private bool CanWrite(string member)
    {
        if (!IsCompleted)
        {
            return true;
        }

        Log.LateResponseContextWrite(logger, member);
        return false;
    }

    private sealed class GuardedDictionary : Dictionary<string, object?>, IDictionary<string, object?>
    {
        public bool Frozen { get; set; }

        public Action? OnRejectedWrite { get; set; }

        object? IDictionary<string, object?>.this[string key]
        {
            get => this[key];
            set { if (Allow()) { this[key] = value; } }
        }

        void IDictionary<string, object?>.Add(string key, object? value)
        {
            if (Allow()) { Add(key, value); }
        }

        bool IDictionary<string, object?>.Remove(string key) => Allow() && Remove(key);

        private bool Allow()
        {
            if (!Frozen)
            {
                return true;
            }

            OnRejectedWrite?.Invoke();
            return false;
        }
    }
}
