using Grpc.Core;
using Scm4220.Capacity;

namespace ServiceB;

public sealed class CapacityService : Capacity.CapacityBase
{
    private readonly CapacityState _state;

    public CapacityService(CapacityState state) => _state = state;

    public override Task<AvailabilityReply> GetAvailability(GetAvailabilityRequest request, ServerCallContext context)
    {
        if (!_state.TryGet(request.ResourceId, out var remaining))
            throw new RpcException(new Status(StatusCode.InvalidArgument, $"Unknown resourceId '{request.ResourceId}'."));

        return Task.FromResult(new AvailabilityReply
        {
            Success = true,
            ResourceId = request.ResourceId,
            RemainingCapacity = remaining,
            Message = "OK"
        });
    }

    public override Task<CapacityReply> Reserve(ReserveRequest request, ServerCallContext context)
    {
        if (!_state.TryReserve(request.TransactionId, request.ResourceId, request.Seats, out var remaining, out var error))
            throw new RpcException(new Status(StatusCode.FailedPrecondition, error));

        return Reply(request.ResourceId, remaining, "Reserved");
    }

    public override Task<CapacityReply> Adjust(AdjustRequest request, ServerCallContext context)
    {
        if (!_state.TryAdjust(request.TransactionId, request.ResourceId, request.SeatDelta, out var remaining, out var error))
            throw new RpcException(new Status(StatusCode.FailedPrecondition, error));

        return Reply(request.ResourceId, remaining, "Adjusted");
    }

    public override Task<CapacityReply> Release(ReleaseRequest request, ServerCallContext context)
    {
        if (!_state.TryRelease(request.TransactionId, request.ResourceId, request.Seats, out var remaining, out var error))
            throw new RpcException(new Status(StatusCode.FailedPrecondition, error));

        return Reply(request.ResourceId, remaining, "Released");
    }

    public override Task<CapacityReply> Reset(ResetRequest request, ServerCallContext context)
    {
        _state.Reset();
        return Reply("", 0, "Reset");
    }

    private static Task<CapacityReply> Reply(string resourceId, int remaining, string message) =>
        Task.FromResult(new CapacityReply
        {
            Success = true,
            ResourceId = resourceId,
            RemainingCapacity = remaining,
            Message = message
        });
}
