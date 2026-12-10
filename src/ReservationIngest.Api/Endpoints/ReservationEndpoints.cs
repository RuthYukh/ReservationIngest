using System.Data.Common;
using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using ReservationIngest.Api.Data;
using ReservationIngest.Api.Models;
using ReservationIngest.Api.RateLimiting;
using ReservationIngest.Api.Services;
using ReservationIngest.Api.Validation;

namespace ReservationIngest.Api.Endpoints;

public static class ReservationEndpoints
{
    public static void MapReservationEndpoints(this IEndpointRouteBuilder app)
    {
        var group = app.MapGroup("/api/reservations");
        group.MapPost("/ingest", IngestAsync);
        group.MapGet("/stats/{supplierId}", StatsAsync);
    }

    // Pipeline (NOTES: "Pipeline order"): extract supplierId -> throttle -> parse/validate -> upsert.
    private static async Task<IResult> IngestAsync(
        HttpRequest http,
        SupplierRateLimiter limiter,
        IngestService service,
        IDbConnectionFactory connections,
        StatsRepository stats,
        CancellationToken ct)
    {
        using var reader = new StreamReader(http.Body);
        var body = await reader.ReadToEndAsync(ct);

        var supplierId = RequestParser.TryExtractSupplierId(body);

        if (supplierId is not null)
        {
            var gate = limiter.TryAcquire(supplierId);
            if (!gate.Allowed)
            {
                await IncrementAsync(connections, stats, supplierId, StatsCounter.Throttled, ct);
                http.HttpContext.Response.Headers.RetryAfter = gate.RetryAfterSeconds!.Value.ToString(CultureInfo.InvariantCulture);
                return Problem(StatusCodes.Status429TooManyRequests, "Rate limit exceeded.",
                    "Too many requests for this supplier; retry after the interval in the Retry-After header.");
            }
        }

        var parsed = RequestParser.Parse(body);
        var errors = parsed.Request is null
            ? parsed.Errors
            : parsed.Errors.Concat(IngestRequestValidator.Validate(parsed.Request)).ToList();

        if (errors.Count > 0)
        {
            // Only requests with a well-formed supplierId were throttle-counted, so only those count as invalid.
            if (supplierId is not null)
                await IncrementAsync(connections, stats, supplierId, StatsCounter.Invalid, ct);
            return ValidationProblem(errors);
        }

        var outcome = await service.IngestAsync(parsed.Request!, ct);
        var response = new IngestResponse(outcome.Status, outcome.ReservationId, outcome.StoredUpdatedAtUtc);
        return outcome.Status switch
        {
            IngestStatus.Created => Results.Json(response, statusCode: StatusCodes.Status201Created),
            IngestStatus.Conflict => Results.Json(response, statusCode: StatusCodes.Status409Conflict),
            _ => Results.Json(response, statusCode: StatusCodes.Status200OK),
        };
    }

    private static async Task<IResult> StatsAsync(
        string supplierId, IDbConnectionFactory connections, StatsRepository stats, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(supplierId))
            return ValidationProblem(new[] { "'supplierId' is required." });

        await using DbConnection conn = await connections.OpenAsync(ct);
        var row = await stats.GetAsync(conn, null, supplierId, ct);
        return Results.Ok(new StatsResponse(
            row.SupplierId,
            row.Created + row.Updated,
            row.Throttled,
            new StatsBreakdown(row.Created, row.Updated, row.Unchanged, row.Stale, row.Conflict, row.Invalid)));
    }

    private static async Task IncrementAsync(
        IDbConnectionFactory connections, StatsRepository stats, string supplierId, StatsCounter counter, CancellationToken ct)
    {
        await using var conn = await connections.OpenAsync(ct);
        await stats.IncrementAsync(conn, null, supplierId, counter, ct);
    }

    private static IResult Problem(int status, string title, string detail) =>
        Results.Problem(new ProblemDetails { Status = status, Title = title, Detail = detail });

    private static IResult ValidationProblem(IReadOnlyCollection<string> errors) =>
        Results.Problem(new ProblemDetails
        {
            Status = StatusCodes.Status400BadRequest,
            Title = "Invalid request.",
            Extensions = { ["errors"] = errors },
        });
}
