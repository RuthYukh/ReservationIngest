namespace ReservationIngest.Api.Data;

/// <summary>Converts between decimal prices and integer thousandths (3 decimal places max).</summary>
public static class PriceConverter
{
    private const decimal Scale = 1000m;

    /// <summary>Returns false if the price has more than 3 significant decimals or overflows. Trailing zeros are fine.</summary>
    public static bool TryToThousandths(decimal price, out long thousandths)
    {
        thousandths = 0;
        if (price < long.MinValue / Scale || price > long.MaxValue / Scale) return false;
        var scaled = price * Scale;
        if (scaled != decimal.Truncate(scaled)) return false;
        thousandths = (long)scaled;
        return true;
    }

    public static long ToThousandths(decimal price) =>
        TryToThousandths(price, out var t)
            ? t
            : throw new ArgumentOutOfRangeException(nameof(price), price, "Price must have at most 3 decimal places.");

    public static decimal FromThousandths(long thousandths) => thousandths / Scale;
}
