# Upgrading from 10.x to 11.0

This guide lists every change an application on 10.x needs to make, in the order you will meet them. Most applications
need steps 1–4; the rest apply only if you use the feature.

Summary of what changes for clients of your API:

- `data` is serialized exactly as returned (camelCase by default); no properties are removed.
- 4xx/5xx MVC results and model-validation failures become error envelopes, with a new `validationErrors` field.
- Some error `message`/`errors` texts change; 500 responses no longer contain exception text.
- `metadata` no longer contains client IP, user agent, user name or `X-Custom-*` headers unless enabled.

## 1. Target .NET 11

All packages target `net11.0` only.

```xml
<TargetFramework>net11.0</TargetFramework>
```

## 2. Update the packages

Update every `FS.AspNetCore.ResponseWrapper*` package to `11.0.0`. Remove `FS.AspNetCore.ResponseWrapper.OpenTelemetry`
(see [step 13](#13-opentelemetry-package-removed)).

The core package no longer depends on FluentValidation or Entity Framework Core. If your application used either
through the wrapper's transitive reference, add a direct package reference.

## 3. Registration

`AddResponseWrapper` is now one method with optional parameters:

```csharp
services.AddResponseWrapper(
    Action<ResponseWrapperOptions>? configureOptions = null,
    Action<ErrorMessageConfiguration>? configureErrorMessages = null);
```

Existing calls such as `AddResponseWrapper()`, `AddResponseWrapper(o => ...)` and `AddResponseWrapper(o => ..., e => ...)`
compile unchanged. Further changes:

| 10.x | 11.0 |
|---|---|
| `AddResponseWrapper<TLogger>(Func<DateTime> dateTimeProvider, ...)` | `AddResponseWrapper(...)`; register a `TimeProvider` (step 6); configure logging through the `FS.AspNetCore.ResponseWrapper` log category |
| `options.DateTimeProvider = () => ...` | register a `TimeProvider` (step 6) |
| `mvc.Filters.Add<ApiResponseWrapperFilter>()` or resolving the filter yourself | remove; `AddResponseWrapper` registers it (the type is now internal) |
| calling `AddResponseWrapper` twice added the filter twice | idempotent; repeated calls only add configuration |
| `services.Configure<ResponseWrapperOptions>(...)` was ignored | honoured |
| invalid options failed on the first request (or never) | fail at startup (`OptionsValidationException`) |

`AddResponseWrapper` now also calls `AddProblemDetails()`.

## 4. Exception handler

```csharp
// 10.x
app.UseMiddleware<GlobalExceptionHandlingMiddleware>();

// 11.0
app.UseExceptionHandler();
```

`AddResponseWrapper` registers an `IExceptionHandler`; `app.UseExceptionHandler()` without arguments runs it. Keep it as
the first middleware. `GlobalExceptionHandlingMiddleware` still exists and still works, but is `[Obsolete]` (warning
`CS0618`).

If you register other `IExceptionHandler`s, the one registered first runs first. ResponseWrapper's handler is registered
by `AddResponseWrapper`; register yours before that call to run ahead of it.

## 5. `IHasMessage`, `IHasStatusCode`, `IHasMetadata`

In 10.x the values were moved to the envelope and the properties removed from `data`. In 11.0 they are **copied**: the
envelope gets them and `data` keeps them, because the wrapper no longer edits your objects.

To keep the 10.x JSON shape, mark the properties `[JsonIgnore]`:

```csharp
public sealed class OrderResult : IHasMessage, IHasStatusCode
{
    public int OrderId { get; init; }
    [JsonIgnore] public string? Message { get; init; }
    [JsonIgnore] public string? StatusCode { get; init; }
}
```

Related changes:

- Only the **root** object is inspected. 10.x also removed properties named `Message`, `StatusCode` or `Metadata` from
  nested objects and list items; they now stay.
- Objects whose properties were removed used to be serialized PascalCase. `data` now always uses your JSON options.
- `IResponseContext` (new) and `Result<T>.With*()` (new) take precedence over `IHas*`. See
  [The envelope](../envelope.md#setting-message-statuscode-and-metadata).

## 6. Time: `TimeProvider`

`ResponseWrapperOptions.DateTimeProvider` and the `Func<DateTime>` overload are removed. The wrapper uses the registered
`TimeProvider` (`TimeProvider.System` by default):

```csharp
// 10.x
services.AddResponseWrapper(o => o.DateTimeProvider = () => fixedTime);

// 11.0
using Microsoft.Extensions.Time.Testing; // package Microsoft.Extensions.TimeProvider.Testing

services.AddSingleton<TimeProvider>(new FakeTimeProvider(fixedTime));
services.AddResponseWrapper();
```

A `FakeTimeProvider` does not move on its own, so `executionTimeMs` stays `0` until you call `Advance(...)`.

`metadata.requestId` is now `HttpContext.TraceIdentifier` (10.x: a new GUID per request).

## 7. Personal data in metadata is opt-in

10.x added the client IP, user agent, user name, request size and `X-Custom-*` request headers to `metadata` for every
client. 11.0 adds none of them unless enabled:

```csharp
services.AddResponseWrapper(o =>
{
    o.IncludeClientIp = true;
    o.IncludeUserAgent = true;
    o.IncludeUserName = true;
    o.IncludeRequestSize = true;
    o.EchoedRequestHeaders = ["X-Custom-Tenant"];
});
```

The values appear under `metadata.additional`, with new key names:

| 10.x key | 11.0 key | Option |
|---|---|---|
| `ClientIP` | `clientIp` | `IncludeClientIp` |
| `UserAgent` | `userAgent` | `IncludeUserAgent` |
| `AuthenticatedUser` | `user` | `IncludeUserName` |
| `RequestSizeBytes` | `requestSizeBytes` | `IncludeRequestSize` |
| `X-Custom-*` headers by name | each listed header by its name, for example `X-Custom-Tenant` | `EchoedRequestHeaders` |

Update clients that read the 10.x keys.

## 8. Correlation id, paths and types

| Behaviour | 10.x | 11.0 |
|---|---|---|
| Incoming `X-Correlation-ID` | echoed as received | used only if 1–128 chars of `A–Z a–z 0–9 - _ . : / + =`; else the W3C trace id |
| `correlationId` without the header | `HttpContext.TraceIdentifier` | the W3C trace id of the request (`TraceIdentifier` when no `Activity` exists) |
| Correlation id response header | — | returned in `X-Correlation-ID` (`CorrelationIdHeaderName`) |
| `ExcludedPaths` | raw prefix: `/api/use` also excluded `/api/users` | whole segments: `/api/use` excludes only `/api/use` and below; a trailing `/` is ignored |
| `ExcludedPaths` entry without leading `/` | silently never matched | startup error |
| `ExcludedTypes` | exact type match | the type and derived types |
| `[ApiController]` | class level only | class or assembly level; `WrapOnlyApiControllers = false` wraps all controllers |
| `[SkipApiResponseWrapper]` | not checked | honoured |
| `IResponseTransformer` | never ran | runs; new `Stage` member (default `BeforePagination`) |

## 9. Pagination

| 10.x | 11.0 |
|---|---|
| `IPagedResult` with `int TotalItems` | `IPagedResult.TotalItems` is `long`; new generic `IPagedResult<T>` with `IEnumerable<T> Items` |
| `PagedResult<T> : IPagedResult`, `int TotalItems` | `PagedResult<T> : IPagedResult<T>`, `long TotalItems` |
| `PaginationMetadata.TotalItems` is `int` | `long` |
| `CleanPagedResult<T>.Items` is `List<T>` (settable) | `IEnumerable<T>` (`required`, init-only) |
| any type with the paging property names was reshaped (extra properties dropped) | only types with exactly the seven paging properties; others are serialized unchanged |
| `PaginationDetectionHelper` (public) | internal; use `IPagedResult<T>` or `options.MapPagination<TSource, TItem>()` |

Implementers of `IPagedResult` change `int TotalItems` to `long TotalItems` and, to get `data.items`, implement
`IPagedResult<T>`. A type that implements only the non-generic `IPagedResult` gets `metadata.pagination` but keeps its
whole object as `data`.

Page types with extra properties (for example `SortBy`) were reshaped in 10.x and lost those properties; in 11.0 they
are not recognised as pages. Implement `IPagedResult<T>` or register `MapPagination` to keep pagination metadata. See
[Pagination](../pagination.md).

## 10. Error responses

### What becomes an error envelope

| Response | 10.x | 11.0 |
|---|---|---|
| `NotFound()`, `Unauthorized()`, `StatusCode(4xx/5xx)` | framework response, not wrapped | error envelope with the configured message |
| `BadRequest(someObject)` | wrapped as `success: true` with status 400 | `success: false`, the object kept in `data` |
| `Problem(...)`, `ValidationProblem(...)` | ProblemDetails | error envelope (`message` from `Detail`/`Title`, `validationErrors`) |
| `[ApiController]` model validation | ProblemDetails | error envelope with `validationErrors`, code `VALIDATION_ERROR` |
| exceptions from endpoints that are not wrapped (non-API controllers, Razor pages) | error envelope | RFC 9457 ProblemDetails with the same status and code |
| exception when error wrapping is off or the path is excluded | not handled (propagated to the server) | framework ProblemDetails (`AddProblemDetails`) |

### Field changes

- New `validationErrors` (field → messages) on validation failures. `errors` still holds the flat list.
- `errors` for unexpected exceptions holds the configured generic message instead of per-type phrases.

### Exception mapping changes

| Exception | 10.x | 11.0 |
|---|---|---|
| `ConflictException` | `message` = exception text | `message` = `ConflictErrorMessage` (default "The request conflicts with the current state of the resource"); exception text in `errors` |
| `ApplicationException` | exception text in `errors` | `errors` = configured message; code `APPLICATION_ERROR` |
| `UnauthorizedAccessException` | exception text in `errors` | `errors` = configured 401 message |
| any other 500 | type-specific phrase in `errors` | configured message; code per type (`INVALID_ARGUMENT`, `INVALID_OPERATION`, `NOT_SUPPORTED`, `TIMEOUT`, `INTERNAL_ERROR`) |
| `TimeoutException`, `TooManyRequestsException`, `ServiceUnavailableException` | hard-coded messages | configurable: `TimeoutErrorMessage`, `TooManyRequestsErrorMessage`, `ServiceUnavailableErrorMessage` (same default texts) |
| 4xx exceptions | logged at `Information` | logged at `Debug` (5xx at `Error`) |
| `CustomHttpStatusException` | any status accepted | status must be 400–599; anything else throws `ArgumentOutOfRangeException` from the constructor |

To show a specific exception's text again, register it with `exposeMessage: true`:

```csharp
services.AddResponseWrapper(o => o.MapException<ConflictException>(409, "CONFLICT", exposeMessage: true));
```

The catch chain is replaced by one exception → status registry (`options.MapException<T>()`), shared with the new
`Result<T>`. `Exception.Data["ExposeMessage"]` and `Exception.Data["ErrorCode"]` keep working. See
[Error handling](../error-handling.md).

### `ValidationException`

| 10.x | 11.0 |
|---|---|
| `new ValidationException(IEnumerable<ValidationFailure>)` (FluentValidation types in core) | `failures.ToValidationException()` from `FS.AspNetCore.ResponseWrapper.FluentValidation` |
| — | `new ValidationException(IReadOnlyDictionary<string, string[]> errors, string? message = null)` |
| — | `new ValidationException(IEnumerable<KeyValuePair<string, string>> failures)` |

For FluentValidation's own `ValidationException` (thrown by `ValidateAndThrow`), call `options.MapFluentValidation()`.

### ProblemDetails instead of the envelope

New option: `options.ErrorFormat = ErrorResponseFormat.ProblemDetails` writes RFC 9457 error responses. See
[Error handling](../error-handling.md#problemdetails-mode).

## 11. Minimal APIs

New in 11.0. Existing Minimal API endpoints are not wrapped until you add `.WithResponseWrapper()`. Their exceptions now
go through the ResponseWrapper exception handler and are written as ProblemDetails with the registry's status and code
(a `NotFoundException` is a 404). See [Minimal APIs](../minimal-apis.md).

## 12. Removed and changed APIs

### Core (`FS.AspNetCore.ResponseWrapper`)

| Removed or changed | Replacement |
|---|---|
| `AddResponseWrapper<TLogger>(Func<DateTime>, Action<ResponseWrapperOptions>?, Action<ErrorMessageConfiguration>?)` | `AddResponseWrapper(configureOptions, configureErrorMessages)` + `TimeProvider` registration |
| `AddResponseWrapper()`, `(configure)`, `(configure, errors)` overloads | one method with optional parameters (source-compatible) |
| `ResponseWrapperOptions.DateTimeProvider` | registered `TimeProvider` |
| `ApiResponseWrapperFilter` (public) | internal; registered by `AddResponseWrapper` |
| `PaginationDetectionHelper` (public) | internal; `IPagedResult<T>`, `MapPagination` |
| `app.UseMiddleware<GlobalExceptionHandlingMiddleware>()` | `app.UseExceptionHandler()` (middleware `[Obsolete]`) |
| `ValidationException(IEnumerable<ValidationFailure>)` | `ToValidationException()` in the FluentValidation package |
| `IPagedResult.TotalItems` `int` | `long` |
| `PagedResult<T>.TotalItems`, `PaginationMetadata.TotalItems` `int` | `long` |
| `CleanPagedResult<T>.Items` `List<T>` | `IEnumerable<T>` |
| `ResponseMetadata.Timestamp` defaulted to `DateTime.UtcNow` | set from `TimeProvider` |
| `ErrorMessageConfiguration` in the global namespace | `FS.AspNetCore.ResponseWrapper.Models`; add `using FS.AspNetCore.ResponseWrapper.Models;` |
| `new CustomHttpStatusException(message, status)` with a status outside 400–599 | use a status in 400–599; for a success status return a result instead of throwing |

Added (non-breaking): `Result`, `Result<T>`, `Error`, `ErrorType`, `IResponseContext`, `HttpContext.GetResponseContext()`,
`IPagedResult<T>`, `ApiResponse<T>.ValidationErrors`, `ErrorResponseFormat`, `WithResponseWrapper()`,
`SkipResponseWrapper()`, `ResponseWrapperEndpointMetadata`, `ResponseWrapperEndpoints.IsWrapped`,
`ResponseWrapperEndpoints.IsExcludedPath`, `ResponseWrapperEndpoints.GetPageItemType`,
`IResponseEnricher.IsCritical`, `IResponseTransformer.Stage`, and the options `MapException`, `MapErrorType`,
`MapPagination`, `ErrorFormat`, `WrapOnlyApiControllers`, `DefaultApiVersion`, `CorrelationIdHeaderName`,
`EnableDuckTypedPagination`, `EnableTelemetryTags`, `IncludeClientIp`, `IncludeUserAgent`, `IncludeUserName`,
`IncludeRequestSize`, `EchoedRequestHeaders`; `ErrorMessageConfiguration.TimeoutErrorMessage`, `ConflictErrorMessage`,
`TooManyRequestsErrorMessage`, `ServiceUnavailableErrorMessage`.

### Transformation (`FS.AspNetCore.ResponseWrapper.Transformation`)

Masking is now opt-in per property with `[Mask]`; nothing is masked by name or content. Field selection is off by
default.

| Removed or changed | Replacement |
|---|---|
| namespaces `.Transformation.Attributes`, `.Transformation.Models` | `FS.AspNetCore.ResponseWrapper.Transformation` |
| `options.AddTransformation(...)` (on `ResponseWrapperOptions`) | `services.AddResponseWrapperTransformation(...)` |
| `AddResponseWrapperDataMasking()` | `AddResponseWrapperTransformation()` + `[Mask]` on the properties |
| `AddResponseWrapperFieldSelection()` | `AddResponseWrapperTransformation(o => o.EnableFieldSelection = true)` |
| `AddResponseWrapperGDPRCompliance()` | `AddResponseWrapperTransformation()` + `[Mask]`; core privacy defaults (step 7) |
| `TransformationOptions.EnableTransformation`, `EnableDataMasking` | masking is active once the package is registered |
| `TransformationOptions.EnableFieldSelection` default `true` | default `false` |
| `AutoMaskEmails`, `AutoMaskPhoneNumbers`, `AutoMaskCreditCards`, `AutoMaskPropertyNames`, phone regex | `[Mask(MaskStrategy.Email / Phone / CreditCard / Full)]` on each property |
| `MaskingCharacter`, `MaskingVisibleChars` | per attribute: `MaskCharacter`, and `KeepFirst`/`KeepLast` with `MaskStrategy.Partial` (e.g. `[Mask(MaskStrategy.Partial, KeepLast = 2, MaskCharacter = '#')]`) |
| `[Mask(MaskType = MaskType.X)]`, `MaskType` enum | `[Mask(MaskStrategy.X)]`, `MaskStrategy` enum |
| `MaskAttribute.VisibleChars` | `KeepLast` (and `KeepFirst` for `Partial`) |
| `MaskAttribute.MaskChar` | `MaskCharacter` |
| `[Exclude]` | `[JsonIgnore]` |
| `DataMaskingService`, `FieldSelectionService`, `TransformationEnricher` | removed (internal implementation) |
| — | `IMaskingStrategy` for custom masking, `MaxSelectedFields`, `MaxFieldDepth` |

Behaviour changes: masking now applies to nested objects, collections and records and also outside the envelope;
`[Mask]` on a non-string property throws instead of being skipped; `?fields=` matches serialized names, keeps
`metadata.pagination`, and rejects malformed or oversized lists with 400. See [Transformation](../transformation.md).

### Caching (`FS.AspNetCore.ResponseWrapper.Caching`)

Rebuilt on ASP.NET Core Output Caching. Endpoints must opt in to a policy.

| Removed | Replacement |
|---|---|
| `AddResponseWrapperCaching(Action<CachingOptions>)` | `AddResponseWrapperCaching(Action<ResponseWrapperCachingOptions>)` |
| `AddResponseWrapperMemoryCache(seconds, etag)` | `AddResponseWrapperCaching(o => { o.DefaultPolicy.Expiration = ...; o.DefaultPolicy.EnableETag = ...; })` (in-memory store by default) |
| `AddResponseWrapperRedisCache(configuration, ...)` | `services.AddStackExchangeRedisOutputCache(...)` (package `Microsoft.AspNetCore.OutputCaching.StackExchangeRedis`) + `AddResponseWrapperCaching()` |
| `AddResponseWrapperSqlServerCache(...)` | an `IOutputCacheStore` implementation of your choice |
| `options.AddCaching(...)` | `services.AddResponseWrapperCaching(...)` |
| `app.UseResponseWrapperCache()` | `app.UseResponseWrapperCaching()` (instead of `UseOutputCache()`), after `UseAuthorization()` |
| `HttpContext.InvalidateCacheAsync(key)`, `InvalidateCacheByPatternAsync(pattern)` | policy `Tags` + `IOutputCacheStore.EvictByTagAsync(tag, ct)` |
| `CachingOptions.DefaultCacheDurationSeconds` | `DefaultPolicy.Expiration` (`TimeSpan`) |
| `CachingOptions.EnableETag` | `DefaultPolicy.EnableETag` |
| `CachingOptions.AddCacheMetadata` | `IncludeCacheMetadata` |
| `CachingOptions.EnableCaching`, `CacheKeyPrefix`, `EnableCompression`, `CacheOnlySuccessful`, `UseDistributedCache`, `UseSlidingExpiration`, `MaxCacheEntrySizeBytes` | removed; keys, size limits and store come from Output Caching; only successful envelopes are ever cached |
| `CachingOptions`, `CacheMiddleware`, `CacheEnricher`, `CacheMetadataProvider`, `CacheKeyGenerator`, `ResponseCacheService` | removed |
| `X-Cache` response header | `metadata.cache = { hit, storedAt, age }` on hits |
| — | `[OutputCache(PolicyName = ResponseWrapperCaching.PolicyName)]` / `.CacheOutput(ResponseWrapperCaching.PolicyName)` on each cached endpoint |

Authenticated requests are no longer cached by default; use `VaryByUser` on a policy to cache them per user. See
[Caching](../caching.md).

### FluentValidation (`FS.AspNetCore.ResponseWrapper.FluentValidation`, new)

| Use | API |
|---|---|
| map `FluentValidation.ValidationException` to 400 | `options.MapFluentValidation()` |
| convert failures | `failures.ToValidationException()`, `validationResult.ToValidationException()` |
| throw when invalid | `validationResult.ThrowIfInvalid()` |

## 13. OpenTelemetry package removed

`FS.AspNetCore.ResponseWrapper.OpenTelemetry` is not published for 11.0. The core package tags ASP.NET Core's server
span and `http.server.request.duration` metric itself (see [Telemetry](../telemetry.md)).

| 10.x | 11.0 |
|---|---|
| `services.AddResponseWrapperOpenTelemetry(serviceName, configureTracing, configureMetrics)` | `services.AddOpenTelemetry().ConfigureResource(r => r.AddService(serviceName)).WithTracing(t => t.AddAspNetCoreInstrumentation()...).WithMetrics(m => m.AddAspNetCoreInstrumentation()...)` |
| `AddResponseWrapperOpenTelemetryWithExporters(...)` | the same, with `.AddOtlpExporter()` / `.AddConsoleExporter()` |
| `options.AddOpenTelemetry(...)` | remove |
| `app.UseResponseWrapperTelemetry()` | remove |
| `OpenTelemetryOptions` | `ResponseWrapperOptions.EnableTelemetryTags` |
| `AddSource("FS.AspNetCore.ResponseWrapper")`, `AddMeter("FS.AspNetCore.ResponseWrapper")` | remove; the tags are on ASP.NET Core's own span and metric |
| `metadata.additional.telemetry_trace_id`, `telemetry_span_id`, `telemetry_traceparent`, ... | `metadata.correlationId` is the W3C trace id when no valid correlation header is sent |

```csharp
// 11.0
builder.Services.AddResponseWrapper();
builder.Services.AddOpenTelemetry()
    .ConfigureResource(r => r.AddService("orders-api"))
    .WithTracing(t => t.AddAspNetCoreInstrumentation().AddOtlpExporter())
    .WithMetrics(m => m.AddAspNetCoreInstrumentation().AddOtlpExporter());
```

## 14. Extensions

`FS.AspNetCore.ResponseWrapper.Extensions` is a thin preset package over core, Transformation and Caching. It no longer
references OpenTelemetry, OpenAPI UIs or cache providers.

| 10.x | 11.0 |
|---|---|
| `PresetType` (9 values) | `ResponseWrapperPreset { Minimal, Standard, Full }` |
| namespaces `FS.AspNetCore.ResponseWrapper.Extensions.Presets`, `.Extensions.Models` | removed: everything is in `FS.AspNetCore.ResponseWrapper.Extensions` |
| `AddResponseWrapperWithPreset(preset, serviceName)` | `AddResponseWrapperDefaults(preset, configure)` |
| `AddResponseWrapperEnterprise(serviceName, redisConfiguration, enableSwashbuckle, enableNSwag, enableScalar)` | `AddResponseWrapperDefaults(ResponseWrapperPreset.Full)` + Redis store, telemetry and OpenAPI registered by the application |
| `AddResponseWrapperGDPR(serviceName)` | `AddResponseWrapperDefaults(ResponseWrapperPreset.Standard)` + `[Mask]` |
| `AddResponseWrapperPerformance(redisConfiguration, cacheDurationSeconds)` | `AddResponseWrapperDefaults(ResponseWrapperPreset.Full, o => o.ConfigureCaching(c => c.DefaultPolicy.Expiration = ...))` |
| `AddResponseWrapperForDevelopment(serviceName)`, `AddResponseWrapperForProduction(serviceName, redisConfiguration)` | `AddResponseWrapperDefaults(...)` with the preset you need; environment-specific settings in `configure` |
| `UseResponseWrapperExtensions(useCache, useTelemetry)` | `UseResponseWrapperDefaults()` |
| `SwaggerGenOptions.AddResponseWrapperSwashbuckle(...)` | the OpenAPI package for your generator (see [OpenAPI](../openapi.md)) |
| `serviceName` parameters | `AddOpenTelemetry().ConfigureResource(r => r.AddService(...))` |
| `redisConfiguration` parameters | `services.AddStackExchangeRedisOutputCache(...)` |

### Preset mapping

| 10.x `PresetType` | Enabled in 10.x | 11.0 preset |
|---|---|---|
| `Minimal` | core | `Minimal` |
| `Basic` | memory cache | `Standard`, or `Full` to keep caching |
| `Standard` | memory cache, field selection | `Full`, or `Standard` if you do not need caching and field selection |
| `Advanced` | cache, masking, field selection, telemetry | `Full` |
| `Enterprise` | cache, masking with auto-masking, field selection, telemetry | `Full` |
| `GDPRCompliant` | cache without ETag, GDPR masking, telemetry | `Standard`, or `Full` with `ConfigureCaching(c => c.DefaultPolicy.EnableETag = false)` |
| `Performance` | 30-minute cache, field selection, telemetry | `Full` with `ConfigureCaching(c => c.DefaultPolicy.Expiration = TimeSpan.FromMinutes(30))` |
| `Development` | cache, transformation, field selection, console telemetry | `Standard` or `Full` |
| `Production` | cache, masking, field selection, OTLP telemetry | `Standard` or `Full` |

In every case, caching applies only to endpoints with `[OutputCache(PolicyName = ResponseWrapperCaching.PolicyName)]` or
`.CacheOutput(ResponseWrapperCaching.PolicyName)`, and masking only to properties with `[Mask]`.

### Pipeline

```csharp
// 10.x
app.UseResponseWrapperExtensions();

// 11.0 — after routing and auth, before the endpoints
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();
app.UseResponseWrapperDefaults();   // UseExceptionHandler() + UseResponseWrapperCaching() when caching is on
app.MapControllers();
```

Do not also call `UseExceptionHandler()` or `UseOutputCache()`. See [Extensions](../extensions.md).

## 15. OpenAPI packages

All three generators now document the same envelope and decide per operation which responses are wrapped (see
[OpenAPI](../openapi.md)). Registration changed:

| Package | 10.x | 11.0 |
|---|---|---|
| Swashbuckle | `services.AddSwaggerGen(o => o.AddResponseWrapper(...))`, `OpenApiResponseWrapperOptions` | `services.AddSwaggerGen(); services.AddResponseWrapperSwashbuckle(o => ...)` |
| NSwag | `settings.AddResponseWrapper(...)` overloads, `OpenApiResponseWrapperOptions` | `services.AddResponseWrapperNSwag(o => ...); services.AddOpenApiDocument((settings, sp) => settings.AddResponseWrapper(sp))` |
| Scalar | `ConfigureForResponseWrapper(...)`, `MapScalarWithResponseWrapper(...)` | `services.AddResponseWrapperOpenApi(); app.MapOpenApi(); app.MapResponseWrapperScalar()` |
| Microsoft.AspNetCore.OpenApi | — | `services.AddResponseWrapperOpenApi()` (new package `FS.AspNetCore.ResponseWrapper.OpenApi`) |

- NSwag's `ResponseWrapperOperationProcessor` is internal: replace `settings.OperationProcessors.Add(new
  ResponseWrapperOperationProcessor(...))` with `settings.AddResponseWrapper(sp)`.
- The only option is `ResponseWrapperOpenApiOptions.DocumentServerError` (default `true`). The 10.x flags
  (`AutoWrapResponses`, `IncludeErrorExamples`, `IncludeMetadataSchema`, `ExcludedStatusCodes`, `ShowWrapperInfo`) have
  no replacement: wrapping follows the runtime, and error responses are documented from what endpoints declare.
- Scalar 3: pass a route prefix (default `/scalar`); Scalar appends the document name. Custom CSS moves to
  `MapResponseWrapperScalar(configure: o => o.WithCustomCss(...))`.
- Package versions: Swashbuckle.AspNetCore 11.0.1, NSwag.AspNetCore 14.8.0, Scalar.AspNetCore 3.4.3.

## Checklist

- [ ] `net11.0`, all ResponseWrapper packages on 11.0.0, OpenTelemetry package removed
- [ ] `app.UseExceptionHandler()` replaces `UseMiddleware<GlobalExceptionHandlingMiddleware>()`
- [ ] `TimeProvider` registered instead of `DateTimeProvider` / `Func<DateTime>`
- [ ] `[JsonIgnore]` on `IHas*` properties where the 10.x shape is required
- [ ] PII metadata options enabled where clients rely on them
- [ ] `IPagedResult` implementations use `long TotalItems`; custom page types implement `IPagedResult<T>` or are mapped
- [ ] clients handle `validationErrors` and error envelopes for 4xx results
- [ ] `[Mask]` on every property that the 10.x auto-masking covered
- [ ] cached endpoints carry an `[OutputCache]` / `.CacheOutput()` policy; `UseResponseWrapperCaching()` in the pipeline
- [ ] presets moved to `AddResponseWrapperDefaults` / `UseResponseWrapperDefaults`
