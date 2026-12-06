# Caching

`FS.AspNetCore.ResponseWrapper.Caching` caches wrapped responses with
[ASP.NET Core Output Caching](https://learn.microsoft.com/aspnet/core/performance/caching/output). A cache hit returns
the stored `data` byte for byte, but with fresh request metadata — its own `requestId`, `timestamp`, `correlationId`,
`executionTimeMs`, `path` (the cache key ignores path casing) and `version` (from the request's `X-API-Version` /
`?version=`, validated as in the core) — plus a `metadata.cache` block. The fields are found under any of
System.Text.Json's built-in naming policies (none, camelCase, snake_case, kebab-case), and `metadata.cache` is named
the same way; a field a custom naming policy spells differently is replayed as stored. The cache key does not vary on `X-API-Version`: if `data` differs per version, add
`VaryByHeader("X-API-Version")` to the endpoint's Output Caching policy.

```bash
dotnet add package FS.AspNetCore.ResponseWrapper.Caching
```

## Setup

```csharp
using FS.AspNetCore.ResponseWrapper;
using FS.AspNetCore.ResponseWrapper.Caching;

builder.Services.AddControllers();
builder.Services.AddResponseWrapper();
builder.Services.AddResponseWrapperCaching(o =>
{
    o.DefaultPolicy.Expiration = TimeSpan.FromMinutes(5);
    o.AddPolicy("products", p =>
    {
        p.Expiration = TimeSpan.FromSeconds(30);
        p.Tags.Add("products");
    });
});

var app = builder.Build();

app.UseExceptionHandler();
app.UseRouting();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseResponseWrapperCaching();   // instead of app.UseOutputCache()

app.MapControllers();
app.Run();
```

- `AddResponseWrapperCaching` calls `AddOutputCache()` and registers the named policies: `ResponseWrapperCaching.PolicyName`
  (`"ResponseWrapper"`) from `DefaultPolicy`, plus every `AddPolicy` name. It is idempotent. It also registers
  `TimeProvider.System` when no `TimeProvider` is registered (`cache.storedAt` and `cache.age` come from it).
- `UseResponseWrapperCaching()` adds the metadata-refresh middleware **and** `UseOutputCache()`, so they cannot be
  misordered. Do not call `UseOutputCache()` yourself. It throws if `AddResponseWrapperCaching()` was not called.
- Order: `UseExceptionHandler → UseRouting → UseCors → UseAuthentication → UseAuthorization → UseResponseWrapperCaching →
  endpoints`. Put response compression (`UseResponseCompression`) before it, outside the cache: the wrapper cannot
  refresh the metadata of a compressed body, so envelopes compressed inside the cache are never stored.

## Opting endpoints in

Nothing is cached until an endpoint uses a policy:

```csharp
using Microsoft.AspNetCore.OutputCaching;   // [OutputCache], IOutputCacheStore

// MVC
[HttpGet]
[OutputCache(PolicyName = ResponseWrapperCaching.PolicyName)]
public Product[] List() => catalog.All();

[HttpGet("featured")]
[OutputCache(PolicyName = "products")]
public Product[] Featured() => catalog.Featured();

// Minimal APIs
app.MapGet("/products", () => catalog.All())
    .WithResponseWrapper()
    .CacheOutput(ResponseWrapperCaching.PolicyName);
```

### Using the policy object directly

The policy behind the named policies is the public `ResponseWrapperCachePolicy` (an `IOutputCachePolicy`). Use it when
a named policy does not fit, for example with your own Output Caching setup or for a single endpoint:

```csharp
var reportCache = new ResponseWrapperCachePolicyOptions { Expiration = TimeSpan.FromMinutes(10) };
reportCache.Tags.Add("reports");

// one endpoint
app.MapGet("/reports", () => reportService.All())
    .WithResponseWrapper()
    .CacheOutput(new ResponseWrapperCachePolicy(reportCache));

// or as a named policy of your own
builder.Services.AddOutputCache(o => o.AddPolicy("reports", new ResponseWrapperCachePolicy(reportCache)));
```

The constructor copies the options once: changing `reportCache` afterwards does not change the policy.
`new ResponseWrapperCachePolicy()` uses the default settings. The policy still needs `AddResponseWrapperCaching()` and
`UseResponseWrapperCaching()`; under a bare `UseOutputCache()` it disables caching (see
[below](#using-useoutputcache-by-mistake)).

## What a hit looks like

First request (stored):

```
HTTP/1.1 200 OK
ETag: W/"d791bc95eb32e803ba8b60deca31044b"
X-Correlation-ID: abc-123
```

```json
{
  "success": true,
  "data": [{ "id": 1, "name": "Keyboard" }],
  "metadata": {
    "requestId": "0HNQJMBO1BC15:00000001",
    "timestamp": "2026-12-06T16:06:52.121352Z",
    "executionTimeMs": 0,
    "version": "1.0",
    "correlationId": "abc-123",
    "path": "/api/products",
    "method": "GET"
  }
}
```

Second request (served from the cache; Output Caching adds `Age`, the seconds since the entry was stored):

```
HTTP/1.1 200 OK
Age: 0
ETag: W/"d791bc95eb32e803ba8b60deca31044b"
X-Correlation-ID: abc-456
```

```json
{
  "success": true,
  "data": [{ "id": 1, "name": "Keyboard" }],
  "metadata": {
    "requestId": "0HNQJMBO1BC16:00000001",
    "timestamp": "2026-12-06T16:06:52.191925Z",
    "executionTimeMs": 5,
    "version": "1.0",
    "correlationId": "abc-456",
    "path": "/api/products",
    "method": "GET",
    "cache": { "hit": true, "storedAt": "2026-12-06T16:06:52.030705Z", "age": 0 }
  }
}
```

- `cache.storedAt` comes from the application's `TimeProvider`; `cache.age` is in whole seconds, rounded down.
- Misses carry no `cache` block. `IncludeCacheMetadata = false` removes it from hits too (metadata is still refreshed).
- `metadata.additional` is replayed as stored. The client details the core can put there — `userAgent`, `clientIp`,
  `requestSizeBytes` and `EchoedRequestHeaders` — therefore vary the cache key when they are enabled (the client IP is
  hashed before it reaches the store), so a client never receives another client's values. Values from
  `IMetadataProvider`s, `IHasMetadata` and `metadata.query` are not refreshed on a hit: a hit replays the values of
  the request that stored the entry. When such a value depends on the request (a tenant header, the user, a query
  value), either vary the policy on that input so each value gets its own entry, or do not cache the endpoint:

  ```csharp
  // TenantMetadataProvider reads X-Tenant: one cache entry per tenant.
  app.MapGet("/products", GetProducts)
      .WithResponseWrapper()
      .CacheOutput(p => p.AddPolicy<ResponseWrapperCachePolicy>().SetVaryByHeader("X-Tenant"));
  ```

  `SetVaryByQuery(...)`, `SetVaryByRouteValue(...)`, `VaryByValue(...)` and `VaryByUser` work the same way. Values
  that must be fresh on every response (a server time, a counter) belong in an `IResponseEnricher` only on endpoints
  that are not cached.
- Only envelopes the wrapper wrote are refreshed: the core reports them through `IResponseEnvelopeFeature` when the
  entry is stored. A hit of an endpoint the wrapper does not wrap (no `.WithResponseWrapper()`, a controller without
  `[ApiController]`, `[SkipApiResponseWrapper]`, an `ExcludedPaths` entry) is replayed exactly as stored, without an
  `X-Correlation-ID` header, even when its JSON has a root `success` and `metadata` of its own. So is a value of a
  wrapped endpoint whose type is in `ExcludedTypes`, and any other body a wrapped endpoint writes without an envelope
  (a file, text); those get the current request's `X-Correlation-ID` header, as their miss did. A minimal endpoint
  returning `Result<T>` counts as wrapped, and an `ApiResponse<T>` an endpoint returns is refreshed like one the wrapper
  composed.

## What is never cached

The policy decides on its own, whatever other Output Caching policies are in front of it:

| Not served from or stored in the cache | Why |
|---|---|
| methods other than `GET` and `HEAD` | not safe to replay |
| requests with an `Authorization` header or an authenticated user | could leak one user's data to another (see `VaryByUser`) |
| responses other than `200` | errors and redirects are per request |
| responses with `Set-Cookie` | per-client state |
| `Cache-Control: no-store` or `private` on the response | explicit opt-out |
| envelopes with `success: false` | errors are never cached, even with status 200 |
| envelopes written as anything but uncompressed JSON (XML picked through `Accept`, compression inside the cache) | a hit could not refresh their `requestId`, `timestamp` and `correlationId` |

A request with `Cache-Control: no-store` is not stored either, but an entry that is already cached is still served to
it.

Every query parameter varies the cache key (`?page=1` and `?page=2` are separate entries). The `Accept` header does
not: with an XML output formatter registered, only the JSON envelope is stored, and a hit serves it to every client.

## Per-user caching

```csharp
builder.Services.AddResponseWrapperCaching(o =>
    o.AddPolicy("per-user", p => p.VaryByUser = true));
```

With `VaryByUser`, authenticated requests are cached per user. The user key is the `NameIdentifier` claim, else `sub`,
else the identity name; users without any of them are not cached. The key is hashed with SHA-256 before it reaches the
cache store, so user ids do not appear in Redis keys or logs. `UseAuthentication()` must run before
`UseResponseWrapperCaching()`.

## ETag and 304

With `EnableETag` (default `true`) a stored response gets a weak `ETag` unique to the stored entry; a response that is
not stored (see [What is never cached](#what-is-never-cached)) gets none. An `ETag` set by the application is kept, on
any status. A request with a matching `If-None-Match` gets `304 Not Modified` without a body, with a fresh
`X-Correlation-ID`.

## Eviction

Policies add their `Tags` to stored entries. Evict them with Output Caching's store. Only entries stored under a policy
that lists the tag are evicted: the `products` policy above, not the default `ResponseWrapper` policy (which has no
tags unless you add some to `DefaultPolicy.Tags`).

```csharp
app.MapGet("/products/featured", () => catalog.Featured())
    .WithResponseWrapper()
    .CacheOutput("products");

app.MapPost("/products", async (Product product, IOutputCacheStore cache, CancellationToken ct) =>
{
    catalog.Add(product);
    await cache.EvictByTagAsync("products", ct);
    return TypedResults.Created($"/products/{product.Id}", product);
}).WithResponseWrapper();
```

## Distributed cache

Storage is whatever `IOutputCacheStore` the application registers — in-memory by default. For Redis, add
`Microsoft.AspNetCore.OutputCaching.StackExchangeRedis`:

```csharp
builder.Services.AddStackExchangeRedisOutputCache(o =>
    o.Configuration = builder.Configuration.GetConnectionString("Redis"));
builder.Services.AddResponseWrapperCaching();
```

The order of the two calls does not matter: the Redis store replaces the in-memory one either way. Entries,
including the tag sets used by `EvictByTagAsync`, are then shared by every instance of the application and carry the
policy's expiration as their Redis TTL. The Caching package itself does not depend on Redis.

## Options

`ResponseWrapperCachingOptions`:

| Member | Default | Description |
|---|---|---|
| `IncludeCacheMetadata` | `true` | Adds `metadata.cache = { hit, storedAt, age }` to hits. |
| `DefaultPolicy` | — | Settings of the `ResponseWrapperCaching.PolicyName` policy. |
| `AddPolicy(name, configure)` | — | Registers another named policy. Adding a name twice configures the same policy (names are case-insensitive); `AddPolicy("ResponseWrapper", ...)` configures `DefaultPolicy`. |

`ResponseWrapperCachePolicyOptions` (one per policy):

| Option | Default | Description |
|---|---|---|
| `Expiration` | `null` → `OutputCacheOptions.DefaultExpirationTimeSpan` (60 s) | How long an entry is served. Must be positive: setting zero or a negative value throws `ArgumentOutOfRangeException` immediately. |
| `VaryByUser` | `false` | Cache authenticated requests per user. |
| `EnableETag` | `true` | Weak `ETag` on stored responses. |
| `Tags` | empty | Tags for `EvictByTagAsync`. |

Other vary-by rules, locking and store size limits come from Output Caching itself (`AddOutputCache(o => ...)`,
`OutputCachePolicyBuilder`).

## Using `UseOutputCache()` by mistake

If a ResponseWrapper policy runs under a bare `app.UseOutputCache()`, a hit would replay the stored request metadata.
The policy detects this, logs an error once and disables caching for those requests. Replace `UseOutputCache()` with
`UseResponseWrapperCaching()`.
