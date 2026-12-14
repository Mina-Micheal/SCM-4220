$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("SCM-4220-tests-" + [guid]::NewGuid().ToString('N'))
$resultsPath = Join-Path $repoRoot 'docs\test-results.txt'

New-Item -ItemType Directory -Path $tempRoot -Force | Out-Null

function Copy-RepositoryFiles([string]$Source, [string]$Destination) {
	foreach ($entry in Get-ChildItem -LiteralPath $Source -Force) {
		if ($entry.PSIsContainer -and $entry.Name -in @('.git', '.vs', 'bin', 'obj')) {
			continue
		}

		$target = Join-Path $Destination $entry.Name
		if ($entry.PSIsContainer) {
			New-Item -ItemType Directory -Path $target -Force | Out-Null
			Copy-RepositoryFiles -Source $entry.FullName -Destination $target
		}
		else {
			Copy-Item -LiteralPath $entry.FullName -Destination $target -Force
		}
	}
}

try {
	Copy-RepositoryFiles -Source $repoRoot -Destination $tempRoot
	$dockerOutputPath = Join-Path $tempRoot 'docker-test-output.txt'
	$utf8 = [System.Text.UTF8Encoding]::new($false)
	[System.IO.File]::WriteAllText($resultsPath, "SCM-4220 container test run: $(Get-Date -Format o)`r`nDocker image: mcr.microsoft.com/dotnet/sdk:10.0`r`n", $utf8)

	$dockerCommand = "docker run --rm --mount `"type=bind,source=$tempRoot,target=/workspace`" -w /workspace mcr.microsoft.com/dotnet/sdk:10.0 dotnet test SCM-4220.sln --logger `"console;verbosity=normal`" > `"$dockerOutputPath`" 2>&1"
	& $env:ComSpec /d /s /c $dockerCommand
	$dockerExitCode = $LASTEXITCODE

	if (Test-Path -LiteralPath $dockerOutputPath) {
		$dockerOutput = [System.IO.File]::ReadAllText($dockerOutputPath, [System.Text.Encoding]::UTF8)
		[System.IO.File]::AppendAllText($resultsPath, $dockerOutput, $utf8)
		Write-Output $dockerOutput
	}
	[System.IO.File]::AppendAllText($resultsPath, "`r`nDocker exit code: $dockerExitCode`r`n", $utf8)
	Write-Output "Docker exit code: $dockerExitCode"
	if ($dockerExitCode -ne 0) {
		throw "Container test run failed with exit code $dockerExitCode. See docs/test-results.txt."
	}
}
finally {
	if (Test-Path -LiteralPath $tempRoot) {
		Remove-Item -LiteralPath $tempRoot -Recurse -Force
	}
}
