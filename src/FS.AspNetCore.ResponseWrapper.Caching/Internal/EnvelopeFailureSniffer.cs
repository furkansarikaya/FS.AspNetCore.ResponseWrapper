using System.Buffers;
using System.Text.Json;

namespace FS.AspNetCore.ResponseWrapper.Caching.Internal;

/// <summary>
/// Reads a JSON body chunk by chunk until the root <c>success</c> property is found, to tell whether the response is
/// a <c>success: false</c> envelope. The envelope writes <c>success</c> first, so usually one chunk decides. Bodies that
/// are not JSON objects, or objects without a root <c>success</c>, are not failures.
/// </summary>
internal sealed class EnvelopeFailureSniffer
{
    /// <summary>Largest incomplete token kept between chunks; longer tokens end the inspection.</summary>
    internal const int MaxPendingBytes = 64 * 1024;

    private JsonReaderState _readerState;
    private byte[] _pending = [];
    private int _pendingLength;
    private bool _started;
    private bool _successValueNext;

    public bool IsComplete { get; private set; }

    public bool IsFailure { get; private set; }

    public void Abandon() => IsComplete = true;

    public void Feed(ReadOnlySpan<byte> chunk)
    {
        if (IsComplete || chunk.IsEmpty)
        {
            return;
        }

        byte[]? rented = null;
        var data = chunk;
        if (_pendingLength > 0)
        {
            rented = ArrayPool<byte>.Shared.Rent(_pendingLength + chunk.Length);
            _pending.AsSpan(0, _pendingLength).CopyTo(rented);
            chunk.CopyTo(rented.AsSpan(_pendingLength));
            data = rented.AsSpan(0, _pendingLength + chunk.Length);
        }

        try
        {
            var consumed = Scan(data);
            if (!IsComplete)
            {
                KeepPending(data[consumed..]);
            }
        }
        catch (JsonException)
        {
            IsComplete = true;
        }
        finally
        {
            if (rented is not null)
            {
                ArrayPool<byte>.Shared.Return(rented);
            }
        }
    }

    private int Scan(ReadOnlySpan<byte> data)
    {
        var reader = new Utf8JsonReader(data, isFinalBlock: false, _readerState);
        while (reader.Read())
        {
            if (!_started)
            {
                _started = true;
                if (reader.TokenType != JsonTokenType.StartObject)
                {
                    IsComplete = true;
                    return 0;
                }

                continue;
            }

            if (_successValueNext)
            {
                IsFailure = reader.TokenType == JsonTokenType.False;
                IsComplete = true;
                return 0;
            }

            if (reader.CurrentDepth == 0)
            {
                // End of the root object without a success property.
                IsComplete = true;
                return 0;
            }

            _successValueNext = reader is { CurrentDepth: 1, TokenType: JsonTokenType.PropertyName }
                && JsonNames.Equals(ref reader, "success"u8);
        }

        _readerState = reader.CurrentState;
        return (int)reader.BytesConsumed;
    }

    private void KeepPending(ReadOnlySpan<byte> rest)
    {
        if (rest.Length > MaxPendingBytes)
        {
            IsComplete = true;
            return;
        }

        if (_pending.Length < rest.Length)
        {
            _pending = new byte[Math.Max(rest.Length, 256)];
        }

        rest.CopyTo(_pending);
        _pendingLength = rest.Length;
    }
}
