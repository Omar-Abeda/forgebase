using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace Forgebase.API.Authorization;

[AttributeUsage(AttributeTargets.Class | AttributeTargets.Method, AllowMultiple = true, Inherited = true)]
public class GuardAttribute : Attribute, IAsyncAuthorizationFilter
{
    public string? Role { get; }
    public string? Permission { get; }

    public GuardAttribute(string? role = null, string? permission = null)
    {
        Role = role;
        Permission = permission;
    }

    public async Task OnAuthorizationAsync(AuthorizationFilterContext context)
    {
        if (context.HttpContext.GetEndpoint()?.Metadata.GetMetadata<IAllowAnonymous>() is not null) return;
        var user = context.HttpContext.User;
        var userClaim = user.FindFirstValue("sub") ?? user.FindFirstValue(ClaimTypes.NameIdentifier);
        var sessionClaim = user.FindFirstValue("sid") ?? user.FindFirstValue(ClaimTypes.Sid);
        if (user.Identity?.IsAuthenticated != true || !Guid.TryParse(userClaim, out var userId)
            || !Guid.TryParse(sessionClaim, out var sessionId))
        {
            context.Result = new UnauthorizedResult();
            return;
        }
        var access = context.HttpContext.RequestServices.GetRequiredService<IAccessGuardService>();
        try
        {
            var organizationId = await access.RequireAccessAsync(userId, sessionId, Role, Permission, context.HttpContext.RequestAborted);
            var requested = context.RouteData.Values["organizationId"]?.ToString()
                ?? context.HttpContext.Request.Query["organizationId"].FirstOrDefault();
            if (requested is not null && (!Guid.TryParse(requested, out var target) || target != organizationId))
                context.Result = new ForbidResult();
        }
        catch (Forgebase.Application.Common.Exceptions.ForbiddenException)
        {
            context.Result = new ForbidResult();
        }
    }
}
