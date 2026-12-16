@echo off
rem Builds Eel-ditor and starts it. Arguments (files or folders to open) are passed on.
echo Building Eel-ditor, this can take a minute...
dotnet build "%~dp0src\EelDitor.App" -v quiet --nologo
if errorlevel 1 (
    echo.
    echo Build failed. If Eel-ditor is already running from this folder, close it first.
    pause
    exit /b 1
)
start "" "%~dp0bin\EelDitor.App\Debug\net10.0\EelDitor.exe" %*
