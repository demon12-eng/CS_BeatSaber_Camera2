<#
.SYNOPSIS
	Downloads verified BeatMods releases with all their dependencies into one folder, ready to copy over a game folder.
.EXAMPLE
	tools/get-mods.ps1 -GameVersion 1.47.0 -Mods SongCore,SiraUtil -Destination dist\mods-1.47.0
#>
param(
	[string]$GameVersion = '1.47.0',
	[Parameter(Mandatory = $true)][string[]]$Mods,
	[Parameter(Mandatory = $true)][string]$Destination
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'

function Get-Key([string]$name) { ($name -replace '[^A-Za-z0-9+]', '').ToLower() }

$available = (Invoke-RestMethod "https://beatmods.com/api/mods?gameName=BeatSaber&gameVersion=$GameVersion&status=verified").mods
$byName = @{}
foreach($mod in $available) {
	$byName[(Get-Key $mod.mod.name)] = $mod
}
$byModId = @{}
foreach($mod in $available) { $byModId[[int]$mod.mod.id] = $mod }

$wanted = [ordered]@{}
$queue = [Collections.Generic.Queue[object]]::new()
foreach($name in $Mods) {
	$mod = $byName[(Get-Key $name)]
	if($mod) { $queue.Enqueue($mod) } else { Write-Warning "$name is not on BeatMods for $GameVersion" }
}

$details = @{}
while($queue.Count) {
	$mod = $queue.Dequeue()
	$id = [int]$mod.mod.id
	if($wanted.Contains("$id")) { continue }
	$wanted["$id"] = $mod

	$version = (Invoke-RestMethod "https://beatmods.com/api/v3/mods/$id").versions | Where-Object id -eq $mod.latest.id
	$details["$id"] = $version
	foreach($dependency in $version.dependencies) {
		$dependencyMod = $byModId[[int]$dependency.pId]
		if($dependencyMod) { $queue.Enqueue($dependencyMod) }
		else { Write-Warning "$($mod.mod.name): unresolved dependency $($dependency | ConvertTo-Json -Compress -Depth 3)" }
	}
}

New-Item -ItemType Directory -Force $Destination | Out-Null
$work = Join-Path ([IO.Path]::GetTempPath()) "cam2mods-$([guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory $work | Out-Null
try {
	foreach($id in $wanted.Keys) {
		$mod = $wanted[$id]
		$zip = Join-Path $work "$id.zip"
		Invoke-WebRequest $details[$id].downloadUrl -OutFile $zip
		$hash = (Get-FileHash $zip -Algorithm MD5).Hash
		if($mod.latest.zipHash -and $hash -ne $mod.latest.zipHash) { throw "$($mod.mod.name): the download does not match the hash on BeatMods" }
		Expand-Archive $zip $Destination -Force
		Write-Host ('{0} {1}' -f $mod.mod.name, $mod.latest.modVersion)
	}
} finally {
	Remove-Item $work -Recurse -Force
}
