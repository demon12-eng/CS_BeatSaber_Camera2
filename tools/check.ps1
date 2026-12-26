<#
.SYNOPSIS
	Answers "does the mod still work on this Beat Saber version, and if not, what broke?" without the game.
.DESCRIPTION
	Gets the references if needed, builds the mod for each version and runs tools/CompatCheck on it. That also finds
	what compiling does not: Harmony targets, injected parameters and everything else that is looked up by name.

	If it does not compile for a version, the build for the baseline version is checked against it instead,
	as that tells exactly what is missing.

	Exit code: 0 fine, 1 something does not compile or is broken, 2 could not check
.EXAMPLE
	tools/check.ps1 -GameVersion 1.48.0 -Baseline 1.47.0
	What broke in 1.48.0, and how the things we use changed since 1.47.0
.EXAMPLE
	tools/check.ps1 -GameVersion 1.46.0,1.47.0
.EXAMPLE
	tools/check.ps1 -GameVersion 1.48.0 -Refresh
	Downloads the references again, for example because a mod like BSML got released for that version since
#>
param(
	[string[]]$GameVersion = @('1.47.0'),
	# A version that is known to work
	[string]$Baseline = '',
	[string]$Configuration = 'Release',
	[string]$RefsRoot = $(if($env:CAM2_REFS) { $env:CAM2_REFS } else { Join-Path (Split-Path $PSScriptRoot -Parent) 'refs' }),
	# Downloads the references of the checked versions again
	[switch]$Refresh,
	# Also lists every hook and parameter that was checked, and all changes to the types the mod uses
	[switch]$Detailed,
	# Also proves that the checker would notice if any of the things the mod uses changed
	[switch]$SelfTest
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$localRefs = Join-Path $root 'refs'
$checker = Join-Path $PSScriptRoot 'CompatCheck\bin\Release\net9.0\CompatCheck.dll'

# See build.ps1
$env:NUGET_CERT_REVOCATION_MODE = 'offline'
$env:DOTNET_CLI_WORKLOAD_UPDATE_NOTIFY_DISABLE = '1'
$env:DOTNET_NOLOGO = '1'
$env:MSBUILDDISABLENODEREUSE = '1'

# Returns the folder that holds refs\<version>. setup-refs.ps1 always writes to the refs of this checkout
function Get-RefsRoot([string]$version, [bool]$download = $false) {
	if(!$download) {
		foreach($folder in $RefsRoot, $localRefs) {
			if(Test-Path (Join-Path $folder "$version\.complete")) { return $folder }
		}
	}

	try {
		& (Join-Path $PSScriptRoot 'setup-refs.ps1') -GameVersion $version -Force:$download *>&1 | Out-Host
	} catch {
		Write-Host "Could not get the references for ${version}: $_"
		Write-Host 'They are made by the community and can take a while after a game update. Until then CompatCheck can'
		Write-Host 'check a real game folder, run it without arguments to see how'
		exit 2
	}
	return $localRefs
}

# Returns if it compiled
function Build-Mod([string]$version, [string]$refsRoot) {
	$global:LASTEXITCODE = 0
	& (Join-Path $PSScriptRoot 'build.ps1') -GameVersion $version -Configuration $Configuration -RefsRoot $refsRoot *>&1 | Out-Host
	return $LASTEXITCODE -eq 0
}

function Get-Mod([string]$version) { Join-Path $root "bin\$version\$Configuration\Camera2.dll" }

$output = & dotnet build (Join-Path $PSScriptRoot 'CompatCheck\CompatCheck.csproj') -m:1 -nologo -v:quiet -c Release 2>&1
if($LASTEXITCODE -ne 0) {
	$output | Out-Host
	exit 2
}

if($Baseline) {
	$baselineRoot = Get-RefsRoot $Baseline
	$baselineRefs = Join-Path $baselineRoot $Baseline
	if(!(Build-Mod $Baseline $baselineRoot)) {
		Write-Host "The mod has to compile for the baseline version $Baseline"
		exit 2
	}
}

$failed = $false
foreach($version in $GameVersion) {
	$versionRoot = Get-RefsRoot $version $Refresh
	$refs = Join-Path $versionRoot $version
	$mod = Get-Mod $version

	if(!(Build-Mod $version $versionRoot)) {
		$failed = $true
		if(!$Baseline) {
			Write-Host "It does not compile for $version. Add -Baseline <version that works> to see what is missing"
			continue
		}
		Write-Host "It does not compile for $version, checking the build for $Baseline instead"
		$mod = Get-Mod $Baseline
	}
	Write-Host ''

	$arguments = @('check', $mod, $refs)
	if($Baseline) { $arguments += '--baseline', $baselineRefs }
	if($Detailed) { $arguments += '--verbose' }
	& dotnet $checker @arguments | Out-Host
	if($LASTEXITCODE -gt 1) { exit 2 }
	if($LASTEXITCODE -ne 0) { $failed = $true }

	if($Baseline -and $Baseline -ne $version) {
		$arguments = @('diff', (Get-Mod $Baseline), $baselineRefs, $refs)
		if($Detailed) { $arguments += '--full' }
		# Changes alone are no failure. If they matter the check above fails
		& dotnet $checker @arguments | Out-Host
		if($LASTEXITCODE -gt 1) { exit 2 }
	}

	if($SelfTest) {
		Write-Host "Self test on ${version}: Changes everything the mod uses, and all of it has to be reported"
		& dotnet $checker selftest $mod $refs | Out-Host
		if($LASTEXITCODE -ne 0) { $failed = $true }
	}
}

exit [int]$failed
