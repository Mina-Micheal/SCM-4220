using Scm4220.Capacity;

namespace ServiceA.Services;

public interface ICapacityClient
{
    Task<AvailabilityReply> GetAsync(string resourceId, CancellationToken cancellationToken = default);
    Task<CapacityReply> ReserveAsync(string transactionId, string resourceId, int seats, CancellationToken cancellationToken = default);
    Task<CapacityReply> AdjustAsync(string transactionId, string resourceId, int seatDelta, CancellationToken cancellationToken = default);
    Task<CapacityReply> ReleaseAsync(string transactionId, string resourceId, int seats, CancellationToken cancellationToken = default);
    Task<CapacityReply> ResetAsync(CancellationToken cancellationToken = default);
}
