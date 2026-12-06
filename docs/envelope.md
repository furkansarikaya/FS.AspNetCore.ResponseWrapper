# The envelope

Every wrapped response has the shape of `ApiResponse<T>`:

| Field | Type | Present | Content |
|---|---|---|---|
| `success` | bool | always | `true` for 2xx, `false` for errors |
| `data` | `T` | always (may be `null`) | your object, serialized as returned |
| `message` | string | when set | human-readable outcome |
| `errors` | string[] | errors only | flat list of error messages |
| `validationErrors` | object (field → string[]) | validation errors only | per-field messages |
| `metadata` | object | always | request metadata, see below |
| `statusCode` | string | when set | machine-readable code such as `USER_CREATED` or `NOT_FOUND` |

Null fields other than `data` are omitted. Property names follow your JSON options (camelCase by default).

## `data` is never re-shaped

`data` is the object your action returned, serialized by the host's `JsonOptions` — the same converters, naming policy
and ignore rules as an unwrapped response. The wrapper never rebuilds the object, never removes properties by name and
never changes casing. A property called `Message`, `StatusCode` or `Metadata` on a nested object stays where it is.

A value whose declared type is polymorphic (`[JsonPolymorphic]` / `[JsonDerivedType]`, or a resolver that configures
polymorphism) is serialized as that declared type, so `data` keeps its `$type` discriminator: an action returning
`Shape`, a `Result<Shape>`, a Minimal API handler declared as returning `Shape` (or `Task<Shape>`), or
`TypedResults.Ok<Shape>(...)` gives `"data": { "$type": "circle", ... }`, exactly like the unwrapped response.

A value that already is an envelope — an `ApiResponse<T>` or a class derived from it — is written as it is, never
wrapped a second time.

The only exception is pagination: a recognised page is split into `data.items` and `metadata.pagination`
(see [Pagination](pagination.md)). Field selection (`?fields=`, see [Transformation](transformation.md)) prunes
`data` only when the client asks for it.

## Metadata

```json
"metadata": {
  "requestId": "0HNQJMBO1BC0K:00000001",
  "timestamp": "2026-12-06T16:06:50.899871Z",
  "executionTimeMs": 13,
  "version": "1.0",
  "correlationId": "cd078561e31eb79b85deea175925ed52",
  "path": "/api/users",
  "method": "POST",
  "pagination": { "...": "..." },
  "query": { "...": "..." },
  "additional": { "tenant": "acme" }
}
```

| Field | Source | Option |
|---|---|---|
| `requestId` | `HttpContext.TraceIdentifier` | — |
| `timestamp` | `TimeProvider.GetUtcNow()` when the request entered the wrapper | — |
| `executionTimeMs` | elapsed time measured with `TimeProvider` | `EnableExecutionTimeTracking` (default `true`) |
| `version` | `X-API-Version` header, else `?version=`, else `DefaultApiVersion`; a client value is used only when it is 1–64 characters of `A-Z a-z 0-9 - _ . : / + =` | `DefaultApiVersion` (default `"1.0"`) |
| `correlationId` | validated incoming header, else the W3C trace id | `EnableCorrelationId` (default `true`), `CorrelationIdHeaderName` |
| `path`, `method` | the request | — |
| `pagination` | a recognised page or `IResponseContext.Pagination` | `EnablePaginationMetadata` (default `true`) |
| `query` | `HttpContext.Items["QueryStats"]` | `EnableQueryStatistics` (default `false`) |
| `additional` | `IHasMetadata`, `IResponseContext.Metadata`, `Result.WithMetadata`, metadata providers, opt-in client details | — |

### Correlation id

The value of the `X-Correlation-ID` request header (or `CorrelationIdHeaderName`) is used when it is 1–128 characters
from `A–Z a–z 0–9 - _ . : / + =`. Anything else is ignored and the W3C trace id of the current `Activity` is used
instead; when no `Activity` exists (no tracing listener), the request id (`HttpContext.TraceIdentifier`) is used. The
chosen value is returned in the same response header, on success and error responses alike. With
`EnableCorrelationId = false` neither the field nor the header is written.

