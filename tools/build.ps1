<#
.SYNOPSIS
	Compiles Camera2 against one or more Beat Saber versions, using the references from tools/setup-refs.ps1.
.EXAMPLE
	pwsh tools/build.ps1
	pwsh tools/build.ps1 -GameVersion 1.46.0,1.47.0
#>
param(
	[string[]]$GameVersion = @('1.47.0'),
	[string]$Configuration = 'Release',
	# Where the refs\<version> folders live. Useful for git worktrees, which do not contain refs\
	[string]$RefsRoot = $(if($env:CAM2_REFS) { $env:CAM2_REFS } else { Join-Path (Split-Path $PSScriptRoot -Parent) 'refs' })
)

$ErrorActionPreference = 'Stop'
$project = Join-Path (Split-Path $PSScriptRoot -Parent) 'Camera2.csproj'

# Only for this process. The revocation mode still verifies package signatures, but does not wait for
# online certificate revocation servers, which made restores hang for minutes on the dev laptop.
$env:NUGET_CERT_REVOCATION_MODE = 'offline'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
$env:DOTNET_NOLOGO = '1'
$env:MSBUILDDISABLENODEREUSE = '1'

$results = $GameVersion | ForEach-Object -ThrottleLimit 3 -Parallel {
	$version = $_
	if(!(Test-Path (Join-Path $using:RefsRoot "$version\.complete"))) {
		return [pscustomobject]@{ Version = $version; Ok = $false; Output = "No references, run: tools/setup-refs.ps1 -GameVersion $version" }
	}

	$output = & dotnet build $using:project -m:1 -nologo -v:minimal -c $using:Configuration `
		-p:Platform=x64 "-p:RefsVersion=$version" "-p:RefsRoot=$($using:RefsRoot)" -p:DisableCopyToPlugins=True 2>&1
	[pscustomobject]@{ Version = $version; Ok = $LASTEXITCODE -eq 0; Output = ($output | Out-String) }
}

foreach($result in $results | Sort-Object Version) {
	Write-Host "=== $($result.Version): $(if($result.Ok) { 'OK' } else { 'FAILED' })"
	$result.Output -split "`r?`n" | Where-Object { $_ -match 'error|warning|->|No references' } |
		ForEach-Object { $_ -replace ' \[[^\]]*csproj[^\]]*\]$', '' } | Sort-Object -Unique | ForEach-Object { Write-Host "  $_" }
}

if($results.Ok -contains $false) { exit 1 }
