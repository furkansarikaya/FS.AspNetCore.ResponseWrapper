using FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Internal;
using NJsonSchema;
using NSwag;

namespace FS.AspNetCore.ResponseWrapper.OpenApi.NSwag.Tests;

public sealed class SchemaNamesTests
{
    private static readonly OpenApiDocument Document = CreateDocument();

    private static OpenApiDocument CreateDocument()
    {
        var document = new OpenApiDocument();
        document.Definitions["UserDto"] = new JsonSchema { Type = JsonObjectType.Object };
        return document;
    }

    private static JsonSchema User => new() { Reference = Document.Definitions["UserDto"] };

    [Fact]
    public void Of_Reference_ReturnsDefinitionName() =>
        SchemaNames.Of(User, Document).ShouldBe("UserDto");

    [Fact]
    public void Of_DefinitionItself_ReturnsDefinitionName() =>
        SchemaNames.Of(Document.Definitions["UserDto"], Document).ShouldBe("UserDto");

    [Fact]
    public void Of_NullableReferenceWrappedInOneOf_ReturnsDefinitionName()
    {
        var wrapper = new JsonSchema { IsNullableRaw = true, OneOf = { User } };

        SchemaNames.Of(wrapper, Document).ShouldBe("UserDto");
    }

    [Fact]
    public void Of_Array_ReturnsListOfItem() =>
        SchemaNames.Of(new JsonSchema { Type = JsonObjectType.Array, Item = User }, Document).ShouldBe("ListOfUserDto");

    [Fact]
    public void Of_NestedArray_ReturnsNestedListOf() =>
        SchemaNames.Of(
                new JsonSchema { Type = JsonObjectType.Array, Item = new JsonSchema { Type = JsonObjectType.Array, Item = User } },
                Document)
            .ShouldBe("ListOfListOfUserDto");

    [Fact]
    public void Of_ByteArrayWasNamedByteOf_IsListOfByteLikeTheOtherAddOns() =>
        SchemaNames.Of(new JsonSchema { Type = JsonObjectType.String, Format = JsonFormatStrings.Byte }, Document, typeof(byte[]))
            .ShouldBe("ListOfByte");

    [Fact]
    public void Of_Dictionary_ReturnsDictionaryOfValue() =>
        SchemaNames.Of(new JsonSchema { Type = JsonObjectType.Object, AdditionalPropertiesSchema = User }, Document)
            .ShouldBe("DictionaryOfUserDto");

    [Theory]
    [InlineData(JsonObjectType.String, null, "String")]
    [InlineData(JsonObjectType.String, JsonFormatStrings.DateTime, "DateTime")]
    [InlineData(JsonObjectType.Integer, null, "Int32")]
    [InlineData(JsonObjectType.Integer, JsonFormatStrings.Integer, "Int32")]
    [InlineData(JsonObjectType.Integer, JsonFormatStrings.Long, "Int64")]
    [InlineData(JsonObjectType.Number, null, "Double")]
    [InlineData(JsonObjectType.Boolean, null, "Boolean")]
    [InlineData(JsonObjectType.Object, null, "Object")]
    [InlineData(JsonObjectType.None, null, "Object")]
    [InlineData(JsonObjectType.String | JsonObjectType.Null, null, "String")]
    public void Of_Primitive_ReturnsTypeName(JsonObjectType type, string? format, string expected) =>
        SchemaNames.Of(new JsonSchema { Type = type, Format = format }, Document).ShouldBe(expected);

    [Theory]
    [InlineData(typeof(int), JsonObjectType.Integer, null, "Int32")]
    [InlineData(typeof(long), JsonObjectType.Integer, JsonFormatStrings.Long, "Int64")]
    [InlineData(typeof(int?), JsonObjectType.Integer, null, "Int32")]
    [InlineData(typeof(short), JsonObjectType.Integer, null, "Int16")]
    [InlineData(typeof(decimal), JsonObjectType.Number, JsonFormatStrings.Decimal, "Decimal")]
    [InlineData(typeof(float), JsonObjectType.Number, JsonFormatStrings.Float, "Single")]
    [InlineData(typeof(Guid), JsonObjectType.String, JsonFormatStrings.Guid, "Guid")]
    [InlineData(typeof(DateTimeOffset), JsonObjectType.String, JsonFormatStrings.DateTime, "DateTimeOffset")]
    [InlineData(typeof(bool), JsonObjectType.Boolean, null, "Boolean")]
    public void Of_PrimitiveWithClrType_ReturnsClrTypeName(Type clrType, JsonObjectType type, string? format, string expected) =>
        SchemaNames.Of(new JsonSchema { Type = type, Format = format }, Document, clrType).ShouldBe(expected);

    [Fact]
    public void Of_ListOfPrimitiveWithClrType_ReturnsListOfClrTypeName() =>
        SchemaNames.Of(
                new JsonSchema { Type = JsonObjectType.Array, Item = new JsonSchema { Type = JsonObjectType.Integer, Format = JsonFormatStrings.Long } },
                Document,
                typeof(List<long>))
            .ShouldBe("ListOfInt64");

    [Fact]
    public void Of_ArrayOfPrimitiveWithClrType_ReturnsListOfClrTypeName() =>
        SchemaNames.Of(
                new JsonSchema { Type = JsonObjectType.Array, Item = new JsonSchema { Type = JsonObjectType.Integer } },
                Document,
                typeof(short[]))
            .ShouldBe("ListOfInt16");

    [Fact]
    public void Of_DictionaryOfPrimitiveWithClrType_ReturnsDictionaryOfClrTypeName() =>
        SchemaNames.Of(
                new JsonSchema { Type = JsonObjectType.Object, AdditionalPropertiesSchema = new JsonSchema { Type = JsonObjectType.Integer } },
                Document,
                typeof(Dictionary<string, int>))
            .ShouldBe("DictionaryOfInt32");
}
