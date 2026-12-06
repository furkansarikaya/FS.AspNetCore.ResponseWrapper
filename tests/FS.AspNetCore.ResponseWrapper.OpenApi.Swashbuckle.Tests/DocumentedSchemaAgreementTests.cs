using System.Text.Json.Nodes;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Tests.Infrastructure;
using FS.AspNetCore.ResponseWrapper.OpenApi.Testing;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Tests;

/// <inheritdoc />
public sealed class DocumentedSchemaAgreementTests : DocumentedSchemaAgreementTestsBase
{
    protected override async Task<IAgreementHost> StartAsync(bool problemDetails) =>
        new Host(await SwaggerTestApp.StartAsync(o =>
        {
            if (problemDetails)
            {
                o.ErrorFormat = ErrorResponseFormat.ProblemDetails;
            }
        }));

    private sealed class Host(SwaggerTestApp app) : IAgreementHost
    {
        public HttpClient Client => app.Client;

        public Task<JsonNode> GetDocumentAsync() => app.GetDocumentAsync();

        public ValueTask DisposeAsync() => app.DisposeAsync();
    }
}
