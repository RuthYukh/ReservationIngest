using ReservationIngest.Api.Models;

namespace ReservationIngest.Api.Services;

/// <summary>Result of processing one (already validated) ingest request.</summary>
public sealed record IngestOutcome(IngestStatus Status, string ReservationId, DateTimeOffset StoredUpdatedAtUtc);
