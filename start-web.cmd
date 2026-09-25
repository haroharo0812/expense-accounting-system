@echo off
setlocal
title ワークフロー型基幹システム (Web版)

cd /d "%~dp0"

echo =====================================================
echo  ワークフロー型基幹システム (Web版 / ASP.NET Core)
echo  http://localhost:5190/
echo =====================================================
echo.

where dotnet >nul 2>&1
if errorlevel 1 goto :nodotnet

echo [1/3] ビルドしています...
dotnet build src\ExpenseAccounting.Web -c Release -v q --nologo
if errorlevel 1 goto :buildfail

echo [2/3] データベース接続を確認しています...
dotnet run -c Release --project src\ExpenseAccounting.DbSetup -- --check
if errorlevel 1 goto :nodb

echo [3/3] Web サーバーを起動します (止めるときはこの画面で Ctrl+C)...
rem サーバーが立ち上がるのを待ってからブラウザを開く
start "" /b powershell -NoProfile -WindowStyle Hidden -Command "for($i=0;$i -lt 60;$i++){try{Invoke-WebRequest http://localhost:5190/Login -UseBasicParsing -TimeoutSec 2 | Out-Null; break}catch{Start-Sleep 1}}; Start-Process http://localhost:5190/"
cd /d "%~dp0src\ExpenseAccounting.Web"
dotnet bin\Release\net10.0-windows\ExpenseAccounting.Web.dll
endlocal
exit /b 0

:nodotnet
echo [エラー] .NET SDK が見つかりません。
echo          https://dotnet.microsoft.com/download から .NET 10 SDK をインストールしてください。
pause
exit /b 1

:buildfail
echo [エラー] ビルドに失敗しました。
pause
exit /b 1

:nodb
echo [エラー] データベースに接続できません。setup-database.cmd を先に実行してください。
pause
exit /b 1