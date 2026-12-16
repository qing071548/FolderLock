@echo off
setlocal
set "EXE=%~dp0FolderLock.exe"
if not exist "%EXE%" (
    echo FolderLock.exe was not found next to this script.
    pause
    exit /b 1
)
"%EXE%" --unregister-shell
if errorlevel 1 (
    echo.
    echo Failed to remove the FolderLock Explorer context-menu entries.
    pause
    exit /b 1
)
echo.
echo FolderLock context-menu entries and the .flock file association have been removed.
echo Encrypted files and folders are unchanged.
pause
