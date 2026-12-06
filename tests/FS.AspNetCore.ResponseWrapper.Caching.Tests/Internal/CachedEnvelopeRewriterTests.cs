using System.Text;
using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Caching.Internal;

namespace FS.AspNetCore.ResponseWrapper.Caching.Tests.Internal;

public sealed class CachedEnvelopeRewriterTests
{
    private static readonly DateTime Now = new(2026, 12, 6, 10, 0, 30, DateTimeKind.Utc);
    private static readonly DateTime StoredAt = new(2026, 12, 6, 10, 0, 0, DateTimeKind.Utc);

    private static readonly FreshMetadata Fresh = new("req-2", Now, "corr-2", 7, new CacheInfo(StoredAt, 30));

    [Fact]
    public void TryRewrite_Envelope_ReplacesOnlyRequestFields()
    {
        const string json = """{"success":true,"data":{"requestId":"inner","timestamp":"keep"},"metadata":{"requestId":"req-1","timestamp":"2026-12-06T10:00:00Z","executionTimeMs":500,"correlationId":"corr-1","path":"/p"}}""";

        var result = Rewrite(json);

        result.ShouldBe("""{"success":true,"data":{"requestId":"inner","timestamp":"keep"},"metadata":{"requestId":"req-2","timestamp":"2026-12-06T10:00:30Z","executionTimeMs":7,"correlationId":"corr-2","path":"/p","cache":{"hit":true,"storedAt":"2026-12-06T10:00:00Z","age":30}}}""");
    }

    [Fact]
    public void TryRewrite_FormattedJson_KeepsEveryOtherByte()
    {
        const string json = "{ \"success\" : true , \"data\" : [ 1 , 2.50 , \"\\u00fc\" ] ,\n \"metadata\" : { \"requestId\" : \"req-1\" } }";

        var result = Rewrite(json);

        result.ShouldBe("{ \"success\" : true , \"data\" : [ 1 , 2.50 , \"\\u00fc\" ] ,\n \"metadata\" : { \"requestId\" : \"req-2\" ,\"cache\":{\"hit\":true,\"storedAt\":\"2026-12-06T10:00:00Z\",\"age\":30}} }");
    }

    [Fact]
    public void TryRewrite_MissingFields_AreNotAdded()
    {
        const string json = """{"success":true,"metadata":{"path":"/p"}}""";

        var result = Rewrite(json, Fresh with { Cache = null });

        result.ShouldBe(json);
    }

    [Fact]
    public void TryRewrite_NoCorrelationIdAvailable_KeepsStoredValue()
    {
        const string json = """{"success":true,"metadata":{"correlationId":"corr-1"}}""";

        var result = Rewrite(json, Fresh with { CorrelationId = null, Cache = null });

        result.ShouldBe(json);
    }

    [Fact]
    public void TryRewrite_StoredVersion_IsReplacedWithCurrentRequestVersion()
    {
        var result = Rewrite("""{"success":true,"metadata":{"version":"2.0","path":"/p"}}""", Fresh with { Cache = null, Version = "3.0" });

        result.ShouldBe("""{"success":true,"metadata":{"version":"3.0","path":"/p"}}""");
    }

    [Fact]
    public void TryRewrite_NonStringVersion_IsKept()
    {
        const string json = """{"success":true,"metadata":{"version":null}}""";

        var result = Rewrite(json, Fresh with { Cache = null, Version = "3.0" });

        result.ShouldBe(json);
    }

    [Fact]
    public void TryRewrite_NonNumericExecutionTime_IsKept()
    {
        const string json = """{"success":true,"metadata":{"executionTimeMs":null}}""";

        var result = Rewrite(json, Fresh with { Cache = null });

        result.ShouldBe(json);
    }

    [Fact]
    public void TryRewrite_EmptyMetadata_AddsCacheWithoutComma()
    {
        var result = Rewrite("""{"success":true,"metadata":{}}""");

        result.ShouldBe("""{"success":true,"metadata":{"cache":{"hit":true,"storedAt":"2026-12-06T10:00:00Z","age":30}}}""");
    }

    [Fact]
    public void TryRewrite_ExistingCacheBlock_IsReplaced()
    {
        var result = Rewrite("""{"success":true,"metadata":{"cache":{"hit":false},"path":"/p"}}""");

        result.ShouldBe("""{"success":true,"metadata":{"cache":{"hit":true,"storedAt":"2026-12-06T10:00:00Z","age":30},"path":"/p"}}""");
    }

