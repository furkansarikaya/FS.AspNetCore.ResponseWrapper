# Transformation: masking and field selection

```bash
dotnet add package FS.AspNetCore.ResponseWrapper.Transformation
```

```csharp
using FS.AspNetCore.ResponseWrapper.Transformation;

builder.Services.AddResponseWrapper();
builder.Services.AddResponseWrapperTransformation(o => o.EnableFieldSelection = true);
```

`AddResponseWrapperTransformation` is idempotent and also honours `services.Configure<TransformationOptions>(...)`.

| Feature | Active when | Applies to |
|---|---|---|
| `[Mask]` | the package is registered | every JSON response written with the host's JSON options (MVC and Minimal APIs, wrapped or not) |
| `?fields=` | `EnableFieldSelection = true` | `data` of wrapped success responses |

## Masking

```csharp
public sealed class UserDto
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    [Mask(MaskStrategy.Email)] public string Email { get; init; } = "";
    [Mask(MaskStrategy.Phone)] public string Phone { get; init; } = "";
    [Mask] public string? ApiKey { get; init; }
    public Address? Address { get; init; }
}
```

```json
{
  "success": true,
  "data": {
    "id": 1,
    "name": "Ada Lovelace",
    "email": "a***@example.com",
    "phone": "+** ** **** **58",
    "apiKey": "********",
    "address": { "city": "London", "street": "12 St James's Square" }
  },
  "metadata": { "...": "..." }
}
```

Masking is a System.Text.Json contract modifier added to the MVC and Minimal API JSON options. It works on nested
objects, collections and records, inside and outside the envelope, and the contract is built once per type. Reading JSON
(model binding) is not affected.

Only those two option instances are modified. JSON written with other `JsonSerializerOptions` is **not** masked — for
example `TypedResults.Json(value, myOptions)` on an endpoint without `.WithResponseWrapper()`, or
`JsonSerializer.Serialize(value)` in your own code:

```csharp
public sealed record Secret([property: Mask] string ApiKey);

var customOptions = new JsonSerializerOptions(JsonSerializerDefaults.Web);
app.MapGet("/keys", () => TypedResults.Json(new Secret("sk_live_123"), customOptions)); // {"apiKey":"sk_live_123"}
app.MapGet("/keys2", () => TypedResults.Ok(new Secret("sk_live_123")));                   // {"apiKey":"********"}
```

Configure serialization through `ConfigureHttpJsonOptions` / `AddJsonOptions` instead of passing options per result.

MVC output formatters that do not write with the masked JSON options — XML (`AddXmlSerializerFormatters()`,
`AddXmlDataContractSerializerFormatters()`), Newtonsoft.Json, a JSON formatter with its own options — decline every type
with a `[Mask]` member anywhere in its declared graph (properties, fields, record parameters, collection elements,
dictionary values). A client asking for `Accept: application/xml` then gets the masked JSON, or `406` when
`ReturnHttpNotAcceptable` is set; it never gets the unmasked values. Types without `[Mask]` members are negotiated as
before. Members typed `object` are not followed: a masked object reached only through one is protected by JSON alone.
On a wrapped endpoint the result's value is re-serialized with the application's options, so it is masked.

### Strategies

| Attribute | Example input | Output |
|---|---|---|
| `[Mask]` / `[Mask(MaskStrategy.Full)]` | `sk_live_123` | `********` (fixed length, hides the length too) |
| `[Mask(MaskStrategy.Partial, KeepFirst = 2, KeepLast = 4)]` | `DE89370400440532013000` | `DE****************3000` |
| `[Mask(MaskStrategy.Email)]` | `john.doe@example.com` | `j***@example.com` |
| `[Mask(MaskStrategy.Phone)]` | `+1 (555) 123-4567` | `+* (***) ***-**67` |
| `[Mask(MaskStrategy.CreditCard)]` | `4111 1111 1111 1234` | `**** **** **** 1234` |
| `[Mask(typeof(MyStrategy))]` | — | whatever `MyStrategy.Mask` returns |

| Property | Default | Meaning |
|---|---|---|
| `MaskCharacter` | `*` | replacement character |
| `KeepFirst` | `0` | leading characters kept (`Partial`) |
| `KeepLast` | `4` (`Partial`, `CreditCard`), `2` (`Phone`) | trailing characters (`Partial`) or digits (`Phone`, `CreditCard`) kept |

