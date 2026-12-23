<#
Test and publish Story Watch to Cloudflare: https://mgs-watch.lack-age-im.workers.dev

  powershell -ExecutionPolicy Bypass -File MetalGearSolid/publish.ps1

The site is a Cloudflare Worker (src/worker.js) that serves ./site and keeps one shared room
(progress + play / pause for everyone) in a Durable Object. It needs Node.js and one
`npx wrangler login`. Run it from PowerShell.
#>
$Root = $PSScriptRoot
$Repo = Split-Path -Parent $Root
$Url = 'https://mgs-watch.lack-age-im.workers.dev/'
$Wrangler = 'wrangler@4.156.0'    # pinned, like the other sites

Set-Location $Repo
if (-not (Get-Command npx -ErrorAction SilentlyContinue)) {
  $node = 'C:\Program Files\nodejs'
  if (-not (Test-Path "$node\npx.cmd")) { Write-Host 'Node.js not found: winget install --id OpenJS.NodeJS.LTS'; exit 1 }
  $env:Path = "$node;$env:Path"
}
$env:CI = '1'
$env:WRANGLER_SEND_METRICS = 'false'

# The page reads site/data.js, which is built from tools/mgs.js, tools/catalog.js and tools/videos.json.
Write-Host '> node MetalGearSolid/tools/build_data.js'
& node MetalGearSolid/tools/build_data.js
if ($LASTEXITCODE) { Write-Host "building data.js failed ($LASTEXITCODE)"; exit 1 }

# Nothing goes live with a failing test.
Write-Host '> node --test MetalGearSolid/tests'
& node --test --test-reporter=dot MetalGearSolid/tests/time.test.mjs MetalGearSolid/tests/rules.test.mjs MetalGearSolid/tests/data.test.mjs
if ($LASTEXITCODE) { Write-Host 'a test failed: not published'; exit 1 }

Write-Host "> npx $Wrangler deploy --config MetalGearSolid/wrangler.jsonc"
& npx --yes $Wrangler deploy --config MetalGearSolid/wrangler.jsonc
if ($LASTEXITCODE) { Write-Host "deploy failed ($LASTEXITCODE)"; exit 1 }

# The live site should answer with the page.
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
# A new upload takes up to a minute to reach every Cloudflare location, so ask a few times.
$files = @('') + (Get-ChildItem (Join-Path $Root 'site') -Recurse -File | Where-Object { $_.Name -ne '_headers' } |
  ForEach-Object { $_.FullName.Substring((Join-Path $Root 'site').Length + 1).Replace('\', '/') })
$left = $files
foreach ($try in 1..12) {
  # Every file must answer, and twice in a row: right after an upload some locations still say 404.
  $left = @($files | Where-Object {
    try { (Invoke-WebRequest -Uri ($Url + $_) -Method Head -UseBasicParsing -TimeoutSec 20).StatusCode -ne 200 } catch { $true }
  })
  if ($left.Count -eq 0) { $good++; if ($good -ge 2) { break } } else { $good = 0 }
  Start-Sleep -Seconds 5
}
if ($left.Count -eq 0) { Write-Host "live: $Url ($($files.Count) files checked)" }
else { Write-Host "uploaded, but these did not answer within a minute: $($left -join ', ')"; exit 1 }
