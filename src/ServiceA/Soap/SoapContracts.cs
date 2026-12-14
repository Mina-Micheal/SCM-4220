using System.Runtime.Serialization;
using CoreWCF;

namespace ServiceA.Soap;

[ServiceContract(Namespace = "http://scm4220.training/soap")]
public interface IEnrolmentSoap
{
    [OperationContract]
    SoapAvailability GetAvailability(string resourceId);
}

[DataContract(Namespace = "http://scm4220.training/soap")]
public sealed class SoapAvailability
{
    [DataMember(Order = 1)] public string ResourceId { get; set; } = "";
    [DataMember(Order = 2)] public int RemainingCapacity { get; set; }
}
