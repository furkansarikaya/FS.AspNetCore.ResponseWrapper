# Examples

Runnable sample: [`samples/FS.AspNetCore.ResponseWrapper.Examples`](../samples/FS.AspNetCore.ResponseWrapper.Examples)
(`dotnet run --project samples/FS.AspNetCore.ResponseWrapper.Examples`, requests in the `.http` file).

## Catalog API (MVC)

Exceptions for unexpected states, `Result<T>` for expected outcomes, a paged list and masked fields.

```csharp
// Program.cs
using FS.AspNetCore.ResponseWrapper;
using FS.AspNetCore.ResponseWrapper.FluentValidation;
using FS.AspNetCore.ResponseWrapper.Transformation;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddResponseWrapper(o =>
{
    o.ExcludedPaths = ["/health"];
    o.MapFluentValidation();
    o.MapException<OutOfStockException>(409, "OUT_OF_STOCK", message: ex => $"{ex.Sku} is out of stock");
});
builder.Services.AddResponseWrapperTransformation(o => o.EnableFieldSelection = true);

var app = builder.Build();
app.UseExceptionHandler();
app.UseAuthorization();
app.MapControllers();
app.MapGet("/health", () => "ok");
app.Run();
```

```csharp
// Models
using FS.AspNetCore.ResponseWrapper.Transformation;

public sealed record ProductDto(int Id, string Sku, string Name, decimal Price);

public sealed class CustomerDto
{
    public int Id { get; init; }
    public string Name { get; init; } = "";
    [Mask(MaskStrategy.Email)] public string Email { get; init; } = "";
    [Mask(MaskStrategy.CreditCard)] public string? CardNumber { get; init; }
}

public sealed class OutOfStockException(string sku) : Exception($"SKU {sku} has no stock")
{
    public string Sku { get; } = sku;
}
```

```csharp
// Controller
using FS.AspNetCore.ResponseWrapper.Context;
using FS.AspNetCore.ResponseWrapper.Errors;
using FS.AspNetCore.ResponseWrapper.Exceptions;
using FS.AspNetCore.ResponseWrapper.Models.Paging;
using Microsoft.AspNetCore.Mvc;

[ApiController]
[Route("api/products")]
public sealed class ProductsController(ICatalog catalog, IResponseContext response) : ControllerBase
{
    [HttpGet]
    public Task<PagedResult<ProductDto>> List(int page = 1, int pageSize = 20) =>
        catalog.GetPageAsync(page, pageSize);                         // data.items + metadata.pagination

    [HttpGet("{id:int}")]
    public async Task<Result<ProductDto>> Get(int id) =>
        await catalog.FindAsync(id) is { } product
            ? product
            : Error.NotFound($"Product {id} does not exist", "PRODUCT_NOT_FOUND");

    [HttpPost]
    public async Task<ActionResult<ProductDto>> Create(CreateProductRequest request)
    {
        if (await catalog.SkuExistsAsync(request.Sku))
        {
            throw new ConflictException($"SKU {request.Sku} already exists");
        }

        var product = await catalog.AddAsync(request);
        response.Message = "Product created";
        response.StatusCode = "PRODUCT_CREATED";
        return CreatedAtAction(nameof(Get), new { id = product.Id }, product);
    }

    [HttpPost("{id:int}/reserve")]
    public async Task<Result> Reserve(int id, int quantity)
    {
        await catalog.ReserveAsync(id, quantity);   // throws OutOfStockException → 409 OUT_OF_STOCK
        return Result.Success().WithMessage("Reserved");
    }
}
```

Responses:

```json
// GET /api/products/99
{
  "success": false,
  "data": null,
  "message": "Product 99 does not exist",
  "errors": ["Product 99 does not exist"],
  "metadata": { "requestId": "0HNQJMBO1BC0P:00000001", "...": "..." },
  "statusCode": "PRODUCT_NOT_FOUND"
}

// POST /api/products/1/reserve?quantity=5 when out of stock
{
  "success": false,
  "data": null,
  "message": "ABC-1 is out of stock",
  "errors": ["ABC-1 is out of stock"],
  "metadata": { "...": "..." },
  "statusCode": "OUT_OF_STOCK"
}

// GET /api/products?page=2&fields=id,name
{
  "success": true,
  "data": { "items": [{ "id": 21, "name": "Keyboard" }, { "id": 22, "name": "Mouse" }] },
  "metadata": { "...": "...", "pagination": { "page": 2, "pageSize": 20, "totalPages": 5, "totalItems": 87, "hasNextPage": true, "hasPreviousPage": true } }
}
```

