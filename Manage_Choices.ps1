$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$url = "http://127.0.0.1:5055/sandbox/choices-ui"
$healthUrl = "http://127.0.0.1:5055/api/environment/envConfiguration"
$exe = Join-Path $root "private_server.exe"
$proc = $null
$startedByMe = $false

function Test-ServerUp {
    try {
        return ((Invoke-WebRequest -Uri $healthUrl -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200)
    } catch {
        return $false
    }
}

try {
    if (Test-ServerUp) {
        Write-Host "Detected private_server already running (e.g. Play_GardenSandbox.bat). Reusing it." -ForegroundColor Cyan
    } else {
        if (-not (Test-Path $exe)) {
            throw "private_server.exe not found in $root"
        }
        Write-Host "Starting private_server.exe..." -ForegroundColor Green
        $proc = Start-Process -FilePath $exe -WorkingDirectory $root -PassThru -WindowStyle Hidden
        $startedByMe = $true

        $ready = $false
        for ($i = 0; $i -lt 30; $i++) {
            if ($proc.HasExited) {
                throw "private_server.exe exited unexpectedly (exit code $($proc.ExitCode))."
            }
            if (Test-ServerUp) {
                $ready = $true
                break
            }
            Start-Sleep -Milliseconds 500
        }
        if (-not $ready) {
            throw "Timed out waiting for private_server.exe on port 5055."
        }
    }

    Write-Host "Opening Story Choices UI: $url" -ForegroundColor Yellow
    Start-Process $url
    Write-Host ""

    if ($startedByMe) {
        Write-Host "Press ENTER (or Ctrl+C) to stop private_server.exe and exit." -ForegroundColor Gray
    } else {
        Write-Host "Leaving existing private_server.exe running. Press ENTER to close this window." -ForegroundColor Gray
    }
    [void](Read-Host)
} catch {
    Write-Host ""
    Write-Host "[ERROR] $($_.Exception.Message)" -ForegroundColor Red
    Write-Host "Press ENTER to close." -ForegroundColor Gray
    [void](Read-Host)
    exit 1
} finally {
    if ($startedByMe -and $proc -and -not $proc.HasExited) {
        Write-Host "Stopping private_server.exe started by Manage_Choices.bat..." -ForegroundColor Cyan
        Stop-Process -Id $proc.Id -Force -ErrorAction SilentlyContinue
    }
}
