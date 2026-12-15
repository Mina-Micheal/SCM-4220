$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
Set-Location $repoRoot
$logPath = Join-Path $repoRoot 'docs\pod-and-rollout.txt'
. (Join-Path $PSScriptRoot 'NativeCommand.ps1')
[System.IO.File]::WriteAllText($logPath, '', [System.Text.UTF8Encoding]::new($false))
Write-NativeLog -Message "Pod replacement and rolling update demonstration: $(Get-Date -Format o)" -LogPath $logPath

$namespace = 'scm-4220'
$services = @(
    [pscustomobject]@{ Name = 'service-a'; Container = 'service-a'; Image = 'scm-4220-service-a' },
    [pscustomobject]@{ Name = 'service-b'; Container = 'service-b'; Image = 'scm-4220-service-b' }
)
$changedDeployments = @()

function Get-ServicePods([string]$ServiceName) {
    $result = Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', $namespace, 'get', 'pods', '-l', "app=$ServiceName", '-o', 'custom-columns=NAME:.metadata.name,IMAGE:.spec.containers[0].image', '--no-headers') -FailureMessage "Unable to list $ServiceName pods." -LogPath $logPath -CaptureOutput
    return @($result.Output | Where-Object { -not [string]::IsNullOrWhiteSpace($_) })
}

try {
    Write-NativeLog -Message 'Creating 1.0.1 tags from the deployed 1.0.0 images' -LogPath $logPath
    foreach ($service in $services) {
        Invoke-NativeCommand -FilePath 'docker' -ArgumentList @('tag', "$($service.Image):1.0.0", "$($service.Image):1.0.1") -FailureMessage "Tagging $($service.Name) image 1.0.1 failed." -LogPath $logPath | Out-Null
        Invoke-NativeCommand -FilePath 'kind' -ArgumentList @('load', 'docker-image', "$($service.Image):1.0.1", '--name', $namespace) -FailureMessage "Loading $($service.Name) image 1.0.1 into kind failed." -LogPath $logPath | Out-Null
    }

    Write-NativeLog -Message 'Ensuring the deployments start from image tag 1.0.0' -LogPath $logPath
    foreach ($service in $services) {
        Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', $namespace, 'set', 'image', "deployment/$($service.Name)", "$($service.Container)=$($service.Image):1.0.0") -FailureMessage "Resetting $($service.Name) to image 1.0.0 failed." -LogPath $logPath | Out-Null
    }
    foreach ($service in $services) {
        Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', $namespace, 'rollout', 'status', "deployment/$($service.Name)", '--timeout=120s') -FailureMessage "Waiting for $($service.Name) at 1.0.0 failed." -LogPath $logPath | Out-Null
    }

    $podResult = Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', $namespace, 'get', 'pod', '-l', 'app=service-a', '-o', 'jsonpath={.items[0].metadata.name}') -FailureMessage 'Unable to find the Service A pod.' -LogPath $logPath -CaptureOutput
    $oldPod = ($podResult.Output -join '').Trim()
    if ([string]::IsNullOrWhiteSpace($oldPod)) { throw 'No Service A pod was found in namespace scm-4220.' }
    Write-NativeLog -Message "Deleting Service A pod $oldPod" -LogPath $logPath
    Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', $namespace, 'delete', 'pod', $oldPod) -FailureMessage 'Deleting the Service A pod failed.' -LogPath $logPath | Out-Null
    Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', $namespace, 'wait', '--for=condition=Ready', 'pod', '-l', 'app=service-a', '--timeout=120s') -FailureMessage 'Replacement Service A pod did not become ready.' -LogPath $logPath | Out-Null

    $oldPods = @{}
    foreach ($service in $services) {
        $oldPods[$service.Name] = Get-ServicePods -ServiceName $service.Name
    }

    Write-NativeLog -Message 'Rolling update to image tag 1.0.1' -LogPath $logPath
    foreach ($service in $services) {
        Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', $namespace, 'set', 'image', "deployment/$($service.Name)", "$($service.Container)=$($service.Image):1.0.1") -FailureMessage "Updating $($service.Name) image failed." -LogPath $logPath | Out-Null
        $changedDeployments += $service.Name
    }
    foreach ($service in $services) {
        Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', $namespace, 'rollout', 'status', "deployment/$($service.Name)", '--timeout=120s') -FailureMessage "$($service.Name) rolling update did not complete." -LogPath $logPath | Out-Null
    }

    foreach ($service in $services) {
        $targetImage = "$($service.Image):1.0.1"
        $newPods = @(Get-ServicePods -ServiceName $service.Name | Where-Object { $_ -like "*$targetImage*" })
        if ($newPods.Count -eq 0) { throw "No $($service.Name) pods running image $targetImage after rollout." }
        Write-NativeLog -Message "Old $($service.Name) pod(s) and image(s):" -LogPath $logPath
        foreach ($pod in $oldPods[$service.Name]) { Write-NativeLog -Message "  $pod" -LogPath $logPath }
        Write-NativeLog -Message "New $($service.Name) pod(s) and image(s):" -LogPath $logPath
        foreach ($pod in $newPods) { Write-NativeLog -Message "  $pod" -LogPath $logPath }
    }
    foreach ($service in $services) {
        Write-NativeLog -Message "> kubectl rollout history deployment/$($service.Name) -n $namespace" -LogPath $logPath
        $history = Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', $namespace, 'rollout', 'history', "deployment/$($service.Name)") -FailureMessage "Showing $($service.Name) rollout history failed." -LogPath $logPath -CaptureOutput -SuppressOutput
        foreach ($line in $history.Output) {
            if (-not [string]::IsNullOrWhiteSpace($line)) { Write-NativeLog -Message $line.TrimEnd() -LogPath $logPath }
        }
    }
    Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', $namespace, 'get', 'pods', '-o', 'wide') -FailureMessage 'Listing pods after the rolling update failed.' -LogPath $logPath | Out-Null
}
catch {
    $rolloutError = $_
    Write-NativeLog -Message "Rolling update failed: $($rolloutError.Exception.Message)" -LogPath $logPath
    foreach ($service in $services) {
        $podResult = Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', $namespace, 'get', 'pods', '-l', "app=$($service.Name)", '-o', 'jsonpath={.items[*].metadata.name}') -FailureMessage "Unable to find $($service.Name) pods for diagnostics." -LogPath $logPath -CaptureOutput -AllowFailure
        $podNames = (($podResult.Output -join '') -split '\s+') | Where-Object { -not [string]::IsNullOrWhiteSpace($_) }
        foreach ($podName in $podNames) {
            Write-NativeLog -Message "> kubectl describe pod $podName -n $namespace" -LogPath $logPath
            Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', $namespace, 'describe', 'pod', $podName) -FailureMessage "Describing pod $podName failed." -LogPath $logPath -AllowFailure | Out-Null
        }
    }
    foreach ($deployment in $changedDeployments) {
        Write-NativeLog -Message "> kubectl rollout undo deployment/$deployment -n $namespace" -LogPath $logPath
        $undoResult = Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', $namespace, 'rollout', 'undo', "deployment/$deployment") -FailureMessage "Rolling back $deployment failed." -LogPath $logPath -AllowFailure
        if ($undoResult.ExitCode -eq 0) {
            Invoke-NativeCommand -FilePath 'kubectl' -ArgumentList @('-n', $namespace, 'rollout', 'status', "deployment/$deployment", '--timeout=120s') -FailureMessage "Waiting for $deployment rollback failed." -LogPath $logPath -AllowFailure | Out-Null
        }
    }
    throw $rolloutError
}
