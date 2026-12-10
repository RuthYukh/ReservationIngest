using System.Data.Common;
using Dapper;

namespace ReservationIngest.Api.Data;

public enum StatsCounter { Created, Updated, Unchanged, Stale, Conflict, Invalid, Throttled }

public sealed record SupplierStatsRow(
    string SupplierId, long Created, long Updated, long Unchanged, long Stale, long Conflict, long Invalid, long Throttled);

public class StatsRepository
{
    /// <summary>Adds 1 to the counter, creating the supplier's row on first use.</summary>
    public virtual async Task IncrementAsync(DbConnection conn, DbTransaction? tx, string supplierId, StatsCounter counter, CancellationToken ct = default)
    {
        // Column name comes from a closed enum switch, never from input.
        var column = counter switch
        {
            StatsCounter.Created => "Created",
            StatsCounter.Updated => "Updated",
            StatsCounter.Unchanged => "Unchanged",
            StatsCounter.Stale => "Stale",
            StatsCounter.Conflict => "Conflict",
            StatsCounter.Invalid => "Invalid",
            StatsCounter.Throttled => "Throttled",
            _ => throw new ArgumentOutOfRangeException(nameof(counter)),
        };
        var sql = $"""
            INSERT INTO SupplierStats (SupplierId, {column}) VALUES (@supplierId, 1)
            ON CONFLICT (SupplierId) DO UPDATE SET {column} = {column} + 1;
            """;
        await conn.ExecuteAsync(new CommandDefinition(sql, new { supplierId }, tx, cancellationToken: ct));
    }

    /// <summary>Returns all-zero stats for a supplier with no row.</summary>
    public async Task<SupplierStatsRow> GetAsync(DbConnection conn, DbTransaction? tx, string supplierId, CancellationToken ct = default)
    {
        const string sql = """
            SELECT SupplierId, Created, Updated, Unchanged, Stale, Conflict, Invalid, Throttled
            FROM SupplierStats WHERE SupplierId = @supplierId;
            """;
        var row = await conn.QuerySingleOrDefaultAsync<SupplierStatsRow>(new CommandDefinition(sql, new { supplierId }, tx, cancellationToken: ct));
        return row ?? new SupplierStatsRow(supplierId, 0, 0, 0, 0, 0, 0, 0);
    }
}
