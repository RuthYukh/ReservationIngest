using System.Globalization;
using System.Text;

namespace ReservationIngest.Tests.Infrastructure;

public static class IngestClientExtensions
{
    public const string IngestPath = "/api/reservations/ingest";

    public static string StatsPath(string supplierId) =>
        $"/api/reservations/stats/{Uri.EscapeDataString(supplierId)}";

    /// <summary>Posts the string as-is, with a JSON content type (no re-serialisation).</summary>
    public static Task<HttpResponseMessage> PostRawJsonAsync(this HttpClient client, string json) =>
        client.PostAsync(IngestPath, new StringContent(json, Encoding.UTF8, "application/json"));

    /// <summary>
    /// Builds a valid ingest body as raw JSON. <paramref name="price"/> is written verbatim so tests
    /// can send 400, 400.0 or 400.00. Pass null for any field to omit it.
    /// </summary>
    public static string ValidBody(
        string? supplierId = "supplier-1",
        string? reservationId = "res-1",
        string? roomId = "room-1",
        string? checkIn = "2026-08-01T14:00:00Z",
        string? checkOut = "2026-08-05T10:00:00Z",
        string? price = "400.00",
        string? updatedAtUtc = "2026-07-01T10:00:00Z")
    {
        var fields = new List<string>();
        void Str(string name, string? v) { if (v is not null) fields.Add($"\"{name}\":{JsonString(v)}"); }

        Str("supplierId", supplierId);
        Str("reservationId", reservationId);
        Str("roomId", roomId);
        Str("checkIn", checkIn);
        Str("checkOut", checkOut);
        if (price is not null) fields.Add($"\"price\":{price}");
        Str("updatedAtUtc", updatedAtUtc);
        return "{" + string.Join(",", fields) + "}";
    }

    public static string Timestamp(DateTimeOffset t) =>
        t.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture);

    private static string JsonString(string v) => System.Text.Json.JsonSerializer.Serialize(v);
}
