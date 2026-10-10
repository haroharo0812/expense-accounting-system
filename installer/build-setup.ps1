# =====================================================================
#  インストーラー EXE (WorkflowKikan_Setup_v<版>.exe) の作成
#
#  3 つの版をまとめて 1 つの EXE にする。配布物 (payload.zip) の中は先頭のフォルダで分ける。
#    core/    Windows フォーム版・DB 初期化ツール・EDI 実行ツール (.NET ランタイム同梱)
#             + DB スクリプト・ドキュメント・アンインストーラー
#    aspnet/  ASP.NET 版 (.NET ランタイム同梱) + 起動用の start.cmd
#    react/   ブラウザ版 (workflow-kikan-web) のサーバー・組み立て済みの画面・部品
#             + Node.js (node.exe) + 起動用の start.cmd
#
#  配らないもの
#    - 開発機の設定 (Windows フォーム版 / ASP.NET 版の appsettings.json、ブラウザ版の config.json)
#      Entra ID のクライアント シークレットなどが入っているため。ASP.NET 版は雛形
#      (installer/templates/aspnet.appsettings.json、Entra ID は無効) を置く
#    - db/_setup (SQL Server の導入メディア)、ASP.NET 版の keys (データ保護の鍵)、証憑・出力フォルダ
#
#  できた EXE 1 つを配れば、導入先では .NET も Node.js も SQL Server も無い状態から入れられます。
# =====================================================================

[CmdletBinding()]
param(
    [string] $OutputDir,

    # ブラウザ版のリポジトリ (既定はこのリポジトリの隣の workflow-kikan-web)
    [string] $ReactRepo,

    # ブラウザ版を入れない EXE を作る
    [switch] $NoReact,

    # ASP.NET 版を入れない EXE を作る
    [switch] $NoAspNet
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputDir)) { $OutputDir = Join-Path $RepoRoot 'package' }
if ([string]::IsNullOrWhiteSpace($ReactRepo)) { $ReactRepo = Join-Path (Split-Path -Parent $RepoRoot) 'workflow-kikan-web' }

$templates = Join-Path $PSScriptRoot 'templates'
$work      = Join-Path $RepoRoot 'obj\setup'
$stage     = Join-Path $work 'stage'
$core      = Join-Path $stage 'core'
$aspnet    = Join-Path $stage 'aspnet'
$react     = Join-Path $stage 'react'
$payload   = Join-Path $work 'payload.zip'
$setupProj = Join-Path $RepoRoot 'src\ExpenseAccounting.Setup\ExpenseAccounting.Setup.csproj'

function Write-Step([string] $Text) { Write-Host "  $Text" -ForegroundColor Gray }

function Publish-Project([string] $Project, [string] $Dest) {
    Write-Step "    発行 : $(Split-Path $Project -Leaf)"
    & dotnet publish (Join-Path $RepoRoot $Project) -c Release -r win-x64 --self-contained true `
        -p:DebugType=none -p:GenerateDocumentationFile=false `
        -o $Dest --nologo -v q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "$Project の発行に失敗しました。" }
}

function Copy-Tree([string] $Source, [string] $Dest, [string[]] $Skip = @()) {
    New-Item -ItemType Directory -Path $Dest -Force | Out-Null
    Get-ChildItem $Source -Force |
        Where-Object { $Skip -notcontains $_.Name } |
        ForEach-Object { Copy-Item $_.FullName $Dest -Recurse -Force }
}

function Get-Size([string] $Path) {
    $files = Get-ChildItem $Path -Recurse -File
    return @{ Count = $files.Count; Mb = ($files | Measure-Object Length -Sum).Sum / 1MB }
}

Write-Host ''
Write-Host '=====================================================' -ForegroundColor DarkCyan
Write-Host ' インストーラー EXE の作成 (Windows フォーム版 + ASP.NET 版 + ブラウザ版)' -ForegroundColor Cyan
Write-Host '=====================================================' -ForegroundColor DarkCyan
Write-Host ''

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw '.NET SDK が見つかりません。' }

$withReact = -not $NoReact
if ($withReact -and -not (Test-Path (Join-Path $ReactRepo 'server\src\index.js'))) {
    throw "ブラウザ版のリポジトリが見つかりません : $ReactRepo  (-ReactRepo で指定するか、-NoReact を付けてください)"
}

if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Path $stage -Force | Out-Null

