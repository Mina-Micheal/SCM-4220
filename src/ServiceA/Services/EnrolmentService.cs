using ServiceA.Configuration;
using ServiceA.Models;
using ServiceA.Storage;

namespace ServiceA.Services;

public enum EnrolmentErrorKind
{
    None,
    Validation,
    NotFound,
    Conflict
}

public sealed class EnrolmentResult
{
    public EnrolmentErrorKind Kind { get; private init; }

    public string? Message { get; private init; }

    public Enrolment? Enrolment { get; private init; }

    public static EnrolmentResult Success(Enrolment enrolment) => new()
    {
        Kind = EnrolmentErrorKind.None,
        Enrolment = enrolment
    };

    public static EnrolmentResult Validation(string message) => new()
    {
        Kind = EnrolmentErrorKind.Validation,
        Message = message
    };

    public static EnrolmentResult NotFound(string message) => new()
    {
        Kind = EnrolmentErrorKind.NotFound,
        Message = message
    };

    public static EnrolmentResult Conflict(string message) => new()
    {
        Kind = EnrolmentErrorKind.Conflict,
        Message = message
    };
}

/// <summary>
/// Enrolment rules for phase 1:
/// 1. seats must be from 1 through maxSeatsPerEnrolment (assignment-config.json).
/// 2. a team may have only one Active enrolment per course. Cancelled ones do not count.
///    On update, the enrolment being saved is excluded from that check.
/// Capacity (the big seat pool) is owned by Service B from phase 2. This service
/// does not decrement it yet, and it does not persist anything when a rule fails.
/// </summary>
public sealed class EnrolmentService
{
    private readonly object _gate = new();
    private readonly InMemoryEnrolmentStore _store;
    private readonly AssignmentConfig _config;
    private readonly HashSet<string> _courseIds;

    public EnrolmentService(InMemoryEnrolmentStore store, AssignmentConfig config)
    {
        _store = store;
        _config = config;
        _courseIds = config.Resources
            .Select(resource => resource.ResourceId)
            .ToHashSet(StringComparer.Ordinal);
    }

    public AssignmentConfig Config => _config;

    public EnrolmentResult Create(CreateEnrolmentRequest request)
    {
        if (!TryNormalize(request.TeamId, request.CourseId, request.Seats, out var teamId, out var courseId, out var error))
            return EnrolmentResult.Validation(error);

        lock (_gate)
        {
            if (_store.HasOtherActive(teamId, courseId, exceptId: null))
                return EnrolmentResult.Conflict(ActiveConflict(teamId, courseId));

            var now = DateTimeOffset.UtcNow;
            var enrolment = new Enrolment
            {
                Id = Guid.NewGuid(),
                TeamId = teamId,
                CourseId = courseId,
                Seats = request.Seats,
                Status = EnrolmentStatus.Active,
                CreatedAt = now,
                UpdatedAt = now
            };

            _store.Add(enrolment);
            return EnrolmentResult.Success(enrolment.Copy());
        }
    }

    public EnrolmentResult Get(Guid id)
    {
        lock (_gate)
        {
            var enrolment = _store.Get(id);
            return enrolment is null
                ? EnrolmentResult.NotFound(Missing(id))
                : EnrolmentResult.Success(enrolment.Copy());
        }
    }

    public EnrolmentResult Update(Guid id, UpdateEnrolmentRequest request)
    {
        lock (_gate)
        {
            var enrolment = _store.Get(id);
            if (enrolment is null)
                return EnrolmentResult.NotFound(Missing(id));

            // Reject the payload before any write. A 400 or 409 leaves the stored row as it was.
            if (!TryNormalize(request.TeamId, request.CourseId, request.Seats, out var teamId, out var courseId, out var error))
                return EnrolmentResult.Validation(error);

            if (enrolment.Status != EnrolmentStatus.Active)
                return EnrolmentResult.Conflict("Cancelled enrolments cannot be updated.");

            // Exclude this id so changing seats on the same team+course is allowed.
            if (_store.HasOtherActive(teamId, courseId, exceptId: id))
                return EnrolmentResult.Conflict(ActiveConflict(teamId, courseId));

            enrolment.TeamId = teamId;
            enrolment.CourseId = courseId;
            enrolment.Seats = request.Seats;
            enrolment.UpdatedAt = DateTimeOffset.UtcNow;
            return EnrolmentResult.Success(enrolment.Copy());
        }
    }

    /// <summary>
    /// DELETE cancels the enrolment. The row stays so GET still works and the
    /// team can enrol again (a cancelled row does not count as active).
    /// </summary>
    public EnrolmentResult Cancel(Guid id)
    {
        lock (_gate)
        {
            var enrolment = _store.Get(id);
            if (enrolment is null)
                return EnrolmentResult.NotFound(Missing(id));

            if (enrolment.Status == EnrolmentStatus.Cancelled)
                return EnrolmentResult.Conflict("Enrolment is already cancelled.");

            enrolment.Status = EnrolmentStatus.Cancelled;
            enrolment.UpdatedAt = DateTimeOffset.UtcNow;
            return EnrolmentResult.Success(enrolment.Copy());
        }
    }

    public ResetResponse Reset()
    {
        lock (_gate)
        {
            _store.Clear();
            return new ResetResponse
            {
                Reset = true,
                AssignmentNumber = _config.AssignmentNumber,
                Project = _config.Project,
                MaxSeatsPerEnrolment = _config.MaxSeatsPerEnrolment,
                Resources = _config.Resources
            };
        }
    }

    private bool TryNormalize(
        string? teamId,
        string? courseId,
        int seats,
        out string normalizedTeam,
        out string normalizedCourse,
        out string error)
    {
        normalizedTeam = teamId?.Trim() ?? "";
        normalizedCourse = courseId?.Trim() ?? "";
        error = "";

        if (normalizedTeam.Length == 0)
        {
            error = "teamId is required.";
            return false;
        }

        if (normalizedCourse.Length == 0)
        {
            error = "courseId is required.";
            return false;
        }

        if (!_courseIds.Contains(normalizedCourse))
        {
            var known = string.Join(", ", _config.Resources.Select(resource => resource.ResourceId));
            error = $"Unknown courseId '{normalizedCourse}'. Known courses: {known}.";
            return false;
        }

        if (seats < 1 || seats > _config.MaxSeatsPerEnrolment)
        {
            error = $"seats must be between 1 and {_config.MaxSeatsPerEnrolment}.";
            return false;
        }

        return true;
    }

    private static string ActiveConflict(string teamId, string courseId) =>
        $"Team '{teamId}' already has an active enrolment for course '{courseId}'.";

    private static string Missing(Guid id) => $"Enrolment '{id}' was not found.";
}
