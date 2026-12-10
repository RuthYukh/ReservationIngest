namespace ReservationIngest.Api.Models;

/// <summary>Serialized as camelCase strings (configured with JsonStringEnumConverter in Phase 5).</summary>
public enum IngestStatus { Created, Updated, Unchanged, Stale, Conflict }

public sealed record IngestResponse(IngestStatus Status, string ReservationId, DateTimeOffset StoredUpdatedAtUtc);
