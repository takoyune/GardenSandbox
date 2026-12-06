@echo off
setlocal
title GardenSandbox - Updater
cd /d "%~dp0"

echo Checking latest GardenSandbox release on GitHub...
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$ErrorActionPreference = 'Stop';" ^
  "$repo = 'takoyune/GardenSandbox';" ^
  "$apiUrl = \"https://api.github.com/repos/$repo/releases/latest\";" ^
  "$headers = @{ 'User-Agent' = 'GardenSandbox-Updater' };" ^
  "$rel = Invoke-RestMethod -Uri $apiUrl -Headers $headers;" ^
  "$tag = $rel.tag_name;" ^
  "$localVer = '';" ^
  "if (Test-Path 'private_server.exe') { $pv = (Get-Item 'private_server.exe').VersionInfo.ProductVersion; if ($pv) { $localVer = 'v' + ($pv -split '\+')[0] } };" ^
  "$isLite = (Test-Path 'private_server.dll') -and ((Get-Item 'private_server.exe' -ErrorAction SilentlyContinue).Length -lt 5MB);" ^
  "$assetName = if ($isLite) { 'GardenSandbox-win-x64-dotnet10.zip' } else { 'GardenSandbox-win-x64.zip' };" ^
  "$asset = $rel.assets | Where-Object { $_.name -eq $assetName } | Select-Object -First 1;" ^
  "if (-not $asset) { throw \"Release asset '$assetName' not found in $tag.\" };" ^
  "Write-Host \"Local version : $(if ($localVer) { $localVer } else { 'not installed' })\";" ^
  "Write-Host \"Latest release: $tag ($assetName, $([math]::Round($asset.size / 1MB, 2)) MB)\";" ^
  "$ans = Read-Host 'Download and install this update now? [Y/n]';" ^
  "if ($ans -match '^(n|no)$') { Write-Host 'Cancelled.'; exit 0 };" ^
  "Get-Process private_server -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith('%~dp0'.TrimEnd('\'), [System.StringComparison]::OrdinalIgnoreCase) } | Stop-Process -Force -ErrorAction SilentlyContinue;" ^
  "$tmpZip = Join-Path $env:TEMP (\"GardenSandbox_update_\" + [Guid]::NewGuid().ToString('N') + '.zip');" ^
  "$tmpStage = Join-Path $env:TEMP (\"GardenSandbox_stage_\" + [Guid]::NewGuid().ToString('N'));" ^
  "try {" ^
  "  Write-Host \"Downloading $assetName...\";" ^
  "  Invoke-WebRequest -Uri $asset.browser_download_url -OutFile $tmpZip -Headers $headers;" ^
  "  Write-Host 'Extracting update...';" ^
  "  Expand-Archive -Path $tmpZip -DestinationPath $tmpStage -Force;" ^
  "  Get-ChildItem $tmpStage -Recurse -File | Unblock-File -ErrorAction SilentlyContinue;" ^
  "  $preserve = @('data', 'cache', 'scenes_to_upload', 'private_save.json', 'master_data.bin', 'doorstop_config.ini', '.env', 'private_server.log');" ^
  "  Get-ChildItem $tmpStage | Where-Object { $preserve -notcontains $_.Name } | ForEach-Object {" ^
  "    Copy-Item $_.FullName -Destination '%~dp0' -Recurse -Force;" ^
  "  };" ^
  "  Write-Host \"Updated GardenSandbox to $tag successfully! (Your save, cache, and config were preserved.)\";" ^
  "} finally {" ^
  "  Remove-Item $tmpZip -Force -ErrorAction SilentlyContinue;" ^
  "  Remove-Item $tmpStage -Recurse -Force -ErrorAction SilentlyContinue;" ^
  "}"
if errorlevel 1 (
    echo [ERROR] Update failed.
    pause
    exit /b 1
)
pause
endlocal