# --- 1. Windows フォーム版 (core) -----------------------------------------
Write-Step '[1/5] Windows フォーム版・DB 初期化ツール'
foreach ($proj in @(
        'src\ExpenseAccounting.App\ExpenseAccounting.App.csproj',
        'src\ExpenseAccounting.DbSetup\ExpenseAccounting.DbSetup.csproj',
        'src\ExpenseAccounting.EdiRunner\ExpenseAccounting.EdiRunner.csproj')) {
    Publish-Project $proj $core
}
Get-ChildItem $core -Filter '*.pdb' | Remove-Item -Force
$coreSettings = Join-Path $core 'appsettings.json'
if (Test-Path $coreSettings) { Remove-Item $coreSettings -Force }

Copy-Tree (Join-Path $RepoRoot 'db') (Join-Path $core 'db') @('_setup')
Copy-Tree (Join-Path $RepoRoot 'docs') (Join-Path $core 'docs')
Copy-Item (Join-Path $RepoRoot 'README.md') $core -Force
Copy-Item (Join-Path $PSScriptRoot 'uninstall.ps1') $core -Force
foreach ($sub in @('receipts', 'export')) { New-Item -ItemType Directory -Path (Join-Path $core $sub) -Force | Out-Null }

# --- 2. ASP.NET 版 -------------------------------------------------------
if (-not $NoAspNet) {
    Write-Step '[2/5] ASP.NET 版'
    Publish-Project 'src\ExpenseAccounting.Web\ExpenseAccounting.Web.csproj' $aspnet
    Get-ChildItem $aspnet -Filter '*.pdb' | Remove-Item -Force
    foreach ($name in @('keys', 'receipts', 'export', 'appsettings.Development.json')) {
        $path = Join-Path $aspnet $name
        if (Test-Path $path) { Remove-Item $path -Recurse -Force }
    }
    # 開発機の設定 (Entra ID のシークレット入り) を、無効化した雛形で置き換える
    Copy-Item (Join-Path $templates 'aspnet.appsettings.json') (Join-Path $aspnet 'appsettings.json') -Force
    Copy-Item (Join-Path $templates 'aspnet.start.cmd') (Join-Path $aspnet 'start.cmd') -Force
}
else {
    Write-Step '[2/5] ASP.NET 版 : 入れません (-NoAspNet)'
}

# --- 3. ブラウザ版 -------------------------------------------------------
if ($withReact) {
    Write-Step "[3/5] ブラウザ版 : $ReactRepo"

    $npm = Get-Command npm -ErrorAction SilentlyContinue
    $node = Get-Command node -ErrorAction SilentlyContinue
    if (-not $node) { throw 'Node.js が見つかりません (同梱する node.exe をこの PC から取ります)。' }

    # 画面を組み立て直す (ソースより古い dist を配らないため)
    if ($npm) {
        Write-Step '    画面を組み立てています (npm run build)'
        Push-Location (Join-Path $ReactRepo 'web')
        try {
            if (-not (Test-Path 'node_modules')) { & npm install --no-fund --no-audit --loglevel=error | Out-Null }
            & npm run build --silent | Out-Null
            if ($LASTEXITCODE -ne 0) { throw '画面の組み立てに失敗しました。' }
        }
        finally { Pop-Location }

        # サーバーの部品は、本番で使うものだけを入れ直した写しを使う
        Write-Step '    サーバーの部品を取得しています (npm ci --omit=dev)'
        $serverWork = Join-Path $work 'react-server'
        New-Item -ItemType Directory -Path $serverWork -Force | Out-Null
        Copy-Item (Join-Path $ReactRepo 'server\package.json') $serverWork
        Copy-Item (Join-Path $ReactRepo 'server\package-lock.json') $serverWork
        Push-Location $serverWork
        try {
            & npm ci --omit=dev --no-fund --no-audit --loglevel=error | Out-Null
            if ($LASTEXITCODE -ne 0) { throw 'サーバーの部品の取得に失敗しました。' }
        }
        finally { Pop-Location }
        $serverModules = Join-Path $serverWork 'node_modules'
    }
    else {
        Write-Step '    npm が無いため、組み立て済みの画面とサーバーの部品をそのまま使います'
        $serverModules = Join-Path $ReactRepo 'server\node_modules'
    }

    $dist = Join-Path $ReactRepo 'web\dist\index.html'
    if (-not (Test-Path $dist)) { throw "組み立て済みの画面がありません : $dist" }

    $server = Join-Path $react 'server'
    New-Item -ItemType Directory -Path $server -Force | Out-Null
    Copy-Tree (Join-Path $ReactRepo 'server\src') (Join-Path $server 'src')
    Copy-Item (Join-Path $ReactRepo 'server\package.json') $server
    Copy-Tree $serverModules (Join-Path $server 'node_modules')
    foreach ($sub in @('receipts', 'export')) { New-Item -ItemType Directory -Path (Join-Path $server $sub) -Force | Out-Null }

    Copy-Tree (Join-Path $ReactRepo 'web\dist') (Join-Path $react 'web\dist')
    Copy-Tree (Join-Path $ReactRepo 'db') (Join-Path $react 'db') @('_setup')
    if (Test-Path (Join-Path $ReactRepo 'README.md')) { Copy-Item (Join-Path $ReactRepo 'README.md') $react -Force }

    New-Item -ItemType Directory -Path (Join-Path $react 'node') -Force | Out-Null
    Copy-Item $node.Source (Join-Path $react 'node\node.exe') -Force
    $nodeVersion = (& $node.Source --version).Trim()
    Write-Step "    Node.js $nodeVersion を同梱します"

    Copy-Item (Join-Path $templates 'react.start.cmd') (Join-Path $react 'start.cmd') -Force

    # 開発機の設定は入れない (コピー元に無いはずだが、念のため)
    $cfg = Join-Path $server 'config.json'
    if (Test-Path $cfg) { Remove-Item $cfg -Force }
}
else {
    Write-Step '[3/5] ブラウザ版 : 入れません (-NoReact)'
}