`null` values are written as `null`. `Partial` keeps the length; values not longer than the kept characters are masked
entirely. Lengths count UTF-16 code units; a character outside the Basic Multilingual Plane (an emoji) that would be cut
in half by `KeepFirst`, `KeepLast` or `Email`'s first character is masked as a whole. `Phone` and `CreditCard` keep separators such as spaces, `+`, `(`, `)` and `-`.

### Records

Put the attribute on the primary-constructor parameter or on the property:

```csharp
public sealed record Customer(int Id, [Mask(MaskStrategy.Email)] string Email, [property: Mask] string TaxId);
```

### Custom strategies

```csharp
public sealed class LastFourStrategy : IMaskingStrategy
{
    public string Mask(string value) => value.Length <= 4 ? "****" : "…" + value[^4..];
}

public sealed class Account
{
    [Mask(typeof(LastFourStrategy))] public string Iban { get; init; } = "";
}
```

The strategy is taken from the application's services if registered there, otherwise created once with its constructor
dependencies resolved from the services. One instance serves all requests, so it must be thread-safe.

### Only strings

`[Mask]` on a non-string property throws an `InvalidOperationException` naming the property the first time the type is
serialized. Masking a number or object cannot keep its JSON type, and silently skipping it would leak the value. Convert
such values to strings in the DTO if they must be masked.

### Removing a property

To leave a property out of the response entirely, use System.Text.Json's `[JsonIgnore]`.

## Field selection

With `EnableFieldSelection = true`, clients can ask for a subset of `data`:

`GET /api/users/1?fields=id,name,address.city`

```json
{
  "success": true,
  "data": { "id": 1, "name": "Ada Lovelace", "address": { "city": "London" } },
  "metadata": { "...": "..." }
}
```

- Paths are comma-separated and dotted for nested objects. They match the **serialized** property names,
  case-insensitively, so `?fields=Name` and `?fields=name` both work with camelCase output.
- Arrays apply the selection to each element. A page keeps `metadata.pagination` and the selection applies to each item
  (`?fields=name` on a page returns `{ "items": [{ "name": ... }] }`).
- The data is selected after it has been serialized with the endpoint's JSON options, so converters, naming and masking
  are the same as in the full response. A polymorphic declared type is serialized as that type, and metadata
  properties whose names start with `$` (the `$type` discriminator, `$id`, `$ref`) are always kept, so
  `?fields=radius` on a `Shape` returns `{ "$type": "circle", "radius": 2 }`. A discriminator renamed with
  `TypeDiscriminatorPropertyName` (not starting with `$`) must be selected like any other field.
- Unknown fields are ignored: a field can legitimately be absent (a `null` omitted by the serializer, a derived type).
- An empty parameter returns every field.
- A selection is always written as JSON: an MVC output formatter that does not write with the application's JSON
  options (XML, Newtonsoft.Json) declines it, so `Accept: application/xml` with `?fields=` gets the selected fields as
  JSON, or `406` when `ReturnHttpNotAcceptable` is set.
- Only wrapped success responses are affected; `metadata` and error responses are never pruned.

Invalid requests get a 400 `BAD_REQUEST` error envelope:

```json
{
  "success": false,
  "data": null,
  "message": "'fields' contains an invalid field path: 'a..b'.",
  "errors": ["'fields' contains an invalid field path: 'a..b'."],
  "metadata": { "...": "..." },
  "statusCode": "BAD_REQUEST"
}
```

| Rejected | Message |
|---|---|
| empty segments, whitespace | `'fields' contains an invalid field path: '...'.` |
| more than `MaxSelectedFields` paths (repeated parameters count together) | `'fields' can list at most 50 fields.` |
| a path deeper than `MaxFieldDepth` | `'fields' paths can be at most 5 levels deep: '...'.` |

## TransformationOptions

| Option | Default | Description |
|---|---|---|
| `EnableFieldSelection` | `false` | Enables `?fields=`. |
| `FieldSelectionParameterName` | `"fields"` | Query parameter name. |
| `MaxSelectedFields` | `50` | Most paths per request. Must be positive. |
| `MaxFieldDepth` | `5` | Most segments in one path (`a.b.c` is 3). Must be positive. |

Masking has no options: it is active for every `[Mask]` once the package is registered. Invalid options fail at startup.
