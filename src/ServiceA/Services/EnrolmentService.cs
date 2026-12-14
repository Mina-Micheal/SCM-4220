using Grpc.Core;
using ServiceA.Configuration;
using ServiceA.Models;
using ServiceA.Storage;

namespace ServiceA.Services;

public enum EnrolmentErrorKind { None, Validation, NotFound, Conflict, ServiceUnavailable }

public sealed class EnrolmentResult
{
    public EnrolmentErrorKind Kind { get; private init; }
    public string? Message { get; private init; }
    public Enrolment? Enrolment { get; private init; }
    public static EnrolmentResult Success(Enrolment value) => new() { Kind = EnrolmentErrorKind.None, Enrolment = value };
    public static EnrolmentResult Validation(string message) => new() { Kind = EnrolmentErrorKind.Validation, Message = message };
    public static EnrolmentResult NotFound(string message) => new() { Kind = EnrolmentErrorKind.NotFound, Message = message };
    public static EnrolmentResult Conflict(string message) => new() { Kind = EnrolmentErrorKind.Conflict, Message = message };
    public static EnrolmentResult ServiceUnavailable(string message) => new() { Kind = EnrolmentErrorKind.ServiceUnavailable, Message = message };
}

public sealed class EnrolmentService
{
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly InMemoryEnrolmentStore _store;
    private readonly AssignmentConfig _config;
    private readonly ICapacityClient _capacity;
    private readonly WebSocketHub _webSockets;
    private readonly HashSet<string> _courseIds;

    public EnrolmentService(InMemoryEnrolmentStore store, AssignmentConfig config, ICapacityClient capacity, WebSocketHub webSockets)
    {
        _store = store;
        _config = config;
        _capacity = capacity;
        _webSockets = webSockets;
        _courseIds = config.Resources.Select(x => x.ResourceId).ToHashSet(StringComparer.Ordinal);
    }

    public AssignmentConfig Config => _config;

    public async Task<EnrolmentResult> CreateAsync(CreateEnrolmentRequest request, CancellationToken cancellationToken = default)
    {
        if (!TryNormalize(request.TeamId, request.CourseId, request.Seats, out var team, out var course, out var error))
            return EnrolmentResult.Validation(error);

        await _gate.WaitAsync(cancellationToken);
        try
        {
            if (_store.HasOtherActive(team, course, null))
                return EnrolmentResult.Conflict($"Team '{team}' already has an active enrolment for course '{course}'.");

            var now = DateTimeOffset.UtcNow;
            var enrolment = new Enrolment { Id = Guid.NewGuid(), TeamId = team, CourseId = course, Seats = request.Seats, Status = EnrolmentStatus.Active, CreatedAt = now, UpdatedAt = now };
            try { await _capacity.ReserveAsync(enrolment.Id.ToString(), course, request.Seats, cancellationToken); }
            catch (RpcException exception) { return CapacityFailure(exception); }

            try { _store.Add(enrolment); }
            catch
            {
                await TryReleaseAsync(enrolment.Id, course, request.Seats);
                throw;
            }
            await NotifyAsync(enrolment.Id, course, "Created");
            return EnrolmentResult.Success(enrolment.Copy());
        }
        finally { _gate.Release(); }
    }

