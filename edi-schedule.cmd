@echo off
setlocal
title EDI 連携のスケジュール登録 - ワークフロー型基幹システム

cd /d "%~dp0"

set TASKNAME=WorkflowCore_EdiRunner
set RUNNER=%~dp0src\ExpenseAccounting.EdiRunner\bin\Release\net10.0-windows\ExpenseAccounting.EdiRunner.exe

echo =====================================================
echo  EDI 連携のスケジュール登録
echo =====================================================
echo.
echo  Windows のタスク スケジューラに EDI 連携の実行を登録します。
echo  アプリを開いていない時間帯でも、設定したスケジュールで
echo  ファイルの取得・読込・転記が行われるようになります。
echo.
echo  タスク名     : %TASKNAME%
echo  実行ファイル : %RUNNER%
echo.
echo  [1] 登録する (5分ごとに実行)
echo  [2] 登録を解除する
echo  [3] 今すぐ1回だけ実行して結果を見る
echo  [4] 登録されている連携の一覧を見る
echo  [0] 何もしない
echo.
set /p ANS="番号を入力してください : "

if "%ANS%"=="1" goto :register
if "%ANS%"=="2" goto :unregister
if "%ANS%"=="3" goto :runonce
if "%ANS%"=="4" goto :list
goto :end

:register
if not exist "%RUNNER%" goto :nobuild
schtasks /Create /TN "%TASKNAME%" /TR "\"%RUNNER%\"" /SC MINUTE /MO 5 /RL LIMITED /F
if errorlevel 1 goto :failed
echo.
echo  登録しました。5分ごとに、実行予定が来ている連携だけが動きます。
echo  個々の連携のスケジュール (一定間隔 / 毎日) はアプリの [EDI連携] 画面で設定します。
echo.
echo  ※ 実行するアカウントから、取得元フォルダと SQL Server に
echo     アクセスできる必要があります。共有フォルダを使う場合は
echo     タスク スケジューラでユーザーを指定してください。
goto :end

:unregister
schtasks /Delete /TN "%TASKNAME%" /F
if errorlevel 1 goto :failed
echo.
echo  登録を解除しました。
goto :end

:runonce
if not exist "%RUNNER%" goto :nobuild
echo.
"%RUNNER%"
echo.
echo  終了コード : %ERRORLEVEL%   (0=正常 / 1=一部エラー / 2=失敗 / 3=起動エラー)
goto :end

:list
if not exist "%RUNNER%" goto :nobuild
echo.
"%RUNNER%" --list
goto :end

:nobuild
echo.
echo  [エラー] 実行ファイルが見つかりません。
echo           先に start.cmd を実行してビルドしてください。
goto :end

:failed
echo.
echo  [エラー] タスクの操作に失敗しました。
echo           管理者として実行しているかを確認してください。
goto :end

:end
echo.
pause
endlocal
