# Troubleshooting

## Responses are not wrapped

| Check | Fix |
|---|---|
| `AddResponseWrapper()` is called | Register it in `Program.cs`. Without it, a `.WithResponseWrapper()` endpoint throws `InvalidOperationException` on its first request. |
| MVC controller has `[ApiController]` | Add it (class or assembly level), or set `WrapOnlyApiControllers = false`. |
| Minimal API endpoint or group has `.WithResponseWrapper()` | Minimal APIs are opt-in. |
| The path is not under an `ExcludedPaths` entry | Entries match whole segments: `/api` excludes everything below `/api`. A trailing `/` is ignored (`/api/` is `/api`). |
| The action has no `[SkipApiResponseWrapper]` and the endpoint no `.SkipResponseWrapper()` | Remove it. |
| The result is an object result | `FileResult`, `ContentResult`, redirects and custom `ActionResult` types are not wrapped. Return the object or `Ok(object)`. Minimal API results returned by an action (`TypedResults.Ok(value)`) are wrapped when they carry a value; `TypedResults.Text`, files and redirects are not. |
| The result does not implement `ISpecialResult` | Results implementing it are never wrapped. |
| The result or data type is not in `ExcludedTypes` | Derived types match too. |
| `WrapSuccessResponses` is `true` | |

## Exceptions are not turned into error envelopes

- `app.UseExceptionHandler()` must be in the pipeline, as the first middleware. It replaces the obsolete
  `GlobalExceptionHandlingMiddleware`.
- Exceptions thrown by middleware registered before `UseExceptionHandler()` are not covered. Middleware registered
  after it that catches exceptions itself (for example an explicit `UseDeveloperExceptionPage()`) answers first.
- On an endpoint that is not wrapped (Minimal API without `.WithResponseWrapper()`, controller without
  `[ApiController]`), errors are written as ProblemDetails on purpose. See
  [Error handling](error-handling.md#endpoints-that-are-not-wrapped).
- `WrapErrorResponses = false`, an excluded path, a skipped endpoint, or a response that already started make the handler
  decline; the framework's ProblemDetails answers then.

## 401, 404 or 405 responses have an empty body

These responses come from authentication or routing, before any endpoint runs, so there is nothing to wrap. Add
`app.UseStatusCodePages()` to give them a ProblemDetails body. See
[Error handling](error-handling.md#responses-the-wrapper-never-sees).

## The exception message is not in the response

By design:

- 5xx responses never contain exception text. Use a domain exception, `MapException<T>(..., exposeMessage: true)`, or a
  `Result` failure when the client must see the text.
- For domain exceptions (`NotFoundException`, `ConflictException`, ...) `message` is the configured message for the
  status and the exception text is in `errors`.

## Wrong status code for an exception

- Register it: `options.MapException<MyException>(404)`. The most derived registered type wins.
- An `ApplicationExceptionBase.Code` or `Exception.Data["ErrorCode"]` on the instance overrides the registered code (not
  the status).
- `Exception.Data["ExposeMessage"] = true` turns a 5xx into 400.

## `message` / `statusCode` from `IHasMessage` appears twice

In 11.0, `IHas*` values are copied to the envelope **and** stay in `data`. Mark the properties `[JsonIgnore]` to show them
only in the envelope. See [The envelope](envelope.md#ihasmessage-ihasstatuscode-ihasmetadata).

## `IResponseContext` values are missing

- Set them before the action returns. Writes after the envelope is composed are ignored and logged as a warning
  (`IsCompleted` is `true` then).
- They apply to success envelopes only; error envelopes take message and code from the error.
- `Result<T>.With*()` values take precedence.

## Pagination is not detected

See [Pagination → Troubleshooting](pagination.md#troubleshooting). The usual cause is an extra public property on the page
type; implement `IPagedResult<T>` or use `MapPagination`.

## `data` has different casing or is missing properties

`data` is serialized with the application's JSON options. Check `AddControllers().AddJsonOptions(...)` (MVC) and
`ConfigureHttpJsonOptions(...)` (Minimal APIs). The wrapper does not remove properties; `[JsonIgnore]` and
`DefaultIgnoreCondition` do.

## Startup fails with `OptionsValidationException`

| Message | Fix |
|---|---|
| `ExcludedPaths entry '...' must start with '/'` | Write `/health`, not `health`. |
| `ExcludedPaths must not contain null, empty or whitespace entries` / `ExcludedPaths must not be null` | Remove the blank entry; use `[]` for none. |
| `EchoedRequestHeaders must not contain null, empty or whitespace entries` / `EchoedRequestHeaders must not be null` | Remove the blank header name; use `[]` for none. |
| `ExcludedTypes must not be null` | Use `[]` for none. |
| `CorrelationIdHeaderName is required when EnableCorrelationId is true` | Set a header name or disable correlation ids. |
| `ExcludedTypes must not contain null` | Remove the `null` entry. |
| `MaxSelectedFields must be positive` / `MaxFieldDepth must be positive` / `FieldSelectionParameterName is required` | Fix the `TransformationOptions` value. |

## A `[Mask]` property is written in clear text

The response was serialized with `JsonSerializerOptions` other than the application's MVC / Minimal API options (for
example `TypedResults.Json(value, options)` on an endpoint that is not wrapped). See
[Transformation](transformation.md#masking).

## `[Mask]` throws `InvalidOperationException`

`[Mask]` is only allowed on `string` properties. The exception names the property. See
[Transformation](transformation.md#only-strings).

## `?fields=` returns 400

The list is malformed (empty segment such as `a..b`, whitespace), has more than `MaxSelectedFields` paths, or a path is
deeper than `MaxFieldDepth`. Unknown field names do not cause errors; they are ignored.

## Caching does not cache

| Check | |
|---|---|
| `UseResponseWrapperCaching()` instead of `UseOutputCache()` | Under a bare `UseOutputCache()` the policy logs an error and disables caching. |
| The endpoint has `[OutputCache(PolicyName = ...)]` or `.CacheOutput(...)` | Nothing is cached by default. |
| The request is anonymous | Authenticated requests and requests with an `Authorization` header are not cached unless the policy has `VaryByUser`. |
| `GET`/`HEAD`, status `200`, no `Set-Cookie`, no `no-store`/`private` | Other responses are never cached. |
| Middleware order | `UseAuthentication` and `UseAuthorization` before `UseResponseWrapperCaching`. |

## Cached responses show an old `requestId`

- The endpoint uses an Output Caching policy of its own (`.CacheOutput()`, `[OutputCache(Duration = 60)]`) instead of
  `ResponseWrapperCaching.PolicyName` or `ResponseWrapperCachePolicy`: those entries are replayed byte for byte. (Under a
  bare `UseOutputCache()` the ResponseWrapper policy does not cache at all.)
- The application uses a custom `PropertyNamingPolicy`: the cache recognizes the metadata fields under the built-in
  policies only.
- The stored response was compressed by a middleware placed after `UseResponseWrapperCaching()`: put response
  compression before it.

## Telemetry tags do not appear

- `EnableTelemetryTags` must be `true` (default).
- Tracing needs `AddAspNetCoreInstrumentation()` in `WithTracing`; the metric tag needs it in `WithMetrics`.
- Span tags are only set on recorded activities; check the sampler.

## Swagger / OpenAPI shows unwrapped schemas

See [OpenAPI](openapi.md).

## Upgrading from 10.x

See [Upgrading to 11.0](migration/upgrading-to-11.md).
