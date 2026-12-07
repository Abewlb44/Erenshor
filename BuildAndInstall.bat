@echo off
setlocal
set "GAME=C:\Program Files (x86)\Steam\steamapps\common\Erenshor"
if not "%~1"=="" set "GAME=%~1"
if not exist "%GAME%\Lunaris.dll" goto fail
if not exist "%GAME%\plugins\" goto fail
dotnet build "%~dp0src\AscendantRealms\AscendantRealms.csproj" -c Release "-p:GameDir=%GAME%"
if errorlevel 1 goto fail
set "DLL=%~dp0src\AscendantRealms\bin\Release\netstandard2.1\AscendantRealms.dll"
if not exist "%DLL%" goto fail
copy /Y "%DLL%" "%GAME%\plugins\AscendantRealms.dll"
if errorlevel 1 goto fail
if exist "%~dp0AtlasArt\icon00.rgba" (
  if not exist "%GAME%\plugins\AtlasArt\" mkdir "%GAME%\plugins\AtlasArt"
  copy /Y "%~dp0AtlasArt\*.rgba" "%GAME%\plugins\AtlasArt\"
  if errorlevel 1 goto fail
)
echo Installed AscendantRealms. Launch Erenshor to test.
pause
exit /b 0
:fail
echo Build or installation failed. Send a screenshot of this window.
pause
exit /b 1
