# Minimal APIs

Minimal API endpoints are wrapped only where you opt in, so existing endpoints keep their responses until you decide
otherwise.

```csharp
using FS.AspNetCore.ResponseWrapper;
using Microsoft.AspNetCore.Http.HttpResults;   // Results<...>, Ok<T>, NotFound

builder.Services.AddResponseWrapper();

var app = builder.Build();
app.UseExceptionHandler();

var orders = app.MapGroup("/orders").WithResponseWrapper();   // every endpoint in the group

orders.MapGet("/{id:int}", Results<Ok<Order>, NotFound> (int id) =>
    id == 1 ? TypedResults.Ok(new Order(1, 99.90m)) : TypedResults.NotFound());

orders.MapPost("/", (Order order) => TypedResults.Created($"/orders/{order.Id}", order));

orders.MapGet("/raw", () => new Order(1, 1m)).SkipResponseWrapper();    // opt one endpoint out

app.MapGet("/ping", () => "pong").WithResponseWrapper();                 // a single endpoint
```

| Method | Applies to | Effect |
|---|---|---|
| `.WithResponseWrapper()` | endpoint, group | adds the wrapper endpoint filter and the `ResponseWrapperEndpointMetadata` marker |
| `.SkipResponseWrapper()` | endpoint, group | adds `[SkipApiResponseWrapper]` metadata; wins over `.WithResponseWrapper()` |

Without `AddResponseWrapper()`, an endpoint with `.WithResponseWrapper()` throws `InvalidOperationException` when its
request pipeline is built, which happens on its first request, not at startup.

## What the filter does with each return value

| Endpoint returns | Response |
|---|---|
| a plain object | `200` success envelope |
| `null` | `204 No Content` |
| `Ok<T>`, `Created<T>`, `Accepted<T>`, `CreatedAtRoute<T>`, `AcceptedAtRoute<T>` | success envelope with the result's status; `Location` is kept |
| `Results<T1, T2, ...>` | the actual result inside the union, as above |
| `NotFound`, `BadRequest`, `Conflict`, `UnauthorizedHttpResult`, `StatusCodeHttpResult` ≥ 400 | error envelope with the configured message |
| `ProblemHttpResult` | error envelope; `message` is `Detail`, else `Title` |
| `ValidationProblem` | 400 error envelope with `validationErrors` |
| `BadRequest<T>` with an object | error envelope; the object is kept as `data` |
| files, streams, redirects, `NoContent`, results without a value | written unchanged |
| `ApiResponse<T>` | written unchanged |
| `Result<T>` / `Result` | envelope written by the result itself |
| an exception | error envelope from the exception handler |

`POST /orders`:

```
HTTP/1.1 201 Created
Location: /orders/5
```

```json
{
  "success": true,
  "data": { "id": 5, "total": 10.5 },
  "metadata": {
    "requestId": "0HNQJMBO1BC19:00000001",
    "timestamp": "2026-12-06T16:06:52.383865Z",
    "executionTimeMs": 0,
    "version": "1.0",
    "correlationId": "2f5761ae2a14fa28005128b051f66094",
    "path": "/orders",
    "method": "POST"
  }
}
```

`GET /orders/2` (`TypedResults.NotFound()`):

```json
{
  "success": false,
  "data": null,
  "message": "Resource not found",
  "errors": ["Resource not found"],
  "metadata": { "...": "..." },
  "statusCode": "NOT_FOUND"
}
```

## `IResponseContext` in handlers

Inject it as a handler parameter:

```csharp
using FS.AspNetCore.ResponseWrapper.Context;

orders.MapGet("/", (IResponseContext context) =>
{
    context.Message = "Orders loaded";
    return LoadOrders();
});
```

## `Result<T>` without the filter

`Result<T>` and `Result` implement `IResult`. They write an envelope on their own, so they work on endpoints without
`.WithResponseWrapper()`:

```csharp
using FS.AspNetCore.ResponseWrapper.Errors;

app.MapGet("/results/{id:int}", Result<Order> (int id) =>
    id == 1
        ? Result<Order>.Success(new Order(1, 99.90m)).WithMessage("Order found")
        : Error.NotFound($"Order {id} does not exist", "ORDER_NOT_FOUND"));
```

They also add `ResponseWrapperEndpointMetadata` and `200 → T` response metadata, so OpenAPI shows the right schema.
See [Result pattern](result-pattern.md).

## Exceptions

On an endpoint with `.WithResponseWrapper()`, exceptions become error envelopes. On an endpoint without it, they become
RFC 9457 ProblemDetails that still use the registry's status and code, so an unwrapped endpoint never returns the
envelope shape unexpectedly:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.5",
  "title": "Resource not found",
  "status": 404,
  "code": "NOT_FOUND",
  "requestId": "0HNQJMBO1BC1F:00000001",
  "correlationId": "aade44f2c17dd6fd73340374ff575e3e",
  "errors": ["Order (7) was not found."],
  "traceId": "00-aade44f2c17dd6fd73340374ff575e3e-6f78c124fae54059-02"
}
```

## Detecting wrapped endpoints

Libraries such as OpenAPI generators can ask whether an endpoint is wrapped:

```csharp
using FS.AspNetCore.ResponseWrapper.Endpoints;

bool wrapped = ResponseWrapperEndpoints.IsWrapped(endpoint, options);           // Endpoint
bool wrapped2 = ResponseWrapperEndpoints.IsWrapped(endpoint.Metadata, options); // metadata list
```

The rule: `[SkipApiResponseWrapper]` → not wrapped; a Minimal API endpoint → wrapped when it has
`ResponseWrapperEndpointMetadata`; an MVC action → wrapped when it has `[ApiController]` or `WrapOnlyApiControllers` is
`false`; a Razor page → never wrapped. `ExcludedPaths` are not considered, because they depend on the request path; ask
`ResponseWrapperEndpoints.IsExcludedPath(path, options)` for that (whole segments, case-insensitive, trailing `/` of an
entry ignored — the rule the runtime uses).

`ResponseWrapperEndpoints.GetPageItemType(responseType, options)` returns the item type when the wrapper reshapes a
response type into `data.items` (a `MapPagination` source, an `IPagedResult<T>` or a duck-typed page), and `null`
otherwise. It applies the same rules as the runtime and uses reflection, so call it while generating documents, not per
request.

## Known limitations

Request binding runs before endpoint filters. When a parameter cannot be bound (malformed JSON body, missing required
value, form over its limits), the framework answers `400` itself — empty or as its own ProblemDetails — and the
`.WithResponseWrapper()` filter never runs, so that response is not an envelope. MVC actions do not have this gap: model
binding failures reach the wrapper as validation results. To get an envelope, let the framework throw instead and keep
`app.UseExceptionHandler()`:

```csharp
builder.Services.Configure<RouteHandlerOptions>(o => o.ThrowOnBadRequest = true);
```

The thrown `BadHttpRequestException` becomes a `400` error envelope with code `BAD_REQUEST` on wrapped endpoints and
ProblemDetails on the others; its message (which names the parameter) is not shown.

A `JsonHttpResult<T>` (`TypedResults.Json(value, serializerOptions)`) is wrapped with the application's JSON options;
custom `JsonSerializerOptions` passed to the result are not preserved. Use `.SkipResponseWrapper()` on such endpoints, or
configure the options globally with `ConfigureHttpJsonOptions`.
