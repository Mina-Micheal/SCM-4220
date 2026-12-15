param([string]$SigningKey = "SCM4220-COMPOSE-DEMO-KEY-AT-LEAST-32")
$env:JWT_SIGNING_KEY = $SigningKey
$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location $repoRoot
$logPath = Join-Path $repoRoot 'docs\compose-run.txt'
. (Join-Path $PSScriptRoot 'NativeCommand.ps1')
[System.IO.File]::WriteAllText($logPath, '', [System.Text.UTF8Encoding]::new($false))
Write-NativeLog -Message "Docker Compose startup: $(Get-Date -Format o)" -LogPath $logPath
Invoke-NativeCommand -FilePath 'docker' -ArgumentList @('compose', 'up', '--build', '-d') -FailureMessage 'docker compose up failed.' -LogPath $logPath | Out-Null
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
