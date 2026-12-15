$ErrorActionPreference = 'Stop'

$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..')).Path
$evidencePath = Join-Path $repoRoot 'docs\demo-evidence.txt'
$script:DemoLines = [System.Collections.Generic.List[string]]::new()
$script:Failure = $null
$script:WsProcess = $null
$script:WsStdout = $null
$script:WsStderr = $null
$script:WsLinesSeen = 0
$script:ServiceBStopped = $false
Add-Type -AssemblyName System.Net.Http
Add-Type -AssemblyName System.Xml.Linq
$script:HttpClient = [System.Net.Http.HttpClient]::new()
$script:HttpClient.Timeout = [TimeSpan]::FromSeconds(15)
. (Join-Path $PSScriptRoot 'NativeCommand.ps1')
$script:ApiBaseUrl = 'http://localhost:18080'
$script:SoapUrl = "$($script:ApiBaseUrl)/soap/enrolments.svc"
$script:DemoTeam = "demo-$([guid]::NewGuid().ToString('N'))"

function Write-DemoLine([string]$Text = '') {
	$script:DemoLines.Add($Text)
}

function Write-Section([string]$Title) {
	Write-DemoLine ''
	Write-DemoLine ('=' * 76)
	Write-DemoLine $Title
	Write-DemoLine ('=' * 76)
}

function Assert-Status($Response, [int]$Expected, [string]$Label) {
	Write-DemoLine "$Label -> HTTP $($Response.StatusCode)"
	if (-not [string]::IsNullOrWhiteSpace($Response.Body)) {
		Write-DemoLine $Response.Body
	}
	if ($Response.StatusCode -ne $Expected) {
		throw "$Label returned HTTP $($Response.StatusCode); expected HTTP $Expected."
	}
}

function Invoke-ApiRequest([string]$Method, [string]$Path, [string]$Token, $Body = $null) {
	$request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::new($Method), "$($script:ApiBaseUrl)$Path")
	if (-not [string]::IsNullOrWhiteSpace($Token)) {
		$request.Headers.Authorization = [System.Net.Http.Headers.AuthenticationHeaderValue]::new('Bearer', $Token)
	}
	if ($null -ne $Body) {
		$json = ConvertTo-Json -InputObject $Body -Compress
		$request.Content = [System.Net.Http.StringContent]::new($json, [System.Text.Encoding]::UTF8, 'application/json')
	}

	try {
		$response = $script:HttpClient.SendAsync($request).GetAwaiter().GetResult()
		$content = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
		return [pscustomobject]@{
			StatusCode = [int]$response.StatusCode
			Body = $content
		}
	}
	finally {
		$request.Dispose()
	}
}

function Invoke-SoapRequest([string]$XmlPath, [string]$Label) {
	$xml = [System.IO.File]::ReadAllText($XmlPath)
	$request = [System.Net.Http.HttpRequestMessage]::new([System.Net.Http.HttpMethod]::Post, $script:SoapUrl)
	$request.Content = [System.Net.Http.StringContent]::new($xml, [System.Text.Encoding]::UTF8, 'text/xml')
	[void]$request.Headers.TryAddWithoutValidation('SOAPAction', 'http://scm4220.training/soap/IEnrolmentSoap/GetAvailability')
	try {
		$response = $script:HttpClient.SendAsync($request).GetAwaiter().GetResult()
		$content = $response.Content.ReadAsStringAsync().GetAwaiter().GetResult()
		Write-DemoLine "$Label -> HTTP $([int]$response.StatusCode)"
		Write-DemoLine $content
		return [pscustomobject]@{
			StatusCode = [int]$response.StatusCode
			Body = $content
		}
	}
	finally {
		$request.Dispose()
	}
}

function Get-SoapElementValue([string]$Xml, [string]$ElementName) {
	$document = [System.Xml.Linq.XDocument]::Parse($Xml)
	$element = $document.Descendants() | Where-Object { $_.Name.LocalName -eq $ElementName } | Select-Object -First 1
	if ($null -eq $element) { return $null }
	return $element.Value
}

