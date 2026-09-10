@echo off
setlocal
title データベース初期化 - ワークフロー型基幹システム

cd /d "%~dp0"

echo =====================================================
echo  データベース初期化
echo =====================================================
echo.
echo  ExpenseAccountingDb を作成し、マスタを登録します。
echo  既存の同名データベースがある場合、テーブルは作り直されます。
echo.
set /p ANS="デモデータ (申請・購買・販売・仕訳・支払) も投入しますか? [Y/n] : "
if /i "%ANS%"=="n" goto :nodemo

dotnet run -c Release --project src\ExpenseAccounting.DbSetup -- --demo
goto :done

:nodemo
dotnet run -c Release --project src\ExpenseAccounting.DbSetup

:done
echo.
pause
endlocal
