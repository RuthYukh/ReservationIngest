using Microsoft.Extensions.DependencyInjection;
using ReservationIngest.Api.Data;
using ReservationIngest.Tests.Infrastructure;

namespace ReservationIngest.Tests.Data;

public sealed class DataLayerTests : IDisposable
{
    private readonly TestApiFactory _factory = new();
    private readonly IDbConnectionFactory _connections;
    private readonly ReservationRepository _reservations = new();
    private readonly StatsRepository _stats = new();

    public DataLayerTests()
    {
        _factory.CreateClient(); // boots host, which creates the schema
        _connections = _factory.Services.GetRequiredService<IDbConnectionFactory>();
    }

    public void Dispose() => _factory.Dispose();

    private static StoredReservation Sample(string supplier, string reservation, long price = 450_000) => new(
        supplier, reservation, "room-1",
        new DateTimeOffset(2026, 8, 1, 0, 0, 0, TimeSpan.Zero),
        new DateTimeOffset(2026, 8, 3, 0, 0, 0, TimeSpan.Zero),
        price,
        new DateTimeOffset(2026, 7, 1, 10, 15, 0, TimeSpan.Zero));

    [Fact]
    public async Task Identity_SameReservationIdUnderTwoSuppliers_GivesTwoRows()
    {
        await using var conn = await _connections.OpenAsync();
        Assert.True(await _reservations.TryInsertAsync(conn, null, Sample("A", "r1", 100_000)));
        Assert.True(await _reservations.TryInsertAsync(conn, null, Sample("B", "r1", 200_000)));

        Assert.Equal(2, await _reservations.CountAsync(conn));
        Assert.Equal(100_000, (await _reservations.GetAsync(conn, null, "A", "r1"))!.PriceThousandths);
        Assert.Equal(200_000, (await _reservations.GetAsync(conn, null, "B", "r1"))!.PriceThousandths);
    }

    [Fact]
    public async Task Insert_DuplicateKey_DoesNothingAndReturnsFalse()
    {
        await using var conn = await _connections.OpenAsync();
        Assert.True(await _reservations.TryInsertAsync(conn, null, Sample("A", "r1", 100_000)));
        Assert.False(await _reservations.TryInsertAsync(conn, null, Sample("A", "r1", 999_000)));

        Assert.Equal(1, await _reservations.CountAsync(conn));
        Assert.Equal(100_000, (await _reservations.GetAsync(conn, null, "A", "r1"))!.PriceThousandths);
    }

    [Fact]
    public async Task Ids_AreCaseSensitiveAndUntrimmed()
    {
        await using var conn = await _connections.OpenAsync();
        await _reservations.TryInsertAsync(conn, null, Sample("A", "r1"));
        await _reservations.TryInsertAsync(conn, null, Sample("A", "R1"));
        await _reservations.TryInsertAsync(conn, null, Sample("A", "r1 "));
        Assert.Equal(3, await _reservations.CountAsync(conn));
    }

    [Fact]
    public async Task Update_ChangesStoredFieldsAndRoundTripsTimestamps()
    {
        await using var conn = await _connections.OpenAsync();
        var original = Sample("A", "r1");
        await _reservations.TryInsertAsync(conn, null, original);

        var changed = original with { RoomId = "room-2", PriceThousandths = 1_234, UpdatedAtUtc = original.UpdatedAtUtc.AddMinutes(10) };
        await _reservations.UpdateAsync(conn, null, changed);

        Assert.Equal(changed, await _reservations.GetAsync(conn, null, "A", "r1"));
    }

    [Fact]
    public async Task Get_Missing_ReturnsNull()
    {
        await using var conn = await _connections.OpenAsync();
        Assert.Null(await _reservations.GetAsync(conn, null, "A", "nope"));
    }

    [Fact]
    public async Task TimestampText_IsFixedWidthAndSortsChronologically()
    {
        var a = TimestampText.ToText(new DateTimeOffset(2026, 7, 1, 10, 0, 0, TimeSpan.Zero));
        var b = TimestampText.ToText(new DateTimeOffset(2026, 7, 1, 10, 0, 0, 1, TimeSpan.Zero));
        Assert.Equal("2026-07-01T10:00:00.0000000Z", a);
        Assert.Equal(a.Length, b.Length);
        Assert.True(string.CompareOrdinal(a, b) < 0);
        await Task.CompletedTask;
    }

    [Fact]
    public async Task Counter_FirstIncrementCreatesRow_ThenAccumulates()
    {
        await using var conn = await _connections.OpenAsync();
        var before = await _stats.GetAsync(conn, null, "A");
        Assert.Equal(new SupplierStatsRow("A", 0, 0, 0, 0, 0, 0, 0), before);

        await _stats.IncrementAsync(conn, null, "A", StatsCounter.Created);
        await _stats.IncrementAsync(conn, null, "A", StatsCounter.Throttled);
        await _stats.IncrementAsync(conn, null, "A", StatsCounter.Throttled);

        Assert.Equal(new SupplierStatsRow("A", 1, 0, 0, 0, 0, 0, 2), await _stats.GetAsync(conn, null, "A"));
        Assert.Equal(0, (await _stats.GetAsync(conn, null, "B")).Created);
    }

    [Theory]
    [InlineData(StatsCounter.Created)]
    [InlineData(StatsCounter.Updated)]
    [InlineData(StatsCounter.Unchanged)]
    [InlineData(StatsCounter.Stale)]
    [InlineData(StatsCounter.Conflict)]
    [InlineData(StatsCounter.Invalid)]
    [InlineData(StatsCounter.Throttled)]
    public async Task Counter_EachCounterMapsToItsOwnColumn(StatsCounter counter)
    {
        await using var conn = await _connections.OpenAsync();
        await _stats.IncrementAsync(conn, null, "A", counter);
        var row = await _stats.GetAsync(conn, null, "A");
        var values = new[] { row.Created, row.Updated, row.Unchanged, row.Stale, row.Conflict, row.Invalid, row.Throttled };
        Assert.Equal(1, values.Sum());
        Assert.Equal(1, values[(int)counter]);
    }

    [Fact]
    public async Task Transaction_Rollback_UndoesReservationAndCounter()
    {
        await using var conn = await _connections.OpenAsync();
        await using (var tx = await conn.BeginTransactionAsync())
        {
            await _reservations.TryInsertAsync(conn, tx, Sample("A", "r1"));
            await _stats.IncrementAsync(conn, tx, "A", StatsCounter.Created);
            await tx.RollbackAsync();
        }
        Assert.Equal(0, await _reservations.CountAsync(conn));
        Assert.Equal(0, (await _stats.GetAsync(conn, null, "A")).Created);
    }

    [Fact]
    public async Task Connection_UsesWalMode()
    {
        await using var conn = await _connections.OpenAsync();
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = "PRAGMA journal_mode;";
        Assert.Equal("wal", (string?)await cmd.ExecuteScalarAsync());
    }
}
