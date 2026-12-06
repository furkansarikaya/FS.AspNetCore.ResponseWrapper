using FS.AspNetCore.ResponseWrapper.Extensibility;
using Microsoft.AspNetCore.Http;

namespace FS.AspNetCore.ResponseWrapper.Caching.Tests.Infrastructure;

/// <summary>A metadata provider whose value depends on the request: <c>metadata.additional.tenant_id</c>.</summary>
public sealed class TenantMetadataProvider : IMetadataProvider
{
    public const string Header = "X-Tenant";

    public string Name => "tenant";

    public Task<Dictionary<string, object>?> GetMetadataAsync(HttpContext context) =>
        Task.FromResult<Dictionary<string, object>?>(new() { ["id"] = context.Request.Headers[Header].ToString() });
}
