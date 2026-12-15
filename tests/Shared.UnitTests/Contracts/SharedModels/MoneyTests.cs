using Shared.Contracts.SharedModels;

namespace Shared.UnitTests.Contracts.SharedModels;

public class MoneyTests
{
    [Fact]
    public void Add_SameCurrency_SumsAmountsAndKeepsCurrency()
    {
        var result = new Money(10.50m, CurrencyCode.EUR).Add(new Money(4.25m, CurrencyCode.EUR));

        Assert.Equal(new Money(14.75m, CurrencyCode.EUR), result);
    }

    [Fact]
    public void Add_DifferentCurrency_Throws()
    {
        var eur = new Money(10m, CurrencyCode.EUR);
        var usd = new Money(10m, CurrencyCode.USD);

        Assert.Throws<InvalidOperationException>(() => eur.Add(usd));
    }

    [Theory]
    [InlineData("19.99", 0, "0")]
    [InlineData("19.99", 1, "19.99")]
    [InlineData("19.99", 3, "59.97")]
    [InlineData("0.01", 1000, "10.00")]
    public void Multiply_ScalesAmountAndKeepsCurrency(string amount, int quantity, string expected)
    {
        var result = new Money(decimal.Parse(amount), CurrencyCode.USD).Multiply(quantity);

        Assert.Equal(new Money(decimal.Parse(expected), CurrencyCode.USD), result);
    }

    [Fact]
    public void Equality_SameAmountAndCurrency_AreEqual()
    {
        Assert.Equal(new Money(5m, CurrencyCode.EUR), new Money(5m, CurrencyCode.EUR));
        Assert.NotEqual(new Money(5m, CurrencyCode.EUR), new Money(5m, CurrencyCode.USD));
        Assert.NotEqual(new Money(5m, CurrencyCode.EUR), new Money(6m, CurrencyCode.EUR));
    }
}