### Query statistics

With `EnableQueryStatistics = true`, put a dictionary into `HttpContext.Items["QueryStats"]` (for example from an EF Core
interceptor) and it becomes `metadata.query`:

```csharp
httpContext.Items["QueryStats"] = new Dictionary<string, object>
{
    ["QueriesCount"] = 3,
    ["ExecutionTimeMs"] = 12L,
    ["CacheHits"] = 1,
    ["CacheMisses"] = 2,
    ["ExecutedQueries"] = new[] { "SELECT ..." },
};
```

```json
"metadata": {
  "...": "...",
  "query": {
    "databaseQueriesCount": 3,
    "databaseExecutionTimeMs": 12,
    "cacheHits": 1,
    "cacheMisses": 2,
    "executedQueries": ["SELECT ..."]
  }
}
```

`Items["QueryStats"]` must be an `IDictionary<string, object>`. The numeric entries may be any `IConvertible` number;
missing or non-numeric ones are `0`, and a value outside the field's range (`int` for the counts, `long` for the time)
is clamped to it, so statistics never fail the response. `ExecutedQueries` must be a `string[]`; without one (or with another collection type) `executedQueries` is omitted, like
every other `null` in the envelope. Without the item,
`metadata.query` is omitted.

Avoid `ExecutedQueries` in production: SQL text can reveal schema details.

### Client details are opt-in