function Invoke-Compose([string[]]$Arguments) {
	Write-DemoLine ('> docker compose ' + ($Arguments -join ' '))
	$result = Invoke-NativeCommand -FilePath 'docker' -ArgumentList (@('compose') + $Arguments) -FailureMessage "docker compose $($Arguments -join ' ') failed." -CaptureOutput -AllowFailure
	foreach ($line in $result.Output) { Write-DemoLine $line }
	Write-DemoLine "docker compose exit code: $($result.ExitCode)"
	if ($result.ExitCode -ne 0) { throw "docker compose $($Arguments -join ' ') failed with exit code $($result.ExitCode)." }
}

function Read-WebSocketOutput {
	if (-not (Test-Path -LiteralPath $script:WsStdout)) { return @() }
	try {
		return @(Get-Content -LiteralPath $script:WsStdout -ErrorAction Stop)
	}
	catch {
		return @()
	}
}

function Write-NewWebSocketOutput {
	$lines = Read-WebSocketOutput
	while ($script:WsLinesSeen -lt $lines.Count) {
		Write-DemoLine "WsClient> $($lines[$script:WsLinesSeen])"
		$script:WsLinesSeen++
	}
	return ($lines -join "`n")
}

function Wait-WebSocketText([string]$ExpectedText, [string]$Label, [int]$TimeoutSeconds = 25) {
	$deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
	do {
		$text = Write-NewWebSocketOutput
		if ($text.Contains($ExpectedText)) {
			Write-DemoLine "$Label observed on the WebSocket client."
			return
		}
		if ($script:WsProcess.HasExited) {
			$stderr = if (Test-Path -LiteralPath $script:WsStderr) { Get-Content -LiteralPath $script:WsStderr -Raw } else { '' }
			throw "WsClient exited before '$ExpectedText' arrived. $stderr"
		}
		Start-Sleep -Milliseconds 200
	} while ([DateTime]::UtcNow -lt $deadline)

	[void](Write-NewWebSocketOutput)
	throw "Timed out waiting for '$ExpectedText' on the WebSocket connection."
}

function Wait-WebSocketEvent([string]$EventType, [string]$TransactionId, [int]$RemainingCapacity, [int]$TimeoutSeconds = 25) {
	$deadline = [DateTime]::UtcNow.AddSeconds($TimeoutSeconds)
	do {
		[void](Write-NewWebSocketOutput)
		foreach ($line in (Read-WebSocketOutput)) {
			if (-not $line.Contains('"eventType":"' + $EventType + '"')) { continue }
			$event = $line | ConvertFrom-Json
			if ($event.transactionId -ne $TransactionId -or $event.resourceId -ne '4220-R1' -or [int]$event.remainingCapacity -ne $RemainingCapacity) {
				throw "WebSocket $EventType event had unexpected transactionId, resourceId, or remainingCapacity: $line"
			}
			Write-DemoLine "Validated WebSocket event ${EventType}: $line"
			return
		}
		if ($script:WsProcess.HasExited) { throw "WsClient exited before the $EventType event arrived." }
		Start-Sleep -Milliseconds 200
	} while ([DateTime]::UtcNow -lt $deadline)

	[void](Write-NewWebSocketOutput)
	throw "Timed out waiting for the WebSocket $EventType event."
}

