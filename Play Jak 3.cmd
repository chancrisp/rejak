@echo off
setlocal EnableExtensions DisableDelayedExpansion
title ReJak - Jak 3
set "PICKER=%~dp0out\launcher-jak3\ReJak.Launcher.exe"
if not exist "%PICKER%" (
  echo Build the Jak 3 launcher with scripts\rejak\Build-Jak3.ps1 -Part Launcher.
  pause
  exit /b 2
)
start "" /d "%~dp0." "%PICKER%" --jak3
exit /b %ERRORLEVEL%
