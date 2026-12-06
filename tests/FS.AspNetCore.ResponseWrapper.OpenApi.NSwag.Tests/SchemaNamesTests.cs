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
    public void Of_Dictionary_ReturnsDictionaryOfValue() =>
        SchemaNames.Of(new JsonSchema { Type = JsonObjectType.Object, AdditionalPropertiesSchema = User }, Document)
            .ShouldBe("DictionaryOfUserDto");

    [Theory]
    [InlineData(JsonObjectType.String, null, "String")]
    [InlineData(JsonObjectType.String, JsonFormatStrings.DateTime, "DateTime")]
    [InlineData(JsonObjectType.Integer, null, "Integer")]
    [InlineData(JsonObjectType.Integer, JsonFormatStrings.Integer, "Integer")]
    [InlineData(JsonObjectType.Integer, JsonFormatStrings.Long, "Long")]
    [InlineData(JsonObjectType.Number, null, "Number")]
    [InlineData(JsonObjectType.Boolean, null, "Boolean")]
    [InlineData(JsonObjectType.Object, null, "Object")]
    [InlineData(JsonObjectType.None, null, "Object")]
    [InlineData(JsonObjectType.String | JsonObjectType.Null, null, "String")]
    public void Of_Primitive_ReturnsTypeName(JsonObjectType type, string? format, string expected) =>
        SchemaNames.Of(new JsonSchema { Type = type, Format = format }, Document).ShouldBe(expected);
}
