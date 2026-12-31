@echo off
setlocal
cd /d "%~dp0"

if not exist "private_server.exe" (
    echo [ERROR] private_server.exe not found in "%~dp0".
    pause
    exit /b 1
)

set "GAME_EXE="
if exist "muv_luv_girlsgardenx_cl.exe" set "GAME_EXE=muv_luv_girlsgardenx_cl.exe"
if not defined GAME_EXE if exist "muv_luv_girlsgarden_cl.exe" set "GAME_EXE=muv_luv_girlsgarden_cl.exe"
if not defined GAME_EXE (
    echo [ERROR] Neither muv_luv_girlsgardenx_cl.exe ^(EROLABS^) nor muv_luv_girlsgarden_cl.exe ^(Steam^) found in "%~dp0".
    pause
    exit /b 1
)

if not exist "winhttp.dll" (
    echo [ERROR] BepInEx 6 ^(IL2CPP win-x64^) is not installed in "%~dp0".
    echo Please download BepInEx-Unity.IL2CPP-win-x64 from:
    echo   https://builds.bepinex.dev/projects/bepinex_be
    echo Extract it into this folder first, then run Play_GardenSandbox.bat again.
    pause
    exit /b 1
)

if not exist "doorstop_config.ini" (
    echo [ERROR] doorstop_config.ini not found. Please extract BepInEx 6 ^(IL2CPP win-x64^) into "%~dp0".
    pause
    exit /b 1
)

echo Starting GardenSandbox ^(private_server.exe^) on http://127.0.0.1:5055...
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "try {" ^
  "  $exe = Join-Path '%~dp0' 'private_server.exe';" ^
  "  $pv = (Get-Item $exe).VersionInfo.ProductVersion;" ^
  "  $curRaw = if ($pv) { ($pv -split '\+|-')[0] } else { '' };" ^
  "  if ($curRaw) {" ^
  "    $req = [System.Net.HttpWebRequest]::Create('https://github.com/takoyune/GardenSandbox/releases/latest');" ^
  "    $req.Method = 'HEAD'; $req.AllowAutoRedirect = $false; $req.Timeout = 2500; $req.UserAgent = 'GardenSandbox-Launcher';" ^
  "    $loc = $null;" ^
  "    try { $r = $req.GetResponse(); $loc = $r.Headers['Location']; $r.Close() } catch [System.Net.WebException] { if ($_.Exception.Response) { $loc = $_.Exception.Response.Headers['Location']; $_.Exception.Response.Close() } }" ^
  "    if ($loc -and $loc -match '/releases/tag/v?(\d+\.\d+\.\d+)') {" ^
  "      $latRaw = $Matches[1];" ^
  "      if ([version]$latRaw -gt [version]$curRaw) {" ^
  "        Write-Host '';" ^
  "        Write-Host '  +----------------------------------------------------------+' -ForegroundColor DarkCyan;" ^
  "        Write-Host (('  |  Update available: v' + $curRaw + ' -> v' + $latRaw).PadRight(61) + '|') -ForegroundColor Cyan;" ^
  "        Write-Host '  |  https://github.com/takoyune/GardenSandbox/releases      |' -ForegroundColor DarkGray;" ^
  "        Write-Host '  +----------------------------------------------------------+' -ForegroundColor DarkCyan;" ^
  "        try {" ^
  "          $rel = Invoke-RestMethod -Uri ('https://api.github.com/repos/takoyune/GardenSandbox/releases/tags/v' + $latRaw) -Headers @{ 'User-Agent' = 'GardenSandbox-Launcher' } -TimeoutSec 3 -UseBasicParsing;" ^
  "          if ($rel -and $rel.body) {" ^
  "            Write-Host '';" ^
  "            Write-Host ('  What''s new in v' + $latRaw) -ForegroundColor Yellow;" ^
  "            Write-Host '  ----------------------------------------------------------' -ForegroundColor DarkGray;" ^
  "            $shown = 0;" ^
  "            foreach ($rawLine in ($rel.body -split '\r?\n')) {" ^
  "              $ln = $rawLine.Trim();" ^
  "              if (-not $ln -or $ln -match '^##\s+GardenSandbox') { continue };" ^
  "              $ln = $ln -replace '\[([^\]]+)\]\([^\)]+\)', '$1' -replace '\x60([^\x60]+)\x60', '$1' -replace '\*\*([^*]+)\*\*', '$1' -replace '\*([^*]+)\*', '$1';" ^
  "              if ($ln -match '^#{1,4}\s+(.+)$') { Write-Host ''; Write-Host ('  ' + $Matches[1]) -ForegroundColor Cyan }" ^
  "              elseif ($ln -match '^-\s+(.+)$') { Write-Host ('   * ' + $Matches[1]) -ForegroundColor Gray; $shown++ }" ^
  "              if ($shown -ge 10) { Write-Host '   ... (see GitHub release page for full notes)' -ForegroundColor DarkGray; break }" ^
  "            }" ^
  "            Write-Host '';" ^
  "          }" ^
  "        } catch {}" ^
  "        $ans = Read-Host '  Run Update_GardenSandbox.bat now? [y/N]';" ^
  "        if ($ans -match '^(y|yes)$') { exit 42 }" ^
  "        Write-Host '';" ^
  "      }" ^
  "    }" ^
  "  }" ^
  "} catch {}"
