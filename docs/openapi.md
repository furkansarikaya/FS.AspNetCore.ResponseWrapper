# OpenAPI

Wrapped endpoints return `ApiResponse<T>`, not `T`. The OpenAPI packages make the generated document say so, for
`Microsoft.AspNetCore.OpenApi`, Swashbuckle and NSwag. All three produce the same shape and use the same rule as the
runtime to decide which operations are wrapped.

| Package | Generator | Registration |
|---|---|---|
| `FS.AspNetCore.ResponseWrapper.OpenApi` | `Microsoft.AspNetCore.OpenApi` 11 | `AddResponseWrapperOpenApi()` or `OpenApiOptions.AddResponseWrapper()` |
| `FS.AspNetCore.ResponseWrapper.OpenApi.Scalar` | Scalar 3 UI over the package above | `MapResponseWrapperScalar()` |
| `FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle` | Swashbuckle.AspNetCore 11 | `AddResponseWrapperSwashbuckle()` |
| `FS.AspNetCore.ResponseWrapper.OpenApi.NSwag` | NSwag 14 | `AddResponseWrapperNSwag()` + `settings.AddResponseWrapper(sp)` |

## Microsoft.AspNetCore.OpenApi

```csharp
builder.Services.AddResponseWrapper();
builder.Services.AddOpenApi();
builder.Services.AddResponseWrapperOpenApi();          // every AddOpenApi(...) document

var app = builder.Build();
app.UseExceptionHandler();
app.MapOpenApi();                                       // /openapi/v1.json
app.MapControllers();
```

To document the envelope in one document only, use the `OpenApiOptions` extension instead:

```csharp
builder.Services.AddOpenApi("internal", o => o.AddResponseWrapper());
```

### Scalar

```csharp
builder.Services.AddResponseWrapperOpenApi();

app.MapOpenApi();
app.MapResponseWrapperScalar();                         // /scalar/{documentName}
app.MapResponseWrapperScalar("/docs", o => o.WithTitle("Orders API"));
```

`MapResponseWrapperScalar(endpointPrefix = "/scalar", configure)` keeps your title and route; Scalar appends the document
name to the prefix. The default prefix is the constant `ResponseWrapperScalarExtensions.DefaultEndpointPrefix`
(namespace `FS.AspNetCore.ResponseWrapper.OpenApi.Scalar`). `configure` runs after the package defaults, so it can
override them. `ScalarOptions.WithResponseWrapperDefaults()` applies the package defaults (C# `HttpClient` snippets,
schema properties in declaration order) when you call `MapScalarApiReference` yourself.

## Swashbuckle

```csharp
builder.Services.AddResponseWrapper();
builder.Services.AddEndpointsApiExplorer();              // needed without controllers; AddControllers() registers it
builder.Services.AddSwaggerGen();
builder.Services.AddResponseWrapperSwashbuckle();

app.UseSwagger();
app.UseSwaggerUI();
```

`AddResponseWrapperSwashbuckle()` adds an operation filter to `SwaggerGenOptions`, so it applies to every Swagger
document. Calling it again only adds configuration.

## NSwag

```csharp
builder.Services.AddResponseWrapper();
builder.Services.AddEndpointsApiExplorer();              // needed without controllers; AddControllers() registers it
builder.Services.AddResponseWrapperNSwag();
builder.Services.AddOpenApiDocument((settings, sp) => settings.AddResponseWrapper(sp));

app.UseOpenApi();
app.UseSwaggerUi();
```

`settings.AddResponseWrapper(sp)` adds the envelope operation processor and the document processor that removes the
components replaced responses left behind, once per settings; call it in every `AddOpenApiDocument` that should show the
envelope. `AddResponseWrapperNSwag()` only registers the options below; without it the defaults apply.

Document generation throws `InvalidOperationException` if `AddResponseWrapper()` was not called.

## What the document contains

