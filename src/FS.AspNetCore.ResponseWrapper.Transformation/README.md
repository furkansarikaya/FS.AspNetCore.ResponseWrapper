# FS.AspNetCore.ResponseWrapper.Transformation

[![NuGet](https://img.shields.io/nuget/v/FS.AspNetCore.ResponseWrapper.Transformation.svg)](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.Transformation)
[![Downloads](https://img.shields.io/nuget/dt/FS.AspNetCore.ResponseWrapper.Transformation.svg)](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper.Transformation)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/LICENSE)

Mask personal data with one attribute and let clients pick the fields they need, for
[FS.AspNetCore.ResponseWrapper](https://www.nuget.org/packages/FS.AspNetCore.ResponseWrapper) APIs. `[Mask]` is a
System.Text.Json contract modifier, so it works in nested objects, collections and records, in MVC and Minimal APIs.

```bash
dotnet add package FS.AspNetCore.ResponseWrapper.Transformation
```

## Setup

```csharp
using FS.AspNetCore.ResponseWrapper;
using FS.AspNetCore.ResponseWrapper.Transformation;

builder.Services.AddResponseWrapper();
builder.Services.AddResponseWrapperTransformation(o => o.EnableFieldSelection = true);

public sealed class Customer
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    [Mask(MaskStrategy.Email)] public string Email { get; init; } = "";
    [Mask(MaskStrategy.Phone)] public string Phone { get; init; } = "";
    [Mask(MaskStrategy.Partial, KeepFirst = 2, KeepLast = 4)] public string Iban { get; init; } = "";
    [Mask] public string? ApiKey { get; init; }
    public Address? Address { get; init; }
}
```

`GET /customers/1`:

```json
{
  "success": true,
  "data": {
    "id": 1,
    "name": "Ada Lovelace",
    "email": "a***@example.com",
    "phone": "+** ** **** **58",
    "iban": "DE****************3000",
    "apiKey": "********",
    "address": { "city": "London", "street": "12 St James's Square" }
  },
  "metadata": { "...": "..." }
}
```

`GET /customers/1?fields=id,name,address.city`:

```json
{
  "success": true,
  "data": { "id": 1, "name": "Ada Lovelace", "address": { "city": "London" } },
  "metadata": { "...": "..." }
}
```

Paths match the serialized names, case-insensitively, and apply to every item of a list or page. `?fields=a..b` gets a
400 `BAD_REQUEST` envelope; `metadata` and error responses are never pruned.

## Masking strategies

| Attribute | Input | Output |
|---|---|---|
| `[Mask]` | `sk_live_123` | `********` (fixed length) |
| `[Mask(MaskStrategy.Email)]` | `john.doe@example.com` | `j***@example.com` |
| `[Mask(MaskStrategy.CreditCard)]` | `4111 1111 1111 1234` | `**** **** **** 1234` |

`[Mask(typeof(MyStrategy))]` plugs in your own `IMaskingStrategy`.

## Options

| `TransformationOptions` | Default | Description |
|---|---|---|
| `EnableFieldSelection` | `false` | Enables `?fields=` |
| `FieldSelectionParameterName` | `"fields"` | Query parameter name |
| `MaxSelectedFields` | `50` | Most paths per request |
| `MaxFieldDepth` | `5` | Most segments in one path |

## Links

- [Masking and field selection in detail](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/docs/transformation.md)
- [FS.AspNetCore.ResponseWrapper](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper#readme), the core package
- [Changelog](https://github.com/furkansarikaya/FS.AspNetCore.ResponseWrapper/blob/main/CHANGELOG.md) · MIT license