# --- 4. payload.zip ------------------------------------------------------
Write-Step '[4/5] payload.zip に圧縮'
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $payload,
    [System.IO.Compression.CompressionLevel]::Optimal, $false)

foreach ($part in @('core', 'aspnet', 'react')) {
    $dir = Join-Path $stage $part
    if (Test-Path $dir) {
        $s = Get-Size $dir
        Write-Host ('        {0,-7} {1,5} ファイル / {2,7:N1} MB' -f $part, $s.Count, $s.Mb) -ForegroundColor DarkGray
    }
}
Write-Host ('        payload.zip → {0:N1} MB' -f ((Get-Item $payload).Length / 1MB)) -ForegroundColor DarkGray

# 配ってはいけない設定が紛れていないかを確かめる (シークレットの書式で探す)
$leaks = Get-ChildItem $stage -Recurse -File -Include '*.json', '*.config', '*.cmd' |
    Where-Object { (Get-Content $_.FullName -Raw -ErrorAction SilentlyContinue) -match '[0-9A-Za-z_\-]{3}8Q~[0-9A-Za-z_.\-~]{20,}' }
if ($leaks) { throw ('クライアント シークレットらしい文字列が配布物に入っています : ' + ($leaks.FullName -join ', ')) }

# --- 5. インストーラー本体 ----------------------------------------------
Write-Step '[5/5] インストーラー本体をビルド (.NET Framework 4.8)'
$setupOut = Join-Path $work 'bin'
& dotnet build $setupProj -c Release "-p:PayloadPath=$payload" -o $setupOut --nologo -v q | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'インストーラーのビルドに失敗しました。' }

[xml] $csproj = Get-Content $setupProj -Encoding UTF8
$version = ($csproj.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if (-not $version) { $version = '0.0.0' }
$shortVersion = ($version -split '\.')[0..1] -join '.'

if (-not (Test-Path $OutputDir)) { New-Item -ItemType Directory -Path $OutputDir | Out-Null }
$exe = Join-Path $OutputDir "WorkflowKikan_Setup_v$shortVersion.exe"
Copy-Item (Join-Path $setupOut 'WorkflowKikan_Setup.exe') $exe -Force

$exeMb = (Get-Item $exe).Length / 1MB
$hash = (Get-FileHash $exe -Algorithm SHA256).Hash

Write-Host ''
Write-Host '=====================================================' -ForegroundColor DarkCyan
Write-Host ' 作成しました' -ForegroundColor Cyan
Write-Host '=====================================================' -ForegroundColor DarkCyan
Write-Host ''
Write-Host "  $exe"
Write-Host ('  {0:N1} MB   SHA-256 {1}' -f $exeMb, $hash)
Write-Host ''
Write-Host '  ダブルクリックでウィザードが開きます。画面を出さずに入れるときは /S を付けます。'
Write-Host '    WorkflowKikan_Setup.exe /S --demo'
Write-Host ''
