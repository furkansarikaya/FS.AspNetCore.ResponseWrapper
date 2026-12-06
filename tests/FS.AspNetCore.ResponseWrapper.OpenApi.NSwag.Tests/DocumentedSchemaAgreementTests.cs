using System.Text.Json.Nodes;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Tests.Infrastructure;
using FS.AspNetCore.ResponseWrapper.OpenApi.Testing;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Tests;

/// <inheritdoc />
public sealed class DocumentedSchemaAgreementTests : DocumentedSchemaAgreementTestsBase
{
    protected override async Task<IAgreementHost> StartAsync(Action<ResponseWrapperOptions> configure) =>
        new Host(await NSwagTestApp.StartAsync(configure));

    private sealed class Host(NSwagTestApp app) : IAgreementHost
    {
        public HttpClient Client => app.Client;

        public async Task<JsonNode> GetDocumentAsync() => await app.GetDocumentAsync();

        public ValueTask DisposeAsync() => app.DisposeAsync();
    }
}
