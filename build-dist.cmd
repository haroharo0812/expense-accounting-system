@echo off
setlocal
title 配布用フォルダの作成 - ワークフロー型基幹システム

cd /d "%~dp0"

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0installer\build-dist.ps1" %*

pause
endlocal
