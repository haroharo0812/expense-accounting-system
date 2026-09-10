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

$size = (Get-ChildItem $OutputDir -Recurse | Measure-Object Length -Sum).Sum / 1MB
$count = (Get-ChildItem $OutputDir -Recurse -File).Count

Write-Host ''
Write-Host "  OK   $count ファイル / $([math]::Round($size, 1)) MB" -ForegroundColor Green
Write-Host ''
Write-Host '  配布するもの' -ForegroundColor Cyan
Write-Host '    install.cmd / installer\ / dist\ / db\ / docs\ / README.md'
Write-Host ''
