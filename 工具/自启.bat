@echo off
rem Turn ON logon autostart for the pet.
rem ASCII only on purpose: Chinese text inside a .bat gets mangled under
rem codepage 936 and cmd then tries to run the garbage as a command.

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0autostart.ps1" on
