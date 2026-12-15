function Convert-NativeOutputText([object]$Entry) {
	if ($Entry -is [System.Management.Automation.ErrorRecord]) {
		if ($null -ne $Entry.Exception -and -not [string]::IsNullOrWhiteSpace($Entry.Exception.Message)) {
			return $Entry.Exception.Message
		}
		return ''
	}
	if ($Entry -is [System.Exception] -and -not [string]::IsNullOrWhiteSpace($Entry.Message)) {
		return $Entry.Message
	}
	return [string]$Entry
}

function Write-NativeLog {
	param(
		[Parameter(Mandatory = $true)][string]$Message,
		[Parameter(Mandatory = $true)][string]$LogPath
	)

	Write-Host $Message
	[System.IO.File]::AppendAllText($LogPath, $Message + [Environment]::NewLine, [System.Text.Encoding]::UTF8)
}

function Invoke-NativeCommand {
	[CmdletBinding()]
	param(
		[Parameter(Mandatory = $true)]
		[string]$FilePath,

		[string[]]$ArgumentList = @(),

		[Parameter(Mandatory = $true)]
		[string]$FailureMessage,

		[string]$LogPath,

		[switch]$CaptureOutput,

		[switch]$SuppressOutput,

		[switch]$AllowFailure,

		[AllowNull()]
		[object[]]$InputObject
	)

	$previousErrorActionPreference = $ErrorActionPreference
	$hasInput = $PSBoundParameters.ContainsKey('InputObject')
	$output = @()
	$exitCode = -1

	try {
		$ErrorActionPreference = 'Continue'
		if ($CaptureOutput) {
			if ($hasInput) {
				$output = @($InputObject | & $FilePath @ArgumentList 2>&1)
			}
			else {
				$output = @(& $FilePath @ArgumentList 2>&1)
			}
			$exitCode = $LASTEXITCODE

			foreach ($entry in $output) {
				if ($SuppressOutput -and $entry -isnot [System.Management.Automation.ErrorRecord]) { continue }
				$line = Convert-NativeOutputText $entry
				if ([string]::IsNullOrWhiteSpace($line)) { continue }
				if (-not [string]::IsNullOrWhiteSpace($LogPath)) {
					Write-NativeLog -Message $line -LogPath $LogPath
				}
				else {
					Write-Host $line
				}
			}
		}
		else {
			if ($hasInput) {
				$InputObject | & $FilePath @ArgumentList 2>&1 | ForEach-Object {
					$line = Convert-NativeOutputText $_
					if ([string]::IsNullOrWhiteSpace($line)) { return }
					if (-not [string]::IsNullOrWhiteSpace($LogPath)) {
						Write-NativeLog -Message $line -LogPath $LogPath
					}
					else {
						Write-Host $line
					}
				}
			}
			else {
				& $FilePath @ArgumentList 2>&1 | ForEach-Object {
					$line = Convert-NativeOutputText $_
					if ([string]::IsNullOrWhiteSpace($line)) { return }
					if (-not [string]::IsNullOrWhiteSpace($LogPath)) {
						Write-NativeLog -Message $line -LogPath $LogPath
					}
					else {
						Write-Host $line
					}
				}
			}
			$exitCode = $LASTEXITCODE
		}
	}
	finally {
		$ErrorActionPreference = $previousErrorActionPreference
	}

	$result = [pscustomobject]@{
		ExitCode = $exitCode
		Output = @($output | ForEach-Object { Convert-NativeOutputText $_ })
	}

	if ($exitCode -ne 0 -and -not $AllowFailure) {
		throw "$FailureMessage Native command '$FilePath' exited with code $exitCode."
	}

	return $result
}
