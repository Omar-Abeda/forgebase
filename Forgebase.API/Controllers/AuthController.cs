using Forgebase.Application.Common.Exceptions;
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

    [HttpPost("register")]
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
}
