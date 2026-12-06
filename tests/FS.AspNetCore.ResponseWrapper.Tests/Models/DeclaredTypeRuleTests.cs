using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using FS.AspNetCore.ResponseWrapper.Internal;

namespace FS.AspNetCore.ResponseWrapper.Tests.Models;

public sealed class DeclaredTypeRuleTests
{
    [JsonPolymorphic]
    [JsonDerivedType(typeof(Circle), "circle")]
    public abstract record Shape;

    public sealed record Circle(double Radius) : Shape;

    public record Animal(string Name);

    public sealed record Dog(string Name, bool Barks) : Animal(Name);

    private static readonly DeclaredTypeRule Rule =
        new(() => new JsonSerializerOptions { TypeInfoResolver = new DefaultJsonTypeInfoResolver() });

    [Fact]
    public void KeepsDeclaredType_PolymorphicDeclaredType_ReturnsTrue()
    {
        var keeps = Rule.KeepsDeclaredType(typeof(Shape), new Circle(1));

        keeps.ShouldBeTrue();
    }

    [Fact]
    public void KeepsDeclaredType_NonPolymorphicBaseType_ReturnsFalse()
    {
        var keeps = Rule.KeepsDeclaredType(typeof(Animal), new Dog("Rex", true));

        keeps.ShouldBeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(typeof(Circle))]
    [InlineData(typeof(string))]
    public void KeepsDeclaredType_NoDeclaredOrSameOrUnrelatedType_ReturnsFalse(Type? declaredType)
    {
        var keeps = Rule.KeepsDeclaredType(declaredType, new Circle(1));

        keeps.ShouldBeFalse();
    }

    [Fact]
    public void KeepsDeclaredType_NullValue_ReturnsFalse()
    {
        var keeps = Rule.KeepsDeclaredType(typeof(Shape), null);

        keeps.ShouldBeFalse();
    }

    [Fact]
    public void KeepsDeclaredType_ResolverWithoutTheType_ReturnsFalse()
    {
        var rule = new DeclaredTypeRule(() => new JsonSerializerOptions { TypeInfoResolver = JsonTypeInfoResolver.Combine() });

        var keeps = rule.KeepsDeclaredType(typeof(Shape), new Circle(1));

        keeps.ShouldBeFalse();
    }
}
