using System.Globalization;
using System.Text.Json;
using ReservationIngest.Api.Models;

namespace ReservationIngest.Api.Validation;

public sealed record ParseResult(IngestRequest? Request, IReadOnlyList<string> Errors)
{
    public bool Success => Request is not null && Errors.Count == 0;
}

/// <summary>Strict hand-written parser for the raw ingest body.</summary>
public static class RequestParser
{
    /// <summary>
    /// Returns the supplierId only if the body is a JSON object whose "supplierId" is a non-blank string.
    /// Used for throttling before full parsing; null means "not throttled, plain 400".
    /// </summary>
    public static string? TryExtractSupplierId(string body)
    {
        try
        {
            using var doc = JsonDocument.Parse(body);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) return null;
            if (!doc.RootElement.TryGetProperty("supplierId", out var el) || el.ValueKind != JsonValueKind.String) return null;
            var s = el.GetString();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }
        catch (JsonException) { return null; }
    }

    public static ParseResult Parse(string body)
    {
        JsonDocument doc;
        try { doc = JsonDocument.Parse(body); }
        catch (JsonException) { return new ParseResult(null, new[] { "Body is not valid JSON." }); }

        using (doc)
        {
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new ParseResult(null, new[] { "Body must be a JSON object." });

            var errors = new List<string>();
            var request = new IngestRequest
            {
                SupplierId = ReadString(root, "supplierId", errors),
                ReservationId = ReadString(root, "reservationId", errors),
                RoomId = ReadString(root, "roomId", errors),
                CheckIn = ReadDate(root, "checkIn", errors),
                CheckOut = ReadDate(root, "checkOut", errors),
                Price = ReadPrice(root, "price", errors),
                UpdatedAtUtc = ReadDate(root, "updatedAtUtc", errors),
            };
            return new ParseResult(request, errors);
        }
    }

    // Absent or JSON null => null (reported as missing by the validator). Wrong type => parse error.
    private static bool TryGet(JsonElement root, string name, out JsonElement el) =>
        root.TryGetProperty(name, out el) && el.ValueKind != JsonValueKind.Null;

    private static string? ReadString(JsonElement root, string name, List<string> errors)
    {
        if (!TryGet(root, name, out var el)) return null;
        if (el.ValueKind == JsonValueKind.String) return el.GetString();
        errors.Add($"'{name}' must be a string.");
        return null;
    }

    private static decimal? ReadPrice(JsonElement root, string name, List<string> errors)
    {
        if (!TryGet(root, name, out var el)) return null;
        if (el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out var d)) return d;
        errors.Add($"'{name}' must be a number.");
        return null;
    }

    private static DateTimeOffset? ReadDate(JsonElement root, string name, List<string> errors)
    {
        if (!TryGet(root, name, out var el)) return null;
        if (el.ValueKind != JsonValueKind.String)
        {
            errors.Add($"'{name}' must be an ISO-8601 date string.");
            return null;
        }
        var s = el.GetString()!;
        if (!DateTimeOffset.TryParseExact(s, IsoFormats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var value)
            || !HasUtcOffset(s))
        {
            errors.Add($"'{name}' must be an ISO-8601 date with offset Z or +00:00.");
            return null;
        }
        return value.ToUniversalTime();
    }

    // Strict ISO-8601 date-time (seconds required, optional fraction up to 7 digits, then an offset).
    private static readonly string[] IsoFormats =
    {
        "yyyy'-'MM'-'dd'T'HH':'mm':'ssK",
        "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'fK", "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'ffK", "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'fffK",
        "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'ffffK", "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'fffffK",
        "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'ffffffK", "yyyy'-'MM'-'dd'T'HH':'mm':'ss'.'fffffffK",
    };

    // N3: only "Z" or "+00:00" accepted; no offset or any other offset is rejected.
    private static bool HasUtcOffset(string s) =>
        s.EndsWith("Z", StringComparison.Ordinal) || s.EndsWith("+00:00", StringComparison.Ordinal);
}
