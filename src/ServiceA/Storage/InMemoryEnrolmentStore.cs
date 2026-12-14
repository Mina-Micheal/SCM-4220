using ServiceA.Models;

namespace ServiceA.Storage;

/// <summary>
/// Process-local store. EnrolmentService is the only caller and holds the lock,
/// so this class itself does not lock.
/// </summary>
public sealed class InMemoryEnrolmentStore
{
    private readonly Dictionary<Guid, Enrolment> _byId = new();

    public Enrolment? Get(Guid id) => _byId.TryGetValue(id, out var enrolment) ? enrolment : null;

    public bool HasOtherActive(string teamId, string courseId, Guid? exceptId)
    {
        foreach (var enrolment in _byId.Values)
        {
            if (enrolment.Status != EnrolmentStatus.Active)
                continue;

            if (exceptId.HasValue && enrolment.Id == exceptId.Value)
                continue;

            if (enrolment.TeamId == teamId && enrolment.CourseId == courseId)
                return true;
        }

        return false;
    }

    public void Add(Enrolment enrolment) => _byId.Add(enrolment.Id, enrolment);

    public void Clear() => _byId.Clear();
}
