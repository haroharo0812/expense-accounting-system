# =====================================================================
#  ワークフロー型基幹システム インストーラー
#
#  やること
#    1. アプリケーションの発行 (.NET ランタイム同梱・SDK があるときのみ)
#    2. インストール先へのコピー
#    3. SQL Server 2022 Express の確認 (未導入なら導入を案内)
#    4. データベースの作成 (統制 1 つ + グループ会社ごとに 1 つ)
#    5. デスクトップとスタートメニューにショートカットを作成
#
#  管理者権限は SQL Server を新しく導入するときだけ必要です。
#  インストール先は既定で %LOCALAPPDATA% 配下のため、通常は昇格なしで完了します。
# =====================================================================

[CmdletBinding()]
param(
    # インストール先。既定は %LOCALAPPDATA%\Programs\WorkflowKikan
    [string] $InstallDir = (Join-Path $env:LOCALAPPDATA 'Programs\WorkflowKikan'),

    # デモデータを投入する / しない (未指定なら対話で確認)
    [switch] $Demo,
    [switch] $NoDemo,

    # 既に作成済みのデータベースを作り直す (既存データは消えます)
    [switch] $Reinitialize,

    # データベースの作成を行わない
    [switch] $SkipDatabase,

    # ショートカットを作らない
    [switch] $NoShortcut,

    # 発行済みの dist フォルダを使う (再発行しない)
    [switch] $UseDist,

    # 確認を一切せずに進める (デモデータは -Demo の指定に従う)
    [switch] $Silent
)

$ErrorActionPreference = 'Stop'
$script:AppName    = 'ワークフロー型基幹システム'
$script:ExeName    = 'ExpenseAccounting.App.exe'
$script:SetupExe   = 'ExpenseAccounting.DbSetup.exe'
$script:RepoRoot   = Split-Path -Parent $PSScriptRoot
$script:Failed     = $false

# ---------------------------------------------------------------- 表示
function Write-Title {
    param([string] $Text)
    Write-Host ''
    Write-Host '=====================================================' -ForegroundColor DarkCyan
    Write-Host " $Text" -ForegroundColor Cyan
    Write-Host '=====================================================' -ForegroundColor DarkCyan
}

function Write-Step {
    param([string] $Text)
    Write-Host ''
    Write-Host "[$Text]" -ForegroundColor Yellow
}

function Write-Ok   { param([string] $Text) Write-Host "  OK   $Text" -ForegroundColor Green }
function Write-Info { param([string] $Text) Write-Host "       $Text" -ForegroundColor Gray }
function Write-Warn2 { param([string] $Text) Write-Host "  !    $Text" -ForegroundColor Yellow }
function Write-Err  { param([string] $Text) Write-Host "  NG   $Text" -ForegroundColor Red }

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

# ---------------------------------------------------------------- 発行
function Publish-App {
    param([string] $StageDir)

    $dist = Join-Path $RepoRoot 'dist'
    $hasDist = Test-Path (Join-Path $dist $ExeName)
    $dotnet = Get-Command dotnet -ErrorAction SilentlyContinue

    # SDK があるときは必ず発行し直す (dist が古いまま入るのを避けるため)。
    # SDK が無い環境、または -UseDist を指定したときだけ dist をそのまま使う。
    if ($hasDist -and ($UseDist -or -not $dotnet)) {
        Write-Ok "発行済みのファイルを使います : $dist"
        return $dist
    }

    if (-not $dotnet) {
        Write-Err '.NET SDK が見つかりません。'
        Write-Info 'https://dotnet.microsoft.com/download から .NET 10 SDK を入れるか、'
        Write-Info '発行済みの dist フォルダを同じ場所に置いてから実行してください。'
        throw '.NET SDK が必要です。'
    }

    Write-Info 'アプリケーションを発行しています (数分かかります) ...'
    if (Test-Path $StageDir) { Remove-Item $StageDir -Recurse -Force }
    New-Item -ItemType Directory -Path $StageDir | Out-Null

    $projects = @(
        'src\ExpenseAccounting.App\ExpenseAccounting.App.csproj',
        'src\ExpenseAccounting.DbSetup\ExpenseAccounting.DbSetup.csproj',
        'src\ExpenseAccounting.EdiRunner\ExpenseAccounting.EdiRunner.csproj'
    )

    foreach ($proj in $projects) {
        $full = Join-Path $RepoRoot $proj
        if (-not (Test-Path $full)) { continue }

        $name = Split-Path $proj -Leaf
        Write-Info "  発行 : $name"

        # ランタイム同梱 (self-contained) にして、導入先に .NET が無くても動くようにする
        & dotnet publish $full -c Release -r win-x64 --self-contained true `
            -p:DebugType=none -p:GenerateDocumentationFile=false `
            -o $StageDir --nologo -v q | Out-Null

        if ($LASTEXITCODE -ne 0) { throw "$name の発行に失敗しました。" }
    }

    Write-Ok '発行しました。'
    return $StageDir
}

