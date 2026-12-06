using FS.AspNetCore.ResponseWrapper.Extensibility;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.Models.Paging;
using Microsoft.AspNetCore.Http;

namespace FS.AspNetCore.ResponseWrapper.IntegrationTests.Infrastructure;

public sealed class MessageEnricher(string message) : IResponseEnricher
{
    public int Order => 0;

    public Task EnrichAsync<T>(ApiResponse<T> response, HttpContext context)
    {
        response.Message = message;
        return Task.CompletedTask;
    }
}

public sealed class ThrowingEnricher(bool isCritical) : IResponseEnricher
{
    public int Order => 0;

    public bool IsCritical => isCritical;

    public Task EnrichAsync<T>(ApiResponse<T> response, HttpContext context) =>
        throw new InvalidOperationException("enricher failed");
}

public sealed class StaticMetadataProvider : IMetadataProvider
{
    public string Name => "static";

    public Task<Dictionary<string, object>?> GetMetadataAsync(HttpContext context) =>
        Task.FromResult<Dictionary<string, object>?>(new() { ["region"] = "eu" });
}

public sealed class UpperCaseNameTransformer : IResponseTransformer
{
    public bool CanTransform(Type responseType) => responseType == typeof(UserDto);

    public object Transform(object data, HttpContext context) =>
        data is UserDto user ? user with { Name = user.Name.ToUpperInvariant() } : data;
}

/// <summary>Runs after pagination resolution, so a page arrives as its items.</summary>
public sealed class UpperCasePageItemsTransformer : IResponseTransformer
{
    public ResponseTransformerStage Stage => ResponseTransformerStage.AfterPagination;

    public bool CanTransform(Type responseType) => responseType == typeof(CleanPagedResult<UserDto>);

    public object Transform(object data, HttpContext context) =>
        new CleanPagedResult<UserDto>
        {
            Items = [.. ((CleanPagedResult<UserDto>)data).Items.Select(u => u with { Name = u.Name.ToUpperInvariant() })],
        };
}
