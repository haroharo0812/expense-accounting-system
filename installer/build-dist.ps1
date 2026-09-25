# =====================================================================
#  配布用フォルダ (dist) の作成
#
#  .NET ランタイムを同梱した実行ファイル一式を dist フォルダに作ります。
#  dist を install.cmd と一緒に配れば、配布先に .NET SDK が無くても
#  インストールできます (SQL Server の導入は別途必要)。
# =====================================================================

[CmdletBinding()]
param(
    [string] $OutputDir
)

$ErrorActionPreference = 'Stop'
$RepoRoot = Split-Path -Parent $PSScriptRoot

if ([string]::IsNullOrWhiteSpace($OutputDir)) {
    $OutputDir = Join-Path $RepoRoot 'dist'
}

Write-Host ''
Write-Host '=====================================================' -ForegroundColor DarkCyan
Write-Host ' 配布用フォルダの作成' -ForegroundColor Cyan
Write-Host '=====================================================' -ForegroundColor DarkCyan
Write-Host ''
Write-Host "  出力先 : $OutputDir"
Write-Host ''

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    Write-Host '  .NET SDK が見つかりません。' -ForegroundColor Red
    exit 1
}

# 設定は残す。
# この dist をそのまま動かしている場合、作り直しで消えると
# 接続先や Entra ID サインインの設定まで失われる (実際に失われた)。
# 配布物には含めない。ZIP を作る側で除いている。
$settingsPath = Join-Path $OutputDir 'appsettings.json'
$savedSettings = $null
if (Test-Path $settingsPath) {
    $savedSettings = Get-Content $settingsPath -Raw -Encoding UTF8
}

if (Test-Path $OutputDir) { Remove-Item $OutputDir -Recurse -Force }
New-Item -ItemType Directory -Path $OutputDir | Out-Null

$projects = @(
    'src\ExpenseAccounting.App\ExpenseAccounting.App.csproj',
    'src\ExpenseAccounting.DbSetup\ExpenseAccounting.DbSetup.csproj',
    'src\ExpenseAccounting.EdiRunner\ExpenseAccounting.EdiRunner.csproj'
)

foreach ($proj in $projects) {
    $full = Join-Path $RepoRoot $proj
    if (-not (Test-Path $full)) { continue }

    Write-Host "  発行 : $(Split-Path $proj -Leaf)" -ForegroundColor Gray
    & dotnet publish $full -c Release -r win-x64 --self-contained true `
        -p:DebugType=none -p:GenerateDocumentationFile=false `
        -o $OutputDir --nologo -v q | Out-Null

    if ($LASTEXITCODE -ne 0) {
        Write-Host '  発行に失敗しました。' -ForegroundColor Red
        exit 1
    }
}

# 実行に不要なファイルは落とす
Get-ChildItem $OutputDir -Filter '*.pdb' | Remove-Item -Force

# 退避しておいた設定を書き戻す
if ($null -ne $savedSettings) {
    Set-Content -Path $settingsPath -Value $savedSettings -Encoding UTF8 -NoNewline
    Write-Host '  appsettings.json は元の内容を残しました。' -ForegroundColor DarkGray
}

$size = (Get-ChildItem $OutputDir -Recurse | Measure-Object Length -Sum).Sum / 1MB
$count = (Get-ChildItem $OutputDir -Recurse -File).Count

Write-Host ''
Write-Host "  OK   $count ファイル / $([math]::Round($size, 1)) MB" -ForegroundColor Green
Write-Host ''
Write-Host '  配布するもの' -ForegroundColor Cyan
Write-Host '    install.cmd / installer\ / dist\ / db\ / docs\ / README.md'
Write-Host ''
