# ワークフロー型基幹システム (ASP.NET版) だけのインストーラー EXE を作る
#
#   pwsh -File installer\build-aspnet-setup.ps1   … package\WorkflowKikanAspNet_Setup_v<版>.exe を作る
#
# 1. ASP.NET 版を .NET ランタイムごと発行する (dotnet publish --self-contained)
# 2. 開発機の設定 (Entra ID のシークレット入り)・鍵・証憑を除き、雛形の appsettings.json (Entra ID・メールは無効) と
#    起動用の start.cmd を置いて payload.zip にまとめる (build-setup.ps1 の ASP.NET 版の部分と同じ中身)
# 3. .NET Framework 4.8 のセットアップ (installer\aspnet-setup) に埋め込む
#
# できた EXE 1 つを配れば、導入先に .NET が無くても入れられる。データベースは C# 版のセットアップが作る。
# Windows フォーム版・ブラウザ版も一緒に入れるときは build-setup.ps1 (WorkflowKikan_Setup) を使う。
$ErrorActionPreference = 'Stop'
$repo = Split-Path $PSScriptRoot -Parent
$templates = Join-Path $PSScriptRoot 'templates'
$work = Join-Path $repo 'obj\aspnet-setup'
$stage = Join-Path $work 'stage'
$payload = Join-Path $work 'payload.zip'
$setupProj = Join-Path $PSScriptRoot 'aspnet-setup\WorkflowKikanAspNet.Setup.csproj'
$outDir = Join-Path $repo 'package'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) { throw '.NET SDK が見つかりません。' }
if (Test-Path $work) { Remove-Item $work -Recurse -Force }
New-Item -ItemType Directory -Force $stage | Out-Null

Write-Host '[1/3] ASP.NET 版を発行します (.NET ランタイム同梱)'
& dotnet publish (Join-Path $repo 'src\ExpenseAccounting.Web\ExpenseAccounting.Web.csproj') -c Release -r win-x64 --self-contained true `
    -p:DebugType=none -p:GenerateDocumentationFile=false -o $stage --nologo -v q | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'ASP.NET 版の発行に失敗しました。' }

Write-Host '[2/3] 配布物をまとめます'
Get-ChildItem $stage -Filter '*.pdb' | Remove-Item -Force
foreach ($name in 'keys', 'receipts', 'export', 'appsettings.Development.json') {
    $p = Join-Path $stage $name
    if (Test-Path $p) { Remove-Item $p -Recurse -Force }
}
# 開発機の設定 (Entra ID のシークレット入り) を、無効化した雛形で置き換える
Copy-Item (Join-Path $templates 'aspnet.appsettings.json') (Join-Path $stage 'appsettings.json') -Force
Copy-Item (Join-Path $templates 'aspnet.start.cmd') (Join-Path $stage 'start.cmd') -Force
Copy-Item (Join-Path $repo 'src\ExpenseAccounting.App\app.ico') $stage -Force
$secret = Select-String -Path (Join-Path $stage 'appsettings.json') -Pattern '"entraClientSecret"\s*:\s*"[^"]+"' -Quiet
if ($secret) { throw 'appsettings.json にシークレットが残っています。' }

$runtimeConfig = Get-Content (Join-Path $stage 'ExpenseAccounting.Web.runtimeconfig.json') -Raw | ConvertFrom-Json
$runtime = ($runtimeConfig.runtimeOptions.includedFrameworks | ForEach-Object { "$($_.name) $($_.version)" }) -join ' / '
Set-Content (Join-Path $stage 'RUNTIME.txt') $runtime -Encoding ascii
Write-Host "      $runtime を同梱します"

Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stage, $payload, [System.IO.Compression.CompressionLevel]::Optimal, $false)
Write-Host ("      payload.zip {0:N0} MB" -f ((Get-Item $payload).Length / 1MB))

Write-Host '[3/3] セットアップ EXE を組み立てます'
$build = Join-Path $work 'bin'
& dotnet build $setupProj -c Release -o $build --nologo -v q "-p:PayloadPath=$payload"
if ($LASTEXITCODE -ne 0) { throw 'セットアップのビルドに失敗しました。' }
$version = ([xml](Get-Content $setupProj -Raw)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
New-Item -ItemType Directory -Force $outDir | Out-Null
$exe = Join-Path $outDir "WorkflowKikanAspNet_Setup_v$version.exe"
Copy-Item (Join-Path $build 'WorkflowKikanAspNet_Setup.exe') $exe -Force
Write-Host ("できました : {0} ({1:N0} MB)" -f $exe, ((Get-Item $exe).Length / 1MB))