# ---------------------------------------------------------------- コピー
function Copy-Files {
    param([string] $SourceDir, [string] $TargetDir)

    if (-not (Test-Path $TargetDir)) {
        New-Item -ItemType Directory -Path $TargetDir -Force | Out-Null
    }

    # 利用者が編集した設定は残す
    $settings = Join-Path $TargetDir 'appsettings.json'
    $keepSettings = Test-Path $settings
    $backup = $null
    if ($keepSettings) {
        $backup = Get-Content $settings -Raw -Encoding UTF8
        Write-Info '既存の appsettings.json を引き継ぎます。'
    }

    Copy-Item (Join-Path $SourceDir '*') $TargetDir -Recurse -Force

    if ($keepSettings -and $backup) {
        Set-Content -Path $settings -Value $backup -Encoding UTF8
    }
    elseif (-not (Test-Path $settings)) {
        # 初回は、開発フォルダで設定済みの appsettings.json があればそれを引き継ぐ
        # (Entra ID やメールの設定を入れ直さずに済むようにするため)
        $seed = Join-Path $RepoRoot 'src\ExpenseAccounting.App\bin\Release\net10.0-windows\appsettings.json'
        if (Test-Path $seed) {
            Copy-Item $seed $settings -Force
            Write-Info '開発フォルダの appsettings.json を引き継ぎました。'
        }
    }

    # SQL スクリプト・ドキュメントも一緒に置く (DbSetup が db\ を探すため)
    #   db\_setup は SQL Server の導入メディア置き場なので持っていかない
    foreach ($item in @('db', 'docs')) {
        $src = Join-Path $RepoRoot $item
        if (-not (Test-Path $src)) { continue }

        $dest = Join-Path $TargetDir $item
        if (-not (Test-Path $dest)) { New-Item -ItemType Directory -Path $dest -Force | Out-Null }

        Get-ChildItem $src -Force |
            Where-Object { $_.Name -ne '_setup' } |
            ForEach-Object { Copy-Item $_.FullName $dest -Recurse -Force }
    }

    foreach ($file in @('README.md')) {
        $src = Join-Path $RepoRoot $file
        if (Test-Path $src) { Copy-Item $src $TargetDir -Force }
    }

    # 実行時に作られるフォルダを先に用意しておく
    foreach ($sub in @('receipts', 'export')) {
        $dir = Join-Path $TargetDir $sub
        if (-not (Test-Path $dir)) { New-Item -ItemType Directory -Path $dir | Out-Null }
    }

    Write-Ok "コピーしました : $TargetDir"
}

# ---------------------------------------------------------------- SQL Server
function Test-SqlServer {
    $service = Get-Service -Name 'MSSQL$SQLEXPRESS' -ErrorAction SilentlyContinue
    if (-not $service) { return 'none' }
    if ($service.Status -ne 'Running') { return 'stopped' }
    return 'running'
}

function Install-SqlServer {
    $script = Join-Path $RepoRoot 'db\install-sqlexpress.cmd'
    if (-not (Test-Path $script)) {
        Write-Err "導入スクリプトが見つかりません : $script"
        return $false
    }

    Write-Info 'SQL Server 2022 Express を導入します。管理者の確認画面が出ます。'
    Write-Info '(ダウンロードを含めて 10 分ほどかかることがあります)'

    try {
        $p = Start-Process -FilePath $script -Verb RunAs -Wait -PassThru
        if ($p.ExitCode -ne 0) {
            Write-Err "導入に失敗しました (終了コード $($p.ExitCode))。"
            Write-Info "ログ : $(Join-Path $RepoRoot 'db\_setup\install.log')"
            return $false
        }
    }
    catch {
        Write-Err "導入を開始できませんでした : $($_.Exception.Message)"
        return $false
    }

    return (Test-SqlServer) -eq 'running'
}

