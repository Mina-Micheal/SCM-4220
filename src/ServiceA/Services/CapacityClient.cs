using Grpc.Core;
using Grpc.Net.Client;
using Scm4220.Capacity;

namespace ServiceA.Services;

public sealed class CapacityClient : IAsyncDisposable
{
    private readonly GrpcChannel _channel;
    private readonly Capacity.CapacityClient _client;

    public CapacityClient(IConfiguration configuration)
    {
        var address = configuration["SERVICE_B_GRPC_ADDRESS"] ?? "http://localhost:5081";
        _channel = GrpcChannel.ForAddress(address);
        _client = new Capacity.CapacityClient(_channel);
    }

    public Task<AvailabilityReply> GetAsync(string resourceId, CancellationToken cancellationToken = default) =>
        _client.GetAvailabilityAsync(new GetAvailabilityRequest { ResourceId = resourceId }, cancellationToken: cancellationToken).ResponseAsync;

    public Task<CapacityReply> ReserveAsync(string transactionId, string resourceId, int seats, CancellationToken cancellationToken = default) =>
        _client.ReserveAsync(new ReserveRequest
        {
            TransactionId = transactionId,
            ResourceId = resourceId,
            Seats = seats
        }, cancellationToken: cancellationToken).ResponseAsync;

    public Task<CapacityReply> AdjustAsync(string transactionId, string resourceId, int seatDelta, CancellationToken cancellationToken = default) =>
        _client.AdjustAsync(new AdjustRequest
        {
            TransactionId = transactionId,
            ResourceId = resourceId,
            SeatDelta = seatDelta
        }, cancellationToken: cancellationToken).ResponseAsync;

    public Task<CapacityReply> ReleaseAsync(string transactionId, string resourceId, int seats, CancellationToken cancellationToken = default) =>
        _client.ReleaseAsync(new ReleaseRequest
        {
            TransactionId = transactionId,
            ResourceId = resourceId,
            Seats = seats
        }, cancellationToken: cancellationToken).ResponseAsync;

    public Task<CapacityReply> ResetAsync(CancellationToken cancellationToken = default) =>
        _client.ResetAsync(new ResetRequest(), cancellationToken: cancellationToken).ResponseAsync;

    public async ValueTask DisposeAsync() => await _channel.ShutdownAsync();
}
