@echo off
rem Turn OFF logon autostart for the pet.

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0autostart.ps1" off
