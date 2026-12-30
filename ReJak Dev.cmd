@echo off
setlocal
cd /d "%~dp0"
if "%~1"=="" (
    python -B scripts\rejak\dev.py jak1
) else (
    python -B scripts\rejak\dev.py %*
)
exit /b %errorlevel%
