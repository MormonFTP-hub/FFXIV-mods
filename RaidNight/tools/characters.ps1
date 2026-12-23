<#
Build the 3D models of the characters people linked on Raid Night, then publish them.

  powershell -ExecutionPolicy Bypass -File RaidNight/tools/characters.ps1 https://raid-night.lack-age-im.workers.dev/g/abcd2345
  powershell -ExecutionPolicy Bypass -File RaidNight/tools/characters.ps1              # the groups given before
  powershell -ExecutionPolicy Bypass -File RaidNight/tools/characters.ps1 -NoPublish   # build only

FF Logs, Tomestone and the Lodestone give a picture of a character, never a 3D model, so the model is made here with
PMP Viewer's code (tools/characters.py): race, clan and gender plus the gear the character is wearing on its Lodestone
page (glamours included), or the exact look when the person pasted a Glamourer design into their profile. It needs the
game installed on this PC. Until a character is built, the site shows its Lodestone picture on a card instead.

Group links are remembered in tools/work/groups.txt (not committed), so later runs need no arguments. A character whose
gear has not changed is skipped. Dyes and face paint are not drawn; a hidden headpiece is drawn (the Lodestone does not
say it is hidden).
#>
param([Parameter(ValueFromRemainingArguments = $true)][string[]]$Groups, [switch]$NoPublish)

$Tools = $PSScriptRoot
$List = Join-Path $Tools 'work\groups.txt'
New-Item -ItemType Directory -Force (Split-Path $List) | Out-Null
$known = @()
if (Test-Path $List) { $known = @(Get-Content $List | Where-Object { $_.Trim() }) }
$all = @($known + @($Groups | Where-Object { $_ -and $_.Trim() }) | ForEach-Object { $_.Trim() } | Select-Object -Unique)
if (-not $all.Count) { Write-Host 'Give at least one group link: characters.ps1 https://raid-night.lack-age-im.workers.dev/g/<id>'; exit 1 }
Set-Content -Path $List -Value $all -Encoding utf8

Set-Location $Tools
Write-Host "> python -P -E characters.py ($($all.Count) group(s))"
& python -P -E characters.py @all
if ($LASTEXITCODE) { Write-Host "characters.py stopped ($LASTEXITCODE)"; exit 1 }

if (-not $NoPublish) {
  & powershell -ExecutionPolicy Bypass -File (Join-Path $Tools 'publish.ps1')
  if ($LASTEXITCODE) { exit 1 }
}
