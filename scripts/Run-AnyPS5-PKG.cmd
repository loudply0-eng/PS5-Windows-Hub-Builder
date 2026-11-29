@echo off
setlocal
cd /d "%~dp0"
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -STA -File "%~dp0Run-AnyPS5-PKG.ps1"
set "RESULT=%ERRORLEVEL%"
if not "%RESULT%"=="0" echo AnyPS5 exited with code %RESULT%.
echo.
pause
exit /b %RESULT%
