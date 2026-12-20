$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$url = "http://127.0.0.1:5055/sandbox/choices-ui"
$healthUrl = "http://127.0.0.1:5055/api/environment/envConfiguration"
$exe = Join-Path $root "private_server.exe"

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
        Write-Host "Opening Story Choices UI: $url" -ForegroundColor Yellow
        Start-Process $url
        Write-Host "Leaving existing private_server.exe running. Press ENTER to close this window." -ForegroundColor Gray
        [void](Read-Host)
        exit 0
    }

    if (-not (Test-Path $exe)) {
        throw "private_server.exe not found in $root"
    }

    Write-Host "Starting private_server.exe in this window..." -ForegroundColor Green
    Write-Host "Close this window (or press Ctrl+C) to stop private_server.exe." -ForegroundColor Gray

    # Open the browser automatically once port 5055 is ready (background job tied to this console)
    $opener = Start-Job -ScriptBlock {
        param($healthUrl, $url)
        for ($i = 0; $i -lt 30; $i++) {
            try {
                if ((Invoke-WebRequest -Uri $healthUrl -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200) {
                    Start-Process $url
                    return
                }
            } catch {
            }
            Start-Sleep -Milliseconds 500
        }
    } -ArgumentList $healthUrl, $url

    Set-Location $root
    & $exe
} catch {
    Write-Host ""
    Write-Host "[ERROR] $($_.Exception.Message)" -ForegroundColor Red
    Write-Host "Press ENTER to close." -ForegroundColor Gray
    [void](Read-Host)
    exit 1
} finally {
    if ($opener) {
        Stop-Job $opener -ErrorAction SilentlyContinue | Out-Null
        Remove-Job $opener -Force -ErrorAction SilentlyContinue | Out-Null
    }
}
