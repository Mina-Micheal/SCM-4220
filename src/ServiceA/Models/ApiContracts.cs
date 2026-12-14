namespace ServiceA.Models;

public sealed class CreateEnrolmentRequest
{
    public string? TeamId { get; set; }

    public string? CourseId { get; set; }

    public int Seats { get; set; }
}

public sealed class UpdateEnrolmentRequest
{
    public string? TeamId { get; set; }

    public string? CourseId { get; set; }

    public int Seats { get; set; }
}

public sealed class EnrolmentResponse
{
    public Guid Id { get; set; }

    public string TeamId { get; set; } = "";

    public string CourseId { get; set; } = "";

    public int Seats { get; set; }

    /// <summary>"Active" or "Cancelled".</summary>
    public string Status { get; set; } = "";

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    public static EnrolmentResponse From(Enrolment enrolment) => new()
    {
        Id = enrolment.Id,
        TeamId = enrolment.TeamId,
        CourseId = enrolment.CourseId,
        Seats = enrolment.Seats,
        Status = enrolment.Status.ToString(),
        CreatedAt = enrolment.CreatedAt,
        UpdatedAt = enrolment.UpdatedAt
    };
}

public sealed class ErrorResponse
{
    public string Error { get; set; } = "";
}

public sealed class ResetResponse
{
    public bool Reset { get; set; }

    public int AssignmentNumber { get; set; }

    public string Project { get; set; } = "";

    public int MaxSeatsPerEnrolment { get; set; }

    public List<Configuration.ResourceSeed> Resources { get; set; } = [];
}
