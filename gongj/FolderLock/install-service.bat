@echo off
setlocal
set "EXE=%~dp0FolderLock.exe"
if not exist "%EXE%" (
    echo FolderLock.exe was not found next to this script.
    pause
    exit /b 1
)
fltmc >nul 2>&1
if errorlevel 1 (
    powershell -NoProfile -ExecutionPolicy Bypass -Command "Start-Process -FilePath '%EXE%' -ArgumentList '--install-service' -Verb RunAs -Wait"
) else (
    "%EXE%" --install-service
)
if errorlevel 1 (
    echo.
    echo Failed to install the guard service. Please run this script as Administrator.
    pause
    exit /b 1
)
echo.
echo The FolderLock guard service is installed and running.
pause