function Start-WebSocketClient([string]$Token) {
	$buildResult = Invoke-NativeCommand -FilePath 'dotnet' -ArgumentList @('build', (Join-Path $repoRoot 'src\WsClient\WsClient.csproj')) -FailureMessage 'Building WsClient failed.' -CaptureOutput -AllowFailure
	foreach ($line in $buildResult.Output) { Write-DemoLine $line }
	if ($buildResult.ExitCode -ne 0) { throw "Building WsClient failed with exit code $($buildResult.ExitCode)." }

	$tempBase = Join-Path ([System.IO.Path]::GetTempPath()) ("scm-4220-ws-" + [guid]::NewGuid().ToString('N'))
	$script:WsStdout = "$tempBase.out.txt"
	$script:WsStderr = "$tempBase.err.txt"
	$oldToken = $env:WS_ACCESS_TOKEN
	try {
		$env:WS_ACCESS_TOKEN = $Token
		$script:WsProcess = Start-Process -FilePath 'dotnet' `
			-ArgumentList '"src\WsClient\bin\Debug\net10.0\WsClient.dll" ws://localhost:18080/ws 4220-R1' `
			-WorkingDirectory $repoRoot `
			-RedirectStandardOutput $script:WsStdout `
			-RedirectStandardError $script:WsStderr `
			-PassThru
	}
	finally {
		$env:WS_ACCESS_TOKEN = $oldToken
	}

	Wait-WebSocketText '"ack":true' 'Subscription acknowledgement'
}

function Stop-WebSocketClient {
	if ($null -ne $script:WsProcess -and -not $script:WsProcess.HasExited) {
		Stop-Process -Id $script:WsProcess.Id -Force
		try { $script:WsProcess.WaitForExit() } catch { }
	}
	[void](Write-NewWebSocketOutput)
	if (Test-Path -LiteralPath $script:WsStderr) {
		$stderr = Get-Content -LiteralPath $script:WsStderr -Raw
		if (-not [string]::IsNullOrWhiteSpace($stderr)) {
			Write-DemoLine 'WsClient stderr:'
			Write-DemoLine $stderr.TrimEnd()
		}
	}
}

try {
	Push-Location $repoRoot
	Write-DemoLine "SCM-4220 live Compose demo: $(Get-Date -Format o)"
	Write-DemoLine "Service A: $script:ApiBaseUrl | Service B: internal gRPC via Compose"
	Write-DemoLine "Demo team: $script:DemoTeam"
	Write-DemoLine 'Tokens and signing key are intentionally omitted from this evidence transcript.'

	Write-Section 'STEP 1 - Generate admin and user tokens from JWT_SIGNING_KEY'
	if ([string]::IsNullOrWhiteSpace($env:JWT_SIGNING_KEY) -or $env:JWT_SIGNING_KEY.Length -lt 32) {
		throw 'Set JWT_SIGNING_KEY to a value of at least 32 characters before running this demo.'
	}
	$tokenScript = Join-Path $PSScriptRoot 'generate-tokens.ps1'
	$tokenOutput = @(& $tokenScript -SigningKey $env:JWT_SIGNING_KEY -Issuer 'scm-4220-local' -Audience 'scm-4220-api')
	$adminTokenLine = $tokenOutput | Where-Object { $_ -like 'ADMIN_TOKEN=*' } | Select-Object -First 1
	$userTokenLine = $tokenOutput | Where-Object { $_ -like 'USER_TOKEN=*' } | Select-Object -First 1
	if (-not $adminTokenLine -or -not $userTokenLine) { throw 'Token script did not return both expected token values.' }
	$adminToken = $adminTokenLine.Substring('ADMIN_TOKEN='.Length)
	$userToken = $userTokenLine.Substring('USER_TOKEN='.Length)
	Write-DemoLine 'Generated both role tokens successfully using the existing script. Token values withheld.'

	Write-Section 'STEP 2 - REST CRUD, validation, duplicate rule, and JWT authorization'
	$adminHeadersToken = $adminToken
	$userHeadersToken = $userToken
	$healthResponse = $script:HttpClient.GetAsync("$script:ApiBaseUrl/swagger/v1/swagger.json").GetAwaiter().GetResult()
	Write-DemoLine "Service A Swagger preflight -> HTTP $([int]$healthResponse.StatusCode)"
	if (-not $healthResponse.IsSuccessStatusCode) { throw 'Service A is not responding at http://localhost:18080.' }

	$createBody = @{ teamId = $script:DemoTeam; courseId = '4220-R1'; seats = 5 }
	$created = Invoke-ApiRequest 'POST' '/api/enrolments' $userHeadersToken $createBody
	Assert-Status $created 201 'Create enrolment with 5 seats (user)'
	$createdJson = $created.Body | ConvertFrom-Json
	$enrolmentId = [string]$createdJson.id
	if ([string]::IsNullOrWhiteSpace($enrolmentId)) { throw 'Create response did not contain an enrolment ID.' }

	$invalidCreate = Invoke-ApiRequest 'POST' '/api/enrolments' $userHeadersToken @{ teamId = "$($script:DemoTeam)-six"; courseId = '4220-R1'; seats = 6 }
	Assert-Status $invalidCreate 400 'Create enrolment with 6 seats'

	$duplicate = Invoke-ApiRequest 'POST' '/api/enrolments' $userHeadersToken @{ teamId = $script:DemoTeam; courseId = '4220-R1'; seats = 1 }
	Assert-Status $duplicate 409 'Create duplicate active team/course enrolment'

	$get = Invoke-ApiRequest 'GET' "/api/enrolments/$enrolmentId" $userHeadersToken
	Assert-Status $get 200 'GET enrolment by ID'

	$updateBody = @{ teamId = $script:DemoTeam; courseId = '4220-R1'; seats = 4 }
	$updated = Invoke-ApiRequest 'PUT' "/api/enrolments/$enrolmentId" $adminHeadersToken $updateBody
	Assert-Status $updated 200 'PUT enrolment as admin'

	$forbiddenUpdate = Invoke-ApiRequest 'PUT' "/api/enrolments/$enrolmentId" $userHeadersToken @{ teamId = $script:DemoTeam; courseId = '4220-R1'; seats = 3 }
	Assert-Status $forbiddenUpdate 403 'PUT enrolment as user'
	$afterForbidden = Invoke-ApiRequest 'GET' "/api/enrolments/$enrolmentId" $adminHeadersToken
	Assert-Status $afterForbidden 200 'Verify forbidden user PUT left enrolment unchanged'
	$afterForbiddenJson = $afterForbidden.Body | ConvertFrom-Json
	if ([int]$afterForbiddenJson.seats -ne 4) { throw 'The rejected user PUT changed the enrolment.' }

	Write-Section 'STEP 3 - SOAP GetAvailability and SOAP 1.1 Fault'
	$soapValidPath = Join-Path $PSScriptRoot 'soap-valid-request.xml'
	$soapInvalidPath = Join-Path $PSScriptRoot 'soap-invalid-request.xml'
	$soapValid = Invoke-SoapRequest $soapValidPath 'SOAP GetAvailability after REST create/update'
	$soapRemaining = Get-SoapElementValue $soapValid.Body 'RemainingCapacity'
	if ($soapValid.StatusCode -ne 200 -or $soapRemaining -ne '4236') {
		throw "SOAP availability did not reflect the four-seat REST enrolment (expected 4236 remaining; got '$soapRemaining')."
	}
	$soapInvalid = Invoke-SoapRequest $soapInvalidPath 'SOAP GetAvailability with invalid resource ID'
	$soapFault = Get-SoapElementValue $soapInvalid.Body 'Fault'
	if ($soapInvalid.StatusCode -lt 400 -or $null -eq $soapFault) {
		throw 'Invalid SOAP resource did not return a SOAP Fault.'
	}
	$mainDelete = Invoke-ApiRequest 'DELETE' "/api/enrolments/$enrolmentId" $adminHeadersToken
	Assert-Status $mainDelete 200 'DELETE enrolment as admin'

	Write-Section 'STEP 4 - WebSocket subscription and create/update/cancel events on one connection'
	Start-WebSocketClient $userToken
	Write-DemoLine 'WsClient is connected and subscribed to 4220-R1; performing REST mutations now.'

	$eventCreate = Invoke-ApiRequest 'POST' '/api/enrolments' $userHeadersToken @{ teamId = "$($script:DemoTeam)-websocket"; courseId = '4220-R1'; seats = 2 }
	Assert-Status $eventCreate 201 'REST create for WebSocket Created event'
	$eventCreateJson = $eventCreate.Body | ConvertFrom-Json
	Wait-WebSocketEvent 'Created' ([string]$eventCreateJson.id) 4238

	$eventUpdate = Invoke-ApiRequest 'PUT' "/api/enrolments/$($eventCreateJson.id)" $adminHeadersToken @{ teamId = "$($script:DemoTeam)-websocket"; courseId = '4220-R1'; seats = 3 }
	Assert-Status $eventUpdate 200 'REST update for WebSocket Updated event'
	Wait-WebSocketEvent 'Updated' ([string]$eventCreateJson.id) 4237

	$eventCancel = Invoke-ApiRequest 'DELETE' "/api/enrolments/$($eventCreateJson.id)" $adminHeadersToken
	Assert-Status $eventCancel 200 'REST cancel for WebSocket Cancelled event'
	Wait-WebSocketEvent 'Cancelled' ([string]$eventCreateJson.id) 4240
	Stop-WebSocketClient

	Write-Section 'STEP 5 - Stop Service B, show failed POST and verify no partial enrolment/capacity state'
	$beforeOutage = Invoke-SoapRequest $soapValidPath 'SOAP availability before stopping Service B'
	$beforeOutageCapacity = Get-SoapElementValue $beforeOutage.Body 'RemainingCapacity'
	if ($beforeOutage.StatusCode -ne 200 -or $beforeOutageCapacity -ne '4240') {
		throw "Unexpected R1 baseline capacity before the gRPC outage: '$beforeOutageCapacity'."
	}

	Invoke-Compose @('stop', 'service-b')
	$script:ServiceBStopped = $true
	$failedCreate = Invoke-ApiRequest 'POST' '/api/enrolments' $userHeadersToken @{ teamId = "$($script:DemoTeam)-grpc-down"; courseId = '4220-R1'; seats = 1 }
	Assert-Status $failedCreate 503 'POST while Service B is stopped'

	Invoke-Compose @('start', 'service-b')
	$script:ServiceBStopped = $false

	$afterOutage = $null
	$readyDeadline = [DateTime]::UtcNow.AddSeconds(45)
	do {
		try {
			$afterOutage = Invoke-SoapRequest $soapValidPath 'SOAP availability after Service B restart'
			if ($afterOutage.StatusCode -eq 200) { break }
		}
		catch { }
		Start-Sleep -Seconds 1
	} while ([DateTime]::UtcNow -lt $readyDeadline)
	if ($null -eq $afterOutage -or $afterOutage.StatusCode -ne 200) {
		throw 'Service B did not become available again within 45 seconds.'
	}
	$afterOutageCapacity = Get-SoapElementValue $afterOutage.Body 'RemainingCapacity'
	if ($afterOutageCapacity -ne '4240') {
		throw "Capacity changed during the rejected POST while Service B was unavailable: '$afterOutageCapacity'."
	}

	$retryCreate = Invoke-ApiRequest 'POST' '/api/enrolments' $userHeadersToken @{ teamId = "$($script:DemoTeam)-grpc-down"; courseId = '4220-R1'; seats = 1 }
	Assert-Status $retryCreate 201 'Retry the same POST after Service B restarts (proves no enrolment was persisted)'
	$retryJson = $retryCreate.Body | ConvertFrom-Json
	$retryDelete = Invoke-ApiRequest 'DELETE' "/api/enrolments/$($retryJson.id)" $adminHeadersToken
	Assert-Status $retryDelete 200 'Cleanup retry enrolment'

	Write-Section 'STEP 6 - Missing and invalid bearer tokens'
	$missingToken = Invoke-ApiRequest 'GET' "/api/enrolments/$enrolmentId" $null
	Assert-Status $missingToken 401 'GET without a token'
	$invalidToken = Invoke-ApiRequest 'GET' "/api/enrolments/$enrolmentId" 'not-a-valid-jwt'
	Assert-Status $invalidToken 401 'GET with an invalid token'

	Write-Section 'DEMO COMPLETE'
	Write-DemoLine 'All requested live-stack checks completed successfully.'
}
catch {
	$script:Failure = $_
	Write-DemoLine "DEMO FAILED: $($_.Exception.Message)"
}
finally {
	if ($script:ServiceBStopped) {
		try {
			Write-DemoLine 'Ensuring Service B is started during cleanup.'
			Invoke-Compose @('start', 'service-b')
		}
		catch { Write-DemoLine "Cleanup error restarting Service B: $($_.Exception.Message)" }
	}
	try { Stop-WebSocketClient } catch { Write-DemoLine "WebSocket cleanup error: $($_.Exception.Message)" }
	if ($null -ne $script:HttpClient) { $script:HttpClient.Dispose() }
	Pop-Location -ErrorAction SilentlyContinue

	Write-DemoLine "Evidence generated: $evidencePath"
	$script:DemoLines | Tee-Object -FilePath $evidencePath

	foreach ($tempFile in @($script:WsStdout, $script:WsStderr)) {
		if ($tempFile -and (Test-Path -LiteralPath $tempFile)) {
			Remove-Item -LiteralPath $tempFile -Force
		}
	}
}

if ($null -ne $script:Failure) {
	throw $script:Failure
}
