@echo off
setlocal EnableExtensions DisableDelayedExpansion
title ReJak - Jak II
set "PICKER=%~dp0out\launcher-jak2\ReJak.Launcher.exe"
if not exist "%PICKER%" set "PICKER=%~dp0out\launcher\ReJak.Launcher.exe"
if not exist "%PICKER%" (
  echo Build the ReJak launcher in this project before starting Jak II.
  pause
  exit /b 2
)
start "" /d "%~dp0." "%PICKER%" --jak2
exit /b %ERRORLEVEL%
