param([string]$BaseUrl = "http://localhost:5000/soap/enrolments.svc")
$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location $repoRoot
$logPath = Join-Path $repoRoot 'docs\soap-demo.txt'
. (Join-Path $PSScriptRoot 'NativeCommand.ps1')
[System.IO.File]::WriteAllText($logPath, '', [System.Text.UTF8Encoding]::new($false))
Write-NativeLog -Message "SOAP demo: $(Get-Date -Format o)" -LogPath $logPath

$commonArguments = @('-i', '-X', 'POST', $BaseUrl, '-H', 'Content-Type: text/xml; charset=utf-8', '-H', 'SOAPAction: http://scm4220.training/soap/IEnrolmentSoap/GetAvailability')
Invoke-NativeCommand -FilePath 'curl.exe' -ArgumentList ($commonArguments + @('--data-binary', '@scripts/soap-valid-request.xml')) -FailureMessage 'SOAP availability request failed at the transport level.' -LogPath $logPath | Out-Null
Write-NativeLog -Message '--- SOAP FAULT ---' -LogPath $logPath
Invoke-NativeCommand -FilePath 'curl.exe' -ArgumentList ($commonArguments + @('--data-binary', '@scripts/soap-invalid-request.xml')) -FailureMessage 'SOAP fault request failed at the transport level.' -LogPath $logPath | Out-Null
