@echo off
cd /d "%~dp0"
if exist "runtime\SteamVRDynamicRes.exe" (
    start "" "runtime\SteamVRDynamicRes.exe"
) else (
    powershell -ExecutionPolicy Bypass -File "deploy-local.ps1"
)
