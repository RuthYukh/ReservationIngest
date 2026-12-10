using System.Data.Common;
using Dapper;
using ReservationIngest.Api.Data;
using ReservationIngest.Api.Models;

namespace ReservationIngest.Api.Services;

/// <summary>
/// One write transaction per request (NOTES: "Ingest transaction"): BEGIN IMMEDIATE takes the write lock up front,
/// so read-decide-write is race-free across connections. The stats counter moves in the same transaction.
/// </summary>
public sealed class IngestService
{
    private readonly IDbConnectionFactory _connections;
    private readonly ReservationRepository _reservations;
    private readonly StatsRepository _stats;

    public IngestService(IDbConnectionFactory connections, ReservationRepository reservations, StatsRepository stats)
    {
        _connections = connections;
        _reservations = reservations;
        _stats = stats;
    }

    /// <param name="request">Must already have passed <see cref="Validation.IngestRequestValidator"/>.</param>
    public async Task<IngestOutcome> IngestAsync(IngestRequest request, CancellationToken ct = default)
    {
        var incoming = ToStored(request);

        await using var conn = await _connections.OpenAsync(ct);
        await conn.ExecuteAsync(new CommandDefinition("BEGIN IMMEDIATE;", cancellationToken: ct));
        try
        {
            var outcome = await ApplyAsync(conn, incoming, ct);
            await conn.ExecuteAsync(new CommandDefinition("COMMIT;", cancellationToken: ct));
            return outcome;
        }
        catch
        {
            // Roll back with no cancellation token so a cancelled request still releases the write lock.
            try { await conn.ExecuteAsync("ROLLBACK;"); } catch { /* connection is disposed next; SQLite rolls back */ }
            throw;
        }
    }

    private async Task<IngestOutcome> ApplyAsync(DbConnection conn, StoredReservation incoming, CancellationToken ct)
    {
        IngestStatus status;
        var storedUpdatedAt = incoming.UpdatedAtUtc;

        if (await _reservations.TryInsertAsync(conn, null, incoming, ct))
        {
            status = IngestStatus.Created;
        }
        else
        {
            var stored = await _reservations.GetAsync(conn, null, incoming.SupplierId, incoming.ReservationId, ct)
                ?? throw new InvalidOperationException("Reservation vanished inside the write transaction.");
            storedUpdatedAt = stored.UpdatedAtUtc;

            if (incoming.UpdatedAtUtc < stored.UpdatedAtUtc)
            {
                status = IngestStatus.Stale;
            }
            else if (incoming.UpdatedAtUtc == stored.UpdatedAtUtc)
            {
                status = incoming == stored ? IngestStatus.Unchanged : IngestStatus.Conflict;
            }
            else
            {
                // Newer timestamp: always written, even if only the timestamp changed (D23).
                await _reservations.UpdateAsync(conn, null, incoming, ct);
                storedUpdatedAt = incoming.UpdatedAtUtc;
                status = IngestStatus.Updated;
            }
        }

        await _stats.IncrementAsync(conn, null, incoming.SupplierId, ToCounter(status), ct);
        return new IngestOutcome(status, incoming.ReservationId, storedUpdatedAt);
    }

    private static StatsCounter ToCounter(IngestStatus status) => status switch
    {
        IngestStatus.Created => StatsCounter.Created,
        IngestStatus.Updated => StatsCounter.Updated,
        IngestStatus.Unchanged => StatsCounter.Unchanged,
        IngestStatus.Stale => StatsCounter.Stale,
        IngestStatus.Conflict => StatsCounter.Conflict,
        _ => throw new ArgumentOutOfRangeException(nameof(status)),
    };

    private static StoredReservation ToStored(IngestRequest r) => new(
        r.SupplierId!, r.ReservationId!, r.RoomId!,
        r.CheckIn!.Value.ToUniversalTime(), r.CheckOut!.Value.ToUniversalTime(),
        PriceConverter.ToThousandths(r.Price!.Value),
        r.UpdatedAtUtc!.Value.ToUniversalTime());
}
