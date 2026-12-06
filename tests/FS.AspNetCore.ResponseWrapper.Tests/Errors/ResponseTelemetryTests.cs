using System.Diagnostics;
using FS.AspNetCore.ResponseWrapper.Internal;
using FS.AspNetCore.ResponseWrapper.Models;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;

namespace FS.AspNetCore.ResponseWrapper.Tests.Errors;

public sealed class ResponseTelemetryTests
{
    private static readonly ResponseWrapperOptions Enabled = new();

    private static readonly ErrorDescriptor NotFound =
        new(404, "USER_NOT_FOUND", "missing", ["missing"], null) { ErrorType = "NotFound", MetricErrorType = "NotFound" };

    private sealed class MetricsTags : IHttpMetricsTagsFeature
    {
        public ICollection<KeyValuePair<string, object?>> Tags { get; } = [];

        public bool MetricsDisabled { get; set; }
    }

    private sealed class ActivityFeature(Activity activity) : IHttpActivityFeature
    {
        public Activity Activity { get; set; } = activity;
    }

    [Fact]
    public void RecordError_MetricTagAlreadyPresent_DoesNotAddSecondErrorType()
    {
        var metrics = new MetricsTags();
        metrics.Tags.Add(new("error.type", "System.InvalidOperationException"));
        var context = new DefaultHttpContext();
        context.Features.Set<IHttpMetricsTagsFeature>(metrics);

        ResponseTelemetry.RecordError(context, NotFound, Enabled);

        metrics.Tags.Count(t => t.Key == "error.type").ShouldBe(1);
    }

    [Fact]
    public void RecordError_ServerActivityFeature_TagsThatActivityNotCurrent()
    {
        using var server = new Activity("server").Start();
        using var child = new Activity("child").Start();
        var context = new DefaultHttpContext();
        context.Features.Set<IHttpActivityFeature>(new ActivityFeature(server));

        ResponseTelemetry.RecordError(context, NotFound, Enabled);

        server.GetTagItem("error.type").ShouldBe("NotFound");
        child.GetTagItem("error.type").ShouldBeNull();
    }

    [Fact]
    public void RecordSuccess_NoActivityFeature_TagsCurrentActivity()
    {
        using var current = new Activity("current").Start();
        var context = new DefaultHttpContext();

        ResponseTelemetry.RecordSuccess(context, Enabled);

        current.GetTagItem("responsewrapper.success").ShouldBe(true);
    }

    [Fact]
    public void RecordError_ActivityNotRecorded_DoesNotTagButAddsMetric()
    {
        using var server = new Activity("server").Start();
        server.IsAllDataRequested = false;
        var metrics = new MetricsTags();
        var context = new DefaultHttpContext();
        context.Features.Set<IHttpActivityFeature>(new ActivityFeature(server));
        context.Features.Set<IHttpMetricsTagsFeature>(metrics);

        ResponseTelemetry.RecordError(context, NotFound, Enabled);

        server.GetTagItem("error.type").ShouldBeNull();
        metrics.Tags.ShouldBe([new KeyValuePair<string, object?>("error.type", "NotFound")]);
    }

    [Fact]
    public void RecordError_NoActivityAndNoMetricsFeature_DoesNothing()
    {
        var context = new DefaultHttpContext();

        Should.NotThrow(() => ResponseTelemetry.RecordError(context, NotFound, Enabled));
    }

    [Fact]
    public void RecordSuccess_TelemetryTagsDisabled_DoesNotTag()
    {
        using var current = new Activity("current").Start();
        var context = new DefaultHttpContext();

        ResponseTelemetry.RecordSuccess(context, new ResponseWrapperOptions { EnableTelemetryTags = false });

        current.GetTagItem("responsewrapper.success").ShouldBeNull();
    }
}
