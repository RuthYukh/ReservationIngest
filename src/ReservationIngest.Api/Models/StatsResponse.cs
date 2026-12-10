namespace ReservationIngest.Api.Models;

public sealed record StatsBreakdown(long Created, long Updated, long Unchanged, long Stale, long Conflict, long Invalid);

public sealed record StatsResponse(string SupplierId, long Ingested, long Throttled, StatsBreakdown Breakdown);
