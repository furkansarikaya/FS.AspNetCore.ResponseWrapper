# Error handling

Every error path produces the same response shape:

| Source | Example |
|---|---|
| Unhandled exception | `throw new NotFoundException("User", id)` |
| `Result` / `Result<T>` failure | `return Error.NotFound("...")` |
| MVC result with status ≥ 400 | `NotFound()`, `BadRequest("...")`, `Problem(...)`, `StatusCode(503)` |
| `[ApiController]` model validation | automatic 400 |
| Minimal API error result | `TypedResults.NotFound()`, `TypedResults.ValidationProblem(...)` |

## Setup

```csharp
builder.Services.AddResponseWrapper();

var app = builder.Build();
app.UseExceptionHandler();   // first middleware
```

`AddResponseWrapper` registers an `IExceptionHandler` and calls `AddProblemDetails()`. `app.UseExceptionHandler()`
activates it. Nothing is written if the response has already started (for example, a streamed response that fails
half-way); the handler logs a warning and leaves the exception to the framework.

## The error envelope

```json
{
  "success": false,
  "data": null,
  "message": "The request conflicts with the current state of the resource",
  "errors": ["Email ada@example.com is already registered"],
  "metadata": {
    "requestId": "0HNQJMBO1BC0R:00000001",
    "timestamp": "2026-12-06T16:06:51.321443Z",
    "executionTimeMs": 0,
    "version": "1.0",
    "correlationId": "648887c7d89ceb9c166862b36749046e",
    "path": "/api/users/conflict",
    "method": "GET"
  },
  "statusCode": "CONFLICT"
}
```

