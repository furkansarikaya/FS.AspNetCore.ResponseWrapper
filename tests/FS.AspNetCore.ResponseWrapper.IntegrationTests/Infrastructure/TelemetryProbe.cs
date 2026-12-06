using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http.Features;

namespace FS.AspNetCore.ResponseWrapper.IntegrationTests.Infrastructure;

/// <summary>
/// Gives each request of one test its own server activity and metrics tags feature, installed as the first
/// middleware. Nothing process-wide (no <see cref="ActivityListener"/>), so parallel tests cannot see each other.
/// </summary>
public sealed class TelemetryProbe
{
    private readonly TestMetricsTagsFeature _metrics = new();

    /// <summary>The server activity of the last request.</summary>
    public Activity? Activity { get; private set; }

    /// <summary>Tags added to <c>http.server.request.duration</c> through <see cref="IHttpMetricsTagsFeature"/>.</summary>
    public ICollection<KeyValuePair<string, object?>> MetricTags => _metrics.Tags;

    public object? SpanTag(string name) => Activity?.GetTagItem(name);

    public object?[] MetricTagValues(string name) => [.. _metrics.Tags.Where(t => t.Key == name).Select(t => t.Value)];

    public void Install(IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        using var activity = new Activity("test-server-request");
        activity.SetIdFormat(ActivityIdFormat.W3C);
        activity.Start();
        Activity = activity;
        context.Features.Set<IHttpActivityFeature>(new ActivityFeature(activity));
        context.Features.Set<IHttpMetricsTagsFeature>(_metrics);
        try
        {
            await next(context);
        }
        finally
        {
            activity.Stop();
        }
    });

    private sealed class ActivityFeature(Activity activity) : IHttpActivityFeature
    {
        public Activity Activity { get; set; } = activity;
    }

    private sealed class TestMetricsTagsFeature : IHttpMetricsTagsFeature
    {
        public ICollection<KeyValuePair<string, object?>> Tags { get; } = [];

        public bool MetricsDisabled { get; set; }
    }
}
