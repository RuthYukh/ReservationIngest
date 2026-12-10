using Dapper;

namespace ReservationIngest.Api.Data;

public sealed class SchemaInitializer
{
    private const string Sql = """
        CREATE TABLE IF NOT EXISTS Reservations (
            SupplierId       TEXT    NOT NULL,
            ReservationId    TEXT    NOT NULL,
            RoomId           TEXT    NOT NULL,
            CheckInUtc       TEXT    NOT NULL,
            CheckOutUtc      TEXT    NOT NULL,
            PriceThousandths INTEGER NOT NULL,
            UpdatedAtUtc     TEXT    NOT NULL,
            PRIMARY KEY (SupplierId, ReservationId)
        ) WITHOUT ROWID;

        CREATE TABLE IF NOT EXISTS SupplierStats (
            SupplierId TEXT    NOT NULL PRIMARY KEY,
            Created    INTEGER NOT NULL DEFAULT 0,
            Updated    INTEGER NOT NULL DEFAULT 0,
            Unchanged  INTEGER NOT NULL DEFAULT 0,
            Stale      INTEGER NOT NULL DEFAULT 0,
            Conflict   INTEGER NOT NULL DEFAULT 0,
            Invalid    INTEGER NOT NULL DEFAULT 0,
            Throttled  INTEGER NOT NULL DEFAULT 0
        ) WITHOUT ROWID;
        """;

    private readonly IDbConnectionFactory _connections;

    public SchemaInitializer(IDbConnectionFactory connections) => _connections = connections;

    public async Task InitializeAsync(CancellationToken ct = default)
    {
        await using var connection = await _connections.OpenAsync(ct);
        await connection.ExecuteAsync(new CommandDefinition(Sql, cancellationToken: ct));
    }
}
