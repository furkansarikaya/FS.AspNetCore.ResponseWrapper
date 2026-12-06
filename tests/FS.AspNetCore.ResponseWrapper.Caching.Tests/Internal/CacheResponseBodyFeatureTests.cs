using System.Text;
using FS.AspNetCore.ResponseWrapper.Caching.Internal;
using FS.AspNetCore.ResponseWrapper.Caching.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.OutputCaching;

namespace FS.AspNetCore.ResponseWrapper.Caching.Tests.Internal;

public sealed class CacheResponseBodyFeatureTests
{
    [Fact]
    public async Task Miss_StreamWrites_PassThroughToServer()
    {
        var (feature, inner, _) = Create();

        await feature.Stream.WriteAsync("ab"u8.ToArray(), TestContext.Current.CancellationToken);
#pragma warning disable CA1835 // The array overload is exercised on purpose.
        await feature.Stream.WriteAsync("cd"u8.ToArray(), 0, 2, TestContext.Current.CancellationToken);
#pragma warning restore CA1835
        feature.Stream.Write("ef"u8);
        feature.Stream.Write("gh"u8.ToArray(), 0, 2);
        feature.Stream.Flush();
        await feature.Stream.FlushAsync(TestContext.Current.CancellationToken);

        Encoding.UTF8.GetString(inner.Body.ToArray()).ShouldBe("abcdefgh");
    }

    [Fact]
    public async Task Miss_WriterAndLifecycle_DelegateToServer()
    {
        var (feature, inner, _) = Create();

        await feature.StartAsync(TestContext.Current.CancellationToken);
        await feature.Writer.WriteAsync("ab"u8.ToArray(), TestContext.Current.CancellationToken);
        feature.DisableBuffering();
        await feature.SendFileAsync("file", 0, null, TestContext.Current.CancellationToken);
        await feature.CompleteAsync();

        inner.Started.ShouldBeTrue();
        inner.BufferingDisabled.ShouldBeTrue();
        inner.SentFile.ShouldBe("file");
        inner.Completed.ShouldBeTrue();
        Encoding.UTF8.GetString(inner.Body.ToArray()).ShouldBe("ab");
    }

    [Fact]
    public async Task Hit_Writes_AreCapturedNotSent()
    {
        var (feature, inner, state) = Create();
        state.MarkHit();

        await feature.StartAsync(TestContext.Current.CancellationToken);
        await feature.Writer.WriteAsync("ab"u8.ToArray(), TestContext.Current.CancellationToken);
        await feature.Stream.WriteAsync("cd"u8.ToArray(), TestContext.Current.CancellationToken);
        await feature.CompleteAsync();
        var captured = await feature.GetCapturedBodyAsync();

        Encoding.UTF8.GetString(captured.Span).ShouldBe("abcd");
        inner.Body.Length.ShouldBe(0);
        inner.Started.ShouldBeFalse();
        inner.Completed.ShouldBeFalse();
    }

    [Fact]
    public async Task Hit_SendFile_IsCaptured()
    {
        var (feature, _, state) = Create();
        state.MarkHit();
        var path = Path.Combine(AppContext.BaseDirectory, "FS.AspNetCore.ResponseWrapper.Caching.Tests.dll");

        await feature.SendFileAsync(path, 0, 4, TestContext.Current.CancellationToken);
        var captured = await feature.GetCapturedBodyAsync();

        captured.Length.ShouldBe(4);
    }

    [Fact]
    public async Task Hit_NothingWritten_CapturesEmptyBody()
    {
        var (feature, _, state) = Create();
        state.MarkHit();

        var captured = await feature.GetCapturedBodyAsync();

        captured.IsEmpty.ShouldBeTrue();
    }

    [Fact]
    public void ObservingStream_ReadAndSeek_AreNotSupported()
    {
        var (feature, _, _) = Create();
        var stream = feature.Stream;

        stream.CanRead.ShouldBeFalse();
        stream.CanSeek.ShouldBeFalse();
        stream.CanWrite.ShouldBeTrue();
        Should.Throw<NotSupportedException>(() => stream.Length);
        Should.Throw<NotSupportedException>(() => stream.Position);
        Should.Throw<NotSupportedException>(() => stream.Position = 0);
        Should.Throw<NotSupportedException>(() => stream.Read(new byte[1], 0, 1));
        Should.Throw<NotSupportedException>(() => stream.Seek(0, SeekOrigin.Begin));
        Should.Throw<NotSupportedException>(() => stream.SetLength(0));
    }

    [Theory]
    [InlineData("application/json", true)]
    [InlineData("application/json; charset=utf-8", true)]
    [InlineData("application/problem+json", true)]
    [InlineData("application/json; charset=utf-16", false)]
    [InlineData("text/plain", false)]
    [InlineData(null, false)]
    public void IsJson_ContentType_DetectsUtf8Json(string? contentType, bool expected) =>
        CacheRequestState.IsJson(contentType).ShouldBe(expected);

    [Fact]
    public void Observe_NonJsonResponse_DoesNotInspectBody()
    {
        var (feature, _, state) = Create("text/plain");

        feature.Stream.Write("""{"success":false}"""u8);

        state.IsFailureEnvelope.ShouldBeFalse();
        state.CacheContext!.AllowCacheStorage.ShouldBeTrue();
    }

    [Fact]
    public void Observe_FailureEnvelope_DisablesStorage()
    {
        var (feature, _, state) = Create();

        feature.Stream.Write("""{"success":false}"""u8);

        state.IsFailureEnvelope.ShouldBeTrue();
        state.CacheContext!.AllowCacheStorage.ShouldBeFalse();
    }

    [Fact]
    public void Detach_NotAttached_ReturnsNull()
    {
        var state = new CacheRequestState(new DefaultHttpContext(), CachingTestApp.Start, 0);

        state.Detach().ShouldBeNull();
    }

    private static (CacheResponseBodyFeature Feature, RecordingBodyFeature Inner, CacheRequestState State) Create(string contentType = "application/json")
    {
        var httpContext = new DefaultHttpContext();
        httpContext.Response.ContentType = contentType;
        var inner = new RecordingBodyFeature();
        httpContext.Features.Set<IHttpResponseBodyFeature>(inner);
        var state = new CacheRequestState(httpContext, CachingTestApp.Start, 0);
        var cacheContext = new OutputCacheContext { HttpContext = httpContext, AllowCacheStorage = true };
        state.Attach(cacheContext, wasAuthenticated: false);
        return (state.BodyFeature!, inner, state);
    }

    private sealed class RecordingBodyFeature : IHttpResponseBodyFeature
    {
        private readonly StreamResponseBodyFeature _streamFeature;

        public RecordingBodyFeature() => _streamFeature = new StreamResponseBodyFeature(Body);

        public MemoryStream Body { get; } = new();

        public bool Started { get; private set; }

        public bool Completed { get; private set; }

        public bool BufferingDisabled { get; private set; }

        public string? SentFile { get; private set; }

        public Stream Stream => Body;

        public System.IO.Pipelines.PipeWriter Writer => _streamFeature.Writer;

        public void DisableBuffering() => BufferingDisabled = true;

        public Task StartAsync(CancellationToken cancellationToken = default)
        {
            Started = true;
            return Task.CompletedTask;
        }

        public Task SendFileAsync(string path, long offset, long? count, CancellationToken cancellationToken = default)
        {
            SentFile = path;
            return Task.CompletedTask;
        }

        public async Task CompleteAsync()
        {
            Completed = true;
            await _streamFeature.CompleteAsync();
        }
    }
}
