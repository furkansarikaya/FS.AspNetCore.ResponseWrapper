using System.Text.Json.Nodes;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.OpenApi.Testing;
using FS.AspNetCore.ResponseWrapper.OpenApi.Tests.Infrastructure;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Tests;

/// <inheritdoc />
public sealed class DocumentedSchemaAgreementTests : DocumentedSchemaAgreementTestsBase
{
    protected override async Task<IAgreementHost> StartAsync(Action<ResponseWrapperOptions> configure) =>
        new Host(await OpenApiTestApp.StartAsync(configure));

    private sealed class Host(OpenApiTestApp app) : IAgreementHost
    {
        public HttpClient Client => app.Client;

        public async Task<JsonNode> GetDocumentAsync() => JsonNode.Parse(await app.GetDocumentAsync())!;

        public ValueTask DisposeAsync() => app.DisposeAsync();
    }
}