    public async Task<EnrolmentResult> GetAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var value = _store.Get(id);
            return value is null ? EnrolmentResult.NotFound($"Enrolment '{id}' was not found.") : EnrolmentResult.Success(value.Copy());
        }
        finally { _gate.Release(); }
    }

    public async Task<EnrolmentResult> UpdateAsync(Guid id, UpdateEnrolmentRequest request, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var enrolment = _store.Get(id);
            if (enrolment is null) return EnrolmentResult.NotFound($"Enrolment '{id}' was not found.");
            if (!TryNormalize(request.TeamId, request.CourseId, request.Seats, out var team, out var course, out var error))
                return EnrolmentResult.Validation(error);
            if (enrolment.Status != EnrolmentStatus.Active)
                return EnrolmentResult.Conflict("Cancelled enrolments cannot be updated.");
            if (_store.HasOtherActive(team, course, id))
                return EnrolmentResult.Conflict($"Team '{team}' already has an active enrolment for course '{course}'.");

            var delta = request.Seats - enrolment.Seats;
            if (delta != 0)
            {
                try
                {
                    if (enrolment.CourseId == course)
                        await _capacity.AdjustAsync(id.ToString(), course, delta, cancellationToken);
                    else
                    {
                        await _capacity.AdjustAsync(id.ToString(), enrolment.CourseId, -enrolment.Seats, cancellationToken);
                        try { await _capacity.ReserveAsync(id.ToString(), course, request.Seats, cancellationToken); }
                        catch
                        {
                            await TryReserveAsync(id.ToString(), enrolment.CourseId, enrolment.Seats);
                            throw;
                        }
                    }
                }
                catch (RpcException exception) { return CapacityFailure(exception); }
            }

            enrolment.TeamId = team;
            enrolment.CourseId = course;
            enrolment.Seats = request.Seats;
            enrolment.UpdatedAt = DateTimeOffset.UtcNow;
            await NotifyAsync(enrolment.Id, course, "Updated");
            return EnrolmentResult.Success(enrolment.Copy());
        }
        finally { _gate.Release(); }
    }

    public async Task<EnrolmentResult> CancelAsync(Guid id, CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var enrolment = _store.Get(id);
            if (enrolment is null) return EnrolmentResult.NotFound($"Enrolment '{id}' was not found.");
            if (enrolment.Status == EnrolmentStatus.Cancelled)
                return EnrolmentResult.Conflict("Enrolment is already cancelled.");

            try { await _capacity.ReleaseAsync(id.ToString(), enrolment.CourseId, enrolment.Seats, cancellationToken); }
            catch (RpcException exception) { return CapacityFailure(exception); }

            enrolment.Status = EnrolmentStatus.Cancelled;
            enrolment.UpdatedAt = DateTimeOffset.UtcNow;
            await NotifyAsync(enrolment.Id, enrolment.CourseId, "Cancelled");
            return EnrolmentResult.Success(enrolment.Copy());
        }
        finally { _gate.Release(); }
    }

    public async Task<ResetResponse> ResetAsync(CancellationToken cancellationToken = default)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            await _capacity.ResetAsync(cancellationToken);
            _store.Clear();
            return new ResetResponse { Reset = true, AssignmentNumber = _config.AssignmentNumber, Project = _config.Project, MaxSeatsPerEnrolment = _config.MaxSeatsPerEnrolment, Resources = _config.Resources };
        }
        catch (RpcException exception) { throw new InvalidOperationException(CapacityFailure(exception).Message); }
        finally { _gate.Release(); }
    }

    private async Task TryReleaseAsync(Guid id, string resourceId, int seats)
    {
        try { await _capacity.ReleaseAsync(id.ToString(), resourceId, seats); } catch { }
    }

    private async Task NotifyAsync(Guid transactionId, string resourceId, string eventType)
    {
        try
        {
            var reply = await _capacity.GetAsync(resourceId);
            await _webSockets.NotifyAsync(resourceId, transactionId, eventType, reply.RemainingCapacity);
        }
        catch { }
    }

    private async Task TryReserveAsync(string transactionId, string resourceId, int seats)
    {
        try { await _capacity.ReserveAsync(transactionId, resourceId, seats); } catch { }
    }

    private static EnrolmentResult CapacityFailure(RpcException exception)
    {
        var message = exception.StatusCode switch
        {
            StatusCode.InvalidArgument => exception.Status.Detail,
            StatusCode.FailedPrecondition => exception.Status.Detail,
            StatusCode.Unavailable => "Seat capacity service is unavailable.",
            _ => $"Seat capacity operation failed: {exception.Status.Detail}"
        };
        if (exception.StatusCode == StatusCode.InvalidArgument) return EnrolmentResult.Validation(message);
        if (exception.StatusCode == StatusCode.FailedPrecondition) return EnrolmentResult.Conflict(message);
        return EnrolmentResult.ServiceUnavailable(message);
    }

    private bool TryNormalize(string? team, string? course, int seats, out string teamId, out string courseId, out string error)
    {
        teamId = team?.Trim() ?? "";
        courseId = course?.Trim() ?? "";
        error = "";
        if (teamId.Length == 0) { error = "teamId is required."; return false; }
        if (courseId.Length == 0) { error = "courseId is required."; return false; }
        if (!_courseIds.Contains(courseId)) { error = $"Unknown courseId '{courseId}'. Known courses: {string.Join(", ", _config.Resources.Select(x => x.ResourceId))}."; return false; }
        if (seats < 1 || seats > _config.MaxSeatsPerEnrolment) { error = $"seats must be between 1 and {_config.MaxSeatsPerEnrolment}."; return false; }
        return true;
    }
}
