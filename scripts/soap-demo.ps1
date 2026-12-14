param([string]$BaseUrl = "http://localhost:5000/soap/enrolments.svc")

curl.exe -i -X POST "$BaseUrl" -H "Content-Type: text/xml; charset=utf-8" -H "SOAPAction: http://scm4220.training/soap/IEnrolmentSoap/GetAvailability" --data-binary '@scripts/soap-valid-request.xml'
Write-Host "--- SOAP FAULT ---"
curl.exe -i -X POST "$BaseUrl" -H "Content-Type: text/xml; charset=utf-8" -H "SOAPAction: http://scm4220.training/soap/IEnrolmentSoap/GetAvailability" --data-binary '@scripts/soap-invalid-request.xml'
