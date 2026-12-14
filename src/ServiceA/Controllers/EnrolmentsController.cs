using Microsoft.AspNetCore.Mvc;
using ServiceA.Models;
using ServiceA.Services;

namespace ServiceA.Controllers;

[ApiController]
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
    public IActionResult Create([FromBody] CreateEnrolmentRequest request)
    {
        var result = _enrolments.Create(request);
        if (result.Kind != EnrolmentErrorKind.None)
            return Map(result);

        var body = EnrolmentResponse.From(result.Enrolment!);
        return CreatedAtAction(nameof(GetById), new { id = body.Id }, body);
    }

    /// <summary>Fetch one enrolment, including a cancelled one.</summary>
    [HttpGet("{id:guid}")]
    [ProducesResponseType(typeof(EnrolmentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    public IActionResult GetById(Guid id) => Map(_enrolments.Get(id));

    /// <summary>Replace team, course, and seats on an active enrolment.</summary>
    [HttpPut("{id:guid}")]
    [ProducesResponseType(typeof(EnrolmentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status400BadRequest)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public IActionResult Update(Guid id, [FromBody] UpdateEnrolmentRequest request) =>
        Map(_enrolments.Update(id, request));

    /// <summary>Cancel an enrolment. The record stays and no longer counts as active.</summary>
    [HttpDelete("{id:guid}")]
    [ProducesResponseType(typeof(EnrolmentResponse), StatusCodes.Status200OK)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status404NotFound)]
    [ProducesResponseType(typeof(ErrorResponse), StatusCodes.Status409Conflict)]
    public IActionResult Delete(Guid id) => Map(_enrolments.Cancel(id));

    private IActionResult Map(EnrolmentResult result) => result.Kind switch
    {
        EnrolmentErrorKind.None => Ok(EnrolmentResponse.From(result.Enrolment!)),
        EnrolmentErrorKind.Validation => BadRequest(new ErrorResponse { Error = result.Message! }),
        EnrolmentErrorKind.NotFound => NotFound(new ErrorResponse { Error = result.Message! }),
        EnrolmentErrorKind.Conflict => Conflict(new ErrorResponse { Error = result.Message! }),
        _ => StatusCode(StatusCodes.Status500InternalServerError)
    };
}
