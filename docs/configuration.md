# Configuration

```csharp
builder.Services.AddResponseWrapper(
    options => { /* ResponseWrapperOptions */ },
    errors  => { /* ErrorMessageConfiguration */ });
```

Both callbacks are optional. Options can also be set with the options pattern, which add-on packages use too:

```csharp
builder.Services.Configure<ResponseWrapperOptions>(o => o.DefaultApiVersion = "2.0");
builder.Services.Configure<ErrorMessageConfiguration>(e => e.NotFoundErrorMessage = "Not found");
```

`AddResponseWrapper` validates `ResponseWrapperOptions` at startup (`ValidateOnStart`): an `ExcludedPaths` entry that is
blank or does not start with `/`, a blank `EchoedRequestHeaders` entry, a `null` `ExcludedPaths`, `EchoedRequestHeaders`
or `ExcludedTypes` array, an empty `CorrelationIdHeaderName` while correlation ids are on, a `null` in
`ExcludedTypes`, or a `null` `ResponseEnrichers`, `MetadataProviders` or `ResponseTransformers` list or entry stops the
application with an `OptionsValidationException`.

## ResponseWrapperOptions

Namespace `FS.AspNetCore.ResponseWrapper.Models`.

### Wrapping

| Option | Default | Description |
|---|---|---|
| `WrapSuccessResponses` | `true` | Wrap 2xx responses in the envelope. |
| `WrapErrorResponses` | `true` | Turn exceptions and 4xx/5xx results into error responses. When `false`, the exception handler declines and the framework's ProblemDetails answers. |
| `ErrorFormat` | `ErrorResponseFormat.Envelope` | `Envelope` or `ProblemDetails` (RFC 9457). See [Error handling](error-handling.md#problemdetails-mode). |
| `WrapOnlyApiControllers` | `true` | MVC: wrap only controllers with `[ApiController]` (class or assembly). `false` wraps every controller. Razor pages are never wrapped. |
| `ExcludedPaths` | `[]` | Path prefixes never wrapped. Matched by whole segments, case-insensitive: `/health` matches `/health` and `/health/ready`, not `/healthz`. A trailing `/` is ignored (`/health/` is `/health`); `/` alone matches only the root path. Must start with `/`. |
| `ExcludedTypes` | `[]` | Result or data types never wrapped; derived types match too. Applies to the value of a `Result<T>` success as well (its declared `T` or the runtime type): it is written as the plain value, with the status from `WithHttpStatus`. |

### Metadata

| Option | Default | Description |
|---|---|---|
| `EnableExecutionTimeTracking` | `true` | Adds `metadata.executionTimeMs`. |
| `EnableCorrelationId` | `true` | Adds `metadata.correlationId` and returns it as a response header. |
| `CorrelationIdHeaderName` | `"X-Correlation-ID"` | Request and response header for the correlation id. |
| `DefaultApiVersion` | `"1.0"` | `metadata.version` when the request has no valid `X-API-Version` header or `version` query parameter (1–64 characters of letters, digits and `-_.:/+=`). |
| `EnableQueryStatistics` | `false` | Adds `metadata.query` from `HttpContext.Items["QueryStats"]`. |
| `EnablePaginationMetadata` | `true` | Moves paging values of a recognised page to `metadata.pagination`. |
| `EnableDuckTypedPagination` | `true` | Recognises pages by their exact shape. See [Pagination](pagination.md). |
| `EnableTelemetryTags` | `true` | Tags the server span and request-duration metric. See [Telemetry](telemetry.md). |

### Privacy

Personal or request-derived data is never added unless enabled.

| Option | Default | Adds |
|---|---|---|
| `IncludeClientIp` | `false` | `metadata.additional.clientIp` (`Connection.RemoteIpAddress`) |
| `IncludeUserAgent` | `false` | `metadata.additional.userAgent` |
| `IncludeUserName` | `false` | `metadata.additional.user` (`User.Identity.Name`) |
| `IncludeRequestSize` | `false` | `metadata.additional.requestSizeBytes` (`Content-Length`) |
| `EchoedRequestHeaders` | `[]` | each listed request header under its own name in `metadata.additional` |

Behind a proxy, configure `UseForwardedHeaders` so `clientIp` is the client's address, not the proxy's.

### Registries and hooks

| Member | Description |
|---|---|
| `MapException<TException>(httpStatus, code, message, exposeMessage, validationErrors)` | Maps an exception type to a status and code. See [Error handling](error-handling.md#custom-mappings). |
| `MapErrorType(ErrorType, httpStatus, code)` | Changes the status of a `Result` error type (400–599). `code` replaces the default code; `null` keeps it. The `ErrorType.Validation` code also applies to validation results the framework builds (model validation, `ValidationProblem`). See [Result pattern](result-pattern.md#error). |
| `MapPagination<TSource, TItem>(items, pagination)` | Treats a type you do not own as a page. |
| `ResponseEnrichers` | `List<IResponseEnricher>`; modify composed success envelopes. |
| `MetadataProviders` | `List<IMetadataProvider>`; add values to `metadata.additional`. |
| `ResponseTransformers` | `List<IResponseTransformer>`; replace `data` before wrapping. |

The hooks are described in [The envelope](envelope.md#extensibility), including how to register hooks that need
services from dependency injection.

## ErrorMessageConfiguration

Client-facing messages used when an error has no message of its own. `null` or whitespace uses the default.
Namespace `FS.AspNetCore.ResponseWrapper.Models` (the same as `ResponseWrapperOptions`). Messages are used as they are;
no placeholders are substituted.

| Property | Used for | Default |
|---|---|---|
| `ValidationErrorMessage` | validation errors (400) | `Validation errors occurred` |
| `BusinessRuleViolationMessage` | `BusinessException` (400) | `Business rule violation` |
| `UnauthorizedAccessMessage` | 401 | `Authentication required` |
| `ForbiddenAccessMessage` | 403 | `Access forbidden` |
| `NotFoundErrorMessage` | 404 | `Resource not found` |
| `TimeoutErrorMessage` | 408 | `The request timed out. Please try again later.` |
| `ConflictErrorMessage` | 409 | `The request conflicts with the current state of the resource` |
| `TooManyRequestsErrorMessage` | 429 | `Too many requests. Please slow down and try again later.` |
| `ServiceUnavailableErrorMessage` | 503 | `Service temporarily unavailable. Please try again later.` |
| `ApplicationErrorMessage` | `ApplicationException` (500) | `Application error occurred` |
| `UnexpectedErrorMessage` | any other 5xx | `An unexpected error occurred` |

Other 4xx statuses without a message use the HTTP reason phrase (for example `Payment Required`). Each property has a
`Get…()` method that returns the configured or default text.

### Localization

The configuration is a singleton, so set messages for one language at startup, or translate them from the values you
receive in the client:

```csharp
builder.Services.AddResponseWrapper(configureErrorMessages: errors =>
{
    errors.ValidationErrorMessage = "Lütfen girdiğiniz bilgileri kontrol edin";
    errors.NotFoundErrorMessage = "Kayıt bulunamadı";
});
```

Per-request localization of a specific error is possible with `Result<T>` (the error's own message) or
`MapException<T>(message: ...)`.

## Time

The wrapper reads time from the registered `TimeProvider` (`TimeProvider.System` unless you register one). In tests,
register `FakeTimeProvider` (package `Microsoft.Extensions.TimeProvider.Testing`) to control `metadata.timestamp` and
`metadata.executionTimeMs`:

```csharp
using Microsoft.Extensions.Time.Testing;

var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
services.AddSingleton<TimeProvider>(time);
```

## Logging

Log categories start with `FS.AspNetCore.ResponseWrapper`. Exceptions mapped to 4xx are logged at `Debug`, 5xx at
`Error`. Every message has a stable event id:

| Id | Level | Message |
|---|---|---|
| 1001 | Warning | `IResponseContext.{Member}` was set after the envelope was composed; the value is ignored |
| 1002 | Debug | request wrapped as `ApiResponse<{DataType}>` |
| 2001 | Error | unhandled exception mapped to a 5xx (logged with the exception) |
| 2002 | Debug | exception mapped to a 4xx |
| 2003 | Warning | the response had already started; no error response could be written |
| 2004 | Debug | an error result (`Result` failure, MVC or Minimal API result ≥ 400) was converted |
| 3001 | Error | a non-critical `IResponseEnricher` threw and was skipped |
| 3002 | Error | an `IMetadataProvider` threw and was skipped |
| 3003 | Warning | an `IMetadataProvider` has no `Name` and was skipped |

Filter them like any other category:

```json
{
  "Logging": {
    "LogLevel": {
      "FS.AspNetCore.ResponseWrapper": "Warning"
    }
  }
}
```

## Configuration recipes

**Public API**

```csharp
builder.Services.AddResponseWrapper(o =>
{
    o.ExcludedPaths = ["/health", "/metrics"];
    o.ErrorFormat = ErrorResponseFormat.ProblemDetails;
});
```

**Internal service with request diagnostics**

```csharp
builder.Services.AddResponseWrapper(o =>
{
    o.EnableQueryStatistics = builder.Environment.IsDevelopment();
    o.IncludeUserName = true;
    o.EchoedRequestHeaders = ["X-Tenant-Id"];
});
```

**Wrap every MVC controller, minimal metadata**

```csharp
builder.Services.AddResponseWrapper(o =>
{
    o.WrapOnlyApiControllers = false;
    o.EnableExecutionTimeTracking = false;
    o.EnableCorrelationId = false;
});
```
