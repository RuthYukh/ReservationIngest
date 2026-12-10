using System.Data.Common;
using Dapper;

namespace ReservationIngest.Api.Data;

/// <summary>Stateless; every call runs on the caller's connection/transaction so the ingest transaction owns atomicity.</summary>
public sealed class ReservationRepository
{
    /// <returns>true if a row was inserted; false if the key already existed (nothing written).</returns>
    public async Task<bool> TryInsertAsync(DbConnection conn, DbTransaction? tx, StoredReservation r, CancellationToken ct = default)
    {
        const string sql = """
            INSERT INTO Reservations (SupplierId, ReservationId, RoomId, CheckInUtc, CheckOutUtc, PriceThousandths, UpdatedAtUtc)
            VALUES (@SupplierId, @ReservationId, @RoomId, @CheckInUtc, @CheckOutUtc, @PriceThousandths, @UpdatedAtUtc)
            ON CONFLICT (SupplierId, ReservationId) DO NOTHING;
            """;
        var rows = await conn.ExecuteAsync(new CommandDefinition(sql, ToRow(r), tx, cancellationToken: ct));
        return rows == 1;
    }

    public async Task<StoredReservation?> GetAsync(DbConnection conn, DbTransaction? tx, string supplierId, string reservationId, CancellationToken ct = default)
    {
        const string sql = """
            SELECT SupplierId, ReservationId, RoomId, CheckInUtc, CheckOutUtc, PriceThousandths, UpdatedAtUtc
            FROM Reservations WHERE SupplierId = @supplierId AND ReservationId = @reservationId;
            """;
        var row = await conn.QuerySingleOrDefaultAsync<Row>(new CommandDefinition(sql, new { supplierId, reservationId }, tx, cancellationToken: ct));
        return row is null ? null : FromRow(row);
    }

    public async Task UpdateAsync(DbConnection conn, DbTransaction? tx, StoredReservation r, CancellationToken ct = default)
    {
        const string sql = """
            UPDATE Reservations
            SET RoomId = @RoomId, CheckInUtc = @CheckInUtc, CheckOutUtc = @CheckOutUtc,
                PriceThousandths = @PriceThousandths, UpdatedAtUtc = @UpdatedAtUtc
            WHERE SupplierId = @SupplierId AND ReservationId = @ReservationId;
            """;
        await conn.ExecuteAsync(new CommandDefinition(sql, ToRow(r), tx, cancellationToken: ct));
    }

    public async Task<int> CountAsync(DbConnection conn, DbTransaction? tx = null, CancellationToken ct = default) =>
        await conn.ExecuteScalarAsync<int>(new CommandDefinition("SELECT COUNT(*) FROM Reservations;", transaction: tx, cancellationToken: ct));

    private sealed record Row(string SupplierId, string ReservationId, string RoomId, string CheckInUtc, string CheckOutUtc, long PriceThousandths, string UpdatedAtUtc);

    private static object ToRow(StoredReservation r) => new
    {
        r.SupplierId,
        r.ReservationId,
        r.RoomId,
        CheckInUtc = TimestampText.ToText(r.CheckInUtc),
        CheckOutUtc = TimestampText.ToText(r.CheckOutUtc),
        r.PriceThousandths,
        UpdatedAtUtc = TimestampText.ToText(r.UpdatedAtUtc),
    };

    private static StoredReservation FromRow(Row r) => new(
        r.SupplierId, r.ReservationId, r.RoomId,
        TimestampText.FromText(r.CheckInUtc), TimestampText.FromText(r.CheckOutUtc),
        r.PriceThousandths, TimestampText.FromText(r.UpdatedAtUtc));
}
