@echo off
setlocal
if not exist "%~dp0Erenshor.exe" (
  echo Copy this launcher and Update-AscendantRealms.ps1 beside Erenshor.exe.
  pause
  exit /b 1
)
rem Read this block before the updater can replace this running batch file.
(
  powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0Update-AscendantRealms.ps1" -GameDirectory "%~dp0."
  if errorlevel 1 (
    echo Update failed. You can still start Erenshor normally with the previous DLL.
    pause
    exit /b 1
  )
  start "" /D "%~dp0." "%~dp0Erenshor.exe"
  if errorlevel 1 exit /b 1
  exit /b 0
)
