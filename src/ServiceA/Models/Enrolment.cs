namespace ServiceA.Models;

public enum EnrolmentStatus
{
    Active,
    Cancelled
}

/// <summary>
/// One team's booking on a course. courseId is the resource id (for example 4220-R1).
/// </summary>
public sealed class Enrolment
{
    public Guid Id { get; set; }

    public string TeamId { get; set; } = "";

    public string CourseId { get; set; } = "";

    public int Seats { get; set; }

    public EnrolmentStatus Status { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public DateTimeOffset UpdatedAt { get; set; }

    /// <summary>
    /// Callers always receive a copy so a failed request cannot change stored state
    /// by editing the object it was given.
    /// </summary>
    public Enrolment Copy() => new()
    {
        Id = Id,
        TeamId = TeamId,
        CourseId = CourseId,
        Seats = Seats,
        Status = Status,
        CreatedAt = CreatedAt,
        UpdatedAt = UpdatedAt
    };
}
