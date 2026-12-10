using ReservationIngest.Api.Data;

namespace ReservationIngest.Tests.Data;

public class PriceConverterTests
{
    [Theory]
    [InlineData("450.00", 450_000)]
    [InlineData("400", 400_000)]
    [InlineData("400.0", 400_000)]
    [InlineData("0", 0)]
    [InlineData("0.001", 1)]
    [InlineData("12.345", 12_345)]
    [InlineData("1234567.891", 1_234_567_891)]
    public void Ingest_PriceWith3Decimals_RoundTripsExactly(string text, long expected)
    {
        var price = decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        Assert.True(PriceConverter.TryToThousandths(price, out var thousandths));
        Assert.Equal(expected, thousandths);
        Assert.Equal(price, PriceConverter.FromThousandths(thousandths));
    }

    [Theory]
    [InlineData("0.0001")]
    [InlineData("12.3456")]
    [InlineData("0.0005")]
    public void MoreThan3Decimals_IsRejectedNotRounded(string text)
    {
        var price = decimal.Parse(text, System.Globalization.CultureInfo.InvariantCulture);
        Assert.False(PriceConverter.TryToThousandths(price, out _));
        Assert.Throws<ArgumentOutOfRangeException>(() => PriceConverter.ToThousandths(price));
    }

    [Fact]
    public void Overflow_IsRejected() =>
        Assert.False(PriceConverter.TryToThousandths(decimal.MaxValue, out _));
}
