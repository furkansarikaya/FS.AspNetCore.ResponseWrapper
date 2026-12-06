# FS.AspNetCore.ResponseWrapper.OpenApi

[![NuGet](https://img.shields.io/nuget/v/FS.AspNetCore.ResponseWrapper.OpenApi.svg)](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.OpenApi)
[![Downloads](https://img.shields.io/nuget/dt/FS.AspNetCore.ResponseWrapper.OpenApi.svg)](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.OpenApi)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/LICENSE)

Your API returns `ApiResponse<UserDto>`; your OpenAPI document should say so. This package adds transformers to
`Microsoft.AspNetCore.OpenApi` that document the
[FS.AspNetCore.ResponseWrapper](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper) envelope exactly as the
runtime writes it, so generated clients deserialize the real response.

```bash
dotnet add package FS.AspNetCore.ResponseWrapper.OpenApi
```

## Setup

```csharp
using FS.AspNetCore.ResponseWrapper;
using FS.AspNetCore.ResponseWrapper.OpenApi;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddResponseWrapper();
builder.Services.AddOpenApi();
builder.Services.AddResponseWrapperOpenApi();   // every AddOpenApi(...) document

var app = builder.Build();
app.UseExceptionHandler();
app.MapOpenApi();                               // /openapi/v1.json

app.MapGet("/users/{id:int}", (int id) => new UserDto(id, "Ada Lovelace"))
    .WithResponseWrapper()
    .ProducesProblem(StatusCodes.Status404NotFound);

app.Run();

public record UserDto(int Id, string Name);
```

For one document only: `builder.Services.AddOpenApi("internal", o => o.AddResponseWrapper());`

## What `/openapi/v1.json` contains

`200` points to `ApiResponseOfUserDto`; the declared `404` and an added `500` point to the shared `ApiErrorResponse`.

```json
"ApiResponseOfUserDto": {
  "required": ["success"],
  "type": "object",
  "properties": {
    "success": { "type": "boolean", "description": "Whether the operation succeeded." },
    "data": { "$ref": "#/components/schemas/UserDto" },
    "message": { "type": ["null", "string"], "description": "Human-readable summary of the outcome. Omitted when there is none." },
    "metadata": { "$ref": "#/components/schemas/ResponseMetadata" },
    "statusCode": { "type": ["null", "string"], "description": "Application-specific status code, for example an error code or a workflow state. Not the HTTP status. Omitted when none applies." }
  },
  "description": "Envelope of a successful response: success is true and data holds the payload."
}
```

- Operations are documented as wrapped by the same rule the runtime uses: `[ApiController]`, `.WithResponseWrapper()`,
  `Result<T>` endpoints, minus `.SkipResponseWrapper()` and excluded paths and types.
- Pages become `ApiResponseOfPageOf{Item}` with `data: { items }` and `metadata.pagination`.
- In ProblemDetails mode, errors are documented as `application/problem+json`.
- The Swashbuckle and NSwag packages produce the same shape.

| `ResponseWrapperOpenApiOptions` | Default | Description |
|---|---|---|
| `DocumentServerError` | `true` | Add a 500 error response to wrapped operations that declare none |

Want a UI? [FS.AspNetCore.ResponseWrapper.OpenApi.Scalar](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.OpenApi.Scalar)
maps Scalar over these documents.

## Links

- [OpenAPI in detail](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/openapi.md)
- [FS.AspNetCore.ResponseWrapper](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper#readme), the core package
- [Changelog](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/CHANGELOG.md) · MIT license
