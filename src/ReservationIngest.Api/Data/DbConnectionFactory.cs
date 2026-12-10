using System.Data.Common;
using Microsoft.Data.Sqlite;

namespace ReservationIngest.Api.Data;

public sealed class DbConnectionFactory : IDbConnectionFactory
{
    private const int BusyTimeoutMs = 5000;
    private readonly string _connectionString;

    public DbConnectionFactory(string connectionString) => _connectionString = connectionString;

    public async Task<DbConnection> OpenAsync(CancellationToken ct = default)
    {
        var connection = new SqliteConnection(_connectionString);
        try
        {
            await connection.OpenAsync(ct);
            await using var cmd = connection.CreateCommand();
            // WAL lets readers run alongside the single writer; busy_timeout makes writers wait for the lock.
            cmd.CommandText = $"PRAGMA journal_mode=WAL; PRAGMA busy_timeout={BusyTimeoutMs};";
            await cmd.ExecuteNonQueryAsync(ct);
            return connection;
        }
        catch
        {
            await connection.DisposeAsync();
            throw;
        }
    }
}
