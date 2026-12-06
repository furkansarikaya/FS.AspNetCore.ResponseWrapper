# FS.AspNetCore.ResponseWrapper documentation

Everything on these pages describes FS.AspNetCore.ResponseWrapper 11.x (`net11.0`). Code samples use the real API and
the JSON shown is what the library writes; if a sample and the library disagree, that is a documentation bug — please
[open an issue](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/issues).

## Start here

| Page | What it covers |
|---|---|
| [Getting started](getting-started.md) | Install, register, pipeline order, MVC and Minimal API basics, skipping and file downloads |
| [The envelope](envelope.md) | Every envelope and metadata field, `message`/`statusCode` precedence, enrichers, metadata providers, transformers |
| [Examples](examples.md) | An MVC and a Minimal API service end to end, a TypeScript client, an API test |

## Core

| Page | What it covers |
|---|---|
| [Configuration](configuration.md) | Every `ResponseWrapperOptions` and `ErrorMessageConfiguration` value with its default, time, logging event ids |
| [Error handling](error-handling.md) | Exceptions, the exception registry, custom mappings, validation, error results, ProblemDetails mode |
| [Result pattern](result-pattern.md) | `Result<T>`, `Result` and `Error`: failures without throwing, envelope overrides, composition |
| [Minimal APIs](minimal-apis.md) | `.WithResponseWrapper()`, typed results, `Results<...>` unions, detecting wrapped endpoints |
| [Pagination](pagination.md) | `IPagedResult<T>`, `MapPagination`, duck-typed pages, pagination without a page type |

## Add-on packages

| Page | What it covers |
|---|---|
| [Transformation](transformation.md) | `[Mask]` strategies and `?fields=` field selection (`FS.AspNetCore.ResponseWrapper.Transformation`) |
| [Caching](caching.md) | Output Caching with fresh metadata on hits, ETags, per-user caching, eviction (`FS.AspNetCore.ResponseWrapper.Caching`) |
| [Extensions](extensions.md) | `Minimal`, `Standard` and `Full` presets in one call (`FS.AspNetCore.ResponseWrapper.Extensions`) |
| [FluentValidation](error-handling.md#fluentvalidation) | `MapFluentValidation()`, `ThrowIfInvalid()`, `ToValidationException()` (`FS.AspNetCore.ResponseWrapper.FluentValidation`) |

## OpenAPI

| Page | What it covers |
|---|---|
| [OpenAPI](openapi.md) | Envelope schemas for Microsoft.AspNetCore.OpenApi, Scalar, Swashbuckle and NSwag; what the document contains |

## Operations

| Page | What it covers |
|---|---|
| [Telemetry](telemetry.md) | Span and metric tags on ASP.NET Core's server telemetry, correlation id and trace id |
| [Troubleshooting](troubleshooting.md) | Symptoms and fixes: responses not wrapped, missing messages, startup validation errors, caching |

## Upgrading

| Page | What it covers |
|---|---|
| [Upgrading to 11.0](migration/upgrading-to-11.md) | Every breaking change from 10.x, removed and renamed APIs, a checklist |