**Which operations are wrapped.** The packages call `ResponseWrapperEndpoints.IsWrapped(...)`, the rule the runtime uses:
`[ApiController]` actions (every action when `WrapOnlyApiControllers = false`), minimal endpoints with
`.WithResponseWrapper()` or a `Result`/`Result<T>` return type, minus `[SkipApiResponseWrapper]` / `.SkipResponseWrapper()`.
`ExcludedPaths` (through `ResponseWrapperEndpoints.IsExcludedPath`), `ExcludedTypes`, `WrapSuccessResponses`,
`WrapErrorResponses` and `ErrorFormat` are applied on top.
Operations that are not wrapped are left exactly as the generator produced them, with one exception: an operation that
returns the non-generic `Result` answers `204` without a body when its success is not wrapped
(`WrapSuccessResponses = false`, `.SkipResponseWrapper()`, an excluded path), so its `200` is documented as `204 No Content`.

**Success responses.** `T` becomes a component named `ApiResponseOf{T}`, for example `ApiResponseOfUserDto`,
`ApiResponseOfListOfUserDto`:

```json
"ApiResponseOfUserDto": {
  "required": [ "success" ],
  "type": "object",
  "description": "Envelope of a successful response: success is true and data holds the payload.",
  "properties": {
    "success": { "type": "boolean", "description": "Whether the operation succeeded." },
    "data": { "$ref": "#/components/schemas/UserDto" },
    "message": { "type": [ "null", "string" ], "description": "Human-readable summary of the outcome. Omitted when there is none." },
    "metadata": { "$ref": "#/components/schemas/ResponseMetadata" },
    "statusCode": { "type": [ "null", "string" ], "description": "Application-specific status code, ... Not the HTTP status. Omitted when none applies." }
  }
}
```

Properties follow the runtime's serialization order. The three packages write the same components with the same
descriptions; what differs is forced by the generator: OpenAPI 3.0 (Swashbuckle, NSwag) spells nullable as
`"nullable": true` and an optional reference as `allOf` + `nullable` where 3.1 uses `"type": [ "null", ... ]` and
`oneOf`; a `$ref` cannot carry a description in 3.0, so `data` and `metadata` are described by the component they point
to; names of user types (and of the generic types built from them) and the schemas of user types follow each generator.
An operation that returns the non-generic `Result` is documented as `ApiResponseOfVoid` (`data` is always null).
Typed HTTP results are documented by what they declare, for minimal endpoints and MVC actions alike: `Ok<T>`,
`Created<T>` and the value cases of `Results<...>` become `ApiResponseOf{T}` with their status, their error cases
(`NotFound`, `Conflict<T>`) become error responses, `NoContent` stays a `204` without a body. An operation that returns
plain `IResult` declares no value type: its `200` is documented as `ApiResponseOfObject`, whose `data` is any value.
The envelope is always JSON: a `text/plain` media type the generator listed for the response (a `string` result, MVC's
string formatter) is dropped, and `application/json` is used when nothing else is left. Responses the framework writes
as they are stay as the generator documented them: declared action or HTTP result types (`FileContentResult`,
`FileStreamResult`, ...) and `Stream`.

Page types (`IPagedResult<T>`, strict duck-typed pages, `MapPagination` sources — decided by
`ResponseWrapperEndpoints.GetPageItemType`) become `ApiResponseOfPageOf{Item}` with `data: { items: Item[] }` and the
paging values under `metadata.pagination`. `ResponseMetadata`, `PaginationMetadata` and `QueryMetadata` are shared
components. Property names follow the application's JSON naming policy.

