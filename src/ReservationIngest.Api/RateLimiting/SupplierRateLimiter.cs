using System.Collections.Concurrent;

namespace ReservationIngest.Api.RateLimiting;

/// <summary>
/// Sliding-window limiter, in memory (NOTES: "Rate limit state location", "Rate limiter concurrency").
/// Per supplier, check and record happen in one critical section under a per-supplier lock that only covers
/// in-memory work. Rejected requests are not recorded. A request counts only while its age is below the window,
/// so one that is exactly 60.000s old has expired.
/// </summary>
public sealed class SupplierRateLimiter
{
    public const int Limit = 100;
    public static readonly TimeSpan Window = TimeSpan.FromSeconds(60);

    private sealed class Bucket
    {
        public readonly object Gate = new();
        public readonly Queue<long> Timestamps = new(); // TimeProvider timestamps, ascending
    }

    private readonly TimeProvider _time;
    private readonly ConcurrentDictionary<string, Bucket> _buckets = new(StringComparer.Ordinal);

    public SupplierRateLimiter(TimeProvider time) => _time = time;

    public RateLimitResult TryAcquire(string supplierId)
    {
        var bucket = _buckets.GetOrAdd(supplierId, static _ => new Bucket());

        lock (bucket.Gate)
        {
            var now = _time.GetTimestamp();

            while (bucket.Timestamps.Count > 0 && _time.GetElapsedTime(bucket.Timestamps.Peek(), now) >= Window)
                bucket.Timestamps.Dequeue();

            if (bucket.Timestamps.Count >= Limit)
            {
                var remaining = Window - _time.GetElapsedTime(bucket.Timestamps.Peek(), now);
                var seconds = (int)Math.Ceiling(remaining.TotalSeconds);
                return RateLimitResult.Rejected(Math.Max(1, seconds));
            }

            bucket.Timestamps.Enqueue(now);
            return RateLimitResult.Admitted;
        }
    }
}
