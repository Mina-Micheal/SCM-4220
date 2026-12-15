param(
    [string]$KindName = 'scm-4220',
    [ValidateSet('docker', 'host')][string]$TestMode = 'docker'
)
$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location $repoRoot
$log = Join-Path $repoRoot 'docs\pipeline-log.txt'
. (Join-Path $PSScriptRoot 'NativeCommand.ps1')
[System.IO.File]::WriteAllText($log, '', [System.Text.UTF8Encoding]::new($false))
Write-NativeLog -Message "Pipeline run: $(Get-Date -Format o)" -LogPath $log
Write-NativeLog -Message "Checkout: repository $repoRoot" -LogPath $log
Write-NativeLog -Message "Test mode: $TestMode" -LogPath $log

try {
    Write-NativeLog -Message '=== Build ===' -LogPath $log
Invoke-NativeCommand -FilePath 'dotnet' -ArgumentList @('build', 'SCM-4220.sln') -FailureMessage 'Build failed; pipeline stopped.' -LogPath $log | Out-Null

Write-NativeLog -Message "=== Test ($TestMode) ===" -LogPath $log
if ($TestMode -eq 'docker') {
    $powershellCommand = if ($PSVersionTable.PSEdition -eq 'Core') { 'pwsh' } else { 'powershell.exe' }
    Invoke-NativeCommand -FilePath $powershellCommand -ArgumentList @('-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', (Join-Path $PSScriptRoot 'run-tests.ps1')) -FailureMessage 'Docker tests failed; Docker/Kubernetes stages were not run.' -LogPath $log | Out-Null
}
else {
    Invoke-NativeCommand -FilePath 'dotnet' -ArgumentList @('test', 'SCM-4220.sln', '--no-build') -FailureMessage 'Host tests failed; Docker/Kubernetes stages were not run.' -LogPath $log | Out-Null
}

Write-NativeLog -Message '=== Docker image build ===' -LogPath $log
Invoke-NativeCommand -FilePath 'docker' -ArgumentList @('build', '-f', 'Dockerfile.service-a', '-t', 'scm-4220-service-a:1.0.0', '.') -FailureMessage 'Service A image build failed.' -LogPath $log | Out-Null
Invoke-NativeCommand -FilePath 'docker' -ArgumentList @('build', '-f', 'Dockerfile.service-b', '-t', 'scm-4220-service-b:1.0.0', '.') -FailureMessage 'Service B image build failed.' -LogPath $log | Out-Null

Write-NativeLog -Message '=== Kind load and deploy ===' -LogPath $log
Invoke-NativeCommand -FilePath 'kind' -ArgumentList @('load', 'docker-image', 'scm-4220-service-a:1.0.0', '--name', $KindName) -FailureMessage 'Loading the Service A image into kind failed.' -LogPath $log | Out-Null
Invoke-NativeCommand -FilePath 'kind' -ArgumentList @('load', 'docker-image', 'scm-4220-service-b:1.0.0', '--name', $KindName) -FailureMessage 'Loading the Service B image into kind failed.' -LogPath $log | Out-Null
Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('apply', '-f', 'k8s/namespace.yaml') -FailureMessage 'Applying the namespace manifest failed.' -LogPath $log | Out-Null
Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('apply', '-f', 'k8s/service-a.yaml') -FailureMessage 'Applying the Service A manifest failed.' -LogPath $log | Out-Null
Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('apply', '-f', 'k8s/service-b.yaml') -FailureMessage 'Applying the Service B manifest failed.' -LogPath $log | Out-Null
Write-NativeLog -Message '=== Rollout checks ===' -LogPath $log
Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', 'scm-4220', 'rollout', 'status', 'deployment/service-a', '--timeout=120s') -FailureMessage 'Service A rollout failed.' -LogPath $log | Out-Null
Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', 'scm-4220', 'rollout', 'status', 'deployment/service-b', '--timeout=120s') -FailureMessage 'Service B rollout failed.' -LogPath $log | Out-Null
Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', 'scm-4220', 'get', 'pods') -FailureMessage 'Listing deployed pods failed.' -LogPath $log | Out-Null
}
catch {
    Write-NativeLog -Message "PIPELINE FAILED: $($_.Exception.Message)" -LogPath $log
    throw
}
