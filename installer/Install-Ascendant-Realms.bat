@echo off
setlocal
if not exist "%~dp0payload\manifest.json" (
  echo Extract the entire ZIP before opening the installer.
  pause
  exit /b 1
)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Install-AscendantRealms.ps1" -Launch %*
set "INSTALL_RESULT=%ERRORLEVEL%"
if not "%INSTALL_RESULT%"=="0" pause
exit /b %INSTALL_RESULT%
