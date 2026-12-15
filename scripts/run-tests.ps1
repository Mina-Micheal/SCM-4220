$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$tempRoot = Join-Path ([System.IO.Path]::GetTempPath()) ("SCM-4220-tests-" + [guid]::NewGuid().ToString('N'))
$resultsPath = Join-Path $repoRoot 'docs\test-results.txt'
. (Join-Path $PSScriptRoot 'NativeCommand.ps1')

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
	$utf8 = [System.Text.UTF8Encoding]::new($false)
	[System.IO.File]::WriteAllText($resultsPath, "SCM-4220 container test run: $(Get-Date -Format o)`r`nDocker image: mcr.microsoft.com/dotnet/sdk:10.0`r`n", $utf8)

	$dockerArguments = @('run', '--rm', '--mount', "type=bind,source=$tempRoot,target=/workspace", '-w', '/workspace', 'mcr.microsoft.com/dotnet/sdk:10.0', 'dotnet', 'test', 'SCM-4220.sln', '--logger', 'console;verbosity=normal')
	$dockerResult = Invoke-NativeCommand -FilePath 'docker' -ArgumentList $dockerArguments -FailureMessage 'Container test run failed.' -LogPath $resultsPath -CaptureOutput -AllowFailure
	$dockerExitCode = $dockerResult.ExitCode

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
