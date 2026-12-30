@echo off
rem Double-click to install. It opens Sandbox on Flatgrass when it's done. Close s^&box first. See Install.ps1 for what it does.
title Installing RAGE mounts
if not exist "%~dp0Install.ps1" (
  echo Extract the whole zip first, then run this from the extracted RAGE folder.
  echo.
  pause
  exit /b 1
)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install.ps1" -Flat
echo.
pause
