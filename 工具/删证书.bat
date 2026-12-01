@echo off
rem Remove the self-signed certificate installed by sign.bat (needs admin).

net session >nul 2>&1
if %errorlevel%==0 goto :run

echo Requesting administrator rights, please click Yes...
powershell -NoProfile -Command "Start-Process -FilePath '%~f0' -Verb RunAs"
exit /b

:run
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0un_sign.ps1"
