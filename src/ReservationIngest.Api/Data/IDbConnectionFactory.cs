using System.Data.Common;

namespace ReservationIngest.Api.Data;

public interface IDbConnectionFactory
{
    /// <summary>Opens a new connection (WAL mode, busy timeout applied). Caller disposes.</summary>
    Task<DbConnection> OpenAsync(CancellationToken ct = default);
}
