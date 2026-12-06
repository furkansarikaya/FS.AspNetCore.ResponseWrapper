# Telemetry

The core package tags ASP.NET Core's own server telemetry. It has no OpenTelemetry dependency and creates no spans or
meters of its own: the application adds the OpenTelemetry SDK and ASP.NET Core instrumentation as usual, and the
wrapper's tags appear on the request span and the request-duration metric.

## Setup

```bash
dotnet add package OpenTelemetry.Extensions.Hosting
dotnet add package OpenTelemetry.Instrumentation.AspNetCore
dotnet add package OpenTelemetry.Exporter.OpenTelemetryProtocol
```

```csharp
using OpenTelemetry.Metrics;
using OpenTelemetry.Resources;
using OpenTelemetry.Trace;

builder.Services.AddResponseWrapper();

builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("orders-api"))
    .WithTracing(t => t
        .AddAspNetCoreInstrumentation()
        .AddOtlpExporter())
    .WithMetrics(m => m
        .AddAspNetCoreInstrumentation()
        .AddOtlpExporter());
```

## Tags

| Where | Tag | Value | When |
|---|---|---|---|
| server span | `responsewrapper.success` | `true` | every success envelope |
| server span | `responsewrapper.success` | `false` | every error response |
| server span | `error.type` | exception type (full name), `ErrorType` name (`NotFound`, ...) or HTTP status code | errors |
| server span | `responsewrapper.error.code` | the error code (`NOT_FOUND`, `PAYMENT_DECLINED`, ...) | errors |
| `http.server.request.duration` | `error.type` | registered exception type, `ErrorType` name, status code, or `_OTHER` | errors |

Error codes can be arbitrary strings, so they are only put on spans. The metric's `error.type` is bounded — an
unregistered exception type is reported as `_OTHER` — to keep metric cardinality low. If the framework or another
component already set `error.type` on the metric, it is left as is.

No request data (path parameters, user, headers, body) is tagged.

## Correlation id and trace id

When a request has no valid `X-Correlation-ID` header, `metadata.correlationId` is the W3C trace id of the request's
`Activity`. A client can therefore look up the trace of any response by its `correlationId`. See
[The envelope](envelope.md#correlation-id).

## Turning it off

```csharp
builder.Services.AddResponseWrapper(o => o.EnableTelemetryTags = false);
```

Span tags are only set when a listener records the request activity (`IsAllDataRequested`); the metric tag is added
through ASP.NET Core's `IHttpMetricsTagsFeature` on error responses only.
