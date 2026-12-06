using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Tests.Infrastructure;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Swashbuckle.Tests;

/// <summary>
/// The whole generated document is the contract. Review <c>.received.</c> diffs before accepting them.
/// </summary>
public sealed class DocumentSnapshotTests
{
    [Fact]
    public async Task Document_DefaultOptions_MatchesSnapshot()
    {
        await using var app = await SwaggerTestApp.StartAsync();

        var document = await app.GetDocumentTextAsync();

        await Verify(document, "json");
    }

    [Fact]
    public async Task Document_ProblemDetailsErrorFormat_MatchesSnapshot()
    {
        await using var app = await SwaggerTestApp.StartAsync(o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails);

        var document = await app.GetDocumentTextAsync();

        await Verify(document, "json");
    }

    [Fact]
    public async Task Document_AllControllersWrapped_MatchesSnapshot()
    {
        await using var app = await SwaggerTestApp.StartAsync(o => o.WrapOnlyApiControllers = false);

        var document = await app.GetDocumentTextAsync();

        await Verify(document, "json");
    }
}
