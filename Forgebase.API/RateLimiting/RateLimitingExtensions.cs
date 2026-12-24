using System.Globalization;
using System.Threading.RateLimiting;
using Forgebase.API.ErrorHandling;
using Microsoft.AspNetCore.RateLimiting;

namespace Forgebase.API.RateLimiting;

public static class RateLimitPolicies
{
    /// <summary>Changing a password checks the current one, so it must not become a way to guess it.</summary>
    public const string PasswordChange = "password-change";
}

public static class RateLimitingExtensions
{
    public static IServiceCollection AddApiRateLimiting(this IServiceCollection services)
    {
        services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.OnRejected = (context, cancellationToken) =>
            {
                if (context.Lease.TryGetMetadata(MetadataName.RetryAfter, out var retryAfter))
                    context.HttpContext.Response.Headers.RetryAfter =
                        Math.Ceiling(retryAfter.TotalSeconds).ToString(CultureInfo.InvariantCulture);
                return new ValueTask(ApiError.WriteAsync(context.HttpContext, StatusCodes.Status429TooManyRequests,
                    "TooManyRequests", "Too many attempts. Wait a few minutes and try again.", cancellationToken));
            };

            // Partitioned by account: the endpoint requires authentication, and the API usually sits
            // behind the frontend proxy, so the client IP would put every user in one bucket.
            options.AddPolicy(RateLimitPolicies.PasswordChange, context => RateLimitPartition.GetFixedWindowLimiter(
                context.User.FindFirst("sub")?.Value ?? "anonymous",
                _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = 5,
                    Window = TimeSpan.FromMinutes(15),
                    QueueLimit = 0,
                }));
        });
        return services;
    }
}
