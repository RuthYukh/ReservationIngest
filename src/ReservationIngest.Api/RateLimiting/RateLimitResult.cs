namespace ReservationIngest.Api.RateLimiting;

/// <param name="Allowed">True if the request was admitted and recorded against the quota.</param>
/// <param name="RetryAfterSeconds">For rejections: whole seconds until the oldest counted request leaves the window
/// (rounded up, minimum 1). Null when allowed.</param>
public readonly record struct RateLimitResult(bool Allowed, int? RetryAfterSeconds)
{
    public static RateLimitResult Admitted { get; } = new(true, null);

    public static RateLimitResult Rejected(int retryAfterSeconds) => new(false, retryAfterSeconds);
}