**Error responses.** Every declared response with status ≥ 400 (`[ProducesResponseType(404)]`, `.ProducesProblem(404)`,
`.ProducesValidationProblem()`) uses the shared `ApiErrorResponse` component: `success`, `data`, `message`, `errors`, `validationErrors`, `metadata`,
`statusCode`. `data` is null, or the body of an error result that is neither a message nor problem details
(`Conflict(order)`), so it is documented without a type. With `ErrorFormat = ErrorResponseFormat.ProblemDetails`, errors
are documented as `application/problem+json` with the framework's `ProblemDetails` schema plus the extensions the runtime
writes: `code`, `requestId`, `correlationId`, `errors`, `traceId`. A 400 or 422 is
`oneOf: [HttpValidationProblemDetails, ProblemDetails]`: a validation failure writes `errors` as field → messages, any
other error (`BadRequestException`, `BadRequest("message")`) as an array of messages. An error response declared with a
body type of its own (`[ProducesResponseType<Order>(409)]`) keeps the generator's schema in this format, because the
runtime writes that body unchanged.

**Server errors.** Wrapped operations that declare no 500 get one with the error schema. Turn it off per package:

```csharp
builder.Services.AddResponseWrapperOpenApi(o => o.DocumentServerError = false);
```

| Option (`ResponseWrapperOpenApiOptions`) | Default | Meaning |
|---|---|---|
| `DocumentServerError` | `true` | Add a 500 error response to wrapped operations that don't declare one |

Each package has its own options class with this property, in its own namespace:
`FS.AspNetCore.ResponseWrapper.OpenApi`, `FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle` and
`FS.AspNetCore.ResponseWrapper.OpenApi.NSwag`. Configure it through the package's `AddResponseWrapper...(o => ...)`
method or `services.Configure<ResponseWrapperOpenApiOptions>(...)` with the matching namespace.

## Notes

- Shared components (`ResponseMetadata`, `ApiResponseOf{T}`, ...) are written once per document, so they use one property naming policy: Microsoft.AspNetCore.OpenApi follows the minimal API (`Http.Json`) `JsonOptions`, Swashbuckle follows the options it generates every schema with (MVC `JsonOptions` when MVC is registered, else `Http.Json`), and NSwag follows whichever options the first operation that needs the component uses (MVC for controllers, `Http.Json` for minimal endpoints). If MVC and minimal endpoints use different naming policies, the components match only one of them.
- The component names `ApiErrorResponse`, `ResponseMetadata`, `PaginationMetadata`, `QueryMetadata` and
  `ApiResponseOf…` belong to the envelope. An application type that the generator names the same way collides with
  them: Microsoft.AspNetCore.OpenApi documents it with the envelope's schema, Swashbuckle fails to generate the document
  (duplicate schema id) and NSwag gives the application's type another name (`PaginationMetadata2`). Give such types a
  different schema id (`OpenApiOptions.CreateSchemaReferenceId`, Swashbuckle's `CustomSchemaIds`) or rename them.
- NSwag support is for OpenAPI 3 documents (`AddOpenApiDocument`); a Swagger 2 document is not post-processed for unreferenced components.
- Declare error responses on your endpoints (`[ProducesResponseType]`, `.ProducesProblem()`); the packages wrap what is
  declared and add only the 500. A `Result<T>` endpoint reports `200 → T` through ApiExplorer; add the error statuses it
  can return yourself.
- Schemas the generator described only for a response the envelope replaced (for example `PagedResultOfUserDto`, the CLR
  shape of `ApiResponse<T>`, `ProblemDetails` while errors are the envelope) are removed from `components` when nothing
  else references them.
- An action that returns `ApiResponse<T>` itself is written as-is by the runtime: it is documented as `ApiResponseOf{T}`
  with `data` of type `T`, never reshaped into `{ items }`, even when `T` is a page. A type derived from `ApiResponse<T>`
  that adds members of its own is written with those members, so it gets a component under the generator's name for
  the type: `allOf` of `ApiResponseOf{T}` and an object with the added members (described as the generator describes
  them):

  ```json
  "TaggedEnvelope": {
    "allOf": [
      { "$ref": "#/components/schemas/ApiResponseOfUserDto" },
      { "type": "object", "properties": { "tag": { "type": "string" } } }
    ]
  }
  ```
