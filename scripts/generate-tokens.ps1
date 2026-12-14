param(
	[string]$SigningKey = $env:JWT_SIGNING_KEY,
	[string]$Issuer = $(if ($env:JWT_ISSUER) { $env:JWT_ISSUER } else { 'scm-4220-local' }),
	[string]$Audience = $(if ($env:JWT_AUDIENCE) { $env:JWT_AUDIENCE } else { 'scm-4220-api' }),
	[int]$LifetimeMinutes = 60
)

if ([string]::IsNullOrWhiteSpace($SigningKey) -or $SigningKey.Length -lt 32) {
	throw 'Set JWT_SIGNING_KEY to at least 32 characters.'
}

function ConvertTo-Base64Url([byte[]]$Bytes) {
	[Convert]::ToBase64String($Bytes).TrimEnd('=').Replace('+','-').Replace('/','_')
}
function ConvertFrom-ObjectToBase64Url($Object) {
	ConvertTo-Base64Url ([Text.Encoding]::UTF8.GetBytes(($Object | ConvertTo-Json -Compress)))
}
function New-Jwt([string]$Role) {
	$now = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
	$header = ConvertFrom-ObjectToBase64Url @{ alg='HS256'; typ='JWT' }
	$payload = ConvertFrom-ObjectToBase64Url @{ sub='assignment-4220'; role=$Role; 'http://schemas.microsoft.com/ws/2008/06/identity/claims/role'= $Role; iss=$Issuer; aud=$Audience; exp=$now + ($LifetimeMinutes * 60); iat=$now }
	$unsigned = "$header.$payload"
	$hmac = [Security.Cryptography.HMACSHA256]::new([Text.Encoding]::UTF8.GetBytes($SigningKey))
	$signature = ConvertTo-Base64Url ($hmac.ComputeHash([Text.Encoding]::UTF8.GetBytes($unsigned)))
	"$unsigned.$signature"
}

$env:JWT_ISSUER = $Issuer
$env:JWT_AUDIENCE = $Audience
Write-Output "USER_TOKEN=$(New-Jwt 'user')"
Write-Output "ADMIN_TOKEN=$(New-Jwt 'admin')"
