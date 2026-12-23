@echo off
rem Builds LLM-PILOT (Release), publishes a win-x64 build into .\publish and packs a portable ZIP
rem into .\artifacts. Requires the .NET SDK; the projects target net10.0-windows.
rem The portable package needs the Microsoft .NET 10 Desktop Runtime (win-x64) installed.
cd /d "%~dp0"
setlocal
set DOTNET_ROLL_FORWARD=Major
set APP_VERSION=1.2.0
set APP_NAME=LLM-PILOT
set ZIP_NAME=%APP_NAME%-%APP_VERSION%-portable-win-x64.zip

dotnet build LLM-Pilot.sln -c Release || goto :fehler
if exist publish rmdir /s /q publish
dotnet publish src\LLM-Pilot\LLM-Pilot.csproj -c Release -r win-x64 --self-contained false -p:DebugType=None -o publish || goto :fehler

rem --- portable package: publish output + legal files + short runtime note ---
if exist artifacts\stage rmdir /s /q artifacts\stage
mkdir artifacts\stage || goto :fehler
xcopy publish artifacts\stage\publish\* /e /i /y >nul || goto :fehler
copy /y LICENSE artifacts\stage\ >nul
copy /y NOTICE artifacts\stage\ >nul
> artifacts\stage\README-RUNTIME.txt echo LLM-PILOT %APP_VERSION% - portable Windows package (win-x64)
>> artifacts\stage\README-RUNTIME.txt echo.
>> artifacts\stage\README-RUNTIME.txt echo Requirement: Microsoft .NET 10 Desktop Runtime, 64-bit (win-x64).
>> artifacts\stage\README-RUNTIME.txt echo Download: https://dotnet.microsoft.com/download/dotnet/10.0
>> artifacts\stage\README-RUNTIME.txt echo.
>> artifacts\stage\README-RUNTIME.txt echo Start: double-click publish\LLM-Pilot.exe - no console window, no PowerShell or CMD.
>> artifacts\stage\README-RUNTIME.txt echo Single instance: starting the exe again opens the dashboard of the running instance.
>> artifacts\stage\README-RUNTIME.txt echo Settings: %%APPDATA%%\LLM-Pilot\config.json. The Ollama endpoint is configured in the settings window.

if exist "artifacts\%ZIP_NAME%" del /q "artifacts\%ZIP_NAME%"
powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -Command "Compress-Archive -Path 'artifacts\stage\*' -DestinationPath 'artifacts\%ZIP_NAME%' -Force" || goto :fehler
rmdir /s /q artifacts\stage

echo Build OK: %~dp0publish\LLM-Pilot.exe
echo Portable package: %~dp0artifacts\%ZIP_NAME%
endlocal
exit /b 0
:fehler
echo Build failed.
endlocal
if not "%LLMPILOT_NOPAUSE%"=="1" pause
exit /b 1
