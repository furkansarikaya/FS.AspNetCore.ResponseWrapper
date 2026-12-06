# FS.AspNetCore.ResponseWrapper.FluentValidation

[![NuGet](https://img.shields.io/nuget/v/FS.AspNetCore.ResponseWrapper.FluentValidation.svg)](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.FluentValidation)
[![Downloads](https://img.shields.io/nuget/dt/FS.AspNetCore.ResponseWrapper.FluentValidation.svg)](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.FluentValidation)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/LICENSE)

FluentValidation failures as [FS.AspNetCore.ResponseWrapper](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper)
error envelopes: a 400 with every field error, the same shape as `[ApiController]` model validation. One line of setup.

```bash
dotnet add package FS.AspNetCore.ResponseWrapper.FluentValidation
```

## Setup

```csharp
using FluentValidation;
using FS.AspNetCore.ResponseWrapper;
using FS.AspNetCore.ResponseWrapper.FluentValidation;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddResponseWrapper(options => options.MapFluentValidation());
builder.Services.AddScoped<IValidator<CreateUser>, CreateUserValidator>();

var app = builder.Build();
app.UseExceptionHandler();

app.MapPost("/users", (CreateUser user, IValidator<CreateUser> validator) =>
{
    validator.ValidateAndThrow(user);   // FluentValidation.ValidationException → 400 envelope
    return TypedResults.Created($"/users/{user.Email}", user);
}).WithResponseWrapper();

app.Run();

public record CreateUser(string Name, string Email);

public sealed class CreateUserValidator : AbstractValidator<CreateUser>
{
    public CreateUserValidator()
    {
        RuleFor(x => x.Name).NotEmpty();
        RuleFor(x => x.Email).EmailAddress();
    }
}
```

`POST /users` with `{"name":"","email":"not-an-email"}`:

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
  "metadata": { "requestId": "0HNQJMV0PU5EU:00000001", "...": "..." },
  "statusCode": "VALIDATION_ERROR"
}
```

With `ErrorFormat = ErrorResponseFormat.ProblemDetails` the same failure is written as RFC 9457 ProblemDetails.

## Without throwing FluentValidation's exception

```csharp
var result = await validator.ValidateAsync(request);
result.ThrowIfInvalid();                        // throws ResponseWrapper's ValidationException
var exception = result.ToValidationException(); // or build it without throwing
```

| API | Does |
|---|---|
| `options.MapFluentValidation()` | Registers `FluentValidation.ValidationException` → 400 `VALIDATION_ERROR` with `validationErrors` |
| `ValidationResult.ThrowIfInvalid()` | Throws the core `ValidationException` when the result has errors |
| `ValidationResult.ToValidationException()` | Builds the core `ValidationException` without throwing |
| `IEnumerable<ValidationFailure>.ToValidationException()` | The same, from a list of failures |

## Links

- [Error handling and validation](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/error-handling.md#fluentvalidation)
- [FS.AspNetCore.ResponseWrapper](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper#readme), the core package
- [Changelog](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/CHANGELOG.md) · MIT license