    [Fact]
    public void TryRewrite_ExistingCacheBlockWithoutCacheInfo_IsKept()
    {
        const string json = """{"success":true,"metadata":{"cache":{"hit":false}}}""";

        var result = Rewrite(json, Fresh with { Cache = null });

        result.ShouldBe(json);
    }

    [Fact]
    public void TryRewrite_EscapedPropertyNames_AreMatched()
    {
        var result = Rewrite("""{"success":true,"meta\u0064ata":{"request\u0049d":"req-1"}}""", Fresh with { Cache = null });

        result.ShouldBe("""{"success":true,"meta\u0064ata":{"request\u0049d":"req-2"}}""");
    }

    [Fact]
    public void TryRewrite_LongEscapedPropertyName_IsNotMatched()
    {
        var name = string.Concat(Enumerable.Repeat("\\u0061", 20));
        var json = "{\"success\":true,\"" + name + "\":1,\"metadata\":{}}";

        var result = Rewrite(json, Fresh with { Cache = null });

        result.ShouldBe(json);
    }

    [Fact]
    public void TryRewrite_PascalCaseMetadata_AddsPascalCaseCacheBlock()
    {
        var result = Rewrite("""{"Success":true,"Metadata":{"RequestId":"req-1"}}""");

        result.ShouldBe("""{"Success":true,"Metadata":{"RequestId":"req-2","Cache":{"Hit":true,"StoredAt":"2026-12-06T10:00:00Z","Age":30}}}""");
    }

    [Theory]
    [InlineData(
        """{"success":true,"metadata":{"request_id":"req-1","timestamp":"t","execution_time_ms":500,"correlation_id":"corr-1"}}""",
        """{"success":true,"metadata":{"request_id":"req-2","timestamp":"2026-12-06T10:00:30Z","execution_time_ms":7,"correlation_id":"corr-2","cache":{"hit":true,"stored_at":"2026-12-06T10:00:00Z","age":30}}}""")]
    [InlineData(
        """{"SUCCESS":true,"METADATA":{"REQUEST_ID":"req-1","CORRELATION_ID":"corr-1"}}""",
        """{"SUCCESS":true,"METADATA":{"REQUEST_ID":"req-2","CORRELATION_ID":"corr-2","CACHE":{"HIT":true,"STORED_AT":"2026-12-06T10:00:00Z","AGE":30}}}""")]
    [InlineData(
        """{"success":true,"metadata":{"request-id":"req-1","execution-time-ms":500,"correlation-id":"corr-1"}}""",
        """{"success":true,"metadata":{"request-id":"req-2","execution-time-ms":7,"correlation-id":"corr-2","cache":{"hit":true,"stored-at":"2026-12-06T10:00:00Z","age":30}}}""")]
    public void TryRewrite_SnakeOrKebabCaseMetadata_RefreshesFieldsAndNamesCacheBlockAlike(string json, string expected)
    {
        var result = Rewrite(json);

        result.ShouldBe(expected);
    }

    [Theory]
    [InlineData("[1,2]")]
    [InlineData("\"text\"")]
    [InlineData("{\"data\":1}")]
    [InlineData("{\"metadata\":null}")]
    [InlineData("{\"metadata\":{\"requestId\":\"user\"}}")]
    [InlineData("{\"success\":\"yes\",\"metadata\":{\"requestId\":\"user\"}}")]
    [InlineData("{\"data\":{\"success\":true},\"metadata\":{\"requestId\":\"user\"}}")]
    [InlineData("{\"metadata\":{\"requestId\":")]
    [InlineData("not json")]
    [InlineData("")]
    public void TryRewrite_NotAnEnvelope_ReturnsFalse(string json)
    {
        var rewritten = CachedEnvelopeRewriter.TryRewrite(Encoding.UTF8.GetBytes(json), Fresh, out var result);

        rewritten.ShouldBeFalse();
        result.ShouldBeEmpty();
    }

    [Fact]
    public void TryRewrite_Result_IsValidJson()
    {
        var result = Rewrite("""{"success":true,"data":null,"metadata":{"requestId":"a","timestamp":"b"}}""");

        Should.NotThrow(() => JsonDocument.Parse(result).Dispose());
    }

    private static string Rewrite(string json, FreshMetadata? fresh = null)
    {
        CachedEnvelopeRewriter.TryRewrite(Encoding.UTF8.GetBytes(json), fresh ?? Fresh, out var result).ShouldBeTrue();
        return Encoding.UTF8.GetString(result);
    }
}
