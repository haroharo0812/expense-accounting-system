@echo off
setlocal
title インストーラー EXE の作成 - ワークフロー型基幹システム

cd /d "%~dp0"

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0installer\build-setup.ps1" %*
set RC=%ERRORLEVEL%

pause
endlocal
exit /b %RC%
