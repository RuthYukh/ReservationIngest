using System.Data.Common;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using ReservationIngest.Api.Data;
using ReservationIngest.Api.RateLimiting;
using ReservationIngest.Tests.Infrastructure;
using static ReservationIngest.Tests.Infrastructure.IngestClientExtensions;

namespace ReservationIngest.Tests.Http;

public sealed class ReservationEndpointTests : IDisposable
{
    private readonly TestApiFactory _factory = new();
    private readonly HttpClient _client;

    public ReservationEndpointTests() => _client = _factory.CreateClient();

    public void Dispose() { _client.Dispose(); _factory.Dispose(); }

    private static async Task<JsonElement> JsonAsync(HttpResponseMessage r) =>
        (await r.Content.ReadFromJsonAsync<JsonElement>());

    private async Task<JsonElement> StatsAsync(string supplier = "supplier-1")
    {
        var r = await _client.GetAsync(StatsPath(supplier));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await JsonAsync(r);
    }

    private async Task<long> RowCountAsync(IServiceProvider? sp = null)
    {
        var f = (sp ?? _factory.Services).GetRequiredService<IDbConnectionFactory>();
        await using DbConnection c = await f.OpenAsync();
        await using var cmd = c.CreateCommand();
        cmd.CommandText = "SELECT COUNT(*) FROM Reservations";
        return (long)(await cmd.ExecuteScalarAsync())!;
    }

    [Fact]
    public async Task Ingest_New_Returns201Created()
    {
        var r = await _client.PostRawJsonAsync(ValidBody());
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var j = await JsonAsync(r);
        Assert.Equal("created", j.GetProperty("status").GetString());
        Assert.Equal("res-1", j.GetProperty("reservationId").GetString());
        Assert.Equal(DateTimeOffset.Parse("2026-07-01T10:00:00Z"), j.GetProperty("storedUpdatedAtUtc").GetDateTimeOffset());
    }

