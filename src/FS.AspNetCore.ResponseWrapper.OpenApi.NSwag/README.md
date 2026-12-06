# FS.AspNetCore.ResponseWrapper.OpenApi.NSwag

[![NuGet](https://img.shields.io/nuget/v/FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.svg)](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.OpenApi.NSwag)
[![Downloads](https://img.shields.io/nuget/dt/FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.svg)](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.OpenApi.NSwag)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/LICENSE)

NSwag documents that match what your
[FS.AspNetCore.ResponseWrapper](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper) API returns. Without it,
NSwag documents `UserDto` while the client receives `{ success, data, metadata }`. With it, the document, Swagger UI
and every generated client see the envelope. For NSwag 14.

```bash
dotnet add package FS.AspNetCore.ResponseWrapper.OpenApi.NSwag
```

## Setup

```csharp
using FS.AspNetCore.ResponseWrapper;
using FS.AspNetCore.ResponseWrapper.OpenApi.NSwag;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddResponseWrapper();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddResponseWrapperNSwag();
builder.Services.AddOpenApiDocument((settings, sp) => settings.AddResponseWrapper(sp));

var app = builder.Build();
app.UseExceptionHandler();
app.UseOpenApi();                    // /swagger/v1/swagger.json
app.UseSwaggerUi();                  // /swagger

app.MapGet("/users/{id:int}", (int id) => new UserDto(id, "Ada Lovelace"))
    .WithResponseWrapper()
    .ProducesProblem(StatusCodes.Status404NotFound);

app.Run();

public record UserDto(int Id, string Name);
```

`AddEndpointsApiExplorer()` is needed when the application has no controllers (`AddControllers()` registers it).

## What `/swagger/v1/swagger.json` contains

`200` points to `ApiResponseOfUserDto`; the declared `404` and an added `500` point to the shared `ApiErrorResponse`.

```json
"ApiResponseOfUserDto": {
  "type": "object",
  "description": "Envelope of a successful response: success is true and data holds the payload.",
  "required": ["success"],
  "properties": {
    "success": { "type": "boolean", "description": "Whether the operation succeeded." },
    "data": { "$ref": "#/components/schemas/UserDto" },
    "message": { "type": "string", "description": "Human-readable summary of the outcome. Omitted when there is none.", "nullable": true },
    "metadata": { "$ref": "#/components/schemas/ResponseMetadata" },
    "statusCode": { "type": "string", "description": "Application-specific status code, for example an error code or a workflow state. Not the HTTP status. Omitted when none applies.", "nullable": true }
  }
}
```

- Operations are documented as wrapped by the same rule the runtime uses: `[ApiController]`, `.WithResponseWrapper()`,
  `Result<T>` endpoints, minus `.SkipResponseWrapper()` and excluded paths and types.
- Pages become `ApiResponseOfPageOf{Item}` with `data: { items }` and `metadata.pagination`.
- In ProblemDetails mode, errors are documented as `application/problem+json`.
- The OpenApi and Swashbuckle packages produce the same shape.

| `ResponseWrapperOpenApiOptions` | Default | Description |
|---|---|---|
| `DocumentServerError` | `true` | Add a 500 error response to wrapped operations that declare none |

```csharp
builder.Services.AddResponseWrapperNSwag(o => o.DocumentServerError = false);
```

## Links

- [OpenAPI in detail](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/openapi.md#nswag)
- [FS.AspNetCore.ResponseWrapper](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper#readme), the core package
- [Changelog](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/CHANGELOG.md) · MIT license
