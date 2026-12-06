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
| server span | `responsewrapper.success` | `false` | every error response the wrapper writes |
| server span | `error.type` | the thrown exception's type (full name), the `ErrorType` name (`NotFound`, `Failure`, ...) or the HTTP status code | errors; for a `5xx` response ASP.NET Core replaces it with the status code (see below) |
| server span | `responsewrapper.error.code` | the error code (`NOT_FOUND`, `PAYMENT_DECLINED`, ...), the same value as the envelope's `statusCode` | errors |
| `http.server.request.duration` | `error.type` | registered exception type, `ErrorType` name, status code, or `_OTHER` | errors |

What was recorded for each kind of request (ASP.NET Core instrumentation with an in-memory exporter, 11.0):

| Request | Span tags | Metric `error.type` |
|---|---|---|
| wrapped success (MVC, `Result<T>`, `.WithResponseWrapper()`) | `responsewrapper.success=true` | none |
| endpoint without `.WithResponseWrapper()`, success | none | none |
| `MapException<OrderNotFoundException>(404, "ORDER_NOT_FOUND")` thrown | `responsewrapper.success=false`, `error.type=Acme.Orders.OrderNotFoundException`, `responsewrapper.error.code=ORDER_NOT_FOUND` | `Acme.Orders.OrderNotFoundException` |
| exception derived from a registered one | `error.type` is the thrown (derived) type | the registered (base) type |
| `Result<T>` failure (`Error.Custom(402, ..., "PAYMENT_DECLINED")`) | `responsewrapper.success=false`, `error.type=Failure`, `responsewrapper.error.code=PAYMENT_DECLINED` | `Failure` |
| MVC `NotFound()` | `responsewrapper.success=false`, `error.type=404`, `responsewrapper.error.code=NOT_FOUND` | `404` |
| unmapped exception (`500`) | `responsewrapper.success=false`, `error.type=500`, `responsewrapper.error.code=INTERNAL_ERROR` | `_OTHER` |
| exception from an endpoint without `.WithResponseWrapper()` (ProblemDetails response) | same as the wrapped case | same as the wrapped case |
| no endpoint matches (plain `404`) | none | none |

- **5xx spans.** ASP.NET Core sets `error.type` to the status code on every `5xx` server span when the request ends, after
  the wrapper has written its value. The span therefore shows `500` (or `503`, ...) for these responses, whatever the
  exception was; `responsewrapper.error.code` is unaffected and identifies the error. The metric tag is not replaced:
  it keeps the wrapper's bounded value (`_OTHER`, `Failure`, the registered exception type).
- **Cardinality.** Error codes can be arbitrary strings, so they are only put on spans. The metric's `error.type` is
  bounded, an unregistered exception type is reported as `_OTHER`, to keep metric cardinality low. If the framework or
  another component already set `error.type` on the metric, it is left as is.
- Only responses the wrapper produces are tagged. A request that matches no endpoint, or that is answered by other
  middleware before reaching the wrapper, carries no `responsewrapper.*` tags.

No request data (path parameters, user, headers, body) is tagged.

## Correlation id and trace id

When a request has no valid `X-Correlation-ID` header, `metadata.correlationId` is the W3C trace id of the request's
`Activity` (the same value as the span's trace id). A client can therefore look up the trace of any response by its
`correlationId`. A valid incoming header is echoed instead, and without any `Activity` (no listener, no OpenTelemetry)
the id of the request (`HttpContext.TraceIdentifier`) is used. See
[The envelope](envelope.md#correlation-id).

## Turning it off

```csharp
builder.Services.AddResponseWrapper(o => o.EnableTelemetryTags = false);
```

Span tags are only set when a listener records the request activity (`IsAllDataRequested`; a sampler that drops the
span gets none); the metric tag is added through ASP.NET Core's `IHttpMetricsTagsFeature` on error responses only.