    [Fact]
    public async Task Ingest_Updated_Returns200Updated()
    {
        await _client.PostRawJsonAsync(ValidBody());
        var r = await _client.PostRawJsonAsync(ValidBody(price: "450", updatedAtUtc: "2026-07-01T10:10:00Z"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("updated", (await JsonAsync(r)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Ingest_Identical_Returns200Unchanged()
    {
        await _client.PostRawJsonAsync(ValidBody());
        var r = await _client.PostRawJsonAsync(ValidBody());
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("unchanged", (await JsonAsync(r)).GetProperty("status").GetString());
    }

    [Fact]
    public async Task Ingest_OlderTimestamp_Returns200StaleAndKeepsNewer()
    {
        await _client.PostRawJsonAsync(ValidBody(updatedAtUtc: "2026-07-01T10:00:00Z"));
        await _client.PostRawJsonAsync(ValidBody(price: "450", updatedAtUtc: "2026-07-01T10:10:00Z"));
        var r = await _client.PostRawJsonAsync(ValidBody(price: "999", updatedAtUtc: "2026-07-01T10:05:00Z"));

        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var j = await JsonAsync(r);
        Assert.Equal("stale", j.GetProperty("status").GetString());
        Assert.Equal(DateTimeOffset.Parse("2026-07-01T10:10:00Z"), j.GetProperty("storedUpdatedAtUtc").GetDateTimeOffset());

        var f = _factory.Services.GetRequiredService<IDbConnectionFactory>();
        await using var c = await f.OpenAsync();
        var row = await new ReservationRepository().GetAsync(c, null, "supplier-1", "res-1");
        Assert.Equal(450_000, row!.PriceThousandths);
    }

    [Fact]
    public async Task Ingest_SameTimestampDifferentDetails_Returns409AndKeepsFirst()
    {
        await _client.PostRawJsonAsync(ValidBody(price: "400"));
        var r = await _client.PostRawJsonAsync(ValidBody(price: "500"));
        Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
        Assert.Equal("conflict", (await JsonAsync(r)).GetProperty("status").GetString());

        var f = _factory.Services.GetRequiredService<IDbConnectionFactory>();
        await using var c = await f.OpenAsync();
        Assert.Equal(400_000, (await new ReservationRepository().GetAsync(c, null, "supplier-1", "res-1"))!.PriceThousandths);
    }

    [Fact]
    public async Task Ingest_Throttled_Returns429WithRetryAfterAndProblemDetails()
    {
        for (var i = 0; i < SupplierRateLimiter.Limit; i++)
            Assert.NotEqual(HttpStatusCode.TooManyRequests, (await _client.PostRawJsonAsync(ValidBody())).StatusCode);

        _factory.Time.Advance(TimeSpan.FromSeconds(10));
        var r = await _client.PostRawJsonAsync(ValidBody());

        Assert.Equal(HttpStatusCode.TooManyRequests, r.StatusCode);
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType!.MediaType);
        Assert.Equal("50", r.Headers.GetValues("Retry-After").Single());
        Assert.Equal(429, (await JsonAsync(r)).GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task Ingest_Throttled_IncrementsThrottledInDb()
    {
        for (var i = 0; i < SupplierRateLimiter.Limit + 3; i++)
            await _client.PostRawJsonAsync(ValidBody());

        var s = await StatsAsync();
        Assert.Equal(3, s.GetProperty("throttled").GetInt64());
        Assert.Equal(1, s.GetProperty("ingested").GetInt64());
    }

    [Fact]
    public async Task Ingest_InvalidBody_Returns400ProblemDetails()
    {
        var r = await _client.PostRawJsonAsync(ValidBody(roomId: " "));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType!.MediaType);
        var j = await JsonAsync(r);
        Assert.Equal(400, j.GetProperty("status").GetInt32());
        Assert.NotEmpty(j.GetProperty("errors").EnumerateArray());
        Assert.Equal(1, (await StatsAsync()).GetProperty("breakdown").GetProperty("invalid").GetInt64());
    }

    [Fact]
    public async Task Ingest_WrongTypedField_Returns400AndCountsInvalid()
    {
        var r = await _client.PostRawJsonAsync(ValidBody(price: "\"400\""));
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal(1, (await StatsAsync()).GetProperty("breakdown").GetProperty("invalid").GetInt64());
    }

    [Theory]
    [InlineData("{not json")]
    [InlineData("[]")]
    [InlineData("{\"reservationId\":\"r\"}")]
    [InlineData("{\"supplierId\":\"  \"}")]
    public async Task Ingest_MalformedBodyWithoutSupplierId_Returns400AndIsNotThrottled(string body)
    {
        for (var i = 0; i < SupplierRateLimiter.Limit + 20; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostRawJsonAsync(body)).StatusCode);
    }

    [Fact]
    public async Task Ingest_InvalidBodiesWithValidSupplier_CountTowardQuota()
    {
        for (var i = 0; i < SupplierRateLimiter.Limit; i++)
            Assert.Equal(HttpStatusCode.BadRequest, (await _client.PostRawJsonAsync(ValidBody(roomId: null))).StatusCode);

        Assert.Equal(HttpStatusCode.TooManyRequests, (await _client.PostRawJsonAsync(ValidBody())).StatusCode);
    }

    [Fact]
    public async Task Stats_UnknownSupplier_Returns200WithAllZeros()
    {
        var s = await StatsAsync("nobody");
        Assert.Equal("nobody", s.GetProperty("supplierId").GetString());
        Assert.Equal(0, s.GetProperty("ingested").GetInt64());
        Assert.Equal(0, s.GetProperty("throttled").GetInt64());
        foreach (var name in new[] { "created", "updated", "unchanged", "stale", "conflict", "invalid" })
            Assert.Equal(0, s.GetProperty("breakdown").GetProperty(name).GetInt64());
    }

    [Theory]
    [InlineData("%20")]
    [InlineData("%20%20")]
    public async Task Stats_BlankSupplierId_Returns400(string id)
    {
        var r = await _client.GetAsync($"/api/reservations/stats/{id}");
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Stats_AfterMixedSequence_AreConsistent()
    {
        await _client.PostRawJsonAsync(ValidBody(reservationId: "a"));                                          // created
        await _client.PostRawJsonAsync(ValidBody(reservationId: "b"));                                          // created
        await _client.PostRawJsonAsync(ValidBody(reservationId: "a", price: "1", updatedAtUtc: "2026-07-01T11:00:00Z")); // updated
        await _client.PostRawJsonAsync(ValidBody(reservationId: "b"));                                          // unchanged
        await _client.PostRawJsonAsync(ValidBody(reservationId: "a", price: "2", updatedAtUtc: "2026-07-01T10:30:00Z")); // stale
        await _client.PostRawJsonAsync(ValidBody(reservationId: "b", price: "2"));                              // conflict
        await _client.PostRawJsonAsync(ValidBody(price: "-1"));                                                 // invalid

        var s = await StatsAsync();
        var b = s.GetProperty("breakdown");
        Assert.Equal(2, b.GetProperty("created").GetInt64());
        Assert.Equal(1, b.GetProperty("updated").GetInt64());
        Assert.Equal(1, b.GetProperty("unchanged").GetInt64());
        Assert.Equal(1, b.GetProperty("stale").GetInt64());
        Assert.Equal(1, b.GetProperty("conflict").GetInt64());
        Assert.Equal(1, b.GetProperty("invalid").GetInt64());
        Assert.Equal(3, s.GetProperty("ingested").GetInt64());
    }

    [Fact]
    public async Task Stats_SurviveNewLimiterInstance()
    {
        await _client.PostRawJsonAsync(ValidBody());

        // A second host on the same DB file has a fresh limiter (and fresh in-memory state).
        using var second = _factory.WithWebHostBuilder(_ => { });
        using var client2 = second.CreateClient();
        var r = await client2.GetAsync(StatsPath("supplier-1"));
        Assert.Equal(1, (await JsonAsync(r)).GetProperty("breakdown").GetProperty("created").GetInt64());
        Assert.NotSame(_factory.Services.GetRequiredService<SupplierRateLimiter>(),
                       second.Services.GetRequiredService<SupplierRateLimiter>());
    }

    private sealed class FailingStatsRepository : StatsRepository
    {
        public override Task IncrementAsync(DbConnection conn, DbTransaction? tx, string supplierId, StatsCounter counter, CancellationToken ct = default) =>
            throw new InvalidOperationException("secret internal detail");
    }

    [Fact]
    public async Task Ingest_UnexpectedException_Returns500ProblemDetailsAndRollsBack()
    {
        using var faulty = _factory.WithWebHostBuilder(b => b.ConfigureServices(s =>
        {
            s.RemoveAll<StatsRepository>();
            s.AddSingleton<StatsRepository, FailingStatsRepository>();
        }));
        using var client = faulty.CreateClient();

        var r = await client.PostRawJsonAsync(ValidBody());
        Assert.Equal(HttpStatusCode.InternalServerError, r.StatusCode);
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType!.MediaType);
        var text = await r.Content.ReadAsStringAsync();
        Assert.DoesNotContain("secret internal detail", text);
        Assert.DoesNotContain("InvalidOperationException", text);
        Assert.Equal(500, JsonDocument.Parse(text).RootElement.GetProperty("status").GetInt32());

        Assert.Equal(0, await RowCountAsync(faulty.Services));
        Assert.Equal(0, (await StatsAsync()).GetProperty("breakdown").GetProperty("created").GetInt64());
    }

    [Fact]
    public async Task Ingest_NIdenticalParallelRequests_OneCreatedRestUnchanged_ThroughHttp()
    {
        const int n = 50;
        var responses = await Task.WhenAll(Enumerable.Range(0, n).Select(_ => _client.PostRawJsonAsync(ValidBody())));

        Assert.Equal(1, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(n - 1, responses.Count(r => r.StatusCode == HttpStatusCode.OK));
        Assert.Equal(1, await RowCountAsync());
        var b = (await StatsAsync()).GetProperty("breakdown");
        Assert.Equal(1, b.GetProperty("created").GetInt64());
        Assert.Equal(n - 1, b.GetProperty("unchanged").GetInt64());
    }

    [Fact]
    public async Task Ingest_150ParallelRequestsFromOneSupplier_Exactly100PassAnd50Throttled_ThroughHttp()
    {
        var responses = await Task.WhenAll(Enumerable.Range(0, 150)
            .Select(i => _client.PostRawJsonAsync(ValidBody(reservationId: $"res-{i}"))));

        Assert.Equal(100, responses.Count(r => r.StatusCode == HttpStatusCode.Created));
        Assert.Equal(50, responses.Count(r => r.StatusCode == HttpStatusCode.TooManyRequests));
        var s = await StatsAsync();
        Assert.Equal(100, s.GetProperty("ingested").GetInt64());
        Assert.Equal(50, s.GetProperty("throttled").GetInt64());
    }
}
