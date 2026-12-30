@echo off
setlocal EnableExtensions DisableDelayedExpansion
title ReJak - Jak II Reimagined
set "PICKER=%~dp0out\launcher-jak2\ReJak.Launcher.exe"
if not exist "%PICKER%" (
  echo Build the Jak II launcher in this project before starting Reimagined.
  pause
  exit /b 2
)
start "" /d "%~dp0." "%PICKER%" --jak2 --jak2-reimagined
exit /b %ERRORLEVEL%
