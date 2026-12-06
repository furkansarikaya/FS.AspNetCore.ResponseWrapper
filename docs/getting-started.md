# Getting started

## Requirements

- .NET 11 SDK; projects target `net11.0`.
- An ASP.NET Core application using MVC controllers, Minimal APIs, or both.

## Install

```bash
dotnet add package FS.AspNetCore.ResponseWrapper
```

Optional add-ons are separate packages; see the [package table](../README.md#add-on-packages).

## Register the services

```csharp
using FS.AspNetCore.ResponseWrapper;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddResponseWrapper();
```

`AddResponseWrapper` registers:

- the MVC result filter that wraps controller results,
- the Minimal API endpoint filter used by `.WithResponseWrapper()`,
- the scoped `IResponseContext`,
- the `IExceptionHandler` that writes error responses,
- `AddProblemDetails()` (required by `app.UseExceptionHandler()` and used by ProblemDetails mode),
- `TimeProvider.System`, unless you registered your own `TimeProvider`.

It is idempotent: calling it again (for example from an add-on package) only adds configuration. Options can be passed
inline or configured with `services.Configure<ResponseWrapperOptions>(...)`; both are honoured. Invalid options fail at
startup.

```csharp
builder.Services.AddResponseWrapper(
    options =>
    {
        options.ExcludedPaths = ["/health", "/metrics"];
        options.DefaultApiVersion = "2.0";
    },
    errors =>
    {
        errors.NotFoundErrorMessage = "The requested item was not found";
    });
```

All options are listed in [Configuration](configuration.md).

## Build the pipeline

```csharp
var app = builder.Build();

app.UseExceptionHandler();   // first: catches exceptions from everything after it
app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();

app.MapControllers();

app.Run();
```

`app.UseExceptionHandler()` without arguments runs the ResponseWrapper exception handler that `AddResponseWrapper`
registered. Without it, unhandled exceptions are not turned into error envelopes.

When you add [Caching](caching.md), its middleware goes after `UseAuthorization()`:

```
UseExceptionHandler → UseRouting → UseCors → UseAuthentication → UseAuthorization → UseResponseWrapperCaching → endpoints
```

## MVC controllers

Controllers marked with `[ApiController]` — on the class or on the assembly — are wrapped. Nothing changes in the
action code.

```csharp
using FS.AspNetCore.ResponseWrapper.Exceptions;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("api/users")]
public class UsersController(IUserService users) : ControllerBase
{
    [HttpGet("{id:int}")]
    public async Task<UserDto> Get(int id) =>
        await users.FindAsync(id) ?? throw new NotFoundException("User", id);

    [HttpPost]
    public async Task<ActionResult<UserDto>> Create(CreateUserRequest request)
    {
        var user = await users.CreateAsync(request);
        return CreatedAtAction(nameof(Get), new { id = user.Id }, user);
    }
}
```

`GET /api/users/1`:

```json
{
  "success": true,
  "data": { "id": 1, "name": "Ada Lovelace", "email": "ada@example.com" },
  "metadata": {
    "requestId": "0HNQJMBO1BC0H:00000001",
    "timestamp": "2026-12-06T16:06:50.76836Z",
    "executionTimeMs": 10,
    "version": "1.0",
    "correlationId": "044b0e73626c5938ae959d0278b731e7",
    "path": "/api/users/1",
    "method": "GET"
  }
}
```

`POST /api/users` keeps `201 Created` and its `Location` header; only the body becomes an envelope.

`[ApiController]` model validation failures and results such as `NotFound()` or `BadRequest(...)` become error
envelopes:

```json
{
  "success": false,
  "data": null,
  "message": "Validation errors occurred",
  "errors": ["The Name field is required.", "The Email field is not a valid e-mail address."],
  "validationErrors": {
    "Name": ["The Name field is required."],
    "Email": ["The Email field is not a valid e-mail address."]
  },
  "metadata": { "...": "..." },
  "statusCode": "VALIDATION_ERROR"
}
```

To wrap controllers without `[ApiController]` too, set `options.WrapOnlyApiControllers = false`. Razor pages are never
wrapped.

## Minimal APIs

Minimal API endpoints are wrapped only when you opt in with `.WithResponseWrapper()` on the endpoint or on a group:

```csharp
using Microsoft.AspNetCore.Http.HttpResults;   // Results<...>, Ok<T>, NotFound

var orders = app.MapGroup("/orders").WithResponseWrapper();

orders.MapGet("/{id:int}", Results<Ok<Order>, NotFound> (int id) =>
    id == 1 ? TypedResults.Ok(new Order(1, 99.90m)) : TypedResults.NotFound());

orders.MapPost("/", (Order order) => TypedResults.Created($"/orders/{order.Id}", order));

orders.MapGet("/raw", () => new Order(1, 1m)).SkipResponseWrapper();
```

Endpoints returning `Result<T>` produce envelopes even without the filter. See [Minimal APIs](minimal-apis.md).

## Skip wrapping

| To skip | Use |
|---|---|
| A controller or action | `[SkipApiResponseWrapper("reason")]` |
| A Minimal API endpoint inside a wrapped group | `.SkipResponseWrapper()` |
| A path and everything below it | `options.ExcludedPaths = ["/health"]` (whole segments: `/health` does not match `/healthz`) |
| A result or data type | `options.ExcludedTypes = [typeof(MyRawResult)]` (derived types match too) |

`SkipApiResponseWrapperAttribute.Reason` is for readers of the code; it does not change behaviour.

In MVC only object results (`ObjectResult`, `Ok(...)`, a returned object) are wrapped as success envelopes; other action
results — files, streams, redirects, `ContentResult`, custom `ActionResult` types such as `CustomExportResult` — are
written unchanged. In Minimal APIs, file, stream and redirect results pass through.

A controller action may also return Minimal API results (`TypedResults.Ok(...)`, `Results<Ok<T>, NotFound>`, `IResult`).
They follow the Minimal API rules: a result with a value becomes a success envelope with the result's status and
`Location` (`TypedResults.Created`), a status ≥ 400 (`TypedResults.NotFound()`, `TypedResults.Problem(...)`) becomes an
error response, and text, files, redirects and results without a value are written unchanged.

### File downloads

`CustomExportResult` (namespace `FS.AspNetCore.ResponseWrapper.Filters`) writes a byte array as an attachment:

```csharp
[HttpGet("export")]
public IActionResult Export() =>
    new CustomExportResult(csvBytes, "users report.csv", "text/csv");
```

```
HTTP/1.1 200 OK
Content-Type: text/csv
Content-Disposition: attachment; filename="users report.csv"; filename*=UTF-8''users%20report.csv
```

`File(...)` from `ControllerBase` works the same way. `CustomExportResult` implements the marker interface
`ISpecialResult` (namespace `FS.AspNetCore.ResponseWrapper.Filters`). A result that implements it is never wrapped —
neither as a success nor as an error, whatever its status — so your own result types can opt out too:

```csharp
public sealed class LegacyResult(object value) : ObjectResult(value), ISpecialResult;

[HttpGet("legacy")]
public IActionResult Legacy() => new LegacyResult(new { id = 1 }); // {"id":1}, no envelope
```

The same holds for an `IResult` returned from a minimal endpoint with `.WithResponseWrapper()`. To keep a whole
action or data type unwrapped, use `[SkipApiResponseWrapper]` or `ExcludedTypes`.

## Next steps

- [The envelope](envelope.md): set `message`, `statusCode` and `metadata` from your code.
- [Error handling](error-handling.md): exceptions, custom mappings, ProblemDetails mode.
- [Result pattern](result-pattern.md): return failures without throwing.
- [Pagination](pagination.md).
