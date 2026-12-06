# Fetches FanControl.Plugins.dll from the latest remote FanControl release
# and places it in Dlls\ next to this script.
#
# Usage:  .\fetch-fancontrol-plugindll.ps1

$ErrorActionPreference = "Stop"

$api = "https://api.github.com/repos/hq78990/remote-fancontrol/releases/latest"
$rel = Invoke-RestMethod -Uri $api -Headers @{ "User-Agent" = "plugin-build" }

# The zip artifact (x64); the Plugins dll ships inside the zip.
$asset = $rel.assets | Where-Object { $_.name -like "*x64*zip" } | Select-Object -First 1
if (-not $asset) { $asset = $rel.assets | Where-Object { $_.name -like "*.zip" } | Select-Object -First 1 }
if (-not $asset) { throw "No zip asset found in release $($rel.tag_name)" }

$zipPath = Join-Path $env:TEMP "fancontrol-$($rel.tag_name).zip"
Write-Host "Downloading $($asset.name) ($($rel.tag_name))..."
Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $zipPath -UseBasicParsing

$work = Join-Path $env:TEMP "fancontrol-$($rel.tag_name)"
Remove-Item $work -Recurse -Force -ErrorAction SilentlyContinue
Expand-Archive -Path $zipPath -DestinationPath $work -Force

$dll = Get-ChildItem $work -Recurse -Filter "FanControl.Plugins.dll" | Select-Object -First 1
if (-not $dll) { throw "FanControl.Plugins.dll not found inside the release zip" }

$outDir = Join-Path (Split-Path $PSCommandPath -Parent) "..\Dlls"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
Copy-Item $dll.FullName (Join-Path $outDir "FanControl.Plugins.dll") -Force
Remove-Item $work -Recurse -Force

Write-Host "OK: $($dll.FullName) -> $(Join-Path $outDir 'FanControl.Plugins.dll')"
Write-Host "Now run: dotnet build FanControl.ThinkPadECPlugin.csproj -c Release"
