param([switch]$SkipUnitTests)
$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location $repoRoot
$logPath = Join-Path $repoRoot 'docs\assignment-test-run.txt'
. (Join-Path $PSScriptRoot 'NativeCommand.ps1')
[System.IO.File]::WriteAllText($logPath, '', [System.Text.UTF8Encoding]::new($false))
Write-NativeLog -Message "Assignment tests and REST demo: $(Get-Date -Format o)" -LogPath $logPath

if (-not $SkipUnitTests) {
	Invoke-NativeCommand -FilePath 'dotnet' -ArgumentList @('test', 'SCM-4220.sln', '--logger', 'console;verbosity=normal') -FailureMessage 'Unit/integration tests failed.' -LogPath $logPath | Out-Null
}

$env:JWT_SIGNING_KEY = 'SCM4220-SCRIPT-DEMO-KEY-AT-LEAST-32-CHARS'
$env:JWT_ISSUER = 'scm-4220-local'
$env:JWT_AUDIENCE = 'scm-4220-api'

$tokenOutput = & (Join-Path $PSScriptRoot 'generate-tokens.ps1') -SigningKey $env:JWT_SIGNING_KEY
$adminToken = ($tokenOutput | Where-Object { $_ -like 'ADMIN_TOKEN=*' }) -replace '^ADMIN_TOKEN=', ''
$userToken = ($tokenOutput | Where-Object { $_ -like 'USER_TOKEN=*' }) -replace '^USER_TOKEN=', ''

$adminHeaders = @{ Authorization = "Bearer $adminToken" }
$userHeaders = @{ Authorization = "Bearer $userToken" }

try {
	Invoke-RestMethod -Method Post -Uri 'http://localhost:5000/admin/reset' -Headers $adminHeaders | Out-Null
}
catch {
	throw 'Service A is not running. Start Service A and Service B before running this script.'
}

try {
	Invoke-RestMethod -Uri 'http://localhost:5000/api/enrolments/00000000-0000-0000-0000-000000000001' -ErrorAction Stop
	throw 'Missing JWT unexpectedly succeeded.'
}
catch [Microsoft.PowerShell.Commands.HttpResponseException] {
	if ($_.Exception.Response.StatusCode.value__ -ne 401) { throw 'Missing JWT did not return 401.' }
}

try {
	Invoke-RestMethod -Uri 'http://localhost:5000/api/enrolments/00000000-0000-0000-0000-000000000001' -Headers @{ Authorization = 'Bearer garbage' } -ErrorAction Stop
	throw 'Invalid JWT unexpectedly succeeded.'
}
catch [Microsoft.PowerShell.Commands.HttpResponseException] {
	if ($_.Exception.Response.StatusCode.value__ -ne 401) { throw 'Invalid JWT did not return 401.' }
}

$created = Invoke-RestMethod -Method Post -Uri 'http://localhost:5000/api/enrolments' -Headers $userHeaders -ContentType 'application/json' -Body '{"teamId":"script-team","courseId":"4220-R1","seats":5}'
if ($created.Seats -ne 5 -or $created.Status -ne 'Active') { throw 'Seat boundary create failed.' }

try {
	Invoke-RestMethod -Method Put -Uri "http://localhost:5000/api/enrolments/$($created.id)" -Headers $userHeaders -ContentType 'application/json' -Body '{"teamId":"script-team","courseId":"4220-R1","seats":1}' -ErrorAction Stop
	throw 'User PUT unexpectedly succeeded.'
}
catch [Microsoft.PowerShell.Commands.HttpResponseException] {
	if ($_.Exception.Response.StatusCode.value__ -ne 403) { throw 'User PUT did not return 403.' }
}

$updated = Invoke-RestMethod -Method Put -Uri "http://localhost:5000/api/enrolments/$($created.id)" -Headers $adminHeaders -ContentType 'application/json' -Body '{"teamId":"script-team","courseId":"4220-R1","seats":3}'
if ($updated.Seats -ne 3) { throw 'Admin update failed.' }

try {
	Invoke-RestMethod -Method Post -Uri 'http://localhost:5000/api/enrolments' -Headers $userHeaders -ContentType 'application/json' -Body '{"teamId":"script-team","courseId":"4220-R1","seats":1}' -ErrorAction Stop
	throw 'Duplicate active enrolment unexpectedly succeeded.'
}
catch [Microsoft.PowerShell.Commands.HttpResponseException] {
	if ($_.Exception.Response.StatusCode.value__ -ne 409) { throw 'Duplicate active enrolment did not return 409.' }
}

Invoke-RestMethod -Method Delete -Uri "http://localhost:5000/api/enrolments/$($created.id)" -Headers $adminHeaders | Out-Null
$again = Invoke-RestMethod -Method Post -Uri 'http://localhost:5000/api/enrolments' -Headers $userHeaders -ContentType 'application/json' -Body '{"teamId":"script-team","courseId":"4220-R1","seats":1}'
if ($again.Status -ne 'Active') { throw 'Create after cancellation failed.' }

Write-Output 'REST, JWT, boundary, duplicate-active, cancel/re-enrol, and role checks passed.'
