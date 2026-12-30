@echo off
setlocal EnableExtensions DisableDelayedExpansion
title ReJak - Jak II GOAL compiler
set "SHELL_EXE=powershell.exe"
where.exe pwsh.exe >nul 2>&1
if not errorlevel 1 set "SHELL_EXE=pwsh.exe"
"%SHELL_EXE%" -NoLogo -NoProfile -File "%~dp0scripts\rejak\Build-Jak2.ps1" -Part Edit
if errorlevel 1 (
  pause
  exit /b 1
)
exit /b 0
