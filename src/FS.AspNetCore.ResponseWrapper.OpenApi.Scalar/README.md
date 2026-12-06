# FS.AspNetCore.ResponseWrapper.OpenApi.Scalar

[![NuGet](https://img.shields.io/nuget/v/FS.AspNetCore.ResponseWrapper.OpenApi.Scalar.svg)](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.OpenApi.Scalar)
[![Downloads](https://img.shields.io/nuget/dt/FS.AspNetCore.ResponseWrapper.OpenApi.Scalar.svg)](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.OpenApi.Scalar)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/LICENSE)

A [Scalar](https://scalar.com) API reference that shows the
[FS.AspNetCore.ResponseWrapper](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper) envelope your API really
returns. One call on top of
[FS.AspNetCore.ResponseWrapper.OpenApi](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.OpenApi), which this
package brings in.

```bash
dotnet add package FS.AspNetCore.ResponseWrapper.OpenApi.Scalar
```

## Setup

```csharp
using FS.AspNetCore.ResponseWrapper;
using FS.AspNetCore.ResponseWrapper.OpenApi;
using FS.AspNetCore.ResponseWrapper.OpenApi.Scalar;
using Scalar.AspNetCore;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddResponseWrapper();
builder.Services.AddOpenApi();
builder.Services.AddResponseWrapperOpenApi();

var app = builder.Build();
app.UseExceptionHandler();
app.MapOpenApi();                    // /openapi/v1.json
app.MapResponseWrapperScalar();      // /scalar/v1

app.MapGet("/users/{id:int}", (int id) => new UserDto(id, "Ada Lovelace")).WithResponseWrapper();

app.Run();

public record UserDto(int Id, string Name);
```

Open `/scalar/v1`. `GET /users/{id}` is documented with the `ApiResponseOfUserDto` schema (`success`, `data`,
`message`, `statusCode`, `metadata`) and a `500` with `ApiErrorResponse`, the same JSON the endpoint returns:

```json
{
  "success": true,
  "data": { "id": 1, "name": "Ada Lovelace" },
  "metadata": { "requestId": "...", "timestamp": "...", "correlationId": "...", "...": "..." }
}
```

## Options

```csharp
app.MapResponseWrapperScalar("/docs", o => o.WithTitle("Orders API"));   // /docs/v1, your title
```

Mapping Scalar yourself instead? `app.MapScalarApiReference(o => o.WithResponseWrapperDefaults())` applies the same
defaults.

| API | Description |
|---|---|
| `MapResponseWrapperScalar(endpointPrefix = "/scalar", configure)` | Maps Scalar; the document name is appended to the prefix |
| `ScalarOptions.WithResponseWrapperDefaults()` | C# `HttpClient` snippets, schema properties in declaration order |

The defaults never overwrite your title or route.

## Links

- [OpenAPI and Scalar in detail](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/openapi.md#scalar)
- [FS.AspNetCore.ResponseWrapper](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper#readme), the core package
- [Changelog](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/CHANGELOG.md) · MIT license
