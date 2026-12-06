# FS.AspNetCore.ResponseWrapper.Extensions

[![NuGet](https://img.shields.io/nuget/v/FS.AspNetCore.ResponseWrapper.Extensions.svg)](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.Extensions)
[![Downloads](https://img.shields.io/nuget/dt/FS.AspNetCore.ResponseWrapper.Extensions.svg)](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.Extensions)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/LICENSE)

[FS.AspNetCore.ResponseWrapper](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper), masking, field
selection and envelope caching in two calls. Pick a preset, override what you need.

```bash
dotnet add package FS.AspNetCore.ResponseWrapper.Extensions
```

| Preset | Core wrapper | `[Mask]` masking | `?fields=` field selection | Output caching policy |
|---|---|---|---|---|
| `Minimal` | yes | | | |
| `Standard` (default) | yes | yes | | |
| `Full` | yes | yes | yes | yes |

It references the core, Transformation and Caching packages only: no cache store, telemetry exporter or OpenAPI UI.

## Setup

```csharp
using FS.AspNetCore.ResponseWrapper;
using FS.AspNetCore.ResponseWrapper.Caching;
using FS.AspNetCore.ResponseWrapper.Extensions;
using FS.AspNetCore.ResponseWrapper.Transformation;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddResponseWrapperDefaults(ResponseWrapperPreset.Full, o =>
{
    o.ConfigureResponseWrapper(w => w.ExcludedPaths = ["/health"]);
    o.ConfigureCaching(c => c.DefaultPolicy.Expiration = TimeSpan.FromMinutes(5));
});

var app = builder.Build();
// after UseRouting, UseCors, UseAuthentication, UseAuthorization; before the endpoints
app.UseResponseWrapperDefaults();   // exception handler + caching middleware

app.MapGet("/customers/{id:int}", (int id) => new Customer(id, "Ada Lovelace", "ada@example.com"))
    .WithResponseWrapper()
    .CacheOutput(ResponseWrapperCaching.PolicyName);

app.Run();

public sealed record Customer(int Id, string Name, [Mask(MaskStrategy.Email)] string Email);
```

The second `GET /customers/1?fields=name,email`: selected, masked, served from the cache with fresh metadata.

```json
{
  "success": true,
  "data": { "name": "Ada Lovelace", "email": "a***@example.com" },
  "metadata": {
    "requestId": "0HNQJMVLF9V4D:00000001", "timestamp": "2026-12-06T16:42:29.704925Z", "...": "...",
    "cache": { "hit": true, "storedAt": "2026-12-06T16:42:29.647535Z", "age": 0 }
  }
}
```

`UseResponseWrapperDefaults()` adds `UseExceptionHandler()` and, when caching is on, `UseResponseWrapperCaching()`; do
not call those yourself.

## Overriding a preset

```csharp
builder.Services.AddResponseWrapperDefaults(ResponseWrapperPreset.Standard, o =>
{
    o.EnableFieldSelection = true;                       // add ?fields= to Standard
    o.ConfigureTransformation(t => t.MaxSelectedFields = 20);
});
```

| `ResponseWrapperDefaultsOptions` | Description |
|---|---|
| `EnableMasking` | Register Transformation so `[Mask]` applies (Standard, Full) |
| `EnableFieldSelection` | Enable `?fields=` (Full) |
| `EnableCaching` | Register the caching policies and middleware (Full) |
| `ConfigureResponseWrapper(...)` | Configure `ResponseWrapperOptions` |
| `ConfigureTransformation(...)` | Configure `TransformationOptions` |
| `ConfigureCaching(...)` | Configure `ResponseWrapperCachingOptions` |

## Links

- [Presets in detail](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/extensions.md)
- [Upgrading the 10.x presets](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/migration/upgrading-to-11.md#14-extensions)
- [FS.AspNetCore.ResponseWrapper](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper#readme), the core package
- [Changelog](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/CHANGELOG.md) · MIT license
