@echo off
title GardenSandbox - Story Choices Manager
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Manage_Choices.ps1"
if errorlevel 1 (
    echo.
    echo [ERROR] Manage_Choices exited with code %errorlevel%.
    pause
)
