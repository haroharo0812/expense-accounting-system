@echo off
setlocal
rem この端末の既定が UTF-8 でも cp932 でも同じように読めるようにする
chcp 65001 >nul
title ワークフロー型基幹システム (ASP.NET版)

cd /d "%~dp0"

echo =====================================================
echo  ワークフロー型基幹システム (ASP.NET版)
echo  http://localhost:5190/
echo =====================================================
echo.

rem 既に起動していたら二重に立ち上げず、ブラウザだけ開く
powershell -NoProfile -Command "try{ Invoke-WebRequest http://localhost:5190/Login -UseBasicParsing -TimeoutSec 2 | Out-Null; exit 0 }catch{ exit 1 }" >nul 2>&1
if not errorlevel 1 goto :already

if not exist "%~dp0ExpenseAccounting.Web.exe" goto :noexe

echo サーバーを起動します。使い終わったらこの画面を閉じてください (Ctrl+C でも止まります)。
echo.
rem サーバーが応じるようになってからブラウザを開く
start "" /b powershell -NoProfile -WindowStyle Hidden -Command "for($i=0;$i -lt 60;$i++){try{Invoke-WebRequest http://localhost:5190/Login -UseBasicParsing -TimeoutSec 2 | Out-Null; break}catch{Start-Sleep 1}}; Start-Process http://localhost:5190/"
rem フォルダ付きで呼ぶ (NoDefaultCurrentDirectoryInExePath が設定された PC では、今のフォルダの EXE を名前だけで探さないため)
"%~dp0ExpenseAccounting.Web.exe"
if errorlevel 1 goto :fail
endlocal
exit /b 0

:already
echo  既に起動しています。ブラウザで http://localhost:5190/ を開きます。
start "" http://localhost:5190/
endlocal
exit /b 0

:noexe
echo  [エラー] ExpenseAccounting.Web.exe が見つかりません。セットアップをやり直してください。
pause
endlocal
exit /b 1

:fail
echo.
echo  [エラー] サーバーが止まりました。上のメッセージを確認してください。
echo          データベースが無い場合は、インストール先の ExpenseAccounting.DbSetup.exe --demo で作れます。
pause
endlocal
exit /b 1
