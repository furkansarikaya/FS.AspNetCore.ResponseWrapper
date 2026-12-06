# FS.AspNetCore.ResponseWrapper

[![NuGet Version](https://img.shields.io/nuget/v/FS.AspNetCore.ResponseWrapper.svg)](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper)
[![NuGet Downloads](https://img.shields.io/nuget/dt/FS.AspNetCore.ResponseWrapper.svg)](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper)
[![GitHub License](https://img.shields.io/github/license/furkansarikaya/FS.AspNetCore.ResponseWrapper)](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/LICENSE)

Wraps ASP.NET Core responses — MVC controllers and Minimal APIs — in one JSON envelope:

```
{ success, data, message, statusCode, errors, validationErrors, metadata }
```

Your actions keep returning plain objects. The wrapper adds the envelope, request metadata (request id, correlation id,
timing, pagination) and turns exceptions, `Result<T>` failures and 4xx/5xx results into error envelopes — or into
RFC 9457 ProblemDetails if you prefer.

Targets **.NET 11** (`net11.0`). The core package has no NuGet dependencies.

- [The envelope](#the-envelope)
- [Install](#install)
- [Quick start](#quick-start)
- [Message, statusCode and metadata](#message-statuscode-and-metadata)
- [Result pattern or exceptions](#result-pattern-or-exceptions)
- [Exception mapping](#exception-mapping)
- [Pagination](#pagination)
- [Privacy defaults](#privacy-defaults)
- [Telemetry](#telemetry)
- [Packages](#packages)
- [Documentation](#documentation)

## The envelope

The responses below were captured from a running application.

**Success** — `data` is your object, serialized with your application's `JsonOptions` (camelCase by default). The
wrapper never strips or re-shapes it.

```json
{
  "success": true,
  "data": { "id": 1, "name": "Ada Lovelace", "email": "ada@example.com" },
  "metadata": {
    "requestId": "0HNQJMBO1BC0H:00000001",
    "timestamp": "2026-12-06T16:06:50.76836Z",
    "executionTimeMs": 10,
    "version": "1.0",
    "correlationId": "044b0e73626c5938ae959d0278b731e7",
    "path": "/api/users/1",
    "method": "GET"
  }
}
```

**Error** — `message` is client-safe, `statusCode` is a machine-readable code, `errors` lists the details.

```json
{
  "success": false,
  "data": null,
  "message": "Resource not found",
  "errors": ["User (9) was not found."],
  "metadata": {
    "requestId": "0HNQJMBO1BC0I:00000001",
    "timestamp": "2026-12-06T16:06:50.82965Z",
    "executionTimeMs": 5,
    "version": "1.0",
    "correlationId": "bb3266037b238790ddab7c2d2d0799e1",
    "path": "/api/users/9",
    "method": "GET"
  },
  "statusCode": "NOT_FOUND"
}
```

**Validation error** — field errors are in `validationErrors`; `errors` holds the same messages as a flat list.

```json
{
  "success": false,
  "data": null,
  "message": "Validation errors occurred",
  "errors": ["The Name field is required.", "The Email field is not a valid e-mail address."],
  "validationErrors": {
    "Name": ["The Name field is required."],
    "Email": ["The Email field is not a valid e-mail address."]
  },
  "metadata": { "requestId": "0HNQJMBO1BC0L:00000001", "...": "..." },
  "statusCode": "VALIDATION_ERROR"
}
```

**Paged** — the page's items stay in `data.items`, the paging values move to `metadata.pagination`.

```json
{
  "success": true,
  "data": { "items": [{ "id": 1, "name": "Keyboard" }, { "id": 2, "name": "Mouse" }] },
  "metadata": {
    "requestId": "0HNQJMBO1BC0J:00000001",
    "...": "...",
    "pagination": {
      "page": 2, "pageSize": 2, "totalPages": 3, "totalItems": 6,
      "hasNextPage": true, "hasPreviousPage": true
    }
  }
}
```

**ProblemDetails mode** — with `options.ErrorFormat = ErrorResponseFormat.ProblemDetails`, errors are written as RFC 9457
(`application/problem+json`) with the extensions `code`, `requestId`, `correlationId` and `errors`. Success responses
keep the envelope.

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.5",
  "title": "Resource not found",
  "status": 404,
  "code": "NOT_FOUND",
  "requestId": "0HNQJMC1KTOIH:00000001",
  "correlationId": "8f0ede47d58a7e6a2d0a3bdaf86e349b",
  "errors": ["User (9) was not found."],
  "traceId": "00-8f0ede47d58a7e6a2d0a3bdaf86e349b-b2dd6367dd526205-02"
}
```

## Install

```bash
dotnet add package FS.AspNetCore.ResponseWrapper
```

## Quick start

```csharp
using FS.AspNetCore.ResponseWrapper;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddResponseWrapper();

var app = builder.Build();

app.UseExceptionHandler();   // exceptions → error envelopes

app.MapControllers();        // [ApiController] controllers are wrapped

// Minimal APIs opt in per endpoint or per group
var orders = app.MapGroup("/orders").WithResponseWrapper();
orders.MapGet("/{id:int}", (int id) => new Order(id, 99.90m));

app.Run();

record Order(int Id, decimal Total);
```

```csharp
[ApiController]
[Route("api/users")]
public class UsersController(IUserService users) : ControllerBase
{
    [HttpGet("{id:int}")]
    public async Task<UserDto> Get(int id) =>
        await users.FindAsync(id) ?? throw new NotFoundException("User", id);
}
```

- `AddResponseWrapper()` registers the MVC filter, the Minimal API filter, the exception handler and
  `AddProblemDetails()`. It is safe to call more than once.
- `app.UseExceptionHandler()` activates the exception handler. Put it first in the pipeline.
- MVC: controllers with `[ApiController]` (class or assembly level) are wrapped. Set `WrapOnlyApiControllers = false`
  to wrap every controller.
- Minimal APIs: `.WithResponseWrapper()` on a route or group; `.SkipResponseWrapper()` opts one endpoint out. Typed
  results keep their status and headers (`Created` keeps `Location`), `null` becomes `204`, files and redirects pass
  through.

See [Getting started](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/getting-started.md) and [Minimal APIs](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/minimal-apis.md).

## Message, statusCode and metadata

Three sources can set the envelope's `message`, `statusCode` and `metadata.additional`. The first one that sets a field
wins:

| Precedence | Source | Use it when |
|---|---|---|
| 1 | `Result<T>.WithMessage()` / `.WithStatusCode()` / `.WithMetadata()` | You return a `Result<T>` |
| 2 | `IResponseContext` (scoped, per request) | Any layer — service, handler, filter — knows the outcome |
| 3 | `IHasMessage` / `IHasStatusCode` / `IHasMetadata` on the returned object | The DTO itself carries the outcome |
| 4 | Defaults (`message` and `statusCode` omitted) | — |

```csharp
// 1. Result<T>
return Result<UserDto>.Success(user)
    .WithMessage("User loaded")
    .WithStatusCode("USER_LOADED")
    .WithMetadata("source", "cache");

// 2. IResponseContext — inject it, or HttpContext.GetResponseContext()
responseContext.Message = "User created";
responseContext.StatusCode = "USER_CREATED";
responseContext.Metadata["tenant"] = "acme";

// 3. IHas* on the root object — values are copied to the envelope and stay in data.
//    Add [JsonIgnore] if they should appear only in the envelope.
public sealed class OrderResult : IHasMessage, IHasStatusCode
{
    public int OrderId { get; init; }
    [JsonIgnore] public string? Message { get; init; }
    [JsonIgnore] public string? StatusCode { get; init; }
}
```

```json
{
  "success": true,
  "data": { "orderId": 7 },
  "message": "Order placed",
  "metadata": { "...": "..." },
  "statusCode": "ORDER_PLACED"
}
```

Details: [The envelope](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/envelope.md).

## Result pattern or exceptions

Both produce the same envelopes and use the same status mapping. Pick per call site.

```csharp
using FS.AspNetCore.ResponseWrapper.Errors;

[HttpGet("{id:int}")]
public Result<UserDto> Get(int id) =>
    users.Find(id) is { } user
        ? user                                                       // implicit success
        : Error.NotFound($"User {id} does not exist", "USER_NOT_FOUND"); // implicit failure
```

`Result<T>` works without any filter in Minimal APIs (it implements `IResult`) and documents `200 → T` for OpenAPI.

Measured with BenchmarkDotNet over `TestServer` (.NET 11): a `Result` failure costs about half of a thrown exception
(MVC: 13.4 µs vs 28.6 µs per request). Use `Result<T>` for expected outcomes (not found, validation, conflicts) on hot
paths; exceptions remain fine for exceptional cases. See [Result pattern](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/result-pattern.md).

## Exception mapping

One registry maps exceptions to HTTP status and code. It serves the exception handler and `Result` failures alike.

| Exception | Status | `statusCode` |
|---|---|---|
| `ValidationException` | 400 | `VALIDATION_ERROR` (+ `validationErrors`) |
| `BadRequestException` | 400 | `BAD_REQUEST` (message shown) |
| `BusinessException` | 400 | `BUSINESS_RULE_VIOLATION` |
| `UnauthorizedException`, `UnauthorizedAccessException` | 401 | `UNAUTHORIZED` |
| `ForbiddenAccessException` | 403 | `FORBIDDEN` |
| `NotFoundException` | 404 | `NOT_FOUND` |
| `TimeoutException` (ResponseWrapper) | 408 | `TIMEOUT` |
| `ConflictException` | 409 | `CONFLICT` |
| `TooManyRequestsException` | 429 | `TOO_MANY_REQUESTS` |
| `ServiceUnavailableException` | 503 | `SERVICE_UNAVAILABLE` |
| `CustomHttpStatusException` | its own | its own |
| anything else | 500 | `INTERNAL_ERROR` or a specific code |

Register your own (most-derived type wins, built-ins can be overridden):

```csharp
builder.Services.AddResponseWrapper(options =>
{
    options.MapException<PaymentDeclinedException>(402, "PAYMENT_DECLINED",
        message: ex => $"Payment declined: {ex.Reason}");
    options.MapException<KeyNotFoundException>(404);
});
```

500 responses never contain exception text. See [Error handling](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/error-handling.md).

## Pagination

Return a page and the wrapper moves its paging values to `metadata.pagination`. A page is recognised when the root
object is

1. an `IPagedResult<T>` (for example the built-in `PagedResult<T>`),
2. a type registered with `options.MapPagination<TSource, TItem>(...)` — for paging types you do not own, or
3. a type with exactly `Items`, `Page`, `PageSize`, `TotalPages`, `TotalItems`, `HasNextPage`, `HasPreviousPage`
   and no other public property (`EnableDuckTypedPagination`, on by default).

See [Pagination](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/pagination.md).

## Privacy defaults

`metadata` contains no personal data unless you ask for it:

| Option | Adds | Default |
|---|---|---|
| `IncludeClientIp` | `metadata.additional.clientIp` | `false` |
| `IncludeUserAgent` | `metadata.additional.userAgent` | `false` |
| `IncludeUserName` | `metadata.additional.user` | `false` |
| `IncludeRequestSize` | `metadata.additional.requestSizeBytes` | `false` |
| `EchoedRequestHeaders` | the listed request headers | none |

The incoming correlation id (`X-Correlation-ID`) is used only if it is at most 128 characters of
`[A-Za-z0-9-_.:/+=]`; otherwise the W3C trace id is used. It is echoed as a response header.

## Telemetry

No extra package. When OpenTelemetry (or any `ActivityListener`) records the ASP.NET Core server span, the wrapper adds:

| Where | Tag | Value |
|---|---|---|
| Server span | `responsewrapper.success` | `true` / `false` |
| Server span (errors) | `error.type` | exception type, `ErrorType` name or status code |
| Server span (errors) | `responsewrapper.error.code` | the envelope `statusCode` |
| `http.server.request.duration` (errors) | `error.type` | bounded: registered exception type, `ErrorType` name, status code or `_OTHER` |

Turn it off with `EnableTelemetryTags = false`. See [Telemetry](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/telemetry.md).

## Packages

| Package | What it adds |
|---|---|
| [`FS.AspNetCore.ResponseWrapper`](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper) | The envelope, error handling, `Result<T>`, pagination, telemetry tags. No dependencies. |
| [`FS.AspNetCore.ResponseWrapper.FluentValidation`](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.FluentValidation) | `options.MapFluentValidation()`, `ToValidationException()`, `ThrowIfInvalid()` |
| [`FS.AspNetCore.ResponseWrapper.Transformation`](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.Transformation) | `[Mask]` data masking and `?fields=` field selection |
| [`FS.AspNetCore.ResponseWrapper.Caching`](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.Caching) | Output caching of envelopes with fresh request metadata, ETag/304 |
| [`FS.AspNetCore.ResponseWrapper.Extensions`](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.Extensions) | Presets: core + Transformation + Caching in one call |
| [`FS.AspNetCore.ResponseWrapper.OpenApi`](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.OpenApi) | Documents the envelope in `Microsoft.AspNetCore.OpenApi` documents (`AddResponseWrapperOpenApi()`) |
| [`FS.AspNetCore.ResponseWrapper.OpenApi.Scalar`](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.OpenApi.Scalar) | Scalar 3 UI on top of the OpenApi package (`MapResponseWrapperScalar()`) |
| [`FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle`](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle) | Documents the envelope in Swashbuckle 11 (`AddResponseWrapperSwashbuckle()`) |
| [`FS.AspNetCore.ResponseWrapper.OpenApi.NSwag`](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.OpenApi.NSwag) | Documents the envelope in NSwag 14 (`AddResponseWrapperNSwag()`) |


### Performance

Wrapper overhead per request (wrapped minus raw), BenchmarkDotNet over `TestServer`, .NET 11:

| Response | 10.x | 11.0 |
|---|---|---|
| Single object | 6.3 µs / 3.2 KB | 2.8 µs / 1.4 KB |
| 100-item list | 11.9 µs / 5.1 KB | 1.3 µs / 1.1 KB |
| Nested object graph | 10.1 µs / 6.0 KB | 1.6 µs / 1.1 KB |

Minimal API wrapping adds about 2.6 µs. Per-type work is cached; nothing is reflected per request.

## Documentation

| Topic | |
|---|---|
| [Getting started](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/getting-started.md) | Install, MVC and Minimal API setup, pipeline order |
| [The envelope](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/envelope.md) | Fields, metadata, precedence, `IResponseContext`, `IHas*`, enrichers |
| [Configuration](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/configuration.md) | Every option with its default |
| [Error handling](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/error-handling.md) | Exception registry, error envelopes, ProblemDetails mode, FluentValidation |
| [Result pattern](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/result-pattern.md) | `Result<T>`, `Error`, `ErrorType` |
| [Minimal APIs](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/minimal-apis.md) | `WithResponseWrapper`, typed results |
| [Pagination](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/pagination.md) | `IPagedResult<T>`, `MapPagination`, duck typing |
| [Transformation](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/transformation.md) | `[Mask]`, `?fields=` |
| [Caching](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/caching.md) | Output caching of envelopes |
| [Extensions](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/extensions.md) | Presets |
| [Telemetry](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/telemetry.md) | Span and metric tags |
| [OpenAPI](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/openapi.md) | OpenAPI, Scalar, Swashbuckle, NSwag |
| [Examples](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/examples.md) | End-to-end samples |
| [Troubleshooting](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/troubleshooting.md) | Common problems |
| [Upgrading to 11.0](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/migration/upgrading-to-11.md) | From 10.x |
| [Changelog](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/CHANGELOG.md) | |

## License

MIT — see [LICENSE](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/LICENSE). Contributions: [CONTRIBUTING.md](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/CONTRIBUTING.md). Security reports: [SECURITY.md](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/SECURITY.md).