if errorlevel 42 (
    call "%~dp0Update_GardenSandbox.bat"
    exit /b 0
)
echo ^(Auto-syncing local BestHTTP episode cache and master_data.bin on startup...^)
echo ^(Note: First launch or after a game update takes 1-3 minutes while BepInEx generates interop files before the game window appears.^)

powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$ErrorActionPreference = 'Stop';" ^
  "$server = Start-Process -FilePath '%~dp0private_server.exe' -ArgumentList '--urls','http://127.0.0.1:5055' -WorkingDirectory '%~dp0' -WindowStyle Minimized -PassThru;" ^
  "try {" ^
  "  $ready = $false;" ^
  "  for ($i = 0; $i -lt 30; $i++) {" ^
  "    if ($server.HasExited) { throw 'private_server.exe exited unexpectedly. Check private_server.log for details.' }" ^
  "    try { $r = Invoke-WebRequest -Uri 'http://127.0.0.1:5055/api/environment/envConfiguration' -UseBasicParsing -TimeoutSec 2; if ($r.StatusCode -eq 200) { $ready = $true; break } } catch {}" ^
  "    Start-Sleep -Milliseconds 500;" ^
  "  }" ^
  "  if (-not $ready) { throw 'Timed out waiting for private_server.exe on port 5055. Check private_server.log.' }" ^
  "  (Get-Content 'doorstop_config.ini') -replace '^enabled\s*=\s*false','enabled = true' | Set-Content 'doorstop_config.ini';" ^
  "  Write-Host 'Launching %GAME_EXE% --private-server...';" ^
  "  $game = Start-Process -FilePath '%~dp0%GAME_EXE%' -ArgumentList '--private-server' -WorkingDirectory '%~dp0' -PassThru;" ^
  "  $game.WaitForExit();" ^
  "} finally {" ^
  "  Write-Host 'Restoring stock doorstop_config.ini (enabled = false) and stopping private_server.exe...';" ^
  "  if (Test-Path 'doorstop_config.ini') { (Get-Content 'doorstop_config.ini') -replace '^enabled\s*=\s*true','enabled = false' | Set-Content 'doorstop_config.ini' }" ^
  "  if ($server -and -not $server.HasExited) { Stop-Process -Id $server.Id -Force -ErrorAction SilentlyContinue }" ^
  "}"
if errorlevel 1 (
    echo [ERROR] GardenSandbox launch failed.
    pause
    exit /b 1
)
endlocal
