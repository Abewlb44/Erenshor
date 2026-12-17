@echo off
setlocal
rem The updater resolves the game directory once and launches that exact copy.
(
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Update-AscendantRealms.ps1" -Launch %*
  if errorlevel 1 (
    echo Update failed. You can still start Erenshor normally with the previous DLL.
    pause
    exit /b 1
  )
  exit /b 0
)
