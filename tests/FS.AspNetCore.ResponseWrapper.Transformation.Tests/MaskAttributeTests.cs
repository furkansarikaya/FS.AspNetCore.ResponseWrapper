namespace FS.AspNetCore.ResponseWrapper.Transformation.Tests;

/// <summary>Output of the built-in strategies, taken from <see cref="MaskAttribute.CreateBuiltInStrategy"/>.</summary>
public sealed class MaskAttributeTests
{
    [Theory]
    [InlineData("hunter2")]
    [InlineData("a much longer secret value")]
    [InlineData("")]
    public void Full_AnyValue_ReturnsFixedLengthMask(string value)
    {
        var strategy = new MaskAttribute().CreateBuiltInStrategy();

        var masked = strategy.Mask(value);

        masked.ShouldBe("********");
    }

    [Theory]
    [InlineData(0, null, "4111111111111234", "************1234")]
    [InlineData(2, 2, "ABCDEFGH", "AB****GH")]
    [InlineData(0, 4, "123", "***")]
    [InlineData(3, 3, "ABCDEF", "******")]
    [InlineData(0, 4, "", "")]
    public void Partial_KeepFirstAndLast_MasksTheMiddle(int keepFirst, int? keepLast, string value, string expected)
    {
        var attribute = new MaskAttribute(MaskStrategy.Partial) { KeepFirst = keepFirst };
        if (keepLast is { } last)
        {
            attribute.KeepLast = last;
        }

        var strategy = attribute.CreateBuiltInStrategy();

        var masked = strategy.Mask(value);

        masked.ShouldBe(expected);
    }

    [Theory]
    [InlineData("john.doe@example.com", "j***@example.com")]
    [InlineData("a@example.com", "***@example.com")]
    [InlineData("not-an-email", "********")]
    [InlineData("@example.com", "********")]
    public void Email_Value_KeepsFirstCharacterAndDomain(string value, string expected)
    {
        var strategy = new MaskAttribute(MaskStrategy.Email).CreateBuiltInStrategy();

        var masked = strategy.Mask(value);

        masked.ShouldBe(expected);
    }

    [Theory]
    [InlineData("+1 (555) 123-4567", "+* (***) ***-**67")]
    [InlineData("12", "**")]
    [InlineData("call me", "call me")]
    public void Phone_Value_KeepsLastTwoDigitsAndSeparators(string value, string expected)
    {
        var strategy = new MaskAttribute(MaskStrategy.Phone).CreateBuiltInStrategy();

        var masked = strategy.Mask(value);

        masked.ShouldBe(expected);
    }

    [Theory]
    [InlineData("4111 1111 1111 1234", "**** **** **** 1234")]
    [InlineData("4111111111111234", "************1234")]
    public void CreditCard_Value_KeepsLastFourDigits(string value, string expected)
    {
        var strategy = new MaskAttribute(MaskStrategy.CreditCard).CreateBuiltInStrategy();

        var masked = strategy.Mask(value);

        masked.ShouldBe(expected);
    }

    [Fact]
    public void CreditCard_KeepLastSet_KeepsThatManyDigits()
    {
        var strategy = new MaskAttribute(MaskStrategy.CreditCard) { KeepLast = 2 }.CreateBuiltInStrategy();

        var masked = strategy.Mask("1234-5678");

        masked.ShouldBe("****-**78");
    }

    [Fact]
    public void MaskCharacter_Set_UsedByStrategy()
    {
        var strategy = new MaskAttribute(MaskStrategy.Partial) { MaskCharacter = '#' }.CreateBuiltInStrategy();

        var masked = strategy.Mask("secret-1234");

        masked.ShouldBe("#######1234");
    }

    [Fact]
    public void Constructor_UndefinedStrategy_Throws()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new MaskAttribute((MaskStrategy)42));
    }

    [Fact]
    public void Constructor_NullStrategyType_Throws()
    {
        Should.Throw<ArgumentNullException>(() => new MaskAttribute((Type)null!));
    }

    [Fact]
    public void KeepFirst_Negative_Throws()
    {
        Should.Throw<ArgumentOutOfRangeException>(() => new MaskAttribute(MaskStrategy.Partial) { KeepFirst = -1 });
    }

    [Fact]
    public void CreateBuiltInStrategy_CustomStrategyType_Throws()
    {
        var attribute = new MaskAttribute(typeof(MaskingTests.BracketStrategy));

        Should.Throw<InvalidOperationException>(attribute.CreateBuiltInStrategy);
    }
}
