using CoreWCF;
using Grpc.Core;
using ServiceA.Services;

namespace ServiceA.Soap;

public sealed class EnrolmentSoapService : IEnrolmentSoap
{
    private readonly ICapacityClient _capacity;

    public EnrolmentSoapService(ICapacityClient capacity) => _capacity = capacity;

    public SoapAvailability GetAvailability(string resourceId)
    {
        if (string.IsNullOrWhiteSpace(resourceId))
            throw new FaultException("resourceId is required.");

        try
        {
            var reply = _capacity.GetAsync(resourceId).GetAwaiter().GetResult();
            return new SoapAvailability
            {
                ResourceId = reply.ResourceId,
                RemainingCapacity = reply.RemainingCapacity
            };
        }
        catch (RpcException exception)
        {
            throw new FaultException(exception.Status.Detail);
        }
    }
}
