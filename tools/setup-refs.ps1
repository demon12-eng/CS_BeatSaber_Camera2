<#
.SYNOPSIS
	Downloads everything needed to compile Camera2 for a given Beat Saber version. No game install needed.
.DESCRIPTION
	Creates refs\<version>, laid out like a modded Beat Saber folder:
	  - game + Unity reference assemblies from nicoco007/BeatSaberReferenceAssemblies
	  - the dependency mods (BSIPA, BSML, SiraUtil, SongCore) from BeatMods
	The result contains reference assemblies only (no method bodies). It can be compiled against, not run.
.EXAMPLE
	pwsh tools/setup-refs.ps1 -GameVersion 1.47.0
#>
param(
	[string]$GameVersion = '1.47.0',
	[switch]$Force
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

$root = Split-Path $PSScriptRoot -Parent
$dest = Join-Path $root "refs\$GameVersion"
$marker = Join-Path $dest '.complete'

if((Test-Path $marker) -and !$Force) {
	Write-Host "refs\$GameVersion is already set up (use -Force to redo it)"
	return
}

$work = Join-Path ([IO.Path]::GetTempPath()) "cam2refs-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory -Force $work, $dest | Out-Null

try {
	Write-Host "Reference assemblies for $GameVersion"
	$zip = Join-Path $work 'refs.zip'
	Invoke-WebRequest "https://github.com/nicoco007/BeatSaberReferenceAssemblies/archive/refs/tags/v$GameVersion.zip" -OutFile $zip
	Expand-Archive $zip (Join-Path $work 'refs')

	# The assemblies sit below <repo>-<version>\<some folder>\ - find the folder that holds "Beat Saber_Data"
	$data = Get-ChildItem (Join-Path $work 'refs') -Recurse -Directory -Filter 'Beat Saber_Data' | Select-Object -First 1
	if(!$data) { throw "Unexpected layout in the reference assembly archive for $GameVersion" }
	Copy-Item (Join-Path $data.Parent.FullName '*') $dest -Recurse -Force

	$projects = Invoke-RestMethod 'https://beatmods.com/api/v3/mods?gameName=beatsaber&status=verified'
	foreach($name in 'BSIPA', 'BeatSaberMarkupLanguage', 'SiraUtil', 'SongCore') {
		$id = ($projects.project | Where-Object nameId -eq $name | Select-Object -First 1).id
		$version = if($id) {
			(Invoke-RestMethod "https://beatmods.com/api/v3/mods/$id").versions |
				Where-Object { $_.supportedGameVersions.version -contains $GameVersion } |
				Sort-Object { [semver]$_.semver } -Descending | Select-Object -First 1
		}
		if(!$version) {
			Write-Warning "$name has no release for $GameVersion on BeatMods, skipped"
			continue
		}

		Write-Host "$name $($version.semver)"
		$modZip = Join-Path $work "$name.zip"
		Invoke-WebRequest $version.downloadUrl -OutFile $modZip
		Expand-Archive $modZip $dest -Force
		# IPA.exe normally moves these into place when it patches the game
		if($name -eq 'BSIPA') {
			Copy-Item (Join-Path $dest 'IPA\Libs') $dest -Recurse -Force
			Copy-Item (Join-Path $dest 'IPA\Data\*') (Join-Path $dest 'Beat Saber_Data') -Recurse -Force
		}
	}

	Set-Content $marker (Get-Date -Format o)
	Write-Host "Done: $dest"
} finally {
	Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
}
