using System.Diagnostics;
using System.Text.Json.Serialization;

namespace Forgebase.API.ErrorHandling;

/// <summary>
/// The body of every error the API returns. <see cref="Code"/> is stable and safe to branch on,
/// <see cref="Message"/> is written for people, and <see cref="TraceId"/> matches the server log
/// entry for the request. <see cref="Errors"/> is only present for validation failures.
/// </summary>
public record ApiError(
    string Code,
    string Message,
    string TraceId,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)]
    IReadOnlyDictionary<string, string[]>? Errors = null)
{
    public static ApiError Create(HttpContext context, string code, string message,
        IReadOnlyDictionary<string, string[]>? errors = null) =>
        new(code, message, Activity.Current?.Id ?? context.TraceIdentifier, errors);

    public static Task WriteAsync(HttpContext context, int statusCode, string code, string message,
        CancellationToken cancellationToken = default)
    {
        context.Response.StatusCode = statusCode;
        context.Response.Headers.CacheControl = "no-store";
        return context.Response.WriteAsJsonAsync(Create(context, code, message), cancellationToken);
    }
}
