namespace Shared.Contracts.SharedModels;

public record Money(decimal Amount, CurrencyCode CurrencyCode)
{
    public Money Add(Money other)
    {
        if (CurrencyCode != other.CurrencyCode)
            throw new InvalidOperationException("Currency mismatch");
        return new Money(Amount + other.Amount, CurrencyCode);
    }

    public Money Multiply(int quantity)
    {
        return new Money(Amount * quantity, CurrencyCode);
    }

    public override string ToString()
    {
        return $"{this.Amount}  {this.CurrencyCode}";
    }
}