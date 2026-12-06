@echo off
setlocal
cd /d "%~dp0"

set "APP=%~dp0VelocityFG.Studio.exe"

if not exist "%APP%" (
    echo.
    echo VelocityFG Studio could not be found.
    echo.
    echo Keep this BAT file in the same folder as VelocityFG.Studio.exe.
    echo Extract the complete VelocityFG Studio ZIP before running this file.
    echo.
    pause
    exit /b 2
)

start "" "%APP%" %*
exit /b 0
