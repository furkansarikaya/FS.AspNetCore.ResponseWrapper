using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.OpenApi.Tests.Infrastructure;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Tests;

/// <summary>
/// The whole generated document for the test app: MVC [ApiController] actions (object, list, pages, Created, declared
/// 404, validation, 204, Result&lt;T&gt;, ApiResponse&lt;T&gt;), a non-API controller, a skipped action, minimal
/// endpoints with and without <c>.WithResponseWrapper()</c>, Result&lt;T&gt; endpoints, an excluded path and an
/// excluded type. Review <c>.received.</c> diffs before accepting them.
/// </summary>
public sealed class OpenApiDocumentSnapshotTests
{
    [Fact]
    public async Task GetDocument_EnvelopeErrorFormat_MatchesSnapshot()
    {
        await using var app = await OpenApiTestApp.StartAsync();

        var document = await app.GetDocumentAsync();

        await Verify(document, "json");
    }

    [Fact]
    public async Task GetDocument_ProblemDetailsErrorFormat_MatchesSnapshot()
    {
        await using var app = await OpenApiTestApp.StartAsync(o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails);

        var document = await app.GetDocumentAsync();

        await Verify(document, "json");
    }
}
