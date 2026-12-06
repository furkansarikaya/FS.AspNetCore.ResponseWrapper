using System.IO.Pipelines;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace FS.AspNetCore.ResponseWrapper.Caching.Internal;

/// <summary>
/// Response body installed for requests a ResponseWrapper policy caches. On a miss it passes writes through to the
/// server (inspecting the bytes Output Caching is about to store); on a hit it captures the cached body in memory so
/// <see cref="ResponseWrapperCachingMiddleware"/> can rewrite the envelope metadata before sending it.
/// </summary>
internal sealed class CacheResponseBodyFeature(IHttpResponseBodyFeature inner, CacheRequestState state) : IHttpResponseBodyFeature
{
    private MemoryStream? _buffer;
    private PipeWriter? _bufferWriter;
    private ObservingStream? _observingStream;

    public IHttpResponseBodyFeature Inner => inner;

    public Stream Stream => state.IsHit ? Buffer : _observingStream ??= new ObservingStream(inner.Stream, state);

    public PipeWriter Writer => state.IsHit
        ? _bufferWriter ??= PipeWriter.Create(Buffer, new StreamPipeWriterOptions(leaveOpen: true))
        : inner.Writer;

    private MemoryStream Buffer => _buffer ??= new MemoryStream();

    public void DisableBuffering() => inner.DisableBuffering();

    public Task StartAsync(CancellationToken cancellationToken = default) =>
        state.IsHit ? Task.CompletedTask : inner.StartAsync(cancellationToken);

    public Task SendFileAsync(string path, long offset, long? count, CancellationToken cancellationToken = default) =>
        state.IsHit
            ? SendFileFallback.SendFileAsync(Buffer, path, offset, count, cancellationToken)
            : inner.SendFileAsync(path, offset, count, cancellationToken);

    public Task CompleteAsync() => state.IsHit ? FlushBufferAsync() : inner.CompleteAsync();

    /// <summary>The body captured on a hit; empty for body-less responses (304, HEAD).</summary>
    public async ValueTask<ReadOnlyMemory<byte>> GetCapturedBodyAsync()
    {
        await FlushBufferAsync();
        return _buffer is null ? ReadOnlyMemory<byte>.Empty : _buffer.GetBuffer().AsMemory(0, (int)_buffer.Length);
    }

    private async Task FlushBufferAsync()
    {
        if (_bufferWriter is not null)
        {
            await _bufferWriter.FlushAsync();
        }
    }
}
