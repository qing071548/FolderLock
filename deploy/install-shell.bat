@echo off
setlocal
set "EXE=%~dp0FolderLock.exe"
if not exist "%EXE%" (
    echo FolderLock.exe was not found next to this script.
    pause
    exit /b 1
)
"%EXE%" --register-shell
if errorlevel 1 (
    echo.
    echo Failed to register the FolderLock Explorer context-menu entries.
    pause
    exit /b 1
)
echo.
echo FolderLock context-menu entries and the .flock file association are registered for this user.
pause
