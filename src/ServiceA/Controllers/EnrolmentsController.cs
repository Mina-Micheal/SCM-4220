using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ServiceA.Models;
using ServiceA.Services;

namespace ServiceA.Controllers;

[ApiController]
[Authorize]
[Route("api/enrolments")]
[Produces("application/json")]
public sealed class EnrolmentsController : ControllerBase
{
    private readonly EnrolmentService _enrolments;

    public EnrolmentsController(EnrolmentService enrolments) => _enrolments = enrolments;

    /// <summary>Create an active enrolment. Fails with 409 if that team already has one on the course.</summary>
    [HttpPost]
    [ProducesResponseType(typeof(EnrolmentResponse), StatusCodes.Status201Created)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Create([FromBody] CreateEnrolmentRequest request)
    {
        var result = await _enrolments.CreateAsync(request);
        if (result.Kind != EnrolmentErrorKind.None)
            return Map(result);

        var body = EnrolmentResponse.From(result.Enrolment!);
        return CreatedAtAction(nameof(GetById), new { id = body.Id }, body);
    }

    /// <summary>Fetch one enrolment, including a cancelled one.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(EnrolmentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    public async Task<IActionResult> GetById(Guid id) => Map(await _enrolments.GetAsync(id));

    /// <summary>Replace team, course, and seats on an active enrolment.</summary>
    [Authorize(Roles = "admin")]
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(EnrolmentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Update(Guid id, [FromBody] UpdateEnrolmentRequest request) =>
        Map(await _enrolments.UpdateAsync(id, request));

    /// <summary>Cancel an enrolment. The record stays and no longer counts as active.</summary>
    [Authorize(Roles = "admin")]
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(typeof(EnrolmentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public async Task<IActionResult> Delete(Guid id) => Map(await _enrolments.CancelAsync(id));

    private IActionResult Map(EnrolmentResult result) => result.Kind switch
    {
        EnrolmentErrorKind.None => Ok(EnrolmentResponse.From(result.Enrolment!)),
        EnrolmentErrorKind.Validation => BadRequest(new ErrorResponse { Error = result.Message! }),
        EnrolmentErrorKind.NotFound => NotFound(new ErrorResponse { Error = result.Message! }),
        EnrolmentErrorKind.Conflict => Conflict(new ErrorResponse { Error = result.Message! }),
        EnrolmentErrorKind.ServiceUnavailable => StatusCode(StatusCodes.Status503ServiceUnavailable,
            new ErrorResponse { Error = result.Message! }),
        _ => StatusCode(StatusCodes.Status500InternalServerError)
    };
}
