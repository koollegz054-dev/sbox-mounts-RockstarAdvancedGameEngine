@echo off
rem Opens s^&box the usual way, at its menu, with no map until you pick one there.
title Opening s^&box
if not exist "%~dp0Play.ps1" (
  echo Extract the whole zip first, then run this from the extracted RAGE folder.
  echo.
  pause
  exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Play.ps1" -Menu
if errorlevel 1 pause
