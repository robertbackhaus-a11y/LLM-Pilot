@echo off
rem Builds LLM-PILOT (Release) and publishes a win-x64 build into .\publish.
rem Requires the .NET SDK; the projects target net10.0-windows.
cd /d "%~dp0"
set DOTNET_ROLL_FORWARD=Major
dotnet build LLM-Pilot.sln -c Release || goto :fehler
if exist publish rmdir /s /q publish
dotnet publish src\LLM-Pilot\LLM-Pilot.csproj -c Release -r win-x64 --self-contained false -p:DebugType=None -o publish || goto :fehler
echo Build OK: %~dp0publish\LLM-Pilot.exe
exit /b 0
:fehler
echo Build failed.
if not "%LLMPILOT_NOPAUSE%"=="1" pause
exit /b 1
