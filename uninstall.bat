@echo off
chcp 65001 >nul
setlocal
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\uninstall.ps1" %*
if errorlevel 1 (
    echo.
    echo [오류] 제거 중 문제가 발생했습니다.
    pause
    exit /b 1
)
echo.
pause
