# Builds deployable packages into .\deploy
#   deploy\sivayaan-crm-web.zip  -> Cloudflare Pages (direct upload) — contents of web\dist
#   deploy\sivayaan-crm-api.zip  -> IIS site on the VM (port 6081)
# Usage:  powershell -ExecutionPolicy Bypass -File .\build.ps1 [-ApiBase https://crmapi.sivayaantechnologies.com]
# The API address lands in config.js inside the web package; edit it there later without rebuilding.
param([string]$ApiBase = 'https://crmapi.sivayaantechnologies.com')
$ErrorActionPreference = 'Stop'
$root = $PSScriptRoot
$out = Join-Path $root 'deploy'
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
New-Item -ItemType Directory -Force $out | Out-Null

Write-Host '== API: dotnet publish (Release) =='
$apiOut = Join-Path $out 'api'
dotnet publish (Join-Path $root 'api\SivayaanCrm.Api.csproj') -c Release -o $apiOut --nologo
if ($LASTEXITCODE) { throw 'dotnet publish failed' }
# Never ship a local database or dev settings.
Get-ChildItem $apiOut -Filter 'crm.db*' | Remove-Item -Force
Remove-Item (Join-Path $apiOut 'appsettings.Development.json') -ErrorAction SilentlyContinue
Compress-Archive -Path (Join-Path $apiOut '*') -DestinationPath (Join-Path $out 'sivayaan-crm-api.zip')

Write-Host '== Web: vite build =='
Push-Location (Join-Path $root 'web')
try {
  npm ci --no-audit --no-fund
  if ($LASTEXITCODE) { throw 'npm ci failed' }
  npm run build
  if ($LASTEXITCODE) { throw 'vite build failed' }
} finally { Pop-Location }
$webOut = Join-Path $out 'web'
Copy-Item (Join-Path $root 'web\dist') $webOut -Recurse
if ($ApiBase) {
  $cfg = Join-Path $webOut 'config.js'
  (Get-Content $cfg -Raw) -replace "apiBase: ''", "apiBase: '$($ApiBase.TrimEnd('/'))'" | Set-Content $cfg -Encoding utf8
}
Compress-Archive -Path (Join-Path $webOut '*') -DestinationPath (Join-Path $out 'sivayaan-crm-web.zip')

Write-Host ''
Write-Host "Done. Packages in $out"
Get-ChildItem $out -Filter *.zip | ForEach-Object { '{0,-28} {1,8:N0} KB' -f $_.Name, ($_.Length / 1KB) }
