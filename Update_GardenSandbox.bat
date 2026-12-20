@echo off
(
    setlocal
    title GardenSandbox - Updater
    cd /d "%~dp0"
    powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Update_GardenSandbox.ps1"
    if errorlevel 1 (
        echo.
        echo [ERROR] Update failed.
        pause
        exit /b 1
    )
    echo.
    pause
    endlocal
    exit /b 0
)
