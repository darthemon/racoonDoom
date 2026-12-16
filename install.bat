@echo off
chcp 65001 >nul
setlocal
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\install.ps1" %*
if errorlevel 1 (
    echo.
    echo [오류] 설치 중 문제가 발생했습니다. 위 메시지를 확인해주세요.
    pause
    exit /b 1
)
echo.
pause
