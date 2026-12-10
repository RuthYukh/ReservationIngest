using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace ReservationIngest.Api.Infrastructure;

/// <summary>Turns unexpected exceptions into a generic 500 ProblemDetails (no stack trace or internals).</summary>
public sealed class GlobalExceptionHandler : IExceptionHandler
{
    private readonly ILogger<GlobalExceptionHandler> _logger;

    public GlobalExceptionHandler(ILogger<GlobalExceptionHandler> logger) => _logger = logger;

    public async ValueTask<bool> TryHandleAsync(HttpContext context, Exception exception, CancellationToken ct)
    {
        // Client disconnected mid-request: nobody is listening, so don't log an error or write a 500.
        if (exception is OperationCanceledException && context.RequestAborted.IsCancellationRequested)
            return true;

        _logger.LogError(exception, "Unhandled exception processing {Method} {Path}", context.Request.Method, context.Request.Path);

        context.Response.StatusCode = StatusCodes.Status500InternalServerError;
        await context.Response.WriteAsJsonAsync(new ProblemDetails
        {
            Status = StatusCodes.Status500InternalServerError,
            Title = "An unexpected error occurred.",
        }, options: null, contentType: "application/problem+json", cancellationToken: ct);
        return true;
    }
}