# ---------------------------------------------------------------- データベース
function Initialize-Database {
    param([string] $TargetDir)

    $setup = Join-Path $TargetDir $SetupExe
    if (-not (Test-Path $setup)) {
        Write-Err "$SetupExe が見つかりません。"
        return $false
    }

    # 状態を確認する : 0 = 初期化済み / 3 = 未作成 / 2 = 接続不可
    & $setup --status | Out-Null
    $status = $LASTEXITCODE

    if ($status -eq 2) {
        Write-Err 'SQL Server へ接続できません。'
        return $false
    }

    if ($status -eq 0) {
        Write-Ok 'データベースは既に作成されています (統制 + 会社ごと)。'
        if (-not $Reinitialize) {
            if ($Silent) { return $true }
            if (-not (Confirm-Yes 'データベースを作り直しますか? (既存のデータは消えます)' $false)) {
                Write-Info '既存のデータベースをそのまま使います。'
                return $true
            }
        }
        else {
            Write-Warn2 '-Reinitialize が指定されたため作り直します。'
        }
    }
    else {
        Write-Info 'データベースが未作成です。作成します。'
        Write-Info '統制データベースを作り、そこに登録された会社の数だけ繰り返します。'
    }

    $withDemo = $Demo
    if (-not $Demo -and -not $NoDemo) {
        $withDemo = Confirm-Yes 'デモデータ (申請・購買・販売・仕訳・支払・グループ間取引・工事・製造) も投入しますか?' $true
    }

    Write-Info 'データベースを作成しています ...'
    if ($withDemo) { & $setup --demo } else { & $setup }

    if ($LASTEXITCODE -ne 0) {
        Write-Err 'データベースの作成に失敗しました。'
        return $false
    }

    Write-Ok 'データベースを作成しました。'

    # 会社ごとにできているかを確かめる (作成の途中で止まっていないか)
    & $setup --status | Out-Null
    if ($LASTEXITCODE -ne 0) {
        Write-Err '会社ごとのデータベースが揃っていません。上の一覧を確認してください。'
        return $false
    }

    return $true
}

# ---------------------------------------------------------------- ショートカット
function New-Shortcut {
    param(
        [string] $Path,
        [string] $Target,
        [string] $WorkingDir,
        [string] $Description,
        [string] $IconLocation
    )

    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut($Path)
    $link.TargetPath = $Target
    $link.WorkingDirectory = $WorkingDir
    $link.Description = $Description
    if ($IconLocation) { $link.IconLocation = $IconLocation }
    $link.Save()

    [System.Runtime.InteropServices.Marshal]::ReleaseComObject($shell) | Out-Null
}

