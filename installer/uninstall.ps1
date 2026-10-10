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
# Windows フォーム版に加えて、ASP.NET 版のサーバーと、ブラウザ版のサーバー (同梱の node.exe) も見る。
# 別の場所から動いている node などは止めないよう、インストール先から起動したものだけを選ぶ。
$prefix = $InstallDir.TrimEnd('\') + '\'
$running = Get-Process -Name 'ExpenseAccounting.App', 'ExpenseAccounting.EdiRunner', 'ExpenseAccounting.Web', 'node' -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase) }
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
# グループ会社に対応してからは、会社ごとにデータベースがある。
# 統制データベース (m_company) から名前を読み、まとめて削除する。
$drop = $DropDatabase
if (-not $DropDatabase -and -not $Silent) {
    $drop = Confirm-Yes 'データベース (統制 + 会社ごと) も削除しますか?' $false
}

if ($drop) {
    $dropped = $false

    # 統制データベースの会社一覧から名前を集めて消す。
    # 統制データベースが無い (旧版) 場合も ExpenseAccountingDb は消える。
    $sql = @'
SET NOCOUNT ON;
DECLARE @names TABLE (Name SYSNAME);

IF DB_ID(N'ExpenseAccountingCtlDb') IS NOT NULL
    INSERT INTO @names (Name)
    EXEC (N'SELECT DatabaseName FROM ExpenseAccountingCtlDb.dbo.m_company');

INSERT INTO @names (Name) VALUES (N'ExpenseAccountingDb'), (N'ExpenseAccountingCtlDb');

DECLARE @sql NVARCHAR(MAX) = N'';
SELECT @sql = @sql
     + N'ALTER DATABASE ' + QUOTENAME(d.Name) + N' SET SINGLE_USER WITH ROLLBACK IMMEDIATE; '
     + N'DROP DATABASE ' + QUOTENAME(d.Name) + N'; '
FROM (SELECT DISTINCT Name FROM @names) d
WHERE DB_ID(d.Name) IS NOT NULL;

IF @sql <> N'' EXEC sp_executesql @sql;
'@

    # sqlcmd があればそれを使う。無ければ .NET から直接消す
    $sqlcmd = Get-Command sqlcmd -ErrorAction SilentlyContinue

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
            $cmd.CommandTimeout = 120
            $cmd.ExecuteNonQuery() | Out-Null
            $con.Close()
            $dropped = $true
        }
        catch {
            Write-Host "  データベースを削除できませんでした : $($_.Exception.Message)" -ForegroundColor Red
        }
    }

    if ($dropped) { Write-Host '  OK   データベースを削除しました (統制 + 会社ごと)。' -ForegroundColor Green }
}
else {
    Write-Host '       データベースは残します。' -ForegroundColor Gray
}

# --- ショートカット ---------------------------------------------------
# セットアップ EXE は 3 つの版のショートカットを作る。インストール先を指しているものだけ消す
# (開発フォルダを指す同名のショートカットを巻き込まないため)
$desktop = [Environment]::GetFolderPath('Desktop')
$shell = New-Object -ComObject WScript.Shell
foreach ($name in @("$AppName.lnk", "$AppName (ASP.NET版).lnk", "$AppName (ブラウザ版).lnk")) {
    $link = Join-Path $desktop $name
    if (-not (Test-Path $link)) { continue }
    $target = $shell.CreateShortcut($link).TargetPath
    if ($target -and -not $target.StartsWith($prefix, [StringComparison]::OrdinalIgnoreCase)) { continue }
    Remove-Item $link -Force
    Write-Host "  OK   デスクトップのショートカットを削除しました : $name" -ForegroundColor Green
}

$menuDir = Join-Path ([Environment]::GetFolderPath('Programs')) $AppName
if (Test-Path $menuDir) {
    Remove-Item $menuDir -Recurse -Force
    Write-Host '  OK   スタートメニューの項目を削除しました。' -ForegroundColor Green
}

# --- 「アプリと機能」の登録 (セットアップ EXE で入れた場合) ----------------
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\WorkflowKikan'
if (Test-Path $uninstallKey) {
    Remove-Item $uninstallKey -Recurse -Force
    Write-Host '  OK   「アプリと機能」の登録を削除しました。' -ForegroundColor Green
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
