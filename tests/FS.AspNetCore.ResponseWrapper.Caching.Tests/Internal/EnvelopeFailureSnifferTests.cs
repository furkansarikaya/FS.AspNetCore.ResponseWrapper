using System.Text;
using FS.AspNetCore.ResponseWrapper.Caching.Internal;

namespace FS.AspNetCore.ResponseWrapper.Caching.Tests.Internal;

public sealed class EnvelopeFailureSnifferTests
{
    [Theory]
    [InlineData("""{"success":false,"data":null}""", true)]
    [InlineData("""{"success":true,"data":null}""", false)]
    [InlineData("""{"data":{"success":false},"Success":false}""", true)]
    [InlineData("""{"data":{"success":false},"success":true}""", false)]
    [InlineData("""{"success":"false"}""", false)]
    public void Feed_WholeBody_DetectsFailureEnvelope(string json, bool expected)
    {
        var sniffer = new EnvelopeFailureSniffer();

        sniffer.Feed(Encoding.UTF8.GetBytes(json));

        sniffer.IsComplete.ShouldBeTrue();
        sniffer.IsFailure.ShouldBe(expected);
    }

    [Fact]
    public void Feed_OneByteAtATime_DetectsFailureEnvelope()
    {
        var sniffer = new EnvelopeFailureSniffer();
        var bytes = Encoding.UTF8.GetBytes("""{"data":{"items":[1,2,3],"name":"long value"},"success":false}""");

        foreach (var b in bytes)
        {
            sniffer.Feed([b]);
        }

        sniffer.IsFailure.ShouldBeTrue();
    }

    [Theory]
    [InlineData("[1,2,3]")]
    [InlineData("\"text\"")]
    [InlineData("{\"data\":1}")]
    [InlineData("not json")]
    public void Feed_NotAnEnvelope_CompletesWithoutFailure(string json)
    {
        var sniffer = new EnvelopeFailureSniffer();

        sniffer.Feed(Encoding.UTF8.GetBytes(json));

        sniffer.IsComplete.ShouldBeTrue();
        sniffer.IsFailure.ShouldBeFalse();
    }

    [Fact]
    public void Feed_IncompleteBody_IsNotComplete()
    {
        var sniffer = new EnvelopeFailureSniffer();

        sniffer.Feed(Encoding.UTF8.GetBytes("""{"data":{"a":1"""));
        sniffer.Feed([]);

        sniffer.IsComplete.ShouldBeFalse();
    }

    [Fact]
    public void Feed_TokenLongerThanLimit_GivesUp()
    {
        var sniffer = new EnvelopeFailureSniffer();
        var huge = "{\"data\":\"" + new string('x', EnvelopeFailureSniffer.MaxPendingBytes + 1);

        sniffer.Feed(Encoding.UTF8.GetBytes(huge));
        sniffer.Feed(Encoding.UTF8.GetBytes("\",\"success\":false}"));

        sniffer.IsComplete.ShouldBeTrue();
        sniffer.IsFailure.ShouldBeFalse();
    }

    [Fact]
    public void Feed_AfterAbandon_IgnoresInput()
    {
        var sniffer = new EnvelopeFailureSniffer();

        sniffer.Abandon();
        sniffer.Feed(Encoding.UTF8.GetBytes("""{"success":false}"""));

        sniffer.IsFailure.ShouldBeFalse();
    }
}