function Add-Shortcuts {
    param([string] $TargetDir)

    $exe = Join-Path $TargetDir $ExeName

    $desktop = [Environment]::GetFolderPath('Desktop')
    $desktopLink = Join-Path $desktop "$AppName.lnk"
    New-Shortcut -Path $desktopLink -Target $exe -WorkingDir $TargetDir `
        -Description $AppName -IconLocation "$exe,0"
    Write-Ok "デスクトップ : $desktopLink"

    $menuDir = Join-Path ([Environment]::GetFolderPath('Programs')) $AppName
    if (-not (Test-Path $menuDir)) { New-Item -ItemType Directory -Path $menuDir -Force | Out-Null }

    New-Shortcut -Path (Join-Path $menuDir "$AppName.lnk") -Target $exe -WorkingDir $TargetDir `
        -Description $AppName -IconLocation "$exe,0"

    $uninstall = Join-Path $TargetDir 'uninstall.cmd'
    if (Test-Path $uninstall) {
        New-Shortcut -Path (Join-Path $menuDir "$AppName のアンインストール.lnk") `
            -Target $uninstall -WorkingDir $TargetDir -Description "$AppName を削除します" -IconLocation ''
    }

    Write-Ok "スタートメニュー : $menuDir"
}

# ---------------------------------------------------------------- アンインストーラー
function Write-Uninstaller {
    param([string] $TargetDir)

    $ps1 = Join-Path $TargetDir 'uninstall.ps1'
    Copy-Item (Join-Path $PSScriptRoot 'uninstall.ps1') $ps1 -Force

    $cmd = @"
@echo off
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0uninstall.ps1"
"@
    $cmdPath = Join-Path $TargetDir 'uninstall.cmd'
    [System.IO.File]::WriteAllText($cmdPath, $cmd.Replace("`n", "`r`n"), [System.Text.Encoding]::GetEncoding(932))
}

# ================================================================== 本体
try {
    Write-Title "$AppName インストーラー"
    Write-Host ''
    Write-Host "  インストール先 : $InstallDir"
    Write-Host "  ソース         : $RepoRoot"

    if (-not $Silent) {
        if (-not (Confirm-Yes 'この内容でインストールしますか?' $true)) {
            Write-Host ''
            Write-Host '中止しました。' -ForegroundColor Yellow
            exit 1
        }
    }

    # --- 1. 発行 -------------------------------------------------
    Write-Step '1/5 アプリケーションの準備'
    $stage = Join-Path $env:TEMP "WorkflowKikan_stage_$PID"
    $source = Publish-App -StageDir $stage

    # --- 2. コピー -----------------------------------------------
    Write-Step '2/5 ファイルのコピー'
    Copy-Files -SourceDir $source -TargetDir $InstallDir
    Write-Uninstaller -TargetDir $InstallDir
    if ($source -eq $stage -and (Test-Path $stage)) { Remove-Item $stage -Recurse -Force }

    # --- 3. SQL Server -------------------------------------------
    Write-Step '3/5 SQL Server の確認'
    $sql = Test-SqlServer

    if ($sql -eq 'none') {
        Write-Warn2 'SQL Server Express (SQLEXPRESS インスタンス) が見つかりません。'
        if ($SkipDatabase) {
            Write-Info '-SkipDatabase が指定されているため、導入を飛ばします。'
        }
        elseif (Confirm-Yes '今すぐ導入しますか? (管理者の確認画面が出ます)' $true) {
            if (-not (Install-SqlServer)) { $script:Failed = $true }
            else { Write-Ok 'SQL Server を導入しました。' }
        }
        else {
            Write-Info '後で db\install-sqlexpress.cmd を管理者として実行してください。'
            $SkipDatabase = $true
        }
    }
    elseif ($sql -eq 'stopped') {
        Write-Warn2 'SQL Server が停止しています。開始します。'
        try {
            Start-Service -Name 'MSSQL$SQLEXPRESS'
            Write-Ok 'SQL Server を開始しました。'
        }
        catch {
            Write-Err "開始できませんでした : $($_.Exception.Message)"
            $SkipDatabase = $true
        }
    }
    else {
        Write-Ok 'SQL Server は動作しています。'
    }

    # --- 4. データベース ------------------------------------------
    Write-Step '4/5 データベースの作成'
    if ($SkipDatabase) {
        Write-Info 'データベースの作成は行いません。'
        Write-Info "後から $InstallDir\$SetupExe --demo を実行してください。"
    }
    elseif (-not (Initialize-Database -TargetDir $InstallDir)) {
        $script:Failed = $true
    }

    # --- 5. ショートカット ----------------------------------------
    Write-Step '5/5 ショートカットの作成'
    if ($NoShortcut) {
        Write-Info '-NoShortcut が指定されたため作成しません。'
    }
    else {
        Add-Shortcuts -TargetDir $InstallDir
    }

    # --- 完了 -----------------------------------------------------
    Write-Title 'インストールが完了しました'
    Write-Host ''
    Write-Host "  実行ファイル : $(Join-Path $InstallDir $ExeName)"
    Write-Host "  デスクトップの「$AppName」から起動できます。"
    Write-Host ''
    Write-Host '  ログイン (初期パスワード)'
    Write-Host '    admin  / Admin#2026   システム管理者'
    Write-Host '    keiri  / Pass#2026    経理'
    Write-Host '    yamada / Pass#2026    営業部 一般'
    Write-Host ''
    Write-Host '  ログイン画面の「会社」で操作する会社を選びます。'
    Write-Host '  連結決算・統合 BI・連結税務は親会社を選んだときだけ出ます。'
    Write-Host '  利用者は会社ごとに登録されているため、上の ID は各社で使えます。'
    Write-Host ''

    if ($script:Failed) {
        Write-Warn2 '一部の手順が完了していません。上のメッセージを確認してください。'
    }

    if (-not $Silent -and -not $script:Failed) {
        if (Confirm-Yes '今すぐ起動しますか?' $true) {
            Start-Process -FilePath (Join-Path $InstallDir $ExeName) -WorkingDirectory $InstallDir
        }
    }

    exit ($(if ($script:Failed) { 2 } else { 0 }))
}
catch {
    Write-Host ''
    Write-Err $_.Exception.Message
    Write-Host ''
    exit 1
}
