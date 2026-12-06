using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Tests.Infrastructure;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Tests;

public sealed class DocumentSnapshotTests
{
    [Fact]
    public async Task Document_DefaultOptions_MatchesSnapshot()
    {
        await using var app = await NSwagTestApp.StartAsync(NSwagTestApp.ConfigureSnapshotOptions);

        var json = await app.GetDocumentJsonAsync();

        await Verifier.Verify(json, "json");
    }

    [Fact]
    public async Task Document_ProblemDetailsMode_MatchesSnapshot()
    {
        await using var app = await NSwagTestApp.StartAsync(o =>
        {
            NSwagTestApp.ConfigureSnapshotOptions(o);
            o.ErrorFormat = ErrorResponseFormat.ProblemDetails;
        });

        var json = await app.GetDocumentJsonAsync();

        await Verifier.Verify(json, "json");
    }
}