The client IP, user agent, user name, request size and request headers are not added unless enabled; see
[Configuration](configuration.md#privacy).

## Setting `message`, `statusCode` and `metadata`

Three sources exist. For each field, the first source that sets it wins:

1. `Result<T>.WithMessage()` / `.WithStatusCode()` / `.WithMetadata()`
2. `IResponseContext`
3. `IHasMessage` / `IHasStatusCode` / `IHasMetadata` on the root object
4. nothing (the field is omitted)

For `metadata.additional`, keys from all sources are merged; on a key collision the higher-precedence source wins.

### `Result<T>.With*()`

```csharp
using FS.AspNetCore.ResponseWrapper.Errors;

[HttpGet("result/{id:int}")]
public Result<UserDto> Get(int id) =>
    Result<UserDto>.Success(LoadUser(id))
        .WithMessage("User loaded")
        .WithStatusCode("USER_LOADED")
        .WithMetadata("source", "cache");
```

```json
{
  "success": true,
  "data": { "id": 1, "name": "Ada" },
  "message": "User loaded",
  "metadata": { "...": "...", "additional": { "source": "cache" } },
  "statusCode": "USER_LOADED"
}
```

`WithHttpStatus(int)` changes the success status (200–299), for example to `202`. See [Result pattern](result-pattern.md).

### `IResponseContext`

`IResponseContext` is a scoped service. Any code running in the request — a controller, an application service, a
MediatR handler, an action filter — can set the outcome without changing return types.

```csharp
using FS.AspNetCore.ResponseWrapper.Context;

public sealed class UserService(IResponseContext responseContext)
{
    public UserDto Create(CreateUserRequest request)
    {
        var user = Save(request);
        responseContext.Message = "User created";
        responseContext.StatusCode = "USER_CREATED";
        responseContext.Metadata["tenant"] = "acme";
        return user;
    }
}
```

Without dependency injection, use `HttpContext.GetResponseContext()`.

| Member | Effect |
|---|---|
| `Message` | envelope `message` |
| `StatusCode` | envelope `statusCode` |
| `Metadata` | entries copied to `metadata.additional` |
| `Pagination` | `metadata.pagination` (overrides a detected page) |
| `IsCompleted` | `true` once the envelope has been composed |

Writes after the envelope was composed are ignored and logged. `IResponseContext` applies to success envelopes only; an
error envelope takes its message and code from the error.

### `IHasMessage`, `IHasStatusCode`, `IHasMetadata`

When the **root** object returned by the action implements one of these interfaces, its value is copied to the envelope.
The property also stays in `data`:

```csharp
public sealed class TransferResult : IHasMessage, IHasStatusCode, IHasMetadata
{
    public string TransferId { get; init; } = "";
    public string? Message { get; init; }
    public string? StatusCode { get; init; }
    public Dictionary<string, object>? Metadata { get; init; }
}
```

```json
{
  "success": true,
  "data": {
    "transferId": "tr_1",
    "message": "Transfer queued",
    "statusCode": "TRANSFER_QUEUED",
    "metadata": { "eta": "2m" }
  },
  "message": "Transfer queued",
  "metadata": { "...": "...", "additional": { "eta": "2m" } },
  "statusCode": "TRANSFER_QUEUED"
}
```

To show the values only in the envelope, mark the properties `[JsonIgnore]`:

```csharp
public sealed class OrderResult : IHasMessage, IHasStatusCode
{
    public int OrderId { get; init; }
    [JsonIgnore] public string? Message { get; init; }
    [JsonIgnore] public string? StatusCode { get; init; }
}
```

```json
{ "success": true, "data": { "orderId": 7 }, "message": "Order placed", "metadata": { "...": "..." }, "statusCode": "ORDER_PLACED" }
```

Nested objects and list items are not inspected.

### Precedence example

```csharp
[HttpGet("precedence")]
public Result<TransferResult> Precedence()
{
    responseContext.Message = "From IResponseContext";
    return Result<TransferResult>
        .Success(new TransferResult { TransferId = "tr_2", Message = "From IHasMessage", StatusCode = "FROM_DATA" })
        .WithStatusCode("FROM_RESULT");
}
```

```json
{
  "success": true,
  "data": { "transferId": "tr_2", "message": "From IHasMessage", "statusCode": "FROM_DATA", "metadata": null },
  "message": "From IResponseContext",
  "metadata": { "...": "..." },
  "statusCode": "FROM_RESULT"
}
```

## Already-wrapped results

Returning an `ApiResponse<T>` yourself is allowed; it is written as is and not wrapped again. The static helpers
`ApiResponse<T>.SuccessResult(...)` and `ApiResponse<T>.ErrorResult(...)` create one, but they do not fill `metadata`.
Prefer returning the plain object or a `Result<T>`.

## Extensibility

Three hooks live in `FS.AspNetCore.ResponseWrapper.Extensibility`. Register instances on the options.

### `IResponseEnricher` — modify the composed envelope

```csharp
public sealed class RegionEnricher : IResponseEnricher
{
    public int Order => 100;

    public Task EnrichAsync<T>(ApiResponse<T> response, HttpContext context)
    {
        response.Metadata!.Additional ??= [];
        response.Metadata.Additional["region"] = "eu-west-1";
        return Task.CompletedTask;
    }
}

builder.Services.AddResponseWrapper(o => o.ResponseEnrichers.Add(new RegionEnricher()));
```

Enrichers run on success envelopes in ascending `Order`, after `metadata` is complete. A failing enricher is logged
(event 3001) and skipped, unless it sets `IsCritical => true`; then the exception fails the request. Error envelopes are
not enriched.

### `IMetadataProvider` — add values to `metadata.additional`

```csharp
public sealed class BuildInfoProvider : IMetadataProvider
{
    public string Name => "build";

    public Task<Dictionary<string, object>?> GetMetadataAsync(HttpContext context) =>
        Task.FromResult<Dictionary<string, object>?>(new() { ["commit"] = "a1b2c3d" });
}
```

Values are added as `{Name}_{key}` (here `build_commit`). Providers run in list order for success and error envelopes,
after all other `additional` values, so a provider key replaces an equal key from another source. Returning `null` adds
nothing. A provider with an empty `Name` is skipped (event 3003); a failing provider is logged and skipped (event 3002).

### `IResponseTransformer` — replace `data` before it is wrapped

```csharp
public interface IResponseTransformer
{
    bool CanTransform(Type responseType);
    object Transform(object data, HttpContext context);
    object Transform(object data, Type dataType, HttpContext context) => Transform(data, context);
    ResponseTransformerStage Stage => ResponseTransformerStage.BeforePagination;
}
```

`CanTransform` receives the runtime type of the current value; `Transform` returns the replacement. ResponseWrapper
calls the overload with `dataType`: the type the data is written as (its declared type when that type is polymorphic,
see above; otherwise its runtime type). Implement it when your transformer serializes the data itself. Example:

```csharp
public sealed class UpperCaseNameTransformer : IResponseTransformer
{
    public bool CanTransform(Type responseType) => responseType == typeof(UserDto);

    public object Transform(object data, HttpContext context)
    {
        var user = (UserDto)data;
        return user with { Name = user.Name.ToUpperInvariant() };
    }
}

builder.Services.AddResponseWrapper(o => o.ResponseTransformers.Add(new UpperCaseNameTransformer()));
```

```json
{
  "success": true,
  "data": { "id": 1, "name": "ADA" },
  "metadata": { "...": "..." }
}
```

`BeforePagination` (the default) transformers see the object the action returned, and may return a page that is then
recognised. `AfterPagination` transformers see `data` after a recognised page has been reduced to `{ items }` — a
`CleanPagedResult<T>` (namespace `FS.AspNetCore.ResponseWrapper.Models.Paging`) whose only property is `Items`; other
values arrive unchanged. The field-selection transformer of the Transformation package runs there, so paged responses
keep `metadata.pagination`. Transformers run in list order, only on success envelopes, and `IHasMessage` /
`IHasStatusCode` / `IHasMetadata` are read from the original object, not from the transformed one.

### Hooks that need services

The hook lists live on `ResponseWrapperOptions`. To add a hook built by dependency injection, configure the options
with the service as a dependency instead of building a service provider:

```csharp
public sealed class EnvironmentMetadataProvider(IHostEnvironment environment) : IMetadataProvider
{
    public string Name => "env";

    public Task<Dictionary<string, object>?> GetMetadataAsync(HttpContext context) =>
        Task.FromResult<Dictionary<string, object>?>(new() { ["name"] = environment.EnvironmentName });
}

builder.Services.AddSingleton<EnvironmentMetadataProvider>();
builder.Services.AddResponseWrapper();
builder.Services.AddOptions<ResponseWrapperOptions>()
    .Configure<EnvironmentMetadataProvider>((options, provider) => options.MetadataProviders.Add(provider));
```

```json
"metadata": { "...": "...", "additional": { "env_name": "Production" } }
```

The same pattern works for `ResponseEnrichers` and `ResponseTransformers`. Registering a hook only as a service
(`AddSingleton<IMetadataProvider, ...>()`) does nothing: the wrapper reads the option lists, not the container. Hooks
are created once and shared by all requests, so they must be thread-safe; read per-request data from the `HttpContext`
argument, not from scoped services captured in the constructor.

### `IResponseEnvelopeFeature` — was the body an envelope?

Middleware that has to know whether a response is an envelope, rather than a plain body that happens to have a root
`success` and `metadata` (a type in `ExcludedTypes`, a skipped endpoint), reads the `IResponseEnvelopeFeature`
(namespace `FS.AspNetCore.ResponseWrapper.Context`) of the request after the endpoint ran. `IsEnvelope` is `true` when
the body is an `ApiResponse<T>` the wrapper composed (success or error) or one a wrapped endpoint returned; otherwise
the feature is absent or `false`. Error envelopes written by the exception handler are reported only to a feature you
installed (see below): adding one there would cost an allocation on every failed request.

```csharp
app.Use(async (context, next) =>
{
    await next(context);
    var isEnvelope = context.Features.Get<IResponseEnvelopeFeature>()?.IsEnvelope == true;
});
```

The wrapper sets it before the body is written. To act at that moment (the Caching package records it in the header
snapshot Output Caching stores), set your own implementation of the interface before the endpoint runs: the wrapper
calls its setter instead of adding its own feature.
