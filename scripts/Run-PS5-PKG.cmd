@echo off
setlocal
powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0Run-PS5-PKG.ps1" %*
set "RESULT=%ERRORLEVEL%"
if not "%RESULT%"=="0" (
    echo.
    echo PS5 PKG conversion or launch failed. See the message above.
    pause
)
exit /b %RESULT%
