using Microsoft.AspNetCore.Authentication.JwtBearer;

public sealed class SessionJwtBearerEvents : JwtBearerEvents
{
    private readonly ISessionValidator _sessionValidator;

    public SessionJwtBearerEvents(
        ISessionValidator sessionValidator)
    {
        _sessionValidator = sessionValidator;
    }

    public override async Task TokenValidated(
        TokenValidatedContext context)
    {
        var userIdClaim = context.Principal?
            .FindFirst("sub")?.Value;

        var sessionIdClaim = context.Principal?
            .FindFirst("sid")?.Value;

        if (!Guid.TryParse(userIdClaim, out var userId) ||
            !Guid.TryParse(sessionIdClaim, out var sessionId))
        {
            context.Fail("Invalid authentication claims.");
            return;
        }

        var isValid = await _sessionValidator.ValidateAndTouchAsync(
            userId,
            sessionId,
            context.HttpContext.RequestAborted);

        if (!isValid)
        {
            context.Fail("Session is invalid or expired.");
        }
    }
}