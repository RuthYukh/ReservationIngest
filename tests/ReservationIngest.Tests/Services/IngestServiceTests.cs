using System.Data.Common;
using Microsoft.Extensions.DependencyInjection;
using ReservationIngest.Api.Data;
using ReservationIngest.Api.Models;
using ReservationIngest.Api.Services;
using ReservationIngest.Tests.Infrastructure;

namespace ReservationIngest.Tests.Services;

public sealed class IngestServiceTests : IDisposable
{
    private readonly TestApiFactory _factory = new();
    private readonly IDbConnectionFactory _connections;
    private readonly ReservationRepository _reservations = new();
    private readonly StatsRepository _stats = new();
    private readonly IngestService _service;

    public IngestServiceTests()
    {
        _factory.CreateClient(); // boots host, which creates the schema
        _connections = _factory.Services.GetRequiredService<IDbConnectionFactory>();
        _service = new IngestService(_connections, _reservations, _stats);
    }

    public void Dispose() => _factory.Dispose();

    private static readonly DateTimeOffset T1000 = new(2026, 7, 1, 10, 0, 0, TimeSpan.Zero);

    private static IngestRequest Req(DateTimeOffset updatedAt, decimal price = 400m, string room = "room-1", string reservation = "res-1") => new()
    {
        SupplierId = "s1",
        ReservationId = reservation,
        RoomId = room,
        CheckIn = new DateTimeOffset(2026, 8, 1, 14, 0, 0, TimeSpan.Zero),
        CheckOut = new DateTimeOffset(2026, 8, 5, 10, 0, 0, TimeSpan.Zero),
        Price = price,
        UpdatedAtUtc = updatedAt,
    };

    private async Task<SupplierStatsRow> StatsAsync()
    {
        await using var c = await _connections.OpenAsync();
        return await _stats.GetAsync(c, null, "s1");
    }

    private async Task<StoredReservation?> RowAsync(string reservation = "res-1")
    {
        await using var c = await _connections.OpenAsync();
        return await _reservations.GetAsync(c, null, "s1", reservation);
    }

    [Fact]
    public async Task Ingest_New_ReturnsCreated()
    {
        var o = await _service.IngestAsync(Req(T1000));
        Assert.Equal(new IngestOutcome(IngestStatus.Created, "res-1", T1000), o);
        Assert.Equal(1, (await StatsAsync()).Created);
        Assert.Equal(400_000, (await RowAsync())!.PriceThousandths);
    }

    [Fact]
    public async Task Ingest_Updated_WritesNewDetails()
    {
        await _service.IngestAsync(Req(T1000));
        var later = T1000.AddMinutes(10);
        var o = await _service.IngestAsync(Req(later, price: 500m));

        Assert.Equal(new IngestOutcome(IngestStatus.Updated, "res-1", later), o);
        var row = (await RowAsync())!;
        Assert.Equal(500_000, row.PriceThousandths);
        Assert.Equal(later, row.UpdatedAtUtc);
        Assert.Equal(1, (await StatsAsync()).Updated);
    }

    [Fact]
    public async Task Ingest_Identical_ReturnsUnchanged()
    {
        await _service.IngestAsync(Req(T1000));
        var o = await _service.IngestAsync(Req(T1000));
        Assert.Equal(IngestStatus.Unchanged, o.Status);
        Assert.Equal(1, (await StatsAsync()).Unchanged);
    }

    [Fact]
    public async Task Ingest_OlderTimestamp_ReturnsStaleAndKeepsNewer()
    {
        await _service.IngestAsync(Req(T1000));
        await _service.IngestAsync(Req(T1000.AddMinutes(10), price: 500m));
        var o = await _service.IngestAsync(Req(T1000.AddMinutes(5), price: 999m));

        Assert.Equal(new IngestOutcome(IngestStatus.Stale, "res-1", T1000.AddMinutes(10)), o);
        var row = (await RowAsync())!;
        Assert.Equal(500_000, row.PriceThousandths);
        Assert.Equal(T1000.AddMinutes(10), row.UpdatedAtUtc);
        Assert.Equal(1, (await StatsAsync()).Stale);
    }

