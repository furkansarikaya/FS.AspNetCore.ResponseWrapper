using System.Text.Json;
using FS.AspNetCore.ResponseWrapper.Models;
using FS.AspNetCore.ResponseWrapper.Transformation.Masking;
using FS.AspNetCore.ResponseWrapper.Transformation.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.Mvc.Formatters;
using Microsoft.Extensions.Options;
using MvcJsonOptions = Microsoft.AspNetCore.Mvc.JsonOptions;

namespace FS.AspNetCore.ResponseWrapper.Transformation.Tests;

/// <summary>Which types a non-masking output formatter must decline, and which formatters get wrapped.</summary>
public sealed class MaskedTypesTests
{
    public sealed class Node
    {
        public Node? Next { get; set; }

        public Holder? Holder { get; set; }
    }

    // Reached only through a cycle: Node → Node → Holder.
    public sealed class Holder
    {
        public Node? Back { get; set; }

        [Mask]
        public string Secret { get; set; } = "";
    }

    // XmlSerializer writes public fields, so a masked field must be found too.
#pragma warning disable CA1051
    public sealed class FieldSecret
    {
        [Mask]
        public string Value = "";
    }

    public sealed class FieldContainer
    {
        public FieldSecret Inner = new();
    }
#pragma warning restore CA1051

    public sealed class Plain
    {
        public int Id { get; set; }

        public DateTimeOffset At { get; set; }

        public object? Anything { get; set; }

        public Dictionary<string, int[]> Counts { get; set; } = [];

        public string this[int index] => "";
    }

    [Theory]
    [InlineData(typeof(Customer))]
    [InlineData(typeof(Address))]
    [InlineData(typeof(Wallet))]
    [InlineData(typeof(Customer[]))]
    [InlineData(typeof(IEnumerable<Customer>))]
    [InlineData(typeof(Dictionary<string, Customer>))]
    [InlineData(typeof(ApiResponse<List<Customer>>))]
    [InlineData(typeof(Node))]
    [InlineData(typeof(FieldContainer))]
    public void Contains_TypeReachingMaskedMember_ReturnsTrue(Type type)
    {
        var result = MaskedTypes.Contains(type);

        result.ShouldBeTrue();
    }

    [Theory]
    [InlineData(typeof(Part))]
    [InlineData(typeof(Plain))]
    [InlineData(typeof(string))]
    [InlineData(typeof(int?))]
    [InlineData(typeof(ApiResponse<Part>))]
    [InlineData(typeof(ProblemDetails))]
    public void Contains_TypeWithoutMaskedMember_ReturnsFalse(Type type)
    {
        var result = MaskedTypes.Contains(type);

        result.ShouldBeFalse();
    }

    [Fact]
    public void CanWriteResult_ObjectDeclaredAsObjectWithMaskedRuntimeType_Declines()
    {
        var formatter = new MaskingOutputFormatter(new XmlSerializerOutputFormatter());
        var context = WriteContext(typeof(object), Samples.Ada());

        var canWrite = formatter.CanWriteResult(context);

        canWrite.ShouldBeFalse();
    }

    [Fact]
    public void CanWriteResult_UnmaskedObject_DelegatesToWrappedFormatter()
    {
        var formatter = new MaskingOutputFormatter(new XmlSerializerOutputFormatter());
        var context = WriteContext(typeof(Part), new Part());

        var canWrite = formatter.CanWriteResult(context);

        canWrite.ShouldBeTrue();
    }

    [Fact]
    public void GetSupportedContentTypes_MaskedType_ReturnsNullAndUnmaskedTypeKeepsInnerTypes()
    {
        var formatter = new MaskingOutputFormatter(new XmlSerializerOutputFormatter());

        var masked = formatter.GetSupportedContentTypes("application/xml", typeof(Customer));
        var plain = formatter.GetSupportedContentTypes("application/xml", typeof(Part));

        masked.ShouldBeNull();
        plain.ShouldNotBeNull().ShouldContain("application/xml");
    }

    [Fact]
    public void PostConfigure_JsonFormatterWithOwnOptions_IsWrappedAndMvcJsonFormatterIsNot()
    {
        var jsonOptions = new MvcJsonOptions();
        jsonOptions.JsonSerializerOptions.TypeInfoResolver = new System.Text.Json.Serialization.Metadata.DefaultJsonTypeInfoResolver();
        var setup = new MaskingFormatterSetup(Options.Create(jsonOptions));
        var mvc = new MvcOptions();
        mvc.OutputFormatters.Add(new SystemTextJsonOutputFormatter(jsonOptions.JsonSerializerOptions));
        mvc.OutputFormatters.Add(new SystemTextJsonOutputFormatter(JsonSerializerOptions.Default));
        mvc.OutputFormatters.Add(new StringOutputFormatter());

        setup.PostConfigure(null, mvc);
        setup.PostConfigure(null, mvc);

        mvc.OutputFormatters[0].ShouldBeOfType<SystemTextJsonOutputFormatter>();
        mvc.OutputFormatters[1].ShouldBeOfType<MaskingOutputFormatter>()
            .Inner.ShouldBeOfType<SystemTextJsonOutputFormatter>();
        mvc.OutputFormatters[2].ShouldBeOfType<StringOutputFormatter>();
    }

    [Fact]
    public void GetSupportedContentTypes_InnerWithoutMetadata_ReturnsNull()
    {
        var formatter = new MaskingOutputFormatter(NSubstitute.Substitute.For<IOutputFormatter>());

        var types = formatter.GetSupportedContentTypes("application/xml", typeof(Part));

        formatter.ShouldBeAssignableTo<IApiResponseTypeMetadataProvider>();
        types.ShouldBeNull();
    }

    private static OutputFormatterWriteContext WriteContext(Type objectType, object value) =>
        new(new DefaultHttpContext(), (stream, encoding) => new StreamWriter(stream, encoding), objectType, value);
}
