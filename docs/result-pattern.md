# Result pattern

`Result<T>` and `Result` (namespace `FS.AspNetCore.ResponseWrapper.Errors`) let an action return a failure without
throwing. They produce the same envelopes, status codes and error codes as exceptions, because both go through the same
registry.

```csharp
using FS.AspNetCore.ResponseWrapper.Errors;

[HttpGet("{id:int}")]
public Result<UserDto> Get(int id)
{
    if (users.Find(id) is not { } user)
    {
        return Error.NotFound($"User {id} does not exist", "USER_NOT_FOUND");
    }

    return user;
}
```

`GET /api/users/5`:

```json
{
  "success": false,
  "data": null,
  "message": "User 5 does not exist",
  "errors": ["User 5 does not exist"],
  "metadata": { "...": "..." },
  "statusCode": "USER_NOT_FOUND"
}
```

## When to use it

| | `Result<T>` | Exceptions |
|---|---|---|
| Cost of a failure | about half of a thrown exception (MVC, BenchmarkDotNet over `TestServer`: 13.4 µs vs 28.6 µs per request) | stack unwinding, exception handler |
| Visible in the signature | yes | no |
| Works across layers without changing return types | no | yes |
| Good for | expected outcomes: not found, validation, conflict, rate limits | unexpected failures, deep call stacks, existing code |

Mixing both in one application is fine.

## Creating results

```csharp
Result<UserDto> ok = Result<UserDto>.Success(user);
Result<UserDto> ok2 = user;                                     // implicit
Result<UserDto> failed = Result<UserDto>.Failure(Error.Conflict("Email already registered"));
Result<UserDto> failed2 = Error.Conflict("Email already registered"); // implicit

Result done = Result.Success();                                 // no value: data is null
Result rejected = Error.Forbidden("Only owners can delete projects");
```

## `Error`

| Factory | `ErrorType` | Status | Default code |
|---|---|---|---|
| `Error.Validation(message, code?)` | `Validation` | 400 | `VALIDATION_ERROR` |
| `Error.Validation(fieldErrors, message?)` | `Validation` | 400 | `VALIDATION_ERROR` (+ `validationErrors`) |
| `Error.BadRequest(message, code?)` | `BadRequest` | 400 | `BAD_REQUEST` |
| `Error.Unauthorized(message, code?)` | `Unauthorized` | 401 | `UNAUTHORIZED` |
| `Error.Forbidden(message, code?)` | `Forbidden` | 403 | `FORBIDDEN` |
| `Error.NotFound(message, code?)` | `NotFound` | 404 | `NOT_FOUND` |
| `Error.Timeout(message, code?)` | `Timeout` | 408 | `TIMEOUT` |
| `Error.Conflict(message, code?)` | `Conflict` | 409 | `CONFLICT` |
| `Error.TooManyRequests(message, code?)` | `TooManyRequests` | 429 | `TOO_MANY_REQUESTS` |
| `Error.Failure(message, code?)` | `Failure` | 500 | `INTERNAL_ERROR` |
| `Error.Unavailable(message, code?)` | `Unavailable` | 503 | `SERVICE_UNAVAILABLE` |
| `Error.Custom(httpStatus, message, code?)` | `Failure` | `httpStatus` (400–599) | default for the status, e.g. `HTTP_402` |

The error's message is the envelope `message` and its `errors` entry. Unlike exceptions, `Error` messages are always shown
— they are written by you for the client, including for `Error.Failure`.

Field errors:

```csharp
return Error.Validation(new Dictionary<string, string[]>
{
    ["email"] = ["Email is already taken"],
});
```

```json
{
  "success": false,
  "data": null,
  "message": "Validation errors occurred",
  "errors": ["Email is already taken"],
  "validationErrors": { "email": ["Email is already taken"] },
  "metadata": { "...": "..." },
  "statusCode": "VALIDATION_ERROR"
}
```

An `Error` is an immutable record:

| Property | Content |
|---|---|
| `Type` | the `ErrorType` (`Failure`, `Validation`, `BadRequest`, `NotFound`, `Conflict`, `Unauthorized`, `Forbidden`, `TooManyRequests`, `Timeout`, `Unavailable`) |
| `Message` | the client message; `null` only for `Error.Validation(fieldErrors)` without a message, which then uses the configured validation message |
| `Code` | the code passed to the factory, or `null` for the default |
| `ValidationErrors` | field → messages, only from `Error.Validation(fieldErrors, ...)` |
| `HttpStatus` | the status passed to `Error.Custom`, otherwise `null` (the status comes from the type) |

Change the status — and optionally the code — of an error type for the whole application:

```csharp
builder.Services.AddResponseWrapper(o => o.MapErrorType(ErrorType.Validation, 422, "INVALID_INPUT"));
```

