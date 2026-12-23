<#
Publish Raid Night to Cloudflare: https://raid-night.lack-age-im.workers.dev

  powershell -ExecutionPolicy Bypass -File RaidNight/tools/publish.ps1

The site is a Cloudflare Worker (src/worker.js) that serves ./site and keeps its data in a D1 database called
"raid-night". The first run creates that database and writes its id into wrangler.jsonc; later runs only upload.
It needs Node.js and one `npx wrangler login`. Run it from PowerShell, not from the Microsoft Store Python (that
one can't see the saved Cloudflare sign-in). The tables are created by the Worker itself on first use.
#>
$Root = Split-Path -Parent $PSScriptRoot
$Repo = Split-Path -Parent $Root
$Config = Join-Path $Root 'wrangler.jsonc'
$Url = 'https://raid-night.lack-age-im.workers.dev/'
$Wrangler = 'wrangler@4.156.0'    # pinned, like the sim's publish script

Set-Location $Repo
if (-not (Get-Command npx -ErrorAction SilentlyContinue)) {
  $node = 'C:\Program Files\nodejs'
  if (-not (Test-Path "$node\npx.cmd")) { Write-Host 'Node.js not found: winget install --id OpenJS.NodeJS.LTS'; exit 1 }
  $env:Path = "$node;$env:Path"
}
$env:CI = '1'
$env:WRANGLER_SEND_METRICS = 'false'

# Every model named in the manifest must be there and complete (a .glb starts with "glTF" and states its own length).
$manifest = Join-Path $Root 'site\models\manifest.json'
if (Test-Path $manifest) {
  foreach ($m in (Get-Content $manifest -Raw | ConvertFrom-Json)) {
    $f = Join-Path $Root "site\models\$($m.file)"
    if (-not (Test-Path $f)) { Write-Host "manifest.json names $($m.file), which is missing"; exit 1 }
    $b = [IO.File]::OpenRead($f); $h = New-Object byte[] 12; [void]$b.Read($h, 0, 12); $len = $b.Length; $b.Close()
    if ([Text.Encoding]::ASCII.GetString($h, 0, 4) -ne 'glTF' -or [BitConverter]::ToUInt32($h, 8) -ne $len) { Write-Host "$($m.file) is not a complete .glb"; exit 1 }
  }
}

# First publish: make the database and remember its id.
$text = Get-Content $Config -Raw
if ($text -match 'REPLACED-BY-PUBLISH') {
  Write-Host '> creating the D1 database "raid-night"'
  $out = (& npx --yes $Wrangler d1 create raid-night 2>&1 | Out-String)
  $id = [regex]::Match($out, '[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}').Value
  if (-not $id) {
    # It may exist already (an earlier run that stopped half way): look it up by name.
    $list = (& npx --yes $Wrangler d1 list --json 2>$null | Out-String)
    try { $id = (($list | ConvertFrom-Json) | Where-Object { $_.name -eq 'raid-night' } | Select-Object -First 1).uuid } catch { $id = $null }
  }
  if (-not $id) { Write-Host "couldn't create or find the database:`n$out"; exit 1 }
  $text = $text.Replace('REPLACED-BY-PUBLISH', $id)
  [IO.File]::WriteAllText($Config, $text, (New-Object Text.UTF8Encoding $false))
  Write-Host "database id $id written to wrangler.jsonc"
}

Write-Host "> npx $Wrangler deploy --config RaidNight/wrangler.jsonc"
& npx --yes $Wrangler deploy --config RaidNight/wrangler.jsonc
if ($LASTEXITCODE) { Write-Host "deploy failed ($LASTEXITCODE)"; exit 1 }

# The live site should answer, and its API should reach the database.
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
try {
  $page = Invoke-WebRequest -Uri $Url -UseBasicParsing -Headers @{ 'Cache-Control' = 'no-cache' } -TimeoutSec 60 -ErrorAction Stop
  $api = Invoke-WebRequest -Uri "${Url}api/config" -UseBasicParsing -TimeoutSec 60 -ErrorAction Stop
} catch { Write-Host "couldn't fetch $Url : $($_.Exception.Message)"; exit 1 }
if ($page.Content -notmatch 'Raid Night') { Write-Host "the live page doesn't look like Raid Night: check $Url"; exit 1 }
Write-Host "live: $Url"
Write-Host "api:  $($api.Content)"
