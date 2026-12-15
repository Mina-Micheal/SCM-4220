param([string]$ImageTag = "1.0.0")

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location $repoRoot
$logPath = Join-Path $repoRoot 'docs\deployment.txt'
. (Join-Path $PSScriptRoot 'NativeCommand.ps1')
[System.IO.File]::WriteAllText($logPath, '', [System.Text.UTF8Encoding]::new($false))
Write-NativeLog -Message "SCM-4220 kind deployment: $(Get-Date -Format o)" -LogPath $logPath

$clusters = Invoke-NativeCommand -FilePath 'kind' -ArgumentList @('get', 'clusters') -FailureMessage 'Unable to list kind clusters.' -LogPath $logPath -CaptureOutput
if ($clusters.Output -contains 'scm-4220') {
    Write-NativeLog -Message 'kind cluster scm-4220 already exists; skipping cluster creation.' -LogPath $logPath
}
else {
    Invoke-NativeCommand -FilePath 'kind' -ArgumentList @('create', 'cluster', '--name', 'scm-4220') -FailureMessage 'kind cluster creation failed.' -LogPath $logPath | Out-Null
}

Invoke-NativeCommand -FilePath 'docker' -ArgumentList @('build', '-f', 'Dockerfile.service-a', '-t', "scm-4220-service-a:$ImageTag", '.') -FailureMessage 'Service A image build failed.' -LogPath $logPath | Out-Null
Invoke-NativeCommand -FilePath 'docker' -ArgumentList @('build', '-f', 'Dockerfile.service-b', '-t', "scm-4220-service-b:$ImageTag", '.') -FailureMessage 'Service B image build failed.' -LogPath $logPath | Out-Null

Invoke-NativeCommand -FilePath 'kind' -ArgumentList @('load', 'docker-image', "scm-4220-service-a:$ImageTag", '--name', 'scm-4220') -FailureMessage 'Loading the Service A image into kind failed.' -LogPath $logPath | Out-Null
Invoke-NativeCommand -FilePath 'kind' -ArgumentList @('load', 'docker-image', "scm-4220-service-b:$ImageTag", '--name', 'scm-4220') -FailureMessage 'Loading the Service B image into kind failed.' -LogPath $logPath | Out-Null

Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('apply', '-f', 'k8s/namespace.yaml') -FailureMessage 'Applying the namespace manifest failed.' -LogPath $logPath | Out-Null
$key = $env:JWT_SIGNING_KEY
if ([string]::IsNullOrWhiteSpace($key)) {
    $key = -join ((1..64) | ForEach-Object { [char](Get-Random -Minimum 65 -Maximum 91) })
}
$secretManifest = Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', 'scm-4220', 'create', 'secret', 'generic', 'scm-4220-jwt', "--from-literal=JWT_SIGNING_KEY=$key", '--from-literal=JWT_ISSUER=scm-4220-k8s', '--from-literal=JWT_AUDIENCE=scm-4220-api', '--dry-run=client', '-o', 'yaml') -FailureMessage 'Generating the runtime JWT secret manifest failed.' -LogPath $logPath -CaptureOutput -SuppressOutput
Write-NativeLog -Message 'Secret manifest generated; key material withheld from deployment logs.' -LogPath $logPath
Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('apply', '-f', '-') -InputObject $secretManifest.Output -FailureMessage 'Applying the runtime JWT secret failed.' -LogPath $logPath | Out-Null

Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('apply', '-f', 'k8s/service-a.yaml') -FailureMessage 'Applying the Service A manifest failed.' -LogPath $logPath | Out-Null
Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('apply', '-f', 'k8s/service-b.yaml') -FailureMessage 'Applying the Service B manifest failed.' -LogPath $logPath | Out-Null
Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', 'scm-4220', 'rollout', 'status', 'deployment/service-a', '--timeout=120s') -FailureMessage 'Service A rollout did not complete.' -LogPath $logPath | Out-Null
Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', 'scm-4220', 'rollout', 'status', 'deployment/service-b', '--timeout=120s') -FailureMessage 'Service B rollout did not complete.' -LogPath $logPath | Out-Null
Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', 'scm-4220', 'get', 'pods,svc') -FailureMessage 'Listing the deployed pods and services failed.' -LogPath $logPath | Out-Null
Write-NativeLog -Message '> kubectl get pods -n scm-4220' -LogPath $logPath
Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('get', 'pods', '-n', 'scm-4220') -FailureMessage 'Listing deployed pods failed.' -LogPath $logPath | Out-Null
