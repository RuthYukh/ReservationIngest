using Microsoft.Extensions.Time.Testing;
using ReservationIngest.Api.RateLimiting;

namespace ReservationIngest.Tests.RateLimiting;

public class SupplierRateLimiterTests
{
    private readonly FakeTimeProvider _time = new();
    private readonly SupplierRateLimiter _limiter;

    public SupplierRateLimiterTests() => _limiter = new SupplierRateLimiter(_time);

    private void Fill(string supplier, int count)
    {
        for (var i = 0; i < count; i++)
            Assert.True(_limiter.TryAcquire(supplier).Allowed);
    }

    [Fact]
    public void Ingest_101stRequestWithin60s_Returns429()
    {
        Fill("s1", 100);
        _time.Advance(TimeSpan.FromSeconds(59));

        var result = _limiter.TryAcquire("s1");

        Assert.False(result.Allowed);
    }

    [Fact]
    public void Ingest_RequestJustBefore60sBoundary_StillThrottled()
    {
        Fill("s1", 100);
        _time.Advance(TimeSpan.FromSeconds(60) - TimeSpan.FromMilliseconds(1));

        Assert.False(_limiter.TryAcquire("s1").Allowed);
    }

    [Fact]
    public void Ingest_RequestAtExactly60sBoundary_Passes()
    {
        Fill("s1", 100);
        _time.Advance(TimeSpan.FromSeconds(60));

        Assert.True(_limiter.TryAcquire("s1").Allowed);
    }

    [Fact]
    public void Ingest_RequestAfter60sBoundary_Passes()
    {
        Fill("s1", 100);
        _time.Advance(TimeSpan.FromSeconds(60) + TimeSpan.FromMilliseconds(1));

        Assert.True(_limiter.TryAcquire("s1").Allowed);
    }

    [Fact]
    public void Ingest_Throttled_RetryAfterIsAtLeast1Second()
    {
        Fill("s1", 100);
        _time.Advance(TimeSpan.FromSeconds(60) - TimeSpan.FromMilliseconds(1)); // 1ms left in window

        var result = _limiter.TryAcquire("s1");

        Assert.False(result.Allowed);
        Assert.Equal(1, result.RetryAfterSeconds);
    }

    [Fact]
    public void Throttled_RetryAfterRoundsUpToWholeSeconds()
    {
        Fill("s1", 100);
        _time.Advance(TimeSpan.FromSeconds(10.5));

        Assert.Equal(50, _limiter.TryAcquire("s1").RetryAfterSeconds); // 49.5s left
    }

    [Fact]
    public void Throttled_WaitingRetryAfterSecondsGetsThrough()
    {
        Fill("s1", 100);
        _time.Advance(TimeSpan.FromSeconds(10.5));
        var retryAfter = _limiter.TryAcquire("s1").RetryAfterSeconds!.Value;

        _time.Advance(TimeSpan.FromSeconds(retryAfter));

        Assert.True(_limiter.TryAcquire("s1").Allowed);
    }

    [Fact]
    public void RejectedRequests_DoNotConsumeQuota()
    {
        Fill("s1", 100);
        _time.Advance(TimeSpan.FromSeconds(30));
        for (var i = 0; i < 50; i++)
            Assert.False(_limiter.TryAcquire("s1").Allowed);

        // The original 100 age out at t=60; the 50 rejections must not have been recorded.
        _time.Advance(TimeSpan.FromSeconds(30));

        Fill("s1", 100);
    }

    [Fact]
    public void Suppliers_AreIsolated()
    {
        Fill("s1", 100);

        Assert.False(_limiter.TryAcquire("s1").Allowed);
        Assert.True(_limiter.TryAcquire("s2").Allowed);
    }

    [Fact]
    public void SupplierIds_AreCaseSensitive()
    {
        Fill("s1", 100);

        Assert.True(_limiter.TryAcquire("S1").Allowed);
    }

    [Fact]
    public async Task Ingest_150ParallelRequestsFromOneSupplier_Exactly100PassAnd50Throttled()
    {
        using var start = new ManualResetEventSlim(false);
        var tasks = Enumerable.Range(0, 150).Select(_ => Task.Factory.StartNew(() =>
        {
            start.Wait();
            return _limiter.TryAcquire("s1").Allowed;
        }, TaskCreationOptions.LongRunning)).ToArray();

        start.Set();
        var results = await Task.WhenAll(tasks);

        Assert.Equal(100, results.Count(r => r));
        Assert.Equal(50, results.Count(r => !r));
    }
}
