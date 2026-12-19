@echo off
setlocal DisableDelayedExpansion
set "gutScript=%~dp0Remove.ps1"
cd /d "%SystemRoot%"
(
 "%SystemRoot%\System32\WindowsPowerShell\v1.0\powershell.exe" -NoProfile -ExecutionPolicy Bypass -File "%gutScript%"
 if errorlevel 1 (
  echo Gal Unzip Tools uninstall failed.
  pause
  exit /b 1
 )
 echo Gal Unzip Tools uninstalled.
 pause
 exit 0
)