```json
{
  "success": false,
  "data": null,
  "message": "Validation errors occurred",
  "errors": ["Email is already taken"],
  "validationErrors": { "email": ["Email is already taken"] },
  "metadata": { "...": "..." },
  "statusCode": "INVALID_INPUT"
}
```

Without `code`, the type keeps its current code. A code passed to the factory (`Error.NotFound("...", "USER_NOT_FOUND")`)
always wins.

The code of `ErrorType.Validation` is also the code of validation failures that carry their own status:
`[ApiController]` model validation, `ValidationProblem(...)` and `TypedResults.ValidationProblem(...)` answer with
`"statusCode": "INVALID_INPUT"` but keep their status `400`. A thrown `ValidationException` is an exception, not a
`Result` error, and stays `400` with `VALIDATION_ERROR`.

## Envelope fields

`With*` methods return a new result (results are immutable):

| Method | Effect | On failures |
|---|---|---|
| `WithMessage(string)` | envelope `message` | overrides the error message |
| `WithStatusCode(string)` | envelope `statusCode` | overrides the error code |
| `WithMetadata(key, value)` | `metadata.additional[key]` | applied |
| `WithHttpStatus(int)` | HTTP status, 200–299 | throws: a failure takes its status from its error |

```csharp
return Result<JobDto>.Success(job)
    .WithHttpStatus(StatusCodes.Status202Accepted)
    .WithMessage("Import queued")
    .WithMetadata("position", 3);
```

`With*` values have the highest precedence; see [The envelope](envelope.md#setting-message-statuscode-and-metadata).
They can be read back through the `Message`, `StatusCode`, `Metadata` and `HttpStatus` properties.

`WithHttpStatus(204)` sends `204 No Content`; the server drops the body, so the client receives no envelope.

## Composing results

```csharp
public Result<OrderDto> PlaceOrder(PlaceOrderRequest request) =>
    FindCustomer(request.CustomerId)                // Result<Customer>
        .Bind(customer => Reserve(customer, request)) // Result<Reservation>
        .Map(reservation => reservation.ToDto());     // Result<OrderDto>

string text = result.Match(
    onSuccess: order => $"Order {order.Id}",
    onFailure: error => error.Message ?? error.Type.ToString());
```

| Member | Description |
|---|---|
| `IsSuccess`, `IsFailure` | outcome |
| `Value` | the value (`Result<T>` only); throws `InvalidOperationException` on a failure |
| `Error` | the error; throws `InvalidOperationException` on a success |
| `Map(f)` | transforms the value of a success; a failure passes through |
| `Bind(f)` | chains another result-returning step; a failure passes through |
| `Match(onSuccess, onFailure)` | folds both cases to one value |

The non-generic `Result` has the same members without a value: `Map(() => value)` turns a success into a
`Result<TOut>`, `Bind(() => Result)` and `Bind(() => Result<TOut>)` chain the next step, and `Match(() => ..., error =>
...)` folds it.

`Map` and `Bind` keep the `With*` values set so far. After `Bind`, a value set on the next step's result wins for that
field (metadata per key); fields it does not set keep the earlier value:

```csharp
Result<Reservation> result = FindCustomer(id)
    .WithMessage("Customer found")
    .WithMetadata("step", "customer")
    .Bind(c => Reserve(c));            // Reserve returns a success without With* values
// message "Customer found", metadata.additional.step "customer"

Result<Reservation> replaced = FindCustomer(id)
    .WithMessage("Customer found")
    .Bind(c => Reserve(c).WithMessage("Reservation created"));
// message "Reservation created"
```

`WithMessage`, `WithStatusCode` and `WithHttpStatus` describe a success, so when the next step fails they are not
carried over: the error response takes its message, code and status from the `Error`. `WithMetadata` entries are
carried over either way.

## MVC and Minimal APIs

- **MVC**: return `Result<T>`, `Result`, `Task<Result<T>>` or `Task<Result>` from the action. The wrapper unwraps the
  result; it is never serialized as itself, even on excluded paths (then the value is written without an envelope and
  failures become ProblemDetails). A success whose value type is in `ExcludedTypes` is also written as the plain value,
  with the status from `WithHttpStatus`.
- **Minimal APIs**: `Result<T>` implements `IResult`, so it writes an envelope even without `.WithResponseWrapper()`.
  It also implements `IEndpointMetadataProvider`, so OpenAPI documents the endpoint as `200 → T`.

```csharp
app.MapGet("/orders/{id:int}", Result<Order> (int id) =>
    id == 1
        ? Result<Order>.Success(new Order(1, 99.90m)).WithMessage("Order found")
        : Error.NotFound($"Order {id} does not exist", "ORDER_NOT_FOUND"));
```

```json
{
  "success": true,
  "data": { "id": 1, "total": 99.90 },
  "message": "Order found",
  "metadata": { "...": "..." }
}
```

With `ErrorFormat = ProblemDetails`, failures are written as RFC 9457 ProblemDetails like any other error.
