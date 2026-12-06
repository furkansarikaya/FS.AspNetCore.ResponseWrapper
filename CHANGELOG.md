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
- Core: `ExcludedPaths` match whole path segments; `ExcludedTypes` match derived types.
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
- Core: startup validation (`ValidateOnStart`) also rejects a `null` `ResponseEnrichers`, `MetadataProviders` or
  `ResponseTransformers` list or a `null` entry in one, which failed every wrapped request with a
  `NullReferenceException`.
- Transformation: masking is a System.Text.Json contract modifier — it covers nested objects, collections and records,
  inside and outside the envelope, in MVC and Minimal APIs. `[Mask]` on a non-string property throws.
- Transformation: field selection works on the serialized JSON, matches serialized names case-insensitively, keeps
  `metadata.pagination`, ignores unknown fields and returns 400 for malformed or oversized lists. It is off by default.
- Transformation: namespace is `FS.AspNetCore.ResponseWrapper.Transformation` (was `.Attributes` / `.Models`).
- Caching: rebuilt on ASP.NET Core Output Caching. Hits return the stored `data` bytes with fresh `requestId`,
  `timestamp`, `correlationId`, `executionTimeMs`, `version` and `path`. Storage is the application's `IOutputCacheStore`. Endpoints opt in
  with `[OutputCache(PolicyName = ...)]` / `.CacheOutput(...)`.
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

- `CustomExportResult` wrote an unquoted `Content-Disposition` file name and threw when the header was already set.
- Properties named `Message`, `StatusCode` or `Metadata` were removed from nested objects, list items and non-promotable
  root objects.
- Objects whose properties were removed were serialized PascalCase instead of with the application's naming policy.
- `[SkipApiResponseWrapper]` was not honoured.
- `IResponseTransformer` implementations never ran.
- `ExcludedPaths` matched raw prefixes (`/api/use` excluded `/api/users`); an entry with a trailing slash (`/api/`)
  excluded nothing below it.
- `ExcludedTypes` was ignored for the value of a `Result<T>` success (MVC and Minimal APIs).
- `ISpecialResult` had no effect; results implementing it are now never wrapped (MVC results and Minimal API `IResult`s).
- `Result.Bind` on a success dropped the `With*` values set before it; they are carried over, and values set on the
  bound result win per field.
- ProblemDetails written for a controller without `[ApiController]` (a `Result` failure, or the obsolete middleware) had
  an empty body.
- XML docs of `IResponseEnricher` and `IMetadataProvider` described failures as failing the request and listed order
  ranges for enrichers that no longer exist; `ErrorMessageConfiguration` promised placeholder substitution.
- Calling `AddResponseWrapper` twice registered the filter twice; options set through
  `services.Configure<ResponseWrapperOptions>` were ignored.
- Duck-typed pagination reshaped any type with the paging property names and dropped its other properties;
  `TotalItems` was limited to `int`.
- `BadRequest(object)` and other error results with a body were wrapped as `success: true`.
- Caching: responses were never served from the cache, cache keys did not vary by user, `SizeLimit` was set on the
  application's shared `IMemoryCache`, `304` responses carried a body, and registration built a second service provider.
- Transformation: masking ran by reflection on the root object only and crashed on non-string values; the phone regex
  masked ordinary numbers.
- Extensions: the `Minimal` preset crashed, `serviceName` was ignored, and presets called `AddResponseWrapper`
  repeatedly.
- Data whose declared type is polymorphic (`[JsonPolymorphic]` / `[JsonDerivedType]`) lost its `$type` discriminator in
  the envelope: it was serialized as its runtime type. MVC actions, `Result<T>`, Minimal API typed results and Minimal
  API handlers declared as returning the type (or `Task<T>` / `ValueTask<T>`) now keep the declared type, as the
  unwrapped response does. `?fields=` serializes the declared type too and always keeps `$`-prefixed metadata
  properties such as `$type`.
- A class derived from `ApiResponse<T>` returned by an endpoint was wrapped in a second envelope.
- An `AggregateException` (from `.Result` / `.Wait()`) was always a 500; with a single inner exception (at any nesting
  depth) it now maps like that exception. Several inner exceptions stay a 500.
- Caching: a hit reported the `metadata.version` of the request that filled the cache; it now reports the current
  request's version.
- Exception error envelopes for MVC actions were serialized with the Minimal API `JsonOptions`, so an application with
  `AddJsonOptions(...)` (for example PascalCase) got differently named success and error envelopes.
- `ErrorFormat = ProblemDetails`: an application's `ProblemDetails` result lost its `type`, `instance` and extension
  members; they are now kept next to ResponseWrapper's `code`, `requestId`, `correlationId` and `errors`.
- Minimal APIs: `.WithResponseWrapper()` on both a group and its route re-described an already written error, so
  `ValidationProblem` field errors and problem titles were replaced by the generic message in ProblemDetails mode.
