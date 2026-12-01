@echo off
rem Start the pet through cmd, which skips the "unverified publisher" check
rem that appears when Explorer launches the .exe directly.
rem The exe is found by wildcard so its Chinese name never appears here.

cd /d "%~dp0.."
for %%F in ("*.exe") do start "" "%%~fF"
exit
