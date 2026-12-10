namespace ReservationIngest.Api.Models;

/// <summary>
/// Parsed ingest body. Properties are nullable because absence is reported by
/// <see cref="Validation.IngestRequestValidator"/>, not by the parser.
/// </summary>
public sealed record IngestRequest
{
    public string? SupplierId { get; init; }
    public string? ReservationId { get; init; }
    public string? RoomId { get; init; }
    public DateTimeOffset? CheckIn { get; init; }
    public DateTimeOffset? CheckOut { get; init; }
    public decimal? Price { get; init; }
    public DateTimeOffset? UpdatedAtUtc { get; init; }
}
