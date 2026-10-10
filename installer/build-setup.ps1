# =====================================================================
#  インストーラー EXE (WorkflowKikan_Setup_v<版>.exe) の作成
#
#  1. アプリ・DB 初期化ツール・EDI 実行ツールを発行 (.NET ランタイム同梱)
#  2. DB スクリプト・ドキュメント・アンインストーラーと合わせて payload.zip に詰める
#     (appsettings.json と db\_setup は入れない。開発機の接続先や Entra ID の設定を配らないため)
#  3. ExpenseAccounting.Setup (.NET Framework 4.8) に payload.zip を埋め込んでビルド
#  4. package フォルダへ出力
#
#  できた EXE 1 つを配れば、導入先では .NET も SQL Server も無い状態から入れられます。
# =====================================================================

[CmdletBinding()]
param(
    [string] $OutputDir
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent $PSScriptRoot
if ([string]::IsNullOrWhiteSpace($OutputDir)) { $OutputDir = Join-Path $RepoRoot 'package' }

$work    = Join-Path $RepoRoot 'obj\setup'
$stage   = Join-Path $work 'stage'
$payload = Join-Path $work 'payload.zip'
$setupProj = Join-Path $RepoRoot 'src\ExpenseAccounting.Setup\ExpenseAccounting.Setup.csproj'

Write-Host ''
Write-Host '=====================================================' -ForegroundColor DarkCyan
Write-Host ' インストーラー EXE の作成' -ForegroundColor Cyan
Write-Host '=====================================================' -ForegroundColor DarkCyan
Write-Host ''

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Host '  .NET SDK が見つかりません。' -ForegroundColor Red
    exit 1
}

# --- 1. 発行 -----------------------------------------------------------
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Path $stage -Force | Out-Null

$projects = @(
    'src\ExpenseAccounting.App\ExpenseAccounting.App.csproj',
    'src\ExpenseAccounting.DbSetup\ExpenseAccounting.DbSetup.csproj',
    'src\ExpenseAccounting.EdiRunner\ExpenseAccounting.EdiRunner.csproj'
)

foreach ($proj in $projects) {
    Write-Host "  [1/4] 発行 : $(Split-Path $proj -Leaf)" -ForegroundColor Gray
    & dotnet publish (Join-Path $RepoRoot $proj) -c Release -r win-x64 --self-contained true `
        -p:DebugType=none -p:GenerateDocumentationFile=false `
        -o $stage --nologo -v q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "$proj の発行に失敗しました。" }
}

Get-ChildItem $stage -Filter '*.pdb' | Remove-Item -Force
$settings = Join-Path $stage 'appsettings.json'
if (Test-Path $settings) { Remove-Item $settings -Force }

# --- 2. 同梱物 ---------------------------------------------------------
Write-Host '  [2/4] DB スクリプト・ドキュメント・アンインストーラーを追加' -ForegroundColor Gray
foreach ($item in @('db', 'docs')) {
    $src = Join-Path $RepoRoot $item
    $dest = Join-Path $stage $item
    New-Item -ItemType Directory -Path $dest -Force | Out-Null
    Get-ChildItem $src -Force |
        Where-Object { $_.Name -ne '_setup' } |
        ForEach-Object { Copy-Item $_.FullName $dest -Recurse -Force }
}
Copy-Item (Join-Path $RepoRoot 'README.md') $stage -Force
Copy-Item (Join-Path $PSScriptRoot 'uninstall.ps1') $stage -Force

foreach ($sub in @('receipts', 'export')) {
    New-Item -ItemType Directory -Path (Join-Path $stage $sub) -Force | Out-Null
}

Write-Host '  [3/4] payload.zip に圧縮' -ForegroundColor Gray
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $payload,
    [System.IO.Compression.CompressionLevel]::Optimal, $false)

$stageMb = (Get-ChildItem $stage -Recurse -File | Measure-Object Length -Sum).Sum / 1MB
$files = (Get-ChildItem $stage -Recurse -File).Count
$zipMb = (Get-Item $payload).Length / 1MB
Write-Host ('        {0} ファイル / {1:N1} MB → {2:N1} MB' -f $files, $stageMb, $zipMb) -ForegroundColor DarkGray

# --- 3. インストーラー本体 ---------------------------------------------
Write-Host '  [4/4] インストーラー本体をビルド (.NET Framework 4.8)' -ForegroundColor Gray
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