- `message` — client-safe text. For domain exceptions it is the configured message for the status
  ([ErrorMessageConfiguration](configuration.md#errormessageconfiguration)); the exception text goes to `errors`.
- `statusCode` — the error code: the exception's own `Code`, else the registered code, else a default per status
  (`BAD_REQUEST`, `NOT_FOUND`, `HTTP_402`, ...).
- `errors` — the detail messages, or the field messages flattened.
- `validationErrors` — field → messages, for validation failures only.
- `metadata` — the same request metadata as success responses (no `pagination`; `IResponseContext` is not applied).

The error envelope of an exception thrown by an MVC action is serialized with MVC's `JsonOptions`
(`AddControllers().AddJsonOptions(...)`), like its success envelopes; other endpoints use the Minimal API `JsonOptions`.

## Built-in exceptions

Namespace `FS.AspNetCore.ResponseWrapper.Exceptions`. All derive from `ApplicationExceptionBase`, which carries an
optional `Code`.

| Exception | Status | Default code | `message` | `errors` |
|---|---|---|---|---|
| `ValidationException` | 400 | `VALIDATION_ERROR` | `message` passed with field errors, else configured validation message | field messages; also `validationErrors` |
| `BadRequestException` | 400 | `BAD_REQUEST` | exception message | exception message |
| `BusinessException` | 400 | `BUSINESS_RULE_VIOLATION` | configured business-rule message | exception message |
| `UnauthorizedException` | 401 | `UNAUTHORIZED` | configured 401 message | exception message |
| `ForbiddenAccessException` | 403 | `FORBIDDEN` | configured 403 message | exception message |
| `NotFoundException` | 404 | `NOT_FOUND` | configured 404 message | exception message |
| `TimeoutException` | 408 | `TIMEOUT` | configured 408 message | exception message |
| `ConflictException` | 409 | `CONFLICT` | configured 409 message | exception message |
| `TooManyRequestsException` | 429 | `TOO_MANY_REQUESTS` | configured 429 message | exception message |
| `ServiceUnavailableException` | 503 | `SERVICE_UNAVAILABLE` | configured 503 message | exception message |
| `CustomHttpStatusException` | `HttpStatusCode` | given code, else `HTTP_{status}` | exception message | exception message |

```csharp
throw new NotFoundException("User", 42);                        // "User (42) was not found."
throw new BusinessException("Credit limit exceeded", "CREDIT_LIMIT");
throw new ValidationException(new Dictionary<string, string[]>
{
    ["email"] = ["Email is already taken"],
});
throw new CustomHttpStatusException("Payment required", 402, "PAYMENT_REQUIRED");
```

Every exception has constructors with an optional `code` (it replaces the default code); all except `ValidationException`
also take an inner exception.
`NotFoundException(name, key)` builds the text `"{name} ({key}) was not found."`. `CustomHttpStatusException` takes an
error status, 400–599 (the same range as `MapException` and `Error.Custom`); any other value throws
`ArgumentOutOfRangeException` when the exception is constructed.

### Your own exceptions

Derive from a built-in exception to inherit its mapping; the most derived registered type wins, so the base mapping
applies:

```csharp
public sealed class QuotaExceededException(int limit)
    : ConflictException($"Monthly quota of {limit} exports reached", "QUOTA_EXCEEDED");
```

```json
{
  "success": false,
  "data": null,
  "message": "The request conflicts with the current state of the resource",
  "errors": ["Monthly quota of 100 exports reached"],
  "metadata": { "...": "..." },
  "statusCode": "QUOTA_EXCEEDED"
}
```

Deriving from `ApplicationExceptionBase` directly gives an exception a `Code` but no status: until it is registered
with `MapException<T>`, it is an unknown exception — `500`, the generic message, its own code:

```csharp
public sealed class TenantMismatchException(string tenant)
    : ApplicationExceptionBase($"Tenant {tenant} does not own this resource", "TENANT_MISMATCH");
```

```json
{
  "success": false,
  "data": null,
  "message": "An unexpected error occurred",
  "errors": ["An unexpected error occurred"],
  "metadata": { "...": "..." },
  "statusCode": "TENANT_MISMATCH"
}
```

`options.MapException<TenantMismatchException>(403)` turns it into a 403 with `statusCode: "TENANT_MISMATCH"` and the
configured 403 message; add `exposeMessage: true` to show the exception text.

### System exceptions

Messages of framework exceptions can contain paths, host names or SQL, so they are never shown:

| Exception | Status | Code |
|---|---|---|
| `UnauthorizedAccessException` | 401 | `UNAUTHORIZED` |
| `BadHttpRequestException` (and Kestrel's) | its `StatusCode` when 4xx, else 400 | default code of the status (`BAD_REQUEST`, `HTTP_413`...) |
| `ArgumentException` (and derived) | 500 | `INVALID_ARGUMENT` |
| `InvalidOperationException` | 500 | `INVALID_OPERATION` |
| `NotSupportedException` | 500 | `NOT_SUPPORTED` |
| `System.TimeoutException` | 500 | `TIMEOUT` |
| `ApplicationException` | 500 | `APPLICATION_ERROR` |
| anything else | 500 | `INTERNAL_ERROR` |

`BadHttpRequestException` is the server's verdict on a bad request: Kestrel throws it when an action reads a body over
`MaxRequestBodySize` (413) or a malformed request, and minimal APIs throw it for binding failures when
`RouteHandlerOptions.ThrowOnBadRequest` is set. It is a client error with the configured message for its status.

A 500 response never contains exception text:

```json
{
  "success": false,
  "data": null,
  "message": "An unexpected error occurred",
  "errors": ["An unexpected error occurred"],
  "metadata": { "...": "..." },
  "statusCode": "INVALID_OPERATION"
}
```

The exception, with its stack trace, is logged at `Error` level. 4xx exceptions are logged at `Debug`.

### `AggregateException`

Blocking on a task (`task.Result`, `task.Wait()`) throws an `AggregateException` around the real failure. When it holds
exactly one exception — at any nesting depth (`Flatten()`) — the response is described as that inner exception, so a
`NotFoundException` behind `.Result` is still a 404 `NOT_FOUND`. An `AggregateException` with several inner exceptions
has no single status and is a 500 `INTERNAL_ERROR`.

## Custom mappings

Register your own exception types — or change built-in ones — on the options:

```csharp
builder.Services.AddResponseWrapper(options =>
{
    // Own exception, message built from the exception
    options.MapException<PaymentDeclinedException>(402, "PAYMENT_DECLINED",
        message: ex => $"Payment declined: {ex.Reason}");

    // Framework exception to 404 with the default code (NOT_FOUND) and message
    options.MapException<KeyNotFoundException>(404);

    // Show the exception message (only for exceptions whose text is written for clients)
    options.MapException<DomainRuleException>(422, "DOMAIN_RULE", exposeMessage: true);

    // Field-level errors
    options.MapException<ImportException>(400, "IMPORT_FAILED",
        validationErrors: ex => ex.Errors);
});
```

```json
{
  "success": false,
  "data": null,
  "message": "Payment declined: insufficient funds",
  "errors": ["Payment declined: insufficient funds"],
  "metadata": { "...": "..." },
  "statusCode": "PAYMENT_DECLINED"
}
```

| Parameter | Meaning |
|---|---|
| `httpStatus` | 400–599 |
| `code` | default `statusCode`; an `ApplicationExceptionBase.Code` on the instance wins; `null` uses the default code of the status |
| `message` | builds the client message from the exception |
| `exposeMessage` | use `Exception.Message` as message and error; leave `false` for exceptions that may carry internal details |
| `validationErrors` | field → messages, written to `validationErrors` |

Resolution walks the exception's type hierarchy: the most derived registered type wins, so a mapping for
`ArgumentNullException` is preferred over the built-in `ArgumentException` mapping. The result is cached per exception
type. Registering a type again replaces its mapping.

### Exception data keys

Exceptions you cannot change can still steer the response through `Exception.Data`:

| Key | Effect |
|---|---|
| `Data["ErrorCode"] = "MY_CODE"` | sets `statusCode` |
| `Data["ExposeMessage"] = true` | uses the exception message as `message`; a 5xx status becomes 400 |

## Validation

### `[ApiController]` model validation

Model-state errors become a 400 error envelope with `validationErrors`, `statusCode: "VALIDATION_ERROR"` and the
configured validation message.

### `ValidationException`

```csharp
throw new ValidationException(new Dictionary<string, string[]>
{
    ["email"] = ["Email is already taken"],
});

// or property/message pairs, grouped by property
throw new ValidationException([new KeyValuePair<string, string>("email", "Email is already taken")]);

// or a single message without field errors
throw new ValidationException("Email is invalid");
```

`message` is the configured validation message. The field messages, or the single message, go to `errors`:

```json
{
  "success": false,
  "data": null,
  "message": "Validation errors occurred",
  "errors": ["Email is invalid"],
  "metadata": { "...": "..." },
  "statusCode": "VALIDATION_ERROR"
}
```

To return your own message with field errors, pass it as the second argument; it replaces the configured validation
message (ProblemDetails `title` in [ProblemDetails mode](#problemdetails-mode)):

```csharp
throw new ValidationException(new Dictionary<string, string[]>
{
    ["email"] = ["Email is already taken"],
}, "Registration failed");
```

```json
{
  "success": false,
  "data": null,
  "message": "Registration failed",
  "errors": ["Email is already taken"],
  "validationErrors": { "email": ["Email is already taken"] },
  "metadata": { "...": "..." },
  "statusCode": "VALIDATION_ERROR"
}
```

`Error.Validation(fieldErrors, message)` from the [Result pattern](result-pattern.md) does the same without throwing.
`ValidationException.Errors` exposes the field dictionary (empty for the single-message constructors).

### FluentValidation

```bash
dotnet add package FS.AspNetCore.ResponseWrapper.FluentValidation
```

```csharp
using FS.AspNetCore.ResponseWrapper.FluentValidation;

// Map FluentValidation.ValidationException (thrown by ValidateAndThrow) to a 400 validation envelope
builder.Services.AddResponseWrapper(options => options.MapFluentValidation());

// Or convert a result yourself
var result = await validator.ValidateAsync(request);
result.ThrowIfInvalid();                       // throws ResponseWrapper's ValidationException
var exception = result.ToValidationException(); // or build it without throwing
var fromList = failures.ToValidationException(); // also on IEnumerable<ValidationFailure>
```

Failures are grouped by `PropertyName`; the field keys are FluentValidation's property names as they are.

```json
{
  "success": false,
  "data": null,
  "message": "Validation errors occurred",
  "errors": ["'Name' must not be empty.", "'Email' is not a valid email address."],
  "validationErrors": {
    "Name": ["'Name' must not be empty."],
    "Email": ["'Email' is not a valid email address."]
  },
  "metadata": { "...": "..." },
  "statusCode": "VALIDATION_ERROR"
}
```

## Error results

MVC results with status ≥ 400 are converted:

| Result | `message` | `data` |
|---|---|---|
| `NotFound()`, `Unauthorized()`, `StatusCode(503)` | configured message for the status | `null` |
| `BadRequest("text")` | `text` | `null` |
| `Problem(detail: "...")` / `ProblemDetails` | `Detail`, else `Title` | `null` |
| `ValidationProblem(...)` | configured validation message (or `Detail`) | `null`, with `validationErrors` |
| `BadRequest(someObject)` | configured message for the status | `someObject` |

Minimal API typed results with status ≥ 400 follow the same rules (see [Minimal APIs](minimal-apis.md)).

## ProblemDetails mode

```csharp
using FS.AspNetCore.ResponseWrapper.Models;   // ErrorResponseFormat

builder.Services.AddResponseWrapper(o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails);
```

Error responses are then RFC 9457 `application/problem+json`, written through `IProblemDetailsService` (so
`AddProblemDetails(o => o.CustomizeProblemDetails = ...)` applies). Success responses keep the envelope. Every error
source — an exception, a `Result` failure, an MVC or minimal API error result — gets the same response: the same
`Content-Type` (`application/problem+json`, without a `charset`) and the same body whatever the `Accept` header, also
for `[ApiController]` actions with an XML output formatter.

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.5",
  "title": "Resource not found",
  "status": 404,
  "code": "NOT_FOUND",
  "requestId": "0HNQJMC1KTOIH:00000001",
  "correlationId": "8f0ede47d58a7e6a2d0a3bdaf86e349b",
  "errors": ["User (9) was not found."],
  "traceId": "00-8f0ede47d58a7e6a2d0a3bdaf86e349b-b2dd6367dd526205-02"
}
```

For validation errors, `errors` is the field dictionary, as in `HttpValidationProblemDetails`:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.1",
  "title": "Validation errors occurred",
  "status": 400,
  "traceId": "00-91b0e08cbd37ff670a21a413c9fd48f2-6e8d1015e538535f-02",
  "code": "VALIDATION_ERROR",
  "requestId": "0HNQJMC1KTOII:00000001",
  "correlationId": "91b0e08cbd37ff670a21a413c9fd48f2",
  "errors": { "email": ["Email is already taken"] }
}
```

An MVC error result whose body is an arbitrary object (`BadRequest(someObject)`) is left as the application wrote it in
this mode, because ProblemDetails has no place for it.

An error result whose body is the application's own `ProblemDetails` (`Problem(...)`, `ValidationProblem(...)`,
`TypedResults.Problem(...)`) keeps its `type`, `instance` and extension members; `title`, `status`, `code`,
`requestId`, `correlationId` and `errors` are ResponseWrapper's, as above.

A `Result` failure maps its overrides onto the ProblemDetails: `WithMessage` sets `title`, `WithStatusCode` sets
`code`, and each `WithMetadata` entry becomes a top-level extension member (`Result<UserDto>.Failure(Error.NotFound("User
9 does not exist", "USER_NOT_FOUND")).WithMetadata("retryable", false)`):

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.5",
  "title": "User 9 does not exist",
  "status": 404,
  "traceId": "00-9cea8c7c950f484dc11980fe3468400f-56c61087e85eb1b9-03",
  "code": "USER_NOT_FOUND",
  "requestId": "0HNQJMVME8LVT:00000001",
  "correlationId": "9cea8c7c950f484dc11980fe3468400f",
  "errors": ["User 9 does not exist"],
  "retryable": false
}
```

A metadata key equal to an existing member (`code`, `errors`, ...) is ignored.

## Endpoints that are not wrapped

Exceptions from endpoints the wrapper does not wrap — a Minimal API endpoint without `.WithResponseWrapper()`, a
controller without `[ApiController]` (while `WrapOnlyApiControllers` is on), a Razor page (whatever the option) — get RFC 9457 ProblemDetails
instead of an envelope. The registry still decides the status and code, so a `NotFoundException` stays a 404:

```json
{
  "type": "https://tools.ietf.org/html/rfc9110#section-15.5.5",
  "title": "Resource not found",
  "status": 404,
  "code": "NOT_FOUND",
  "requestId": "0HNQJMBO1BC1F:00000001",
  "correlationId": "aade44f2c17dd6fd73340374ff575e3e",
  "errors": ["Order (7) was not found."],
  "traceId": "00-aade44f2c17dd6fd73340374ff575e3e-6f78c124fae54059-02"
}
```

Requests that matched no endpoint (failures in middleware or routing) use the configured `ErrorFormat`.

The handler does not handle the exception at all when `WrapErrorResponses` is `false`, the path is in `ExcludedPaths`,
the endpoint has `[SkipApiResponseWrapper]` / `.SkipResponseWrapper()`, or the response has started. The next
`IExceptionHandler`, or the framework's default ProblemDetails response, handles it then.

## Responses the wrapper never sees

Responses that no endpoint produced have no body to wrap and are sent as the framework writes them — status code only:

| Response | Produced by |
|---|---|
| `401` / `403` from `[Authorize]` | the authentication handler's challenge / forbid, before the action runs |
| `404` for an unknown URL | routing (no endpoint matched) |
| `405` for a wrong HTTP method | routing |
| `415`, `413`, ... | other middleware |

To give them a body, add `app.UseStatusCodePages()` (it writes ProblemDetails, because `AddResponseWrapper` registers
`AddProblemDetails()`), or handle the authentication events (`OnChallenge`, `OnForbidden`) yourself. Exceptions thrown
by such middleware still go through `UseExceptionHandler()` and use the configured `ErrorFormat`.

## The obsolete middleware

`GlobalExceptionHandlingMiddleware` still exists, marked `[Obsolete]`, and uses the same writer and the same rules:
exceptions from endpoints that are not wrapped get ProblemDetails with the registry's status and code, as described
[above](#endpoints-that-are-not-wrapped). Remove its registration and call `app.UseExceptionHandler()` instead.
