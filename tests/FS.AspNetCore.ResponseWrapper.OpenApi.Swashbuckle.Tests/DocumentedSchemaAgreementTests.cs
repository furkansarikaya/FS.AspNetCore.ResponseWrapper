using System.Text.Json.Nodes;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Tests.Infrastructure;
using FS.AspNetCore.ResponseWrapper.OpenApi.Testing;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Tests;

/// <inheritdoc />
public sealed class DocumentedSchemaAgreementTests : DocumentedSchemaAgreementTestsBase
{
    protected override async Task<IAgreementHost> StartAsync(Action<ResponseWrapperOptions> configure) =>
        new Host(await SwaggerTestApp.StartAsync(configure));

    private sealed class Host(SwaggerTestApp app) : IAgreementHost
    {
        public HttpClient Client => app.Client;

        public Task<JsonNode> GetDocumentAsync() => app.GetDocumentAsync();

        public ValueTask DisposeAsync() => app.DisposeAsync();
    }
}
