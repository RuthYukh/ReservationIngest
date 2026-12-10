using ReservationIngest.Api.Models;
using ReservationIngest.Api.Validation;

namespace ReservationIngest.Tests.Validation;

public class RequestValidationTests
{
    private static string Body(
        string supplierId = "\"s1\"", string reservationId = "\"r1\"", string roomId = "\"101\"",
        string checkIn = "\"2026-07-01T14:00:00Z\"", string checkOut = "\"2026-07-03T10:00:00Z\"",
        string price = "400", string updatedAtUtc = "\"2026-07-01T10:00:00Z\"")
    {
        var fields = new Dictionary<string, string>
        {
            ["supplierId"] = supplierId, ["reservationId"] = reservationId, ["roomId"] = roomId,
            ["checkIn"] = checkIn, ["checkOut"] = checkOut, ["price"] = price, ["updatedAtUtc"] = updatedAtUtc,
        };
        // A null/absent value (use "") omits the field entirely.
        return "{" + string.Join(",", fields.Where(f => f.Value != "").Select(f => $"\"{f.Key}\":{f.Value}")) + "}";
    }

    private static IReadOnlyList<string> Errors(string body)
    {
        var parsed = RequestParser.Parse(body);
        return parsed.Errors.Concat(parsed.Request is null ? [] : IngestRequestValidator.Validate(parsed.Request)).ToList();
    }

    [Fact] public void ValidBody_HasNoErrors() => Assert.Empty(Errors(Body()));

    [Theory]
    [InlineData("\"\"")] [InlineData("\"   \"")] [InlineData("")]
    public void BlankSupplierId(string v) => Assert.Contains(Errors(Body(supplierId: v)), e => e.Contains("supplierId"));

    [Theory]
    [InlineData("\"\"")] [InlineData("\"   \"")] [InlineData("")]
    public void BlankReservationId(string v) => Assert.Contains(Errors(Body(reservationId: v)), e => e.Contains("reservationId"));

    [Theory]
    [InlineData("\"\"")] [InlineData("\"   \"")] [InlineData("")]
    public void BlankRoomId(string v) => Assert.Contains(Errors(Body(roomId: v)), e => e.Contains("roomId"));

    [Theory]
    [InlineData("\"2026-07-01T14:00:00Z\"")] // equal
    [InlineData("\"2026-07-01T10:00:00Z\"")] // before
    public void CheckOutNotAfterCheckIn(string checkOut) =>
        Assert.Contains(Errors(Body(checkOut: checkOut)), e => e.Contains("checkOut"));

    [Fact] public void NegativePrice() => Assert.Contains(Errors(Body(price: "-1")), e => e.Contains("price"));
    [Fact] public void ZeroPrice_IsAccepted() => Assert.Empty(Errors(Body(price: "0")));
    [Fact] public void MissingUpdatedAtUtc() => Assert.Contains(Errors(Body(updatedAtUtc: "")), e => e.Contains("updatedAtUtc"));

    [Fact]
    public void PastCheckIn_IsAccepted() =>
        Assert.Empty(Errors(Body(checkIn: "\"2001-01-01T00:00:00Z\"", checkOut: "\"2001-01-02T00:00:00Z\"")));

    [Fact] public void PriceWithMoreThan3Decimals() => Assert.Contains(Errors(Body(price: "400.0001")), e => e.Contains("3 decimal"));

    [Theory]
    [InlineData("400")] [InlineData("400.0")] [InlineData("400.00")] [InlineData("400.123")]
    public void PriceWithUpTo3Decimals_IsAccepted(string price) => Assert.Empty(Errors(Body(price: price)));

    [Fact]
    public void PriceRawFormsParseToEqualDecimals()
    {
        var prices = new[] { "400", "400.0", "400.00" }.Select(p => RequestParser.Parse(Body(price: p)).Request!.Price).ToList();
        Assert.All(prices, p => Assert.Equal(400m, p));
    }

    [Theory]
    [InlineData("\"2026-07-01T14:00:00Z\"")]
    [InlineData("\"2026-07-01T14:00:00+00:00\"")]
    [InlineData("\"2026-07-01T14:00:00.1234567Z\"")]
    public void UtcOffsets_AreAccepted(string d) => Assert.Empty(Errors(Body(checkIn: d)));

    [Theory]
    [InlineData("\"2026-07-01T14:00:00+02:00\"")]
    [InlineData("\"2026-07-01T14:00:00-05:00\"")]
    [InlineData("\"2026-07-01T14:00:00\"")]
    [InlineData("\"2026-07-01\"")]
    [InlineData("\"garbage\"")]
    [InlineData("\"8/1/2026 12:00 AM Z\"")]
    [InlineData("\"Aug 1 2026 00:00:00 Z\"")]
    [InlineData("\"2026-08-01 00:00:00Z\"")]
    [InlineData("\"2026-08-01T00:00Z\"")]
    [InlineData("\"2026-08-01T00:00:00.Z\"")]
    [InlineData("\"2026-08-01T00:00:00.12345678Z\"")]
    [InlineData("\"2026-08-01T00:00:00z\"")]
    public void NonUtcOrOffsetlessDates_AreRejected(string d) => Assert.Contains(Errors(Body(checkIn: d)), e => e.Contains("checkIn"));

    [Theory]
    [InlineData("price", "\"400\"")]
    [InlineData("checkIn", "12345")]
    [InlineData("roomId", "42")]
    [InlineData("reservationId", "true")]
    [InlineData("updatedAtUtc", "{}")]
    public void WrongTypedFields_AreRejected(string field, string raw)
    {
        var body = field switch
        {
            "price" => Body(price: raw), "checkIn" => Body(checkIn: raw), "roomId" => Body(roomId: raw),
            "reservationId" => Body(reservationId: raw), _ => Body(updatedAtUtc: raw),
        };
        var parsed = RequestParser.Parse(body);
        Assert.False(parsed.Success);
        Assert.Contains(parsed.Errors, e => e.Contains(field));
        Assert.Equal("s1", RequestParser.TryExtractSupplierId(body)); // N1: still throttle-counted
    }

    [Fact]
    public void WhitespaceIds_AreNotTrimmed()
    {
        var req = RequestParser.Parse(Body(supplierId: "\" s1 \"", reservationId: "\" R1\"")).Request!;
        Assert.Equal(" s1 ", req.SupplierId);
        Assert.Equal(" R1", req.ReservationId);
        Assert.Empty(IngestRequestValidator.Validate(req));
    }

    [Fact]
    public void IdsAreCaseSensitive()
    {
        Assert.Equal("S1", RequestParser.Parse(Body(supplierId: "\"S1\"")).Request!.SupplierId);
        Assert.NotEqual("s1", RequestParser.Parse(Body(supplierId: "\"S1\"")).Request!.SupplierId);
    }

    [Theory]
    [InlineData("not json")] [InlineData("[]")] [InlineData("")] [InlineData("{}")] [InlineData("{\"supplierId\":\"  \"}")]
    [InlineData("{\"supplierId\":5}")] [InlineData("{\"supplierId\":null}")]
    public void ExtractSupplierId_NullForUnusableBodies(string body) => Assert.Null(RequestParser.TryExtractSupplierId(body));

    [Fact] public void ExtractSupplierId_ReturnsExactValue() => Assert.Equal(" s1 ", RequestParser.TryExtractSupplierId("{\"supplierId\":\" s1 \"}"));

    [Theory]
    [InlineData("not json")] [InlineData("[]")]
    public void UnparsableBody_ReportsError(string body) => Assert.False(RequestParser.Parse(body).Success);
}
