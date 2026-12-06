using System.Net.Http.Json;
using System.Text.Json.Nodes;
using FS.AspNetCore.ResponseWrapper.Models;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.Testing;

/// <summary>A running app with one OpenAPI add-on and the <see cref="AgreementEndpoints"/>.</summary>
public interface IAgreementHost : IAsyncDisposable
{
    HttpClient Client { get; }

    Task<JsonNode> GetDocumentAsync();
}

/// <summary>
/// The runtime is the oracle: every response of the <see cref="AgreementEndpoints"/> is validated against the schema
/// the document gives for its status and media type (types, nullability, required members, undocumented members).
/// Each OpenAPI test project derives from this class, so the three add-ons pass the same cases.
/// </summary>
public abstract class DocumentedSchemaAgreementTestsBase
{
    /// <param name="configure">The ResponseWrapper options of the app.</param>
    protected abstract Task<IAgreementHost> StartAsync(Action<ResponseWrapperOptions> configure);

    [Theory]
    [InlineData("GET", "/api/agreement/user/1", null, "/api/agreement/user/{id}", 200)]
    [InlineData("GET", "/api/agreement/user/9", null, "/api/agreement/user/{id}", 404)]
    [InlineData("POST", "/api/agreement/user", """{"name":"Grace"}""", "/api/agreement/user", 201)]
    [InlineData("POST", "/api/agreement/user", "{}", "/api/agreement/user", 400)]
    [InlineData("GET", "/api/agreement/derived-envelope", null, "/api/agreement/derived-envelope", 200)]
    [InlineData("GET", "/api/agreement/derived-page-envelope", null, "/api/agreement/derived-page-envelope", 200)]
    [InlineData("GET", "/api/agreement/tagged-envelope", null, "/api/agreement/tagged-envelope", 200)]
    [InlineData("GET", "/api/agreement/typed/ok", null, "/api/agreement/typed/ok", 200)]
    [InlineData("POST", "/api/agreement/typed/user", null, "/api/agreement/typed/user", 201)]
    [InlineData("GET", "/api/agreement/typed/user/1", null, "/api/agreement/typed/user/{id}", 200)]
    [InlineData("GET", "/api/agreement/typed/user/9", null, "/api/agreement/typed/user/{id}", 404)]
    [InlineData("GET", "/api/agreement/typed/conflict", null, "/api/agreement/typed/conflict", 409)]
    [InlineData("GET", "/api/agreement/typed/no-content", null, "/api/agreement/typed/no-content", 204)]
    [InlineData("GET", "/api/agreement/typed/any", null, "/api/agreement/typed/any", 200)]
    [InlineData("GET", "/api/agreement/result-void", null, "/api/agreement/result-void", 200)]
    [InlineData("GET", "/api/agreement/file", null, "/api/agreement/file", 200)]
    [InlineData("GET", "/api/agreement/stream", null, "/api/agreement/stream", 200)]
    [InlineData("GET", "/api/agreement/conflict", null, "/api/agreement/conflict", 409)]
    [InlineData("GET", "/api/agreement/bad-request", null, "/api/agreement/bad-request", 400)]
    [InlineData("GET", "/api/agreement/fail", null, "/api/agreement/fail", 500)]
    [InlineData("GET", "/agreement/text", null, "/agreement/text", 200)]
    [InlineData("GET", "/agreement/user/1", null, "/agreement/user/{id}", 200)]
    [InlineData("GET", "/agreement/user/9", null, "/agreement/user/{id}", 404)]
    [InlineData("POST", "/agreement/user", null, "/agreement/user", 201)]
    [InlineData("GET", "/agreement/derived-envelope", null, "/agreement/derived-envelope", 200)]
    [InlineData("GET", "/agreement/tagged-envelope", null, "/agreement/tagged-envelope", 200)]
    [InlineData("GET", "/agreement/bad-request", null, "/agreement/bad-request", 400)]
    [InlineData("GET", "/agreement/conflict", null, "/agreement/conflict", 409)]
    [InlineData("GET", "/agreement/file", null, "/agreement/file", 200)]
    [InlineData("GET", "/agreement/result-void", null, "/agreement/result-void", 200)]
    [InlineData("GET", "/agreement/result-void-skipped", null, "/agreement/result-void-skipped", 204)]
    [InlineData("GET", "/agreement/any", null, "/agreement/any", 200)]
    public Task EnvelopeFormat_Response_IsDescribedByTheDocument(string method, string url, string? body, string path, int status) =>
        AssertDescribedAsync(_ => { }, method, url, body, path, status);

