using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ServiceA.Models;
using ServiceA.Services;

namespace ServiceA.Controllers;

/// <summary>
/// Phase 1 leaves this open so tests can restore seed state.
/// Phase 5 restricts it to the admin role.
/// </summary>
[ApiController]
[Authorize(Roles = "admin")]
[Route("admin")]
[Produces("application/json")]
public sealed class AdminController : ControllerBase
{
    private readonly EnrolmentService _enrolments;

    public AdminController(EnrolmentService enrolments) => _enrolments = enrolments;

    /// <summary>Drop every enrolment and report the seed values loaded from assignment-config.json.</summary>
    [HttpPost("reset")]
    [ProducesResponseType(typeof(ResetResponse), StatusCodes.Status200OK)]
    public async Task<ActionResult<ResetResponse>> Reset()
    {
        try { return Ok(await _enrolments.ResetAsync()); }
        catch (InvalidOperationException exception)
        {
            return StatusCode(StatusCodes.Status503ServiceUnavailable,
                new ErrorResponse { Error = exception.Message });
        }
    }
}
