@echo off
rem Double-click and choose a map, or run it with one: "Play Map.cmd" rdr1
title RAGE map
if not exist "%~dp0Play.ps1" (
  echo Extract the whole zip first, then run this from the extracted RAGE folder.
  echo.
  pause
  exit /b 1
)
set "WHICH=%~1"
if not defined WHICH set /p "WHICH=Which map? Type 1 for GTA IV, 2 for RDR1 or 3 for GTA V, then Enter: "
if not defined WHICH set "WHICH=1"
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Play.ps1" -Map "%WHICH%"
if errorlevel 1 pause