    [Fact]
    public async Task Ingest_SameTimestampDifferentDetails_ReturnsConflictAndKeepsFirst()
    {
        await _service.IngestAsync(Req(T1000, price: 400m));
        var o = await _service.IngestAsync(Req(T1000, price: 450m));

        Assert.Equal(IngestStatus.Conflict, o.Status);
        Assert.Equal(400_000, (await RowAsync())!.PriceThousandths);
        Assert.Equal(1, (await StatsAsync()).Conflict);
    }

    [Fact]
    public async Task Ingest_NewerTimestampSameBusinessFields_ReturnsUpdatedAndAdvancesTimestamp()
    {
        await _service.IngestAsync(Req(T1000));
        var later = T1000.AddMinutes(1);
        var o = await _service.IngestAsync(Req(later));

        Assert.Equal(IngestStatus.Updated, o.Status);
        Assert.Equal(later, (await RowAsync())!.UpdatedAtUtc);
    }

    [Fact]
    public async Task Ingest_IdenticalIncludingTimestamp_ReturnsUnchanged()
    {
        await _service.IngestAsync(Req(T1000));
        Assert.Equal(IngestStatus.Unchanged, (await _service.IngestAsync(Req(T1000))).Status);
    }

    [Fact]
    public async Task Ingest_PriceWrittenAs400_400Point0_400Point00_IsSamePrice()
    {
        // Decimal literals keep their scale, as the JSON parser does for 400 / 400.0 / 400.00.
        var first = await _service.IngestAsync(Req(T1000, price: 400m));
        var second = await _service.IngestAsync(Req(T1000, price: 400.0m));
        var third = await _service.IngestAsync(Req(T1000, price: 400.00m));

        Assert.Equal(IngestStatus.Created, first.Status);
        Assert.Equal(IngestStatus.Unchanged, second.Status);
        Assert.Equal(IngestStatus.Unchanged, third.Status);
        Assert.Equal(2, (await StatsAsync()).Unchanged);
        Assert.Equal(400_000, (await RowAsync())!.PriceThousandths);
    }

    private sealed class FailingStatsRepository : StatsRepository
    {
        public override Task IncrementAsync(DbConnection conn, DbTransaction? tx, string supplierId, StatsCounter counter, CancellationToken ct = default) =>
            throw new InvalidOperationException("injected fault");
    }

    [Fact]
    public async Task Ingest_Created_IncrementsCreatedAtomicallyWithUpsert()
    {
        var faulty = new IngestService(_connections, _reservations, new FailingStatsRepository());
        await Assert.ThrowsAsync<InvalidOperationException>(() => faulty.IngestAsync(Req(T1000)));

        Assert.Null(await RowAsync());
        Assert.Equal(0, (await StatsAsync()).Created);

        // The write lock was released: a normal ingest still works afterwards.
        Assert.Equal(IngestStatus.Created, (await _service.IngestAsync(Req(T1000))).Status);
    }

    [Fact]
    public async Task Ingest_NIdenticalParallelRequests_OneCreatedRestUnchanged()
    {
        const int n = 25;
        var outcomes = await Task.WhenAll(Enumerable.Range(0, n)
            .Select(_ => Task.Run(() => _service.IngestAsync(Req(T1000)))));

        Assert.Equal(1, outcomes.Count(o => o.Status == IngestStatus.Created));
        Assert.Equal(n - 1, outcomes.Count(o => o.Status == IngestStatus.Unchanged));

        await using var c = await _connections.OpenAsync();
        Assert.Equal(1, await _reservations.CountAsync(c));
        var stats = await _stats.GetAsync(c, null, "s1");
        Assert.Equal(1, stats.Created);
        Assert.Equal(n - 1, stats.Unchanged);
    }
}
