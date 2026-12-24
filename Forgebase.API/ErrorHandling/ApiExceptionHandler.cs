using Forgebase.Application.Common.Exceptions;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Forgebase.API.ErrorHandling;

/// <summary>
/// Maps exceptions that escape a controller to an <see cref="ApiError"/>. Application exceptions
/// carry their own code and message; anything unexpected becomes a 500 with a generic message, and
/// only its trace ID reaches the client.
/// </summary>
public class ApiExceptionHandler : IExceptionHandler
{
    private readonly ILogger<ApiExceptionHandler> _logger;

    public ApiExceptionHandler(ILogger<ApiExceptionHandler> logger)
    {
        _logger = logger;
    }

    public async ValueTask<bool> TryHandleAsync(HttpContext httpContext, Exception exception, CancellationToken cancellationToken)
    {
        if (httpContext.Response.HasStarted) return false;

        var (status, code, message) = exception switch
        {
            BadRequestException e => (StatusCodes.Status400BadRequest, e.Code, e.Message),
            NotFoundException e => (StatusCodes.Status404NotFound, e.Code, e.Message),
            ConflictException e => (StatusCodes.Status409Conflict, e.Code, e.Message),
            TooManyRequestsException e => (StatusCodes.Status429TooManyRequests, e.Code, e.Message),
            ForbiddenException => (StatusCodes.Status403Forbidden, "Forbidden", "You don't have access to this in your current organization."),
            BadHttpRequestException e => (e.StatusCode, "BadRequest", "The request could not be read."),
            _ when IsConcurrentUpdate(exception) => (StatusCodes.Status409Conflict, "ConcurrentUpdate",
                "Someone else changed this at the same time. Reload and try again."),
            _ => (StatusCodes.Status500InternalServerError, "InternalError",
                "Something went wrong on our side. Try again, and if it keeps happening, report the trace ID."),
        };

        // Expected failures are part of normal operation. Only unexpected ones are logged, and only
        // with the endpoint name: paths, query strings and bodies can carry tokens.
        if (status == StatusCodes.Status500InternalServerError)
            _logger.LogError(exception, "Unhandled exception in {Endpoint}", httpContext.GetEndpoint()?.DisplayName ?? "(no endpoint)");

        httpContext.Response.StatusCode = status;
        if (exception is TooManyRequestsException limited)
            httpContext.Response.Headers.RetryAfter = Math.Max(1, (int)Math.Ceiling(limited.RetryAfter.TotalSeconds)).ToString();
        httpContext.Response.Headers.CacheControl = "no-store";
        await httpContext.Response.WriteAsJsonAsync(ApiError.Create(httpContext, code, message), cancellationToken);
        return true;
    }

    // Serializable transactions (teams, membership lifecycle) fail with 40001/40P01 when they lose a
    // race. The losing transaction changed nothing, so the client can reload and retry.
    private static bool IsConcurrentUpdate(Exception? exception)
    {
        for (; exception is not null; exception = exception.InnerException)
            if (exception is DbUpdateConcurrencyException
                or PostgresException { SqlState: PostgresErrorCodes.SerializationFailure or PostgresErrorCodes.DeadlockDetected })
                return true;
        return false;
    }
}
