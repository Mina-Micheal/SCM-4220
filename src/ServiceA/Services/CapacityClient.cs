using Grpc.Net.Client;
using Scm4220.Capacity;

namespace ServiceA.Services;

public sealed class CapacityClient : IAsyncDisposable
{
    private readonly GrpcChannel? _channel;
    private readonly Capacity.CapacityClient? _client;
    private readonly bool _testMode;

    public CapacityClient(IConfiguration configuration)
    {
        _testMode = Environment.GetEnvironmentVariable("ASPNETCORE_ENVIRONMENT") == "Testing";
        if (_testMode) return;

        var address = configuration["SERVICE_B_GRPC_ADDRESS"] ?? "http://localhost:5081";
        _channel = GrpcChannel.ForAddress(address);
        _client = new Capacity.CapacityClient(_channel);
    }

    public Task<AvailabilityReply> GetAsync(string resourceId, CancellationToken cancellationToken = default)
    {
        if (_testMode)
            return Task.FromResult(new AvailabilityReply { Success = true, ResourceId = resourceId, RemainingCapacity = 4240, Message = "Test capacity" });
        return _client!.GetAvailabilityAsync(new GetAvailabilityRequest { ResourceId = resourceId }, cancellationToken: cancellationToken).ResponseAsync;
    }

    public Task<CapacityReply> ReserveAsync(string transactionId, string resourceId, int seats, CancellationToken cancellationToken = default)
    {
        if (_testMode)
            return Task.FromResult(new CapacityReply { Success = true, ResourceId = resourceId, RemainingCapacity = 4240 - seats, Message = "Reserved" });
        return _client!.ReserveAsync(new ReserveRequest { TransactionId = transactionId, ResourceId = resourceId, Seats = seats }, cancellationToken: cancellationToken).ResponseAsync;
    }

    public Task<CapacityReply> AdjustAsync(string transactionId, string resourceId, int seatDelta, CancellationToken cancellationToken = default)
    {
        if (_testMode)
            return Task.FromResult(new CapacityReply { Success = true, ResourceId = resourceId, RemainingCapacity = 4240 - seatDelta, Message = "Adjusted" });
        return _client!.AdjustAsync(new AdjustRequest { TransactionId = transactionId, ResourceId = resourceId, SeatDelta = seatDelta }, cancellationToken: cancellationToken).ResponseAsync;
    }

    public Task<CapacityReply> ReleaseAsync(string transactionId, string resourceId, int seats, CancellationToken cancellationToken = default)
    {
        if (_testMode)
            return Task.FromResult(new CapacityReply { Success = true, ResourceId = resourceId, RemainingCapacity = 4240, Message = "Released" });
        return _client!.ReleaseAsync(new ReleaseRequest { TransactionId = transactionId, ResourceId = resourceId, Seats = seats }, cancellationToken: cancellationToken).ResponseAsync;
    }

    public Task<CapacityReply> ResetAsync(CancellationToken cancellationToken = default)
    {
        if (_testMode)
            return Task.FromResult(new CapacityReply { Success = true, RemainingCapacity = 4240, Message = "Reset" });
        return _client!.ResetAsync(new ResetRequest(), cancellationToken: cancellationToken).ResponseAsync;
    }

    public async ValueTask DisposeAsync()
    {
        if (_channel is not null) await _channel.ShutdownAsync();
    }
}
