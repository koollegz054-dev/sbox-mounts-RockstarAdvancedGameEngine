@echo off
rem Double-click and type a name, or run it with one: "Play Cutscene.cmd" intro
title RAGE cutscene
if not exist "%~dp0Play.ps1" (
  echo Extract the whole zip first, then run this from the extracted RAGE folder.
  echo.
  pause
  exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Play.ps1" %*
if errorlevel 1 pause