- The obsolete `GlobalExceptionHandlingMiddleware` sent headers the endpoint had set before throwing (`Cache-Control`,
  `ETag`, ...) with the error response; it now clears the response first, as the exception handler does.
- `ValidationException` built from failures (and `ToValidationException()` / `MapFluentValidation()`) threw
  `ArgumentNullException` for a failure without a property name; such failures are grouped under `""`.
- Caching: a cached JSON object that was not an envelope but had a root `metadata` object (an unwrapped endpoint) had
  that object rewritten on hits; only objects with a root boolean `success` are refreshed.
- Caching: a hit of an endpoint the wrapper does not wrap (no `.WithResponseWrapper()`, a controller without
  `[ApiController]`, `[SkipApiResponseWrapper]`, an `ExcludedPaths` entry) whose own JSON had a root `success` and
  `metadata` got `metadata.cache` added to that object and an `X-Correlation-ID` header the miss did not have. Such hits
  are replayed exactly as stored (see the next entry for how envelopes are recognized).
- Caching: a wrapped endpoint returning a type listed in `ExcludedTypes` whose JSON had a root `success` and `metadata`
  got that object rewritten on hits (`metadata.cache` added, `requestId`, `timestamp` and `correlationId` replaced). Only
  entries the core reported as envelopes (`IResponseEnvelopeFeature`) are rewritten now; others are replayed as stored.
- `EnableQueryStatistics`: a `QueryStats` count beyond `int` (for example a `long` above `int.MaxValue`), a NaN or a
  non-numeric value turned the response into a 500; values are now clamped to the field's range and non-numeric ones
  are `0`.
- `Result<ApiResponse<T>>.Success(null)` (MVC and Minimal APIs) failed with a 500 because the wrapper tried to wrap the
  envelope type; a `Result` whose declared value type is an envelope is written as is, so a `null` one is a `204`.
- Transformation: `Partial` and `Email` masking could keep half of a surrogate pair (emoji and other non-BMP
  characters), which was written as `U+FFFD` and revealed part of the masked character; the whole character is masked.
- Caching: with `IncludeUserAgent`, `IncludeClientIp`, `IncludeRequestSize` or `EchoedRequestHeaders`, a hit replayed
  the `metadata.additional` values of the client that filled the cache (its IP address, user agent, echoed headers) to
  every other client. The cache key now varies on those request values (the IP address hashed), so each client only
  gets an entry built from its own values.
- OpenAPI (NSwag): with `DefaultResponseReferenceTypeNullHandling = Null`, response schemas are `oneOf` wrappers; the
  generator's own `ApiResponseOf…` components behind them were kept while the metadata components they referenced were
  removed, so generating the document threw and the document endpoint answered 500. Wrapped schemas are now followed.
- OpenAPI (all three packages): a replaced component (page type, CLR envelope, problem details) that a remaining
  component still referenced was removed when no operation referenced it, leaving a dangling `$ref`; components that
  stay now keep everything they reference.
- XML docs of `ApiResponse<T>`, `ResponseMetadata`, `IHasMessage`, `IHasStatusCode`, `IHasMetadata`, `QueryMetadata`,
  `IResponseEnricher`, `IMetadataProvider`, `IResponseTransformer`, `Error`, `ErrorMessageConfiguration`,
  `BusinessException`, `NotFoundException` and `ValidationException` described 10.x behaviour (values removed from
  `data`, enrichers on error envelopes, `null` transformer results, empty `errors` lists, GUID request ids, codes and
  messages the registry does not produce).
- `WrapOnlyApiControllers = false` also wrapped Razor pages: a page handler's `NotFound()` or `ObjectResult` became a
  JSON envelope and a page exception an error envelope. Razor pages are never wrapped; their exceptions get RFC 9457
  ProblemDetails, and `ResponseWrapperEndpoints.IsWrapped` returns `false` for them.
- An `[ApiController]` action returning Minimal API results (`TypedResults.Ok(...)`, `Results<Ok<T>, NotFound>`,
  `Task<IResult>`) was never wrapped: `TypedResults.NotFound()` gave an empty 404 and `TypedResults.Ok(value)` the bare
  value. They now follow the Minimal API rules (success envelope with status and `Location`, error response for
  status ≥ 400, text/files/redirects unchanged). `AddResponseWrapper` decorates MVC's public `IActionResultTypeMapper`
  to see these results.
- Startup validation: a `null` `EchoedRequestHeaders` entry failed every wrapped request (`ArgumentNullException`) and
  an empty or whitespace one was silently ignored; a `null` `ExcludedPaths`, `EchoedRequestHeaders` or `ExcludedTypes`
  array threw `NullReferenceException` from the validator; a blank `ExcludedPaths` entry got the misleading
  "must start with '/'" message. `ValidateOnStart` now rejects all of them with a message naming the option.
