using System.Text;

var baseUrl = args.Length > 0 ? args[0] : "http://localhost:5000/soap/enrolments.svc";
var resourceId = args.Length > 1 ? args[1] : "4220-R1";

var soap = $"""
<s:Envelope xmlns:s="http://schemas.xmlsoap.org/soap/envelope/">
  <s:Body>
    <GetAvailability xmlns="http://scm4220.training/soap">
      <resourceId>{resourceId}</resourceId>
    </GetAvailability>
  </s:Body>
</s:Envelope>
""";

using var client = new HttpClient();
using var content = new StringContent(soap, Encoding.UTF8, "text/xml");
content.Headers.Add("SOAPAction", "http://scm4220.training/soap/IEnrolmentSoap/GetAvailability");
using var response = await client.PostAsync(baseUrl, content);
Console.WriteLine($"HTTP {(int)response.StatusCode} {response.ReasonPhrase}");
Console.WriteLine(await response.Content.ReadAsStringAsync());
