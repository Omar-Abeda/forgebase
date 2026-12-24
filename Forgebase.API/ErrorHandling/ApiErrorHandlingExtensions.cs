using Microsoft.AspNetCore.Mvc;

namespace Forgebase.API.ErrorHandling;

public static class ApiErrorHandlingExtensions
{
    /// <summary>Every error response, whatever produced it, uses the <see cref="ApiError"/> body.</summary>
    public static IServiceCollection AddApiErrorHandling(this IServiceCollection services)
    {
        services.AddExceptionHandler<ApiExceptionHandler>();
        services.AddProblemDetails();
        services.Configure<ApiBehaviorOptions>(options =>
        {
            // Bodyless results such as Unauthorized() or Forbid() get their body from the status code pages below.
            options.SuppressMapClientErrors = true;
            options.InvalidModelStateResponseFactory = context =>
            {
                var errors = context.ModelState
                    .Where(entry => entry.Value is { Errors.Count: > 0 })
                    .ToDictionary(
                        entry => entry.Key,
                        entry => entry.Value!.Errors.Select(error => Describe(entry.Key, error.ErrorMessage)).ToArray());
                var message = string.Join(" ", errors.Values.SelectMany(messages => messages).Distinct());
                return new BadRequestObjectResult(ApiError.Create(context.HttpContext, "ValidationFailed", message, errors));
            };
        });
        return services;
    }

    // Keys starting with '$' come from the JSON reader; its messages name internal types.
    private static string Describe(string key, string message) =>
        key.StartsWith('$') ? "The request body is not valid JSON for this endpoint."
        : string.IsNullOrWhiteSpace(message) ? "The value is invalid." : message;

    public static IApplicationBuilder UseApiErrorHandling(this IApplicationBuilder app)
    {
        app.UseExceptionHandler();
        app.UseStatusCodePages(context =>
        {
            var http = context.HttpContext;
            var (code, message) = http.Response.StatusCode switch
            {
                StatusCodes.Status401Unauthorized => ("Unauthorized", "Sign in to continue."),
                StatusCodes.Status403Forbidden => ("Forbidden", "You don't have access to this in your current organization."),
                StatusCodes.Status404NotFound => ("NotFound", "Nothing was found at this address."),
                StatusCodes.Status405MethodNotAllowed => ("MethodNotAllowed", "This address doesn't support that method."),
                StatusCodes.Status415UnsupportedMediaType => ("UnsupportedMediaType", "Send the request body as JSON."),
                StatusCodes.Status429TooManyRequests => ("TooManyRequests", "Too many attempts. Wait a few minutes and try again."),
                >= 500 => ("InternalError", "Something went wrong on our side. Try again in a moment."),
                _ => ("RequestFailed", "The request could not be completed."),
            };
            return ApiError.WriteAsync(http, http.Response.StatusCode, code, message, http.RequestAborted);
        });
        return app;
    }
}