- `metadata.query.executedQueries` was written as `null` when no `string[]` was supplied, while the envelope omits every
  other `null`; it is omitted too.
- `ErrorFormat = ProblemDetails`: a `Result` failure or an error result of an `[ApiController]` action was sent as
  `application/problem+json; charset=utf-8` (or `application/problem+xml` with an XML formatter and
  `Accept: application/xml`) while exceptions were sent as `application/problem+json`; a client whose `Accept` header had no JSON media type got a
  problem without `type` and `traceId` and without `CustomizeProblemDetails` applied. Every error source now sends the
  same `application/problem+json` response whatever the `Accept` header.
- Transformation: `?fields=` on an MVC action with an XML output formatter registered and `Accept: application/xml`
  failed with a 500 (the selection, a `JsonNode`, cannot be written as XML); it is written as JSON, or `406` with
  `ReturnHttpNotAcceptable`.
- Caching: an envelope written as XML (an XML output formatter picked through `Accept`) or compressed by
  `UseResponseCompression()` placed inside the cache was stored although a hit cannot refresh it: hits replayed the
  `requestId`, `timestamp` and `correlationId` of the request that filled the cache, so a client got another client's
  correlation id in the body next to its own in the header. Such envelopes are no longer stored.
- OpenAPI: the Swashbuckle schema filter crashed because its options were not registered; registration overloads were
  ambiguous (CS0121) in Swashbuckle, NSwag and Scalar; NSwag wrapped non-API endpoints and added fake 400/401 responses;
  Scalar ignored the route pattern and overwrote the document title.
- An MVC action returning a `Stream` (directly or through `Ok(stream)`) failed with a 500: the stream was put in an
  envelope and could not be serialized. It is written as the raw body again, as MVC writes it without ResponseWrapper.
- OpenAPI (all three packages): documents now agree with the runtime in these cases:
  - a declared file or other action result type (`[ProducesResponseType(typeof(FileContentResult), 200)]`) or a `Stream`
    was documented as `ApiResponseOf{T}`; the runtime writes it unchanged, so the generator's schema is kept;
  - envelope responses listed `text/plain` (a `string` result, MVC's string formatter); an envelope is always JSON;
  - `ApiErrorResponse.data` was documented as always null; the runtime keeps the body of an error result such as
    `Conflict(order)` there, so `data` is now any value;
  - ProblemDetails mode: a 400/422 was documented as `HttpValidationProblemDetails` only, but errors other than
    validation failures write `errors` as an array; it is now `oneOf` `HttpValidationProblemDetails` / `ProblemDetails`.
    An error response declared with its own body type keeps the generator's schema, because the runtime writes that
    body unchanged in this format.
  - a type derived from `ApiResponse<T>` with members of its own (`class TaggedEnvelope : ApiResponse<UserDto> { Tag }`)
    was documented as `ApiResponseOf{T}` without those members; it is now its own component, `allOf` of
    `ApiResponseOf{T}` and the added members;
  - an MVC action or minimal endpoint returning plain `IResult` documented its `200` without a body; the runtime wraps
    the value, so it is now `ApiResponseOfObject` (`data` is any value). `Ok<T>`, `Created<T>`, `Results<...>` and
    `NoContent` returned by `[ApiController]` actions are covered by the runtime-agreement tests;
  - `Result.Success()` (non-generic) whose success is not wrapped (`WrapSuccessResponses = false`,
    `.SkipResponseWrapper()`, an excluded path) was documented as `200`; the runtime answers `204` without a body, and
    the document now says `204`.
- OpenAPI: NSwag named the envelope of a `byte[]` `ApiResponseOfByteOf`; it is `ApiResponseOfListOfByte`, as in the other
  two packages.
- `BadHttpRequestException` (a body over Kestrel's `MaxRequestBodySize`, a malformed request, a minimal API binding
  failure with `ThrowOnBadRequest`) was answered `500 INTERNAL_ERROR` and logged as an unhandled error; it is now a client
  error with the status it carries (413, 400...) and that status's default code and configured message.
- OpenAPI, Scalar: the Microsoft.AspNetCore.OpenApi XML-comment source generator compiled unused types into both
  assemblies (about 300 KB each); it no longer runs for the library projects. Applications still get it.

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

- Transformation: `[Mask]` is part of the System.Text.Json contract, so an MVC output formatter that does not write with
  the masked JSON options (XML from `AddXmlSerializerFormatters()` / `AddXmlDataContractSerializerFormatters()`,
  Newtonsoft.Json, a JSON formatter with its own options) wrote the unmasked values, and any client could pick it with
  `Accept: application/xml`. Those formatters now decline types with `[Mask]` members: such responses are written as
  masked JSON, or `406` when `ReturnHttpNotAcceptable` is set.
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
