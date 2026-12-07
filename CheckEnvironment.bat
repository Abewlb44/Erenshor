@echo off
setlocal
set "GAME=C:\Program Files (x86)\Steam\steamapps\common\Erenshor"
if not "%~1"=="" set "GAME=%~1"
echo Game path: %GAME%
dotnet --version
for %%F in (Erenshor.exe Lunaris.dll Lunaris.Boot.dll Erenshor_Data\Managed\UnityEngine.CoreModule.dll Erenshor_Data\Managed\Assembly-CSharp.dll) do (
 if exist "%GAME%\%%F" (echo FOUND %%F) else (echo MISSING %%F)
)
if exist "%GAME%\plugins\" (echo FOUND plugins folder) else (echo MISSING plugins folder)
pause
