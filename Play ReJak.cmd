@echo off
setlocal EnableExtensions DisableDelayedExpansion
title ReJak
set "ERRORLEVEL="
set "RC=1"
set "PUSHED="

pushd "%~dp0"
if errorlevel 1 (
  echo ERROR: Could not open the ReJak folder.
  goto fail
)

set "PUSHED=1"
set "GK=out\build\Release\bin\gk.exe"
for %%I in (".rejak-player") do set "PROFILE_DIR=%%~fI"
if exist "%PROFILE_DIR%" if not exist "%PROFILE_DIR%\" (
  echo ERROR: A file is blocking the .rejak-player save folder.
  set "RC=2"
  goto fail
)
set "MISSING="
call :need "%GK%"
call :need "out\jak1\iso\KERNEL.CGO"
call :need "out\jak1\iso\GAME.CGO"
for %%L in (TIT INT VI1 MIS TRA) do call :need "out\jak1\iso\%%L.DGO"
call :need "out\jak1\iso\TRA.VIS"
call :need "out\jak1\iso\VAGDIR.AYB"
call :need "out\jak1\iso\VAGWAD.ENG"
for %%L in (GAME title intro village1 misty training) do call :need "out\jak1\fr3\%%L.fr3"
call :need "game\graphics\opengl_renderer\shaders\collision.frag"
if defined MISSING (
  echo.
  echo Build the Release game and extract the Jak 1 data, then try again.
  set "RC=2"
  goto fail
)

"%GK%" --game jak1 --proj-path . --config-path "%PROFILE_DIR%" -- -boot -fakeiso
set "RC=%ERRORLEVEL%"
if "%RC%"=="0" goto done

echo.
echo ERROR: ReJak stopped unexpectedly, exit code %RC%.
if "%RC%"=="-1073741515" echo A required DLL is missing. Rebuild the Release game.

:fail
echo.
pause
:done
if defined PUSHED popd
exit /b %RC%

:need
if exist "%~1" if not exist "%~1\" if not "%~z1"=="0" exit /b 0
echo ERROR: Missing or empty file: "%~1"
set "MISSING=1"
exit /b 0
