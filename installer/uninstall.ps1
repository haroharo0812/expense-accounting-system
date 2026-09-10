# =====================================================================
#  ワークフロー型基幹システム アンインストーラー
#
#  ショートカットとインストール先のファイルを削除します。
#  データベースは既定では残します (削除するか個別に確認します)。
# =====================================================================

[CmdletBinding()]
param(
    # データベースも削除する
    [switch] $DropDatabase,

    # 確認せずに進める (データベースは -DropDatabase の指定に従う)
    [switch] $Silent
)

$ErrorActionPreference = 'Stop'
$AppName = 'ワークフロー型基幹システム'
$InstallDir = $PSScriptRoot

function Confirm-Yes {
    param([string] $Question, [bool] $DefaultYes = $true)

    if ($Silent) { return $DefaultYes }

    $suffix = if ($DefaultYes) { '[Y/n]' } else { '[y/N]' }
    while ($true) {
        $answer = Read-Host "  $Question $suffix"
        if ([string]::IsNullOrWhiteSpace($answer)) { return $DefaultYes }
        if ($answer -match '^[yY]') { return $true }
        if ($answer -match '^[nN]') { return $false }
    }
}

Write-Host ''
Write-Host '=====================================================' -ForegroundColor DarkCyan
Write-Host " $AppName のアンインストール" -ForegroundColor Cyan
Write-Host '=====================================================' -ForegroundColor DarkCyan
Write-Host ''
Write-Host "  削除対象 : $InstallDir"
Write-Host ''

if (-not $Silent -and -not (Confirm-Yes '削除してよろしいですか?' $false)) {
    Write-Host '  中止しました。' -ForegroundColor Yellow
    Read-Host '  Enter キーで閉じます'
    exit 1
}

# --- 起動中なら止める -------------------------------------------------
$running = Get-Process -Name 'ExpenseAccounting.App' -ErrorAction SilentlyContinue
if ($running) {
    if (Confirm-Yes 'アプリケーションが起動しています。終了しますか?' $true) {
        $running | Stop-Process -Force
        Start-Sleep -Milliseconds 800
    }
    else {
        Write-Host '  アプリケーションを閉じてから、もう一度実行してください。' -ForegroundColor Yellow
        if (-not $Silent) { Read-Host '  Enter キーで閉じます' }
        exit 1
    }
}

# --- データベース -----------------------------------------------------
$drop = $DropDatabase
if (-not $DropDatabase -and -not $Silent) {
    $drop = Confirm-Yes 'データベース ExpenseAccountingDb も削除しますか?' $false
}

if ($drop) {
    $setup = Join-Path $InstallDir 'ExpenseAccounting.DbSetup.exe'
    $dropped = $false

    # sqlcmd があればそれを使う。無ければ .NET から直接消す
    $sqlcmd = Get-Command sqlcmd -ErrorAction SilentlyContinue
    $sql = "IF DB_ID('ExpenseAccountingDb') IS NOT NULL BEGIN ALTER DATABASE ExpenseAccountingDb SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE ExpenseAccountingDb; END"

    if ($sqlcmd) {
        & sqlcmd -S '.\SQLEXPRESS' -d master -C -Q $sql | Out-Null
        $dropped = ($LASTEXITCODE -eq 0)
    }
    else {
        try {
            Add-Type -AssemblyName System.Data
            $cs = 'Server=.\SQLEXPRESS;Database=master;Integrated Security=True;TrustServerCertificate=True;Encrypt=False;Connect Timeout=5;'
            $con = New-Object System.Data.SqlClient.SqlConnection $cs
            $con.Open()
            $cmd = $con.CreateCommand()
            $cmd.CommandText = $sql
            $cmd.ExecuteNonQuery() | Out-Null
            $con.Close()
            $dropped = $true
        }
        catch {
            Write-Host "  データベースを削除できませんでした : $($_.Exception.Message)" -ForegroundColor Red
        }
    }

    if ($dropped) { Write-Host '  OK   データベースを削除しました。' -ForegroundColor Green }
}
else {
    Write-Host '       データベースは残します。' -ForegroundColor Gray
}

# --- ショートカット ---------------------------------------------------
$desktopLink = Join-Path ([Environment]::GetFolderPath('Desktop')) "$AppName.lnk"
if (Test-Path $desktopLink) {
    Remove-Item $desktopLink -Force
    Write-Host '  OK   デスクトップのショートカットを削除しました。' -ForegroundColor Green
}

$menuDir = Join-Path ([Environment]::GetFolderPath('Programs')) $AppName
if (Test-Path $menuDir) {
    Remove-Item $menuDir -Recurse -Force
    Write-Host '  OK   スタートメニューの項目を削除しました。' -ForegroundColor Green
}

# --- 本体 -------------------------------------------------------------
# 自分自身 (uninstall.ps1) が実行中のため、別プロセスに削除させる
$target = $InstallDir
$script = @"
Start-Sleep -Seconds 2
try { Remove-Item -LiteralPath '$target' -Recurse -Force -ErrorAction Stop } catch { }
"@

Write-Host '  OK   ファイルを削除しています ...' -ForegroundColor Green
Start-Process -FilePath 'powershell' -WindowStyle Hidden `
    -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-Command', $script

Write-Host ''
Write-Host '  アンインストールしました。' -ForegroundColor Cyan
Write-Host ''

if (-not $Silent) { Read-Host '  Enter キーで閉じます' }
