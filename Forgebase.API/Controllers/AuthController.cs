using System.Security.Claims;
using Forgebase.Application.Common.Exceptions;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Forgebase.API.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController : ControllerBase
{
    private readonly IAuthService _authService;

    public AuthController(IAuthService authService)
    {
        _authService = authService;
    }


    [Authorize]
    [HttpGet("me")]
    public async Task<IActionResult> GetMe()
    {
        var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub");
        var sessionIdClaim = User.FindFirstValue("sid")
            ?? User.FindFirstValue(ClaimTypes.Sid);

        if (!Guid.TryParse(userIdClaim, out var userId) ||
            !Guid.TryParse(sessionIdClaim, out var sessionId))
        {
            return Unauthorized();
        }

        var result = await _authService.GetMeInfo(userId, sessionId);
        return Ok(result);
    }


    [Authorize]
    [HttpGet("organizations")]
    [ProducesResponseType(typeof(List<UserOrganizationDto>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> GetOrganizations()
    {
        var userIdClaim = User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        var sessionIdClaim = User.FindFirstValue("sid") ?? User.FindFirstValue(ClaimTypes.Sid);
        if (!Guid.TryParse(userIdClaim, out var userId) ||
            !Guid.TryParse(sessionIdClaim, out var sessionId))
            return Unauthorized();

        try
        {
            return Ok(await _authService.GetSwitchOrganizationsAsync(userId, sessionId));
        }
        catch (BadRequestException exception) when (
            exception.Code == AuthenticationErrorCodes.SessionNotFound ||
            exception.Code == AuthenticationErrorCodes.NotSessionOwner)
        {
            return Unauthorized();
        }
    }

    [Authorize]
    [HttpGet("switch")]
    public async Task<IActionResult> SwitchAccount([FromQuery] Guid organizationId)
    {
        var userIdClaim = User.FindFirstValue(ClaimTypes.NameIdentifier)
            ?? User.FindFirstValue("sub");
        var sessionIdClaim = User.FindFirstValue("sid")
            ?? User.FindFirstValue(ClaimTypes.Sid);

        if (!Guid.TryParse(userIdClaim, out var userId) ||
            !Guid.TryParse(sessionIdClaim, out var sessionId))
        {
            return Unauthorized();
        }

        try
        {
            return Ok(await _authService.SwitchAccount(userId, sessionId, organizationId));
        }
        catch (BadRequestException exception)
        {
            return BadRequest(new { exception.Code, exception.Message });
        }
    }

    [HttpPost("login")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Login([FromBody] LoginDto request)
    {
        try
        {
            return Ok(await _authService.LoginAsync(request));
        }
        catch (BadRequestException exception)
        {
            return BadRequest(new { exception.Code, exception.Message });
        }
    }

    [AllowAnonymous]
    [HttpPost("forget-password")]
    public async Task<IActionResult> ForgetPassword([FromBody] ForgetPasswordDto request)
    {
        try
        {
            return Ok(await _authService.ForgetPasswordAsync(request));
        }
        catch (BadRequestException exception)
        {
            return BadRequest(new { exception.Code, exception.Message });
        }
    }

    [Authorize]
    [HttpPost("reset-password")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordDto request)
    {
        if (!Guid.TryParse(User.FindFirst("sub")?.Value, out var userId))
            return Unauthorized();
        try
        {
            await _authService.ResetPasswordAsync(userId, request);
            return NoContent();
        }
        catch (BadRequestException exception)
        {
            return BadRequest(new { exception.Code, exception.Message });
        }
    }

    [Authorize]
    [HttpPost("logout")]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> Logout()
    {
        if (!Guid.TryParse(User.FindFirst("sub")?.Value, out var userId) ||
            !Guid.TryParse(User.FindFirst("sid")?.Value, out var sessionId))
        {
            return Unauthorized();
        }

        try
        {
            await _authService.LogoutAsync(userId, sessionId);
            return NoContent();
        }
        catch (BadRequestException exception)
        {
            return BadRequest(new { exception.Code, exception.Message });
        }
    }

    [Authorize]
    [HttpPost("logout-all")]
    [ProducesResponseType(StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    public async Task<IActionResult> LogoutAll()
    {
        if (!Guid.TryParse(User.FindFirst("sub")?.Value, out var userId))
        {
            return Unauthorized();
        }

        var message = await _authService.LogoutAllAsync(userId);
        return Ok(new { Message = message });
    }

    [AllowAnonymous]
    [HttpPost("register-invited")]
    public async Task<IActionResult> RegisterInvited(
        [FromBody] RegisterUserDto request,
        [FromHeader(Name = "X-Invitation-Token")] string? token)
    {
        Response.Headers["Cache-Control"] = "no-store";
        try
        {
            await _authService.RegisterInvitedUserAsync(request, token ?? "");
            return NoContent();
        }
        catch (BadRequestException exception)
        {
            return BadRequest(new { exception.Code, exception.Message });
        }
    }

    [HttpPost("register")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> Register([FromBody] RegisterUserDto request)
    {
        try
        {
            await _authService.RegisterUserAsync(request);
            return NoContent();
        }
        catch (BadRequestException exception)
        {
            return BadRequest(new { exception.Code, exception.Message });
        }
    }

    [HttpPost("complete-registration")]
    [AllowAnonymous]
    [ProducesResponseType(StatusCodes.Status204NoContent)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    public async Task<IActionResult> CompleteRegistration([FromBody] RegisterOrganizationDto request)
    {
        try
        {
            await _authService.CompleteRegistrationAsync(request);
            return NoContent();
        }
        catch (BadRequestException exception)
        {
            return BadRequest(new { exception.Code, exception.Message });
        }
    }


    [AllowAnonymous]
    [HttpPost("refresh")]
    public async Task<IActionResult> Refresh(
         [FromBody] RefreshTokenDto request)
    {
        var result = await _authService.RefreshAsync(
            request);

        Response.Headers["Cache-Control"] = "no-store";

        if (result is null)
        {
            return Unauthorized(new
            {
                Code = "InvalidRefreshToken",
                Message = "The session is invalid or expired."
            });
        }

        return Ok(result);
    }
}
