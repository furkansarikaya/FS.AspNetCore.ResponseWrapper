using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.Models.Paging;
using Microsoft.AspNetCore.Mvc;

namespace FS.AspNetCore.ResponseWrapper.Transformation.Tests.Infrastructure;

[System.Text.Json.Serialization.JsonPolymorphic]
[System.Text.Json.Serialization.JsonDerivedType(typeof(Circle), "circle")]
public abstract record Shape(string Name);

public sealed record Circle(string Name, double Radius) : Shape(Name);

public sealed class Address
{
    public string City { get; set; } = "";

    public string Street { get; set; } = "";

    [Mask(MaskStrategy.Partial, KeepLast = 2)]
    public string PostalCode { get; set; } = "";
}

public sealed class Customer
{
    public int Id { get; set; }

    public string Name { get; set; } = "";

    [Mask(MaskStrategy.Email)]
    public string Email { get; set; } = "";

    [Mask]
    public string? Password { get; set; }

    public Address? Address { get; set; }

    public List<string> Tags { get; set; } = [];
}

// The attribute sits on the primary-constructor parameter, as it usually does in records.
public sealed record Card([Mask(MaskStrategy.CreditCard)] string Number, string Holder);

public sealed record Wallet(int Id, List<Card> Cards);

public sealed class Part
{
    public int Id { get; set; }

    public string Name { get; set; } = "";
}

public sealed class DuckPage
{
    public List<Customer> Items { get; set; } = [];
    public int Page { get; set; }
    public int PageSize { get; set; }
    public int TotalPages { get; set; }
    public int TotalItems { get; set; }
    public bool HasNextPage { get; set; }
    public bool HasPreviousPage { get; set; }
}

public sealed class ExternalPage
{
    public Customer[] Rows { get; init; } = [];

    public int Number { get; init; }
}

public static class Samples
{
    public static Customer Ada() => new()
    {
        Id = 1,
        Name = "Ada",
        Email = "ada@example.com",
        Password = "hunter2",
        Address = new Address { City = "London", Street = "St James's Square", PostalCode = "SW1Y4" },
        Tags = ["math", "engines"],
    };

    public static Customer Grace() => new()
    {
        Id = 2,
        Name = "Grace",
        Email = "grace@example.com",
        Password = "cobol",
        Address = new Address { City = "Arlington", Street = "Navy Rd", PostalCode = "22202" },
    };
}

[ApiController]
[Route("api")]
public sealed class TransformationController : ControllerBase
{
    [HttpGet("customer")]
    public Customer Customer() => Samples.Ada();

    [HttpGet("shape")]
    public Shape Shape() => new Circle("wheel", 2);

    [HttpGet("customer-without-address")]
    public Customer CustomerWithoutAddress()
    {
        var customer = Samples.Ada();
        customer.Address = null;
        customer.Password = null;
        return customer;
    }

    [HttpGet("customers")]
    public List<Customer> Customers() => [Samples.Ada(), Samples.Grace()];

    [HttpGet("wallet")]
    public Wallet Wallet() => new(7, [new("4111 1111 1111 1234", "Ada"), new("5500-0000-0000-9876", "Grace")]);

    [HttpGet("part")]
    public Part Part() => new() { Id = 3, Name = "bolt" };

    [HttpGet("customers-by-name")]
    public Dictionary<string, Customer> CustomersByName() => new() { ["ada"] = Samples.Ada() };

    [HttpGet("text")]
    public string Text() => "plain";

    [HttpGet("paged")]
    public PagedResult<Customer> Paged() => new()
    {
        Items = [Samples.Ada(), Samples.Grace()],
        Page = 1,
        PageSize = 2,
        TotalPages = 5,
        TotalItems = 10,
        HasNextPage = true,
    };

    [HttpGet("duck-paged")]
    public DuckPage DuckPaged() => new()
    {
        Items = [Samples.Ada()],
        Page = 2,
        PageSize = 1,
        TotalPages = 3,
        TotalItems = 3,
        HasNextPage = true,
        HasPreviousPage = true,
    };

    [HttpGet("external-page")]
    public ExternalPage External() => new() { Rows = [Samples.Grace()], Number = 4 };
}
