@echo off
setlocal
title ワークフロー型基幹システム

cd /d "%~dp0"

echo =====================================================
echo  ワークフロー型基幹システム
echo =====================================================
echo.

where dotnet >nul 2>&1
if errorlevel 1 goto :nodotnet

echo [1/3] ビルドしています...
dotnet build -c Release -v q --nologo
if errorlevel 1 goto :buildfail

echo [2/3] データベース接続を確認しています...
dotnet run -c Release --project src\ExpenseAccounting.DbSetup --no-build -- --check
if errorlevel 1 goto :nodb

echo [3/3] アプリケーションを起動します...
start "" "src\ExpenseAccounting.App\bin\Release\net10.0-windows\ExpenseAccounting.App.exe"
endlocal
exit /b 0

:nodotnet
echo [エラー] .NET SDK が見つかりません。
echo          https://dotnet.microsoft.com/download から .NET 10 SDK をインストールしてください。
pause
exit /b 1

:buildfail
echo.
echo [エラー] ビルドに失敗しました。上のメッセージを確認してください。
pause
exit /b 1

:nodb
echo.
echo [エラー] データベースに接続できません。
echo.
echo   1. SQL Server が未導入の場合
echo        db\install-sqlexpress.cmd を「管理者として実行」してください。
echo   2. データベースが未作成の場合
echo        setup-database.cmd を実行してください。
echo   3. 接続先を変更する場合
echo        src\ExpenseAccounting.App\bin\Release\net10.0-windows\appsettings.json を編集するか、
echo        アプリ起動時の接続設定画面で指定してください。
echo.
pause
exit /b 2
