using FS.AspNetCore.ResponseWrapper.Context;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace FS.AspNetCore.ResponseWrapper.Tests.Context;

/// <summary>Writes after the envelope was composed are ignored and logged, so they can never change a sent response.</summary>
public sealed class ResponseContextTests
{
    [Fact]
    public void Setters_BeforeCompletion_AreApplied()
    {
        var context = new ResponseContext(NullLogger<ResponseContext>.Instance);
        var pagination = new PaginationMetadata { Page = 2 };

        context.Message = "m";
        context.StatusCode = "S";
        context.Pagination = pagination;
        context.Metadata["k"] = "v";
        context.Metadata.Add("k2", 2);
        context.Metadata.Remove("k2").ShouldBeTrue();

        context.Message.ShouldBe("m");
        context.StatusCode.ShouldBe("S");
        context.Pagination.ShouldBeSameAs(pagination);
        context.Metadata["k"].ShouldBe("v");
        context.Metadata.Count.ShouldBe(1);
        context.IsCompleted.ShouldBeFalse();
    }

    [Fact]
    public void Setters_AfterCompletion_AreIgnoredAndLogged()
    {
        var logger = new CountingLogger();
        var context = new ResponseContext(logger);
        context.Message = "before";
        context.Metadata["kept"] = 1;
        context.Complete();

        context.Message = "after";
        context.StatusCode = "LATE";
        context.Pagination = new PaginationMetadata();
        context.Metadata["late"] = 2;
        context.Metadata.Add("late2", 3);
        var removed = context.Metadata.Remove("kept");

        context.IsCompleted.ShouldBeTrue();
        context.Message.ShouldBe("before");
        context.StatusCode.ShouldBeNull();
        context.Pagination.ShouldBeNull();
        removed.ShouldBeFalse();
        context.Metadata.Count.ShouldBe(1);
        context.Metadata["kept"].ShouldBe(1);
        logger.LateWrites.ShouldBe(6);
    }

    [Fact]
    public void GetResponseContext_ReturnsTheScopedInstance()
    {
        using var services = new ServiceCollection().AddLogging().AddResponseWrapper().BuildServiceProvider();
        using var scope = services.CreateScope();
        var httpContext = new DefaultHttpContext { RequestServices = scope.ServiceProvider };

        var context = httpContext.GetResponseContext();

        context.ShouldBeSameAs(scope.ServiceProvider.GetRequiredService<IResponseContext>());
    }

    [Fact]
    public void GetResponseContext_NullContext_Throws()
    {
        Should.Throw<ArgumentNullException>(() => HttpContextResponseExtensions.GetResponseContext(null!));
    }

    private sealed class CountingLogger : ILogger<ResponseContext>
    {
        public int LateWrites { get; private set; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning && eventId.Id == 1001)
            {
                LateWrites++;
            }
        }
    }
}