## Orders API (Minimal APIs)

```csharp
using FS.AspNetCore.ResponseWrapper;
using FS.AspNetCore.ResponseWrapper.Context;
using FS.AspNetCore.ResponseWrapper.Errors;
using Microsoft.AspNetCore.Http.HttpResults;

builder.Services.AddResponseWrapper();
var app = builder.Build();
app.UseExceptionHandler();

var orders = app.MapGroup("/orders").WithResponseWrapper();

orders.MapGet("/", (IOrderStore store, IResponseContext context) =>
{
    var list = store.All();
    context.Message = $"{list.Count} orders";
    return list;
});

orders.MapGet("/{id:int}", Results<Ok<Order>, NotFound> (int id, IOrderStore store) =>
    store.Find(id) is { } order ? TypedResults.Ok(order) : TypedResults.NotFound());

orders.MapPost("/", Result<Order> (CreateOrder command, IOrderStore store) =>
    command.Lines.Count == 0
        ? Error.Validation(new Dictionary<string, string[]> { ["lines"] = ["An order needs at least one line"] })
        : Result<Order>.Success(store.Add(command)).WithHttpStatus(StatusCodes.Status201Created));

orders.MapGet("/{id:int}/invoice.pdf", (int id, IOrderStore store) =>
    TypedResults.File(store.Invoice(id), "application/pdf"));   // files pass through unwrapped
```

## Setting the outcome from a service layer

`IResponseContext` is scoped, so application services can describe the outcome without knowing about HTTP:

```csharp
public sealed class RegistrationService(IUserRepository users, IResponseContext response)
{
    public async Task<UserDto> RegisterAsync(RegisterUser command)
    {
        var user = await users.AddAsync(command);
        response.Message = user.RequiresApproval ? "Registration pending approval" : "Registration complete";
        response.StatusCode = user.RequiresApproval ? "PENDING_APPROVAL" : "REGISTERED";
        response.Metadata["approvalRequired"] = user.RequiresApproval;
        return user.ToDto();
    }
}
```

## Client-side handling (TypeScript)

```ts
interface ApiResponse<T> {
  success: boolean;
  data: T | null;
  message?: string;
  statusCode?: string;
  errors?: string[];
  validationErrors?: Record<string, string[]>;
  metadata: { requestId?: string; correlationId?: string; [key: string]: unknown };
}

class ApiError extends Error {
  constructor(public readonly response: ApiResponse<unknown>, public readonly status: number) {
    super(response.message ?? "Request failed");
  }
}

async function api<T>(input: RequestInfo, init?: RequestInit): Promise<ApiResponse<T>> {
  const res = await fetch(input, init);
  if (res.status === 204) return { success: true, data: null, metadata: {} };
  const body = (await res.json()) as ApiResponse<T>;
  if (!body.success) throw new ApiError(body, res.status);
  return body;
}

try {
  const { data } = await api<Product>("/api/products/1");
} catch (e) {
  if (e instanceof ApiError) {
    switch (e.response.statusCode) {
      case "VALIDATION_ERROR": showFieldErrors(e.response.validationErrors ?? {}); break;
      case "PRODUCT_NOT_FOUND": showNotFound(); break;
      default: showToast(`${e.message} (ref ${e.response.metadata.correlationId})`);
    }
  }
}
```

Branch on `statusCode` (stable, machine-readable), show `message` (client-safe), log `metadata.correlationId` (links to
the server trace).

## Testing your API

Assert on the JSON a client receives, with a fixed clock:

```csharp
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Time.Testing;

public sealed class ProductsApiTests(WebApplicationFactory<Program> factory) : IClassFixture<WebApplicationFactory<Program>>
{
    [Fact]
    public async Task Get_UnknownProduct_ReturnsNotFoundEnvelope()
    {
        var time = new FakeTimeProvider(new DateTimeOffset(2026, 12, 6, 12, 0, 0, TimeSpan.Zero));
        var client = factory.WithWebHostBuilder(b => b.ConfigureServices(s => s.AddSingleton<TimeProvider>(time)))
            .CreateClient();

        var response = await client.GetAsync("/api/products/99");
        var json = await response.Content.ReadFromJsonAsync<JsonElement>();

        Assert.Equal(404, (int)response.StatusCode);
        Assert.False(json.GetProperty("success").GetBoolean());
        Assert.Equal("PRODUCT_NOT_FOUND", json.GetProperty("statusCode").GetString());
        Assert.Equal("2026-12-06T12:00:00Z", json.GetProperty("metadata").GetProperty("timestamp").GetString());
    }
}
```
