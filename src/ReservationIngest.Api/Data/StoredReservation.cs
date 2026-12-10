using System.Globalization;

namespace ReservationIngest.Api.Data;

public sealed record StoredReservation(
    string SupplierId,
    string ReservationId,
    string RoomId,
    DateTimeOffset CheckInUtc,
    DateTimeOffset CheckOutUtc,
    long PriceThousandths,
    DateTimeOffset UpdatedAtUtc);

/// <summary>Fixed-width ISO-8601 UTC text, so string comparison equals time comparison.</summary>
public static class TimestampText
{
    private const string Format = "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'fffffff'Z'";

    public static string ToText(DateTimeOffset value) =>
        value.UtcDateTime.ToString(Format, CultureInfo.InvariantCulture);

    public static DateTimeOffset FromText(string text) =>
        new(DateTime.ParseExact(text, Format, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal), TimeSpan.Zero);
}
