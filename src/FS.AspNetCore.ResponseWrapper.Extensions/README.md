# FS.AspNetCore.ResponseWrapper.Extensions

One-call setup for [FS.AspNetCore.ResponseWrapper](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper) and its
add-ons. A preset decides which of these are registered:

| Preset | Core wrapper | `[Mask]` masking | `?fields=` field selection | Output caching policy |
|---|---|---|---|---|
| `Minimal` | yes | — | — | — |
| `Standard` (default) | yes | yes | — | — |
| `Full` | yes | yes | yes | yes |

The package references `FS.AspNetCore.ResponseWrapper`, `FS.AspNetCore.ResponseWrapper.Transformation` and
`FS.AspNetCore.ResponseWrapper.Caching`. It has no dependency on a cache store, a telemetry exporter or an OpenAPI UI.
Targets .NET 11.

## Install

```bash
dotnet add package FS.AspNetCore.ResponseWrapper.Extensions
```

## Use

```csharp
using FS.AspNetCore.ResponseWrapper.Extensions;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddResponseWrapperDefaults(ResponseWrapperPreset.Full, o =>
{
    o.ConfigureResponseWrapper(w => w.ExcludedPaths = ["/health"]);
    o.ConfigureCaching(c => c.DefaultPolicy.Expiration = TimeSpan.FromMinutes(5));
});

var app = builder.Build();

app.UseRouting();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseResponseWrapperDefaults();   // exception handler + caching middleware

app.MapControllers();
app.Run();
```

- `AddResponseWrapperDefaults(preset = Standard, configure = null)` registers the selected packages. Calling it again
  adds configuration and enables what it selects; nothing is registered twice or turned off.
- `UseResponseWrapperDefaults()` adds `UseExceptionHandler()` and, if caching is enabled, `UseResponseWrapperCaching()`.
  Place it after `UseRouting`, `UseCors`, `UseAuthentication`, `UseAuthorization` and before the endpoints. Do not also
  call `UseExceptionHandler()` or `UseOutputCache()`.
- `Full` registers the cache policy; endpoints opt in with
  `[OutputCache(PolicyName = ResponseWrapperCaching.PolicyName)]` or `.CacheOutput(ResponseWrapperCaching.PolicyName)`.

## Overriding a preset

```csharp
builder.Services.AddResponseWrapperDefaults(ResponseWrapperPreset.Standard, o =>
{
    o.EnableFieldSelection = true;                       // add ?fields= to Standard
    o.ConfigureTransformation(t => t.MaxSelectedFields = 20);
});
```

| `ResponseWrapperDefaultsOptions` member | Description |
|---|---|
| `EnableMasking` | Register Transformation so `[Mask]` applies (Standard, Full) |
| `EnableFieldSelection` | Enable `?fields=` (Full) |
| `EnableCaching` | Register the caching policies and middleware (Full) |
| `ConfigureResponseWrapper(...)` | Configure `ResponseWrapperOptions` |
| `ConfigureTransformation(...)` | Configure `TransformationOptions` |
| `ConfigureCaching(...)` | Configure `ResponseWrapperCachingOptions` |

## Distributed cache, telemetry, OpenAPI

- **Redis**: register an `IOutputCacheStore`, for example `builder.Services.AddStackExchangeRedisOutputCache(...)` from
  `Microsoft.AspNetCore.OutputCaching.StackExchangeRedis`.
- **Telemetry**: built into the core package; add the OpenTelemetry SDK and `AddAspNetCoreInstrumentation()`.
- **OpenAPI**: add the ResponseWrapper OpenAPI package for your generator.

## Upgrading from 10.x

The 10.x preset enum and the per-scenario registration methods were replaced by `ResponseWrapperPreset`,
`AddResponseWrapperDefaults` and `UseResponseWrapperDefaults`. The
[upgrade guide](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/migration/upgrading-to-11.md#14-extensions)
maps every 10.x preset and method to its 11.0 equivalent.

## Documentation

- [Presets in detail](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/extensions.md)
- [ResponseWrapper documentation](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper#documentation)
- [Changelog](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/CHANGELOG.md)

License: MIT.
