# FS.AspNetCore.ResponseWrapper.Caching

[![NuGet](https://img.shields.io/nuget/v/FS.AspNetCore.ResponseWrapper.Caching.svg)](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.Caching)
[![Downloads](https://img.shields.io/nuget/dt/FS.AspNetCore.ResponseWrapper.Caching.svg)](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.Caching)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/LICENSE)

Cache [FS.AspNetCore.ResponseWrapper](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper) envelopes with
ASP.NET Core Output Caching, without replaying stale request metadata. A hit returns the stored `data` byte for byte
with its own `requestId`, `timestamp` and `correlationId`. Errors and authenticated responses are never cached.

```bash
dotnet add package FS.AspNetCore.ResponseWrapper.Caching
```

## Setup

```csharp
using FS.AspNetCore.ResponseWrapper;
using FS.AspNetCore.ResponseWrapper.Caching;
using Microsoft.AspNetCore.OutputCaching;

builder.Services.AddResponseWrapper();
builder.Services.AddResponseWrapperCaching(o =>
{
    o.DefaultPolicy.Expiration = TimeSpan.FromMinutes(5);
    o.AddPolicy("products", p => p.Tags.Add("products"));
});

var app = builder.Build();
app.UseExceptionHandler();
app.UseResponseWrapperCaching();   // instead of app.UseOutputCache()

app.MapGet("/products", () => catalog)
    .WithResponseWrapper()
    .CacheOutput("products");

app.MapPost("/products", async (Product product, IOutputCacheStore cache, CancellationToken ct) =>
{
    catalog.Add(product);
    await cache.EvictByTagAsync("products", ct);
    return TypedResults.Created($"/products/{product.Id}", product);
}).WithResponseWrapper();
```

`UseResponseWrapperCaching()` adds the metadata refresh and `UseOutputCache()` in the right order, after `UseRouting`
and auth. MVC actions opt in with `[OutputCache(PolicyName = ResponseWrapperCaching.PolicyName)]`.

The second `GET /products` (`X-Correlation-ID: abc-456`) is served from the cache:

```text
HTTP/1.1 200 OK
Age: 0
ETag: W/"6ffa0d73046219ca46473ee2d7b26c51"
X-Correlation-ID: abc-456
```

```json
{
  "success": true,
  "data": [{ "id": 1, "name": "Keyboard" }],
  "metadata": {
    "requestId": "0HNQJMV5EI1N1:00000001",
    "timestamp": "2026-12-06T16:41:35.936267Z",
    "correlationId": "abc-456",
    "...": "...",
    "cache": { "hit": true, "storedAt": "2026-12-06T16:41:35.893382Z", "age": 0 }
  }
}
```

Never cached: methods other than `GET`/`HEAD`, requests with `Authorization` or an authenticated user (unless
`VaryByUser`), statuses other than 200, `Set-Cookie`, `Cache-Control: no-store`/`private`, and `success: false`.
Storage is whatever `IOutputCacheStore` you register: in-memory by default, Redis with
`builder.Services.AddStackExchangeRedisOutputCache(...)` from `Microsoft.AspNetCore.OutputCaching.StackExchangeRedis`.

## Options

| Option | Default | Description |
|---|---|---|
| `IncludeCacheMetadata` | `true` | Adds `metadata.cache` to hits |
| `Expiration` (per policy) | 60 s | How long an entry is served |
| `VaryByUser` (per policy) | `false` | Cache authenticated requests per user (hashed key) |
| `EnableETag` (per policy) | `true` | Weak `ETag`, `304` on `If-None-Match` |
| `Tags` (per policy) | empty | Tags for `EvictByTagAsync` |

## Links

- [Caching in detail](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/caching.md)
- [FS.AspNetCore.ResponseWrapper](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper#readme), the core package
- [Changelog](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/CHANGELOG.md) · MIT license