    [Theory]
    [InlineData("GET", "/api/agreement/typed/user/9", null, "/api/agreement/typed/user/{id}", 404)]
    [InlineData("GET", "/api/agreement/typed/conflict", null, "/api/agreement/typed/conflict", 409)]
    [InlineData("GET", "/api/agreement/user/9", null, "/api/agreement/user/{id}", 404)]
    [InlineData("POST", "/api/agreement/user", "{}", "/api/agreement/user", 400)]
    [InlineData("GET", "/api/agreement/bad-request", null, "/api/agreement/bad-request", 400)]
    [InlineData("GET", "/api/agreement/conflict", null, "/api/agreement/conflict", 409)]
    [InlineData("GET", "/api/agreement/fail", null, "/api/agreement/fail", 500)]
    [InlineData("GET", "/agreement/user/9", null, "/agreement/user/{id}", 404)]
    [InlineData("GET", "/agreement/bad-request", null, "/agreement/bad-request", 400)]
    [InlineData("GET", "/agreement/conflict", null, "/agreement/conflict", 409)]
    public Task ProblemDetailsFormat_Response_IsDescribedByTheDocument(string method, string url, string? body, string path, int status) =>
        AssertDescribedAsync(o => o.ErrorFormat = ErrorResponseFormat.ProblemDetails, method, url, body, path, status);

    [Theory]
    [InlineData("GET", "/api/agreement/result-void", null, "/api/agreement/result-void", 204)]
    [InlineData("GET", "/agreement/result-void", null, "/agreement/result-void", 204)]
    [InlineData("GET", "/api/agreement/typed/ok", null, "/api/agreement/typed/ok", 200)]
    [InlineData("GET", "/api/agreement/user/1", null, "/api/agreement/user/{id}", 200)]
    [InlineData("GET", "/agreement/user/1", null, "/agreement/user/{id}", 200)]
    public Task UnwrappedSuccess_Response_IsDescribedByTheDocument(string method, string url, string? body, string path, int status) =>
        AssertDescribedAsync(o => o.WrapSuccessResponses = false, method, url, body, path, status);

    private async Task AssertDescribedAsync(
        Action<ResponseWrapperOptions> configure, string method, string url, string? body, string path, int status)
    {
        await using var app = await StartAsync(configure);
        var document = new DocumentedSchema(await app.GetDocumentAsync());
        using var request = new HttpRequestMessage(new HttpMethod(method), url);
        if (body is not null)
        {
            request.Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json");
        }

        using var response = await app.Client.SendAsync(request, TestContext.Current.CancellationToken);
        var text = await response.Content.ReadAsStringAsync(TestContext.Current.CancellationToken);
        var mediaType = response.Content.Headers.ContentType?.MediaType;

        ((int)response.StatusCode).ShouldBe(status, text);
        var verb = method.ToLowerInvariant();
        document.Response(path, verb, status).ShouldNotBeNull($"{method} {path}: status {status} is not documented");
        var mediaTypes = document.MediaTypes(path, verb, status);
        if (text.Length == 0)
        {
            mediaTypes.ShouldBeEmpty($"{method} {path} {status}: the runtime writes no body");
            if (status == 204)
            {
                document.Response(path, verb, 200).ShouldBeNull($"{method} {path}: the runtime answers 204, the document says 200");
            }

            return;
        }

        if (mediaType is null || !mediaType.Contains("json", StringComparison.Ordinal))
        {
            // A raw body (file, stream): whatever the generator documents (if anything), it is not an envelope.
            foreach (var documented in mediaTypes)
            {
                DocumentedSchema.RefOf(document.Schema(path, verb, status, documented))?.ShouldNotStartWith("ApiResponseOf");
            }

            return;
        }

        mediaTypes.ShouldContain(mediaType, $"{method} {path}: the runtime writes {mediaType}");
        var errors = document.Validate(document.Schema(path, verb, status, mediaType)!, JsonNode.Parse(text));
        errors.ShouldBeEmpty($"{method} {path} {status}: {text}");
    }
}
