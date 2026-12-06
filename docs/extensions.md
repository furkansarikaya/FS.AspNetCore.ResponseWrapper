# Extensions: presets

`FS.AspNetCore.ResponseWrapper.Extensions` registers the core wrapper and the add-on packages in one call. It references
the core, [Transformation](transformation.md) and [Caching](caching.md) packages only — no cache store, telemetry
exporter or OpenAPI UI.

```bash
dotnet add package FS.AspNetCore.ResponseWrapper.Extensions
```

```csharp
using FS.AspNetCore.ResponseWrapper.Extensions;

builder.Services.AddControllers();
builder.Services.AddResponseWrapperDefaults(ResponseWrapperPreset.Full, o =>
    o.ConfigureCaching(c => c.DefaultPolicy.Expiration = TimeSpan.FromMinutes(5)));

var app = builder.Build();

app.UseRouting();
app.UseCors();
app.UseAuthentication();
app.UseAuthorization();
app.UseResponseWrapperDefaults();

app.MapControllers();
app.Run();
```

## Presets

| Preset | Core wrapper | `[Mask]` masking | `?fields=` field selection | Output caching policy |
|---|---|---|---|---|
| `Minimal` | yes | — | — | — |
| `Standard` (default) | yes | yes | — | — |
| `Full` | yes | yes | yes | yes |

A preset only sets the starting values of `ResponseWrapperDefaultsOptions`; the `configure` callback can change any of
them. `Full` registers the caching policies; endpoints still opt in with `[OutputCache(PolicyName =
ResponseWrapperCaching.PolicyName)]` or `.CacheOutput(ResponseWrapperCaching.PolicyName)`.

## `AddResponseWrapperDefaults(preset, configure)`

```csharp
builder.Services.AddResponseWrapperDefaults(ResponseWrapperPreset.Standard, o =>
{
    o.EnableFieldSelection = true;   // Standard + ?fields=
    o.ConfigureResponseWrapper(w => w.ExcludedPaths = ["/health"]);
    o.ConfigureTransformation(t => t.MaxSelectedFields = 20);
});
```

`ResponseWrapperDefaultsOptions`:

| Member | Minimal | Standard | Full | Description |
|---|---|---|---|---|
| `EnableMasking` | `false` | `true` | `true` | Registers Transformation so `[Mask]` applies. |
| `EnableFieldSelection` | `false` | `false` | `true` | Registers Transformation with `EnableFieldSelection = true`. |
| `EnableCaching` | `false` | `false` | `true` | Registers the caching policies and puts the caching middleware in the pipeline. |
| `ConfigureResponseWrapper(Action<ResponseWrapperOptions>)` | | | | Configures the core options. |
| `ConfigureTransformation(Action<TransformationOptions>)` | | | | Applied when masking or field selection is enabled. |
| `ConfigureCaching(Action<ResponseWrapperCachingOptions>)` | | | | Applied when caching is enabled. |

The call is idempotent: calling it again adds configuration and enables what the new call selects; nothing is registered
twice and nothing is turned off. Calling the individual `AddResponseWrapper*` methods as well is allowed.

Field selection and masking come from the same package: `EnableFieldSelection = true` registers Transformation, which
activates `[Mask]` too, even with `EnableMasking = false`.

## `UseResponseWrapperDefaults()`

Adds, in this order:

1. `app.UseExceptionHandler()`
2. `app.UseResponseWrapperCaching()` — only when caching was enabled

Place it after `UseRouting`, `UseCors`, `UseAuthentication` and `UseAuthorization` and before the endpoints, because the
caching middleware requires that position. Do not also call `UseExceptionHandler()` or `UseOutputCache()`. Calling it
twice has no further effect; calling it without `AddResponseWrapperDefaults` throws.

Because the exception handler is added at this position, exceptions thrown by middleware placed earlier in the pipeline
are not handled by it. If you need the handler first, call `UseExceptionHandler()` yourself at the top and use
`UseResponseWrapperCaching()` instead of `UseResponseWrapperDefaults()`.

## Distributed caching and telemetry

- Cache store: register any `IOutputCacheStore`, for example `services.AddStackExchangeRedisOutputCache(...)` from
  `Microsoft.AspNetCore.OutputCaching.StackExchangeRedis`. See [Caching](caching.md#distributed-cache).
- Telemetry: built into the core package. Add the OpenTelemetry SDK and `AddAspNetCoreInstrumentation()` in the
  application. See [Telemetry](telemetry.md).
- OpenAPI: add the OpenAPI package for your generator. See [OpenAPI](openapi.md).
