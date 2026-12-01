@echo off
rem Sign the exe with a self-signed certificate (needs admin).
rem NOTE: in practice this did NOT stop SmartScreen. Kept for the record.

net session >nul 2>&1
if %errorlevel%==0 goto :run

echo Requesting administrator rights, please click Yes...
powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
exit /b

:run
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0sign.ps1"
