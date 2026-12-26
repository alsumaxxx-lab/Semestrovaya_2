@echo off
chcp 65001 >nul
cd /d "%~dp0"
dotnet build Server -c Release || goto :e
dotnet build Client -c Release || goto :e
dotnet Server\bin\Release\net10.0\Server.dll
exit /b
:e
pause
