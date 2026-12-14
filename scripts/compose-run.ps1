param([string]$SigningKey = "SCM4220-COMPOSE-DEMO-KEY-AT-LEAST-32")
$env:JWT_SIGNING_KEY = $SigningKey
$ErrorActionPreference = 'Stop'

docker compose up --build -d
if ($LASTEXITCODE -ne 0) { throw 'docker compose up failed.' }
Start-Sleep -Seconds 5
try
{
	Invoke-RestMethod -Method Post -Uri 'http://localhost:8080/admin/reset' -Headers @{Authorization="Bearer placeholder"} -ErrorAction Stop
}
catch
{
	Write-Host "A is running; admin JWT is required for reset (HTTP $([int]$_.Exception.Response.StatusCode.value__))"
}
Invoke-RestMethod -Uri 'http://localhost:8080/swagger/v1/swagger.json' | Out-Null
Write-Host 'Compose services are running: A=http://localhost:8080 B=gRPC localhost:5081'
