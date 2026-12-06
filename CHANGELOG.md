# Changelog

All notable changes to the FS.AspNetCore.ResponseWrapper packages are documented here.
The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and the packages follow
[Semantic Versioning](https://semver.org/spec/v2.0.0.html).

Upgrading from 10.x: see [docs/migration/upgrading-to-11.md](docs/migration/upgrading-to-11.md).

## [11.0.0] - 2026-12-06

### Added

- Core: `Result`, `Result<T>`, `Error` and `ErrorType` (namespace `FS.AspNetCore.ResponseWrapper.Errors`) with
  `Success`/`Failure`, implicit conversions from `T` and `Error`, `WithMessage`, `WithStatusCode`, `WithMetadata`,
  `WithHttpStatus`, `Match`, `Map` and `Bind`. Error factories: `NotFound`, `Validation`, `BadRequest`, `Conflict`,
  `Unauthorized`, `Forbidden`, `TooManyRequests`, `Timeout`, `Unavailable`, `Failure`, `Custom`. Results implement
  `IResult`, `IConvertToActionResult` and `IEndpointMetadataProvider` (OpenAPI documents `200 → T`).
- Core: one exception → status registry shared by the exception handler and `Result` failures:
  `options.MapException<TException>(httpStatus, code, message, exposeMessage, validationErrors)` and
  `options.MapErrorType(...)`. Built-in exceptions are registrations; the most derived type wins.
- Core: `IExceptionHandler` activated with `app.UseExceptionHandler()`. `AddResponseWrapper` calls `AddProblemDetails()`.
- Core: `ErrorFormat = ErrorResponseFormat.ProblemDetails` writes errors as RFC 9457 with the extensions `code`,
  `requestId`, `correlationId` and `errors`.
- Core: `ApiResponse<T>.ValidationErrors` (field → messages).
- Core: Minimal API support with `.WithResponseWrapper()` / `.SkipResponseWrapper()` on endpoints and groups. Typed
  results keep their status and `Location`, `Results<...>` unions are unwrapped, problem/validation/status results
  become error envelopes, files/streams/redirects pass through, `null` becomes `204`.
- Core: `ResponseWrapperEndpointMetadata`, `ResponseWrapperEndpoints.IsWrapped(...)`,
  `ResponseWrapperEndpoints.IsExcludedPath(...)` and `ResponseWrapperEndpoints.GetPageItemType(...)` for OpenAPI add-ons.
- Core: `IResponseContext` (scoped) and `HttpContext.GetResponseContext()` to set `message`, `statusCode`, `metadata`
  and `pagination` from any layer. Precedence: `Result.With*()` > `IResponseContext` > `IHas*` > defaults.
- Core: `IPagedResult<T>`, `options.MapPagination<TSource, TItem>()` for page types you do not own,
  `EnableDuckTypedPagination`.
- Core: `IResponseEnricher.IsCritical` (critical enricher failures fail the request) and `IResponseTransformer.Stage`
  (`BeforePagination` | `AfterPagination`).
- Core: options `WrapOnlyApiControllers` (default `true`, honours assembly-level `[ApiController]`), `DefaultApiVersion`,
  `CorrelationIdHeaderName`, `EnableTelemetryTags`, `ErrorFormat`, and the privacy opt-ins `IncludeClientIp`,
  `IncludeUserAgent`, `IncludeUserName`, `IncludeRequestSize`, `EchoedRequestHeaders`.
- Core: `ErrorMessageConfiguration.TimeoutErrorMessage`, `ConflictErrorMessage`, `TooManyRequestsErrorMessage`,
  `ServiceUnavailableErrorMessage` and their `Get…()` methods.
- Core: OpenTelemetry tags without a dependency: `responsewrapper.success`, `error.type` and
  `responsewrapper.error.code` on the server span; a bounded `error.type` on `http.server.request.duration`.
- Core: the correlation id is returned as a response header.
- New package `FS.AspNetCore.ResponseWrapper.FluentValidation`: `options.MapFluentValidation()`,
  `ToValidationException()`, `ThrowIfInvalid()`.
- Transformation: `[Mask]` with `MaskStrategy` (`Full`, `Partial`, `Email`, `Phone`, `CreditCard`), custom
  `IMaskingStrategy` types, `MaskCharacter`, `KeepFirst`, `KeepLast`; `TransformationOptions.MaxSelectedFields` and
  `MaxFieldDepth`.
- Caching: `AddResponseWrapperCaching(o => ...)`, `UseResponseWrapperCaching()`, `ResponseWrapperCaching.PolicyName`,
  named policies (`AddPolicy`), `VaryByUser`, `Tags`, `metadata.cache = { hit, storedAt, age }` on hits.
- Extensions: `ResponseWrapperPreset { Minimal, Standard, Full }`, `AddResponseWrapperDefaults(preset, configure)`,
  `UseResponseWrapperDefaults()`, `ResponseWrapperDefaultsOptions`.
- `CHANGELOG.md` and the upgrade guide.
- OpenAPI: new `FS.AspNetCore.ResponseWrapper.OpenApi` package for `Microsoft.AspNetCore.OpenApi`
  (`AddResponseWrapperOpenApi()`, per-document `OpenApiOptions.AddResponseWrapper()`). Swashbuckle
  (`AddResponseWrapperSwashbuckle()`) and NSwag (`AddResponseWrapperNSwag()`, `settings.AddResponseWrapper(sp)`) document
  the same shape: `ApiResponseOf{T}`, `ApiResponseOfPageOf{Item}`, `ApiErrorResponse`, ProblemDetails mode, optional 500
  (`ResponseWrapperOpenApiOptions.DocumentServerError`). Scalar: `MapResponseWrapperScalar()`,
  `ScalarOptions.WithResponseWrapperDefaults()`.
- Core: `IResponseEnvelopeFeature` (namespace `FS.AspNetCore.ResponseWrapper.Context`), an `HttpContext` feature whose
  `IsEnvelope` is set before the body is written when the response is an `ApiResponse<T>` envelope (composed, or
  returned by a wrapped endpoint), so add-ons can tell it apart from a plain body shaped like one.
- Core: `IResponseTransformer.Transform(object data, Type dataType, HttpContext context)`, a default interface method
  that receives the type the data is written as (its declared type when that type is polymorphic). ResponseWrapper calls
  it; the default forwards to `Transform(data, context)`.

### Changed

- All packages target `net11.0` only.
- Core: `data` is serialized exactly as returned with the application's `JsonOptions`; the wrapper never rebuilds,
  strips or re-cases user objects.
- Core: `IHasMessage` / `IHasStatusCode` / `IHasMetadata` values are copied to the envelope and stay in `data` (add
  `[JsonIgnore]` for the 10.x shape). Only the root object is inspected.
- Core: MVC results with status ≥ 400 and `[ApiController]` model-validation failures become error envelopes; an object
  body of an error result is kept as `data` with `success: false`.
- Core: exceptions from endpoints that are not wrapped (Minimal API endpoints without the filter, non-API controllers,
  Razor pages) become RFC 9457 ProblemDetails with the registry's status and code.
- Core: when the exception handler declines (error wrapping off, excluded path, skipped endpoint), the framework's
  ProblemDetails answers.
- Core: `ConflictException` uses the configured 409 message; the exception text is in `errors`.
- Core: `errors` of unexpected exceptions holds the configured generic message instead of per-type phrases.
- Core: exceptions mapped to 4xx are logged at `Debug`.
- Core: `AddResponseWrapper` is a single method with optional parameters, is idempotent, and honours
  `services.Configure<ResponseWrapperOptions>`. Invalid options fail at startup (`ValidateOnStart`).
- Core: time comes from the registered `TimeProvider`; `metadata.requestId` is `HttpContext.TraceIdentifier`.
- Core: `ExcludedPaths` match whole path segments; `ExcludedTypes` match derived types and the value of a
  `Result<T>`.
- Core: duck-typed pagination applies only to types with exactly the seven paging properties.
- Core: `IPagedResult.TotalItems`, `PagedResult<T>.TotalItems` and `PaginationMetadata.TotalItems` are `long`;
  `CleanPagedResult<T>.Items` is `IEnumerable<T>`; `PagedResult<T>` implements `IPagedResult<T>`.
- Core: `ValidationException` takes `IReadOnlyDictionary<string, string[]>` or property/message pairs.
- Core: `GlobalExceptionHandlingMiddleware` is `[Obsolete]`; use `app.UseExceptionHandler()`. It follows the same
  rules: exceptions from endpoints that are not wrapped become ProblemDetails.
- Core: `ErrorMessageConfiguration` moved from the global namespace to `FS.AspNetCore.ResponseWrapper.Models`.
- Core: `CustomHttpStatusException` constructors throw `ArgumentOutOfRangeException` for a status outside 400–599, the
  range `MapException` and `Error.Custom` accept.
- Core: `ValidationException(errors, message)` — the message, when given, is the response `message` (ProblemDetails
  `title`) instead of the configured validation message.
- Core: `ApiResponseWrapperFilter` and `PaginationDetectionHelper` are internal.
- Core: an `[ApiController]` action returning Minimal API results (`TypedResults.Ok(...)`, `Results<Ok<T>, NotFound>`,
  `IResult`) follows the Minimal API rules: success envelope with status and `Location`, error response for status
  ≥ 400, text/files/redirects unchanged. `AddResponseWrapper` decorates MVC's `IActionResultTypeMapper` for this.
- Core: Razor pages are never wrapped, also with `WrapOnlyApiControllers = false`; their exceptions get ProblemDetails.
- Core: an `AggregateException` with a single inner exception (at any depth, from `.Result` / `.Wait()`) maps like that
  exception; several inner exceptions stay a 500.
- Core: `BadHttpRequestException` (body too large, malformed request) answers with the status it carries (413, 400...)
  instead of `500 INTERNAL_ERROR`.
- Core: ProblemDetails responses are always `application/problem+json`, whatever the `Accept` header, and keep the
  `type`, `instance` and extension members of an application's own `ProblemDetails`.
- Core: MVC exception envelopes use the MVC `JsonOptions`, like MVC success envelopes.
- Core: startup validation (`ValidateOnStart`) also rejects a `null` `ResponseEnrichers`, `MetadataProviders` or
  `ResponseTransformers` list or a `null` entry in one, which failed every wrapped request with a
  `NullReferenceException`.
- Transformation: masking is a System.Text.Json contract modifier — it covers nested objects, collections and records,
  inside and outside the envelope, in MVC and Minimal APIs. `[Mask]` on a non-string property throws.
- Transformation: field selection works on the serialized JSON, matches serialized names case-insensitively, keeps
  `metadata.pagination`, ignores unknown fields and returns 400 for malformed or oversized lists. It is off by default.
- Transformation: namespace is `FS.AspNetCore.ResponseWrapper.Transformation` (was `.Attributes` / `.Models`).
- Caching: rebuilt on ASP.NET Core Output Caching. Hits return the stored `data` bytes with fresh `requestId`,
  `timestamp`, `correlationId`, `executionTimeMs`, `version` and `path`. Storage is the application's
  `IOutputCacheStore`. Endpoints opt in with `[OutputCache(PolicyName = ...)]` / `.CacheOutput(...)`.
- Extensions: references only core, Caching and Transformation.
- OpenAPI: wrapping is decided per operation with `ResponseWrapperEndpoints.IsWrapped` and `GetPageItemType`, the
  rules the runtime uses. Scalar is built on the OpenApi package and Scalar.AspNetCore 3.4.3; Swashbuckle.AspNetCore
  11.0.1; NSwag.AspNetCore 14.8.0.
- OpenAPI: NSwag's `ResponseWrapperOperationProcessor` (namespace `FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Processors`)
  is internal, like the Swashbuckle and Microsoft.AspNetCore.OpenApi transformers. `settings.AddResponseWrapper(sp)`
  registers it together with the document processor that removes replaced components; added alone, it left them behind.

### Removed

- Core: `ResponseWrapperOptions.DateTimeProvider` and `AddResponseWrapper<TLogger>(Func<DateTime>, ...)` — register a
  `TimeProvider`.
- Core: the dependencies on FluentValidation and Entity Framework Core; `ValidationException(IEnumerable<ValidationFailure>)`
  moved to the FluentValidation package as `ToValidationException()`.
- Transformation: `AutoMaskEmails`, `AutoMaskPhoneNumbers`, `AutoMaskCreditCards`, `AutoMaskPropertyNames`, the phone
  regex, `EnableTransformation`, `EnableDataMasking`, `MaskingCharacter`, `MaskingVisibleChars`, `MaskType`, `[Exclude]`
  (use `[JsonIgnore]`), `DataMaskingService`, `FieldSelectionService`, `TransformationEnricher`, `AddTransformation`,
  `AddResponseWrapperDataMasking`, `AddResponseWrapperFieldSelection`, `AddResponseWrapperGDPRCompliance`.
- Caching: `AddResponseWrapperMemoryCache`, `AddResponseWrapperRedisCache`, `AddResponseWrapperSqlServerCache`,
  `UseResponseWrapperCache`, `options.AddCaching`, `InvalidateCacheAsync`, `InvalidateCacheByPatternAsync`,
  `CachingOptions`, `CacheMiddleware`, `CacheEnricher`, `CacheMetadataProvider`, `CacheKeyGenerator`,
  `ResponseCacheService`, the `X-Cache` headers.
- Extensions: `PresetType`, `AddResponseWrapperWithPreset`, `AddResponseWrapperEnterprise`, `AddResponseWrapperGDPR`,
  `AddResponseWrapperPerformance`, `AddResponseWrapperForDevelopment`, `AddResponseWrapperForProduction`,
  `UseResponseWrapperExtensions`, the Swashbuckle helper, and the `serviceName`, `redisConfiguration`,
  `enableSwashbuckle`, `enableNSwag` and `enableScalar` parameters.
- The `FS.AspNetCore.ResponseWrapper.OpenTelemetry` package (`AddResponseWrapperOpenTelemetry`,
  `AddResponseWrapperOpenTelemetryWithExporters`, `options.AddOpenTelemetry`, `UseResponseWrapperTelemetry`,
  `OpenTelemetryOptions`). The core package tags ASP.NET Core's telemetry; applications add the OpenTelemetry SDK and
  `AddAspNetCoreInstrumentation()`.
- OpenAPI: Swashbuckle `SwaggerGenOptions.AddResponseWrapper(...)` overloads, its schema filter and
  `OpenApiResponseWrapperOptions`; NSwag `AddResponseWrapper(settings, ...)` overloads and `OpenApiResponseWrapperOptions`
  (`AutoWrapResponses`, `IncludeErrorExamples`, `IncludeMetadataSchema`, `ExcludedStatusCodes`); Scalar
  `ConfigureForResponseWrapper`, `MapScalarWithResponseWrapper` and `OpenApiResponseWrapperOptions` (`ShowWrapperInfo`,
  `CustomCss` — use `o.WithCustomCss(...)`).

### Fixed

Defects of 10.x. Behaviour that is new in 11.0 is listed under Added and Changed.

- `CustomExportResult` wrote an unquoted `Content-Disposition` file name and threw when the header was already set.
- Properties named `Message`, `StatusCode` or `Metadata` were removed from nested objects, list items and non-promotable
  root objects.
- Objects whose properties were removed were serialized PascalCase instead of with the application's naming policy.
- Data whose declared type is polymorphic (`[JsonPolymorphic]` / `[JsonDerivedType]`) lost its `$type` discriminator in
  the envelope; the declared type is kept, as in the unwrapped response (also with `?fields=`).
- A class derived from `ApiResponse<T>` returned by an action was wrapped in a second envelope.
- `[SkipApiResponseWrapper]` was not honoured.
- `ISpecialResult` had no effect; results implementing it are never wrapped.
- `IResponseTransformer` implementations never ran.
- `ExcludedPaths` matched raw prefixes (`/api/use` excluded `/api/users`).
- Calling `AddResponseWrapper` twice registered the filter twice; options set through
  `services.Configure<ResponseWrapperOptions>` were ignored.
- Duck-typed pagination reshaped any type with the paging property names and dropped its other properties;
  `TotalItems` was limited to `int`.
- `BadRequest(object)` and other error results with a body were wrapped as `success: true`.
- An MVC action returning a `Stream` failed with a 500; the stream is written as the raw body.
- `EnableQueryStatistics`: a `QueryStats` value that did not fit the field (a `long` above `int.MaxValue`, NaN, a
  non-numeric value) failed the request; values are clamped, non-numeric ones are `0`. `executedQueries` is omitted
  when not supplied instead of written as `null`.
- `ValidationException` built from failures without a property name threw `ArgumentNullException`; such failures are
  grouped under `""`.
- `GlobalExceptionHandlingMiddleware` sent headers the endpoint had set before throwing (`Cache-Control`, `ETag`, ...)
  with the error response; it now clears the response first.
- Caching: responses were never served from the cache, cache keys did not vary by user, `SizeLimit` was set on the
  application's shared `IMemoryCache`, `304` responses carried a body, and registration built a second service provider.
- Transformation: masking ran by reflection on the root object only and crashed on non-string values; the phone regex
  masked ordinary numbers.
- Extensions: the `Minimal` preset crashed, `serviceName` was ignored, and presets called `AddResponseWrapper`
  repeatedly.
- OpenAPI: the Swashbuckle schema filter crashed because its options were not registered; registration overloads were
  ambiguous (CS0121) in Swashbuckle, NSwag and Scalar; NSwag wrapped non-API endpoints and added fake 400/401 responses;
  Scalar ignored the route pattern and overwrote the document title.

### Security

- Response metadata no longer contains the client IP, user agent, user name, request size or `X-Custom-*` request
  headers unless enabled (`IncludeClientIp`, `IncludeUserAgent`, `IncludeUserName`, `IncludeRequestSize`,
  `EchoedRequestHeaders`).
- The incoming correlation id is validated (1–128 characters of `[A-Za-z0-9-_.:/+=]`) before it is echoed; otherwise
  the W3C trace id is used.
- `metadata.version` from `X-API-Version` / `?version=` is validated (1–64 characters of `[A-Za-z0-9-_.:/+=]`) before it
  is echoed; otherwise `DefaultApiVersion` is used.
- 500 responses never contain exception text, including `ApplicationException` and `UnauthorizedAccessException`.
- Caching never serves or stores authenticated responses unless `VaryByUser` is set, then keys entries by a SHA-256 hash
  of the user id; error envelopes, `Set-Cookie` responses and `no-store`/`private` responses are never cached.
- Dependency advisories resolved: the Caching package no longer pulls `System.Security.Cryptography.Pkcs` (via
  `Microsoft.Extensions.Caching.SqlServer`); SourceLink 11 fixes the `Microsoft.Build.Tasks.Git` advisory.
- Transformation: output formatters that do not write with the masked JSON options (XML, Newtonsoft.Json, a JSON
  formatter with its own options) decline types with `[Mask]` members, so `Accept: application/xml` cannot bypass
  masking: such responses are written as masked JSON, or `406` with `ReturnHttpNotAcceptable`. `?fields=` responses are
  always JSON.
- Caching: entries are keyed by the opted-in client details (`IncludeClientIp` hashed, `IncludeUserAgent`,
  `IncludeRequestSize`, `EchoedRequestHeaders`), so a hit never shows another client's values; hits refresh
  `requestId`, `timestamp`, `correlationId`, `executionTimeMs`, `version` and `path` only in envelopes the core wrote
  (`IResponseEnvelopeFeature`), and envelopes a hit cannot refresh (XML, compressed inside the cache) are not stored.
- OpenAPI: examples no longer contain the generation time.

### Performance

Wrapper overhead per request (wrapped − raw), BenchmarkDotNet over `TestServer`, .NET 11:

| Response | 10.x | 11.0 |
|---|---|---|
| Single object | 6.3 µs / 3.2 KB | 2.8 µs / 1.4 KB |
| 100-item list | 11.9 µs / 5.1 KB | 1.3 µs / 1.1 KB |
| Nested object graph | 10.1 µs / 6.0 KB | 1.6 µs / 1.1 KB |

- Per-type work (envelope construction, pagination plans, exception resolution, masking contracts) is computed once and
  cached; no per-request reflection.
- Logging uses source-generated `[LoggerMessage]` methods.
- Minimal API wrapping adds about 2.6 µs per request.
- A `Result` failure costs about half of a thrown exception (MVC: 13.4 µs vs 28.6 µs per request).

[11.0.0]: https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/releases/tag/v11.0.0
