using Forgebase.API.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace Forgebase.Test.Integration;

// Registered only by the integration-test host.
[ApiController]
[Route("guard-probe")]
public class GuardProbeController : ControllerBase
{
    [HttpGet("future"), Guard("", "future.permission")]
    public IActionResult FuturePermission() => Ok();
    [HttpGet("either"), Guard("Editor", PermissionNames.RolesRead)]
    public IActionResult Either() => Ok();
    [HttpGet("role"), Guard("Editor", "")]
    public IActionResult Role() => Ok();
    [HttpGet("permission"), Guard("", PermissionNames.RolesRead)]
    public IActionResult Permission() => Ok();
    [HttpGet("empty"), Guard("", "")]
    public IActionResult EmptyRequirement() => Ok();
}
