# FS.AspNetCore.ResponseWrapper

[![NuGet](https://img.shields.io/nuget/v/FS.AspNetCore.ResponseWrapper.svg)](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper)
[![Downloads](https://img.shields.io/nuget/dt/FS.AspNetCore.ResponseWrapper.svg)](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper)
[![Build](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/actions/workflows/build.yml/badge.svg)](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/actions/workflows/build.yml)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/LICENSE)
[![.NET 11](https://img.shields.io/badge/.NET-11-512BD4.svg)](https://dotnet.microsoft.com/)

One JSON envelope for every ASP.NET Core response: success, error, validation and paged, from MVC controllers and
Minimal APIs. Your actions keep returning plain objects; exceptions stop leaking.

```bash
dotnet add package FS.AspNetCore.ResponseWrapper
```

## Before and after

A stock ASP.NET Core API answers three requests to the same controller in three shapes:

```text
GET  /api/users/1   200  {"id":1,"name":"Ada Lovelace","email":"ada@example.com"}
GET  /api/users/9   500  empty body in Production, the full stack trace in Development
POST /api/users     400  {"type":"https://tools.ietf.org/html/rfc9110#section-15.5.1","title":"One or more validation errors occurred.","status":400,"errors":{...},"traceId":"00-a7c4..."}
```

Add two lines and every response has the same shape. Same controller, same requests:

```json
{
  "success": true,
  "data": { "id": 1, "name": "Ada Lovelace", "email": "ada@example.com" },
  "metadata": {
    "requestId": "0HNQJMULOVKF8:00000001",
    "timestamp": "2026-12-06T16:40:43.281612Z",
    "executionTimeMs": 6,
    "version": "1.0",
    "correlationId": "11c0f48e6778a95272681e518fca99b5",
    "path": "/api/users/1",
    "method": "GET"
  }
}
```

```json
{
  "success": false,
  "data": null,
  "message": "Resource not found",
  "errors": ["User (9) was not found."],
  "metadata": { "requestId": "0HNQJMULOVKF9:00000001", "correlationId": "fb27e35760ba711bb184331817f6a958", "...": "..." },
  "statusCode": "NOT_FOUND"
}
```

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
  "metadata": { "requestId": "0HNQJMULOVKFA:00000001", "...": "..." },
  "statusCode": "VALIDATION_ERROR"
}
```

The 404 is a real 404, the client gets a machine-readable `statusCode`, and the stack trace stays in your logs.
Unless the client sends its own `X-Correlation-ID`, `correlationId` is the request's W3C trace id, so any response can
be found in your traces.

## Why FS.AspNetCore.ResponseWrapper

- **Your DTOs are never touched.** `data` is your object, serialized by your own `JsonOptions`. No re-shaping, no
  property stripping, no reflection per request.
- **One table for every error.** Thrown exceptions, `Result<T>` failures, `NotFound()`, model validation and
  FluentValidation all go through one exception registry and come out as the same envelope with the same codes.
- **No leaked exception text.** A 500 says `An unexpected error occurred`. The connection string in the exception
  message stays in your logs.
- **Private by default.** Metadata carries no client IP, user agent or user name unless you turn them on. Incoming
  correlation ids are validated before they are echoed.
- **Standards, not a framework.** Built on `IExceptionHandler`, RFC 9457 ProblemDetails (one option away), Output
  Caching and the ASP.NET Core OpenTelemetry instrumentation you already have.
- **MVC and Minimal APIs.** Controllers are wrapped by a filter, endpoints opt in with `.WithResponseWrapper()`.
  Status codes, `Location` headers and content negotiation survive.
- **Zero package dependencies, measured overhead.** The core package needs only the ASP.NET Core shared framework.
  Wrapping a response costs about 2.8 µs. Numbers and method are [below](#performance).

## Quick start

A complete application (`dotnet new web`, then add the package):

```csharp
using System.ComponentModel.DataAnnotations;
using FS.AspNetCore.ResponseWrapper;
using FS.AspNetCore.ResponseWrapper.Exceptions;
using Microsoft.AspNetCore.Mvc;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddControllers();
builder.Services.AddResponseWrapper();

var app = builder.Build();
app.UseExceptionHandler();   // exceptions become error envelopes
app.MapControllers();        // [ApiController] controllers are wrapped
app.MapGet("/ping", () => new { pong = true }).WithResponseWrapper();
app.Run();

public record UserDto(int Id, string Name, string Email);
public record CreateUser([Required] string Name, [EmailAddress] string Email);

[ApiController]
[Route("api/users")]
public class UsersController : ControllerBase
{
    private static readonly Dictionary<int, UserDto> Users = new() { [1] = new(1, "Ada Lovelace", "ada@example.com") };

    [HttpGet("{id:int}")]
    public UserDto Get(int id) => Users.GetValueOrDefault(id) ?? throw new NotFoundException("User", id);

    [HttpPost]
    public UserDto Create(CreateUser user) => new(2, user.Name, user.Email);
}
```

That is the app behind the responses above. `AddResponseWrapper()` registers the MVC filter, the Minimal API filter,
the exception handler and `AddProblemDetails()`, and is safe to call more than once. Next:
[Getting started](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/getting-started.md).

## Feature tour

### `Result<T>` instead of exceptions

```csharp
using FS.AspNetCore.ResponseWrapper.Errors;   // Result<T>, Error

[HttpGet("{id:int}/profile")]
public Result<UserDto> Profile(int id) =>
    Users.GetValueOrDefault(id) is { } user
        ? Result<UserDto>.Success(user).WithMessage("Profile loaded").WithMetadata("source", "cache")
        : Error.NotFound($"User {id} does not exist", "USER_NOT_FOUND");
```

```json
{
  "success": true,
  "data": { "id": 1, "name": "Ada Lovelace", "email": "ada@example.com" },
  "message": "Profile loaded",
  "metadata": { "...": "...", "additional": { "source": "cache" } }
}
```

`GET /api/users/7/profile` returns `404` with `"message": "User 7 does not exist"` and
`"statusCode": "USER_NOT_FOUND"`. A `Result` failure costs about half of a thrown exception, and `Result<T>` also works
in Minimal APIs without any filter (it implements `IResult`). See
[Result pattern](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/result-pattern.md).

### Your exceptions, your status codes

```csharp
builder.Services.AddResponseWrapper(options =>
{
    options.MapException<PaymentDeclinedException>(402, "PAYMENT_DECLINED",
        message: ex => $"Payment declined: {ex.Reason}");
});
```

```json
{
  "success": false,
  "data": null,
  "message": "Payment declined: card expired",
  "errors": ["Payment declined: card expired"],
  "metadata": { "...": "..." },
  "statusCode": "PAYMENT_DECLINED"
}
```

The most-derived registered type wins, and the built-ins (`NotFoundException` → 404, `ConflictException` → 409,
`ValidationException` → 400, and [the rest](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/error-handling.md#built-in-exceptions))
are registrations you can override. Anything unmapped is a 500 that keeps its message to itself:

```csharp
throw new InvalidOperationException("Login failed for 'sa' on Server=db01;Password=hunter2");
```

```json
{
  "success": false,
  "data": null,
  "message": "An unexpected error occurred",
  "errors": ["An unexpected error occurred"],
  "metadata": { "...": "..." },
  "statusCode": "INVALID_OPERATION"
}
```

### RFC 9457 ProblemDetails, one option away

```csharp
using FS.AspNetCore.ResponseWrapper.Models;   // ErrorResponseFormat

builder.Services.AddResponseWrapper(o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails);
```

Errors become `application/problem+json`; success responses keep the envelope.

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.5",
  "title": "Resource not found",
  "status": 404,
  "code": "NOT_FOUND",
  "requestId": "0HNQJMUSS4IR0:00000001",
  "correlationId": "589ab8fed721abc2e2a6538948e5a18e",
  "errors": ["User (9) was not found."],
  "traceId": "00-589ab8fed721abc2e2a6538948e5a18e-971c9bc1114e7576-02"
}
```

### Minimal APIs

```csharp
using Microsoft.AspNetCore.Http.HttpResults;   // Results<...>, Ok<T>, NotFound

var orders = app.MapGroup("/orders").WithResponseWrapper();

orders.MapGet("/{id:int}", Results<Ok<Order>, NotFound> (int id) =>
    id == 1 ? TypedResults.Ok(new Order(1, 99.90m)) : TypedResults.NotFound());

orders.MapPost("/", (Order order) => TypedResults.Created($"/orders/{order.Id}", order));
```

```text
POST /orders  →  201 Created
Location: /orders/7
{"success":true,"data":{"id":7,"total":12.50},"metadata":{...}}
```

Typed results keep their status and headers, `Results<…>` unions are unwrapped, `NotFound()` becomes a `NOT_FOUND`
envelope, and files, streams and redirects pass through untouched. `.SkipResponseWrapper()` opts one endpoint out. See
[Minimal APIs](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/minimal-apis.md).

### Pagination

Return a page; the items stay in `data.items` and the paging values move to `metadata.pagination`.

```csharp
using FS.AspNetCore.ResponseWrapper.Models.Paging;   // PagedResult<T>, IPagedResult<T>

[HttpGet]
public PagedResult<Product> List(int page = 1) => catalog.GetPage(page, pageSize: 2);
```

```json
{
  "success": true,
  "data": { "items": [{ "id": 3, "name": "Monitor" }, { "id": 4, "name": "Headset" }] },
  "metadata": {
    "...": "...",
    "pagination": {
      "page": 2, "pageSize": 2, "totalPages": 3, "totalItems": 6,
      "hasNextPage": true, "hasPreviousPage": true
    }
  }
}
```

`IPagedResult<T>`, a `MapPagination<TSource, TItem>` mapping for paging types you do not own, or the exact duck-typed
shape are recognised. See [Pagination](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/pagination.md).

### Set the message from any layer

`IResponseContext` is scoped to the request. A service deep in your code can set the outcome without changing its
return type:

```csharp
using FS.AspNetCore.ResponseWrapper.Context;   // IResponseContext

public sealed class CheckoutService(IResponseContext response)
{
    public Receipt Checkout(Cart cart)
    {
        response.Message = "Order placed";
        response.StatusCode = "ORDER_PLACED";
        response.Metadata["warehouse"] = "IST-2";
        return new Receipt(1042, 149.90m);
    }
}
```

```json
{
  "success": true,
  "data": { "orderId": 1042, "total": 149.90 },
  "message": "Order placed",
  "metadata": { "...": "...", "additional": { "warehouse": "IST-2" } },
  "statusCode": "ORDER_PLACED"
}
```

Precedence, highest first: `Result<T>.With*()`, `IResponseContext`, `IHasMessage` / `IHasStatusCode` /
`IHasMetadata` on the returned object, then defaults. See
[The envelope](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/envelope.md).

### Privacy defaults

| Option | Adds | Default |
|---|---|---|
| `IncludeClientIp` | `metadata.additional.clientIp` | `false` |
| `IncludeUserAgent` | `metadata.additional.userAgent` | `false` |
| `IncludeUserName` | `metadata.additional.user` | `false` |
| `IncludeRequestSize` | `metadata.additional.requestSizeBytes` | `false` |
| `EchoedRequestHeaders` | the listed request headers | none |

An incoming `X-Correlation-ID` is used only if it is at most 128 characters of `[A-Za-z0-9-_.:/+=]`; otherwise the W3C
trace id is used.

### Telemetry tags, no extra package

When OpenTelemetry (or any `ActivityListener`) records the ASP.NET Core request, the wrapper tags it:

| Where | Tag | Value |
|---|---|---|
| Server span | `responsewrapper.success` | `true` / `false` |
| Server span (errors) | `responsewrapper.error.code` | the envelope's `statusCode`, for example `PAYMENT_DECLINED` |
| Server span (errors) | `error.type` | exception type, `ErrorType` name or status code |
| `http.server.request.duration` (errors) | `error.type` | bounded: registered exception type, `ErrorType` name, status code or `_OTHER` |

On `5xx` spans ASP.NET Core replaces `error.type` with the status code when the request ends;
`responsewrapper.error.code` still identifies the error. Turn tagging off with `EnableTelemetryTags = false`. See
[Telemetry](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/telemetry.md).

## Add-on packages

Optional, each built on the core's public API only.

| Package | What it adds |
|---|---|
| [FluentValidation](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.FluentValidation) | `options.MapFluentValidation()`: `ValidateAndThrow` becomes a 400 envelope with `validationErrors`. [Docs](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/error-handling.md#fluentvalidation) |
| [Transformation](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.Transformation) | `[Mask]` for emails, phones, cards and secrets; `?fields=id,name` field selection. [Docs](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/transformation.md) |
| [Caching](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.Caching) | Output Caching for envelopes: hits get fresh `requestId` and `timestamp`, errors are never cached, Redis via any `IOutputCacheStore`. [Docs](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/caching.md) |
| [Extensions](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.Extensions) | `Minimal`, `Standard` and `Full` presets over core, Transformation and Caching. [Docs](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/extensions.md) |
| [OpenApi](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.OpenApi) | `Microsoft.AspNetCore.OpenApi` documents show `ApiResponseOfUserDto`, not `UserDto`. [Docs](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/openapi.md) |
| [OpenApi.Scalar](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.OpenApi.Scalar) | Scalar API reference over those documents. [Docs](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/openapi.md#scalar) |
| [OpenApi.Swashbuckle](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle) | The same document shape for Swashbuckle. [Docs](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/openapi.md#swashbuckle) |
| [OpenApi.NSwag](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.OpenApi.NSwag) | The same document shape for NSwag. [Docs](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/openapi.md#nswag) |

## Everything else

| Area | What is included |
|---|---|
| Envelope | `success`, `data`, `message`, `statusCode`, `errors`, `validationErrors`, `metadata` (request id, timestamp, execution time, version, correlation id, path, method) |
| Outcome | `Result<T>.With*()`, `IResponseContext`, `IHasMessage` / `IHasStatusCode` / `IHasMetadata` |
| Errors | Exception registry (`MapException`, `MapErrorType`), 11 built-in exceptions, ≥ 400 MVC and typed results, model validation, configurable messages |
| Error format | Envelope or RFC 9457 ProblemDetails; exceptions from endpoints that are not wrapped get ProblemDetails |
| Pagination | `IPagedResult<T>`, `PagedResult<T>`, `MapPagination`, strict duck typing |
| Opting out | `ExcludedPaths`, `ExcludedTypes`, `[SkipApiResponseWrapper]`, `.SkipResponseWrapper()` |
| Extensibility | `IResponseEnricher`, `IMetadataProvider`, `IResponseTransformer` |
| Observability | Span and metric tags, correlation id = trace id, `[LoggerMessage]` logging |
| Testing | All time goes through `TimeProvider`, so `FakeTimeProvider` controls timestamps and durations |

## Performance

Overhead per request (wrapped request minus the same request unwrapped):

| Response | 11.0 | 10.x |
|---|---|---|
| Single object | 2.8 µs / 1.4 KB | 6.3 µs / 3.2 KB |
| 100-item list | 1.3 µs / 1.1 KB | 11.9 µs / 5.1 KB |
| Nested object graph | 1.6 µs / 1.1 KB | 10.1 µs / 6.0 KB |
| Minimal API endpoint | ≈ 2.6 µs | |

A `Result` failure costs about half of a thrown exception (MVC: 13.4 µs vs 28.6 µs per request).

How these were measured: BenchmarkDotNet, short job, .NET 11, full requests through `TestServer`, allocations from
`MemoryDiagnoser`. The unwrapped baseline runs in the same application: MVC actions on a path in `ExcludedPaths` (the
MVC filter still records the request, so that small cost is in both numbers) and a Minimal API endpoint without
`.WithResponseWrapper()`. Per-type work is built once and cached; nothing is reflected per request.
The benchmark project is in
[`benchmarks/`](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/tree/main/benchmarks); run it with
`dotnet run -c Release --project benchmarks/FS.AspNetCore.ResponseWrapper.Benchmarks -- --filter '*' --job short`.

## Supported frameworks

The package major version matches the .NET version it targets.

| FS.AspNetCore.ResponseWrapper | Target framework |
|---|---|
| 11.x | `net11.0` |
| 10.x | `net10.0` |

Upgrading from 10.x: [upgrade guide](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/migration/upgrading-to-11.md).

## Documentation

- [Documentation index](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/README.md)
- [Getting started](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/getting-started.md) and [the envelope](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/envelope.md)
- [Error handling](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/error-handling.md) and [Result pattern](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/result-pattern.md)
- [Minimal APIs](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/minimal-apis.md) and [pagination](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/pagination.md)
- [Configuration](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/configuration.md): every option with its default
- [Telemetry](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/telemetry.md), [caching](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/caching.md), [transformation](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/transformation.md), [OpenAPI](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/openapi.md)
- [Examples](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/examples.md) and [troubleshooting](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/troubleshooting.md)
- [Changelog](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/CHANGELOG.md)

## Contributing, security, license

Contributions are welcome; see [CONTRIBUTING.md](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/CONTRIBUTING.md).
Report vulnerabilities as described in [SECURITY.md](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/SECURITY.md).
Released under the [MIT license](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/LICENSE).
