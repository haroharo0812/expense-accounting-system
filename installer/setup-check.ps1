# デスクトップのショートカットから統合版のセットアップ (WorkflowKikan_Setup) を起動し、ウィザードを最後まで操作して各画面を撮る
# (Windows PowerShell 5.1 で実行)。「入れるもの」では既定で Windows フォーム版だけにする
# (-All を付けると ASP.NET 版・ブラウザ版も入れる。同名のショートカットを、別に入れた単独版から付け替えるので注意)。
# 完了の画面で「今すぐ起動する」を付けたまま [完了] を押し、Windows フォーム版のログイン画面が出ることまで確かめる。
#   powershell -NoProfile -File installer\setup-check.ps1 -OutDir <撮影先>
param([string]$OutDir, [switch]$All,
      [string]$Link = (Join-Path ([Environment]::GetFolderPath('Desktop')) 'ワークフロー型基幹システム セットアップ v2.6.lnk'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes
Add-Type @"
using System;
using System.Text;
using System.Runtime.InteropServices;
public static class W {
  [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h, IntPtr dc, uint f);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h, out RECT r);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, uint m, IntPtr w, IntPtr l);
  [DllImport("user32.dll")] public static extern bool IsWindowEnabled(IntPtr h);
  [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
  delegate bool EnumProc(IntPtr h, IntPtr l);
  [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr p, EnumProc f, IntPtr l);
  [StructLayout(LayoutKind.Sequential)] public struct RECT { public int L, T, R, B; }
  // 子ウィンドウ (ボタンなど) を表示文字列で探す。見えているものだけ
  public static IntPtr FindChild(IntPtr parent, string text) {
    IntPtr found = IntPtr.Zero;
    EnumChildWindows(parent, (h, l) => {
      var sb = new StringBuilder(256);
      GetWindowText(h, sb, 256);
      if (sb.ToString() == text && IsWindowVisible(h)) { found = h; return false; }
      return true;
    }, IntPtr.Zero);
    return found;
  }
}
"@
New-Item -ItemType Directory -Force $OutDir | Out-Null
$A = [System.Windows.Automation.AutomationElement]
$root = $A::RootElement

function Shot($h, $name) {
  # 後ろに隠れた窓は自前で描く部分 (左の帯) が描き直されず空で撮れることがあるため、前に出してから撮る
  [W]::SetForegroundWindow($h) | Out-Null
  Start-Sleep -Milliseconds 400
  $r = New-Object W+RECT; [W]::GetWindowRect($h, [ref]$r) | Out-Null
  $bmp = New-Object System.Drawing.Bitmap ($r.R - $r.L), ($r.B - $r.T)
  $g = [System.Drawing.Graphics]::FromImage($bmp); $dc = $g.GetHdc()
  [W]::PrintWindow($h, $dc, 2) | Out-Null
  $g.ReleaseHdc($dc); $g.Dispose()
  $bmp.Save((Join-Path $OutDir $name), [System.Drawing.Imaging.ImageFormat]::Png); $bmp.Dispose()
  Write-Output "撮影: $name"
}
function FindWindow($pattern, $sec) {
  for ($i = 0; $i -lt $sec * 4; $i++) {
    foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
      if ($w.Current.Name -like $pattern) { return $w }
    }
    Start-Sleep -Milliseconds 250
  }
  throw "ウィンドウが出ません: $pattern"
}
function Button($win, $name) {
  # 平らな (FlatStyle.Flat) ボタンは UI オートメーションでは Pane に見え、Invoke できない。
  # Win32 の子ウィンドウを表示文字列で探し、BM_CLICK を送る (PostMessage なので確認の画面が出ても止まらない)
  $b = [W]::FindChild([IntPtr]$win.Current.NativeWindowHandle, $name)
  if ($b -eq [IntPtr]::Zero) { throw "ボタンがありません: $name" }
  return $b
}
function Click($win, $name) {
  [W]::PostMessage((Button $win $name), 0x00F5, [IntPtr]::Zero, [IntPtr]::Zero) | Out-Null
  Start-Sleep -Milliseconds 800
}


Get-Process 'WorkflowKikan_Setup*' -ErrorAction SilentlyContinue | Stop-Process -Force
Write-Output "ショートカット: $Link (存在: $(Test-Path $Link))"
Start-Process $Link
$win = FindWindow 'ワークフロー型基幹システム セットアップ' 30
$h = [IntPtr]$win.Current.NativeWindowHandle
Start-Sleep 1
Shot $h '01_ようこそ.png'
Click $win '次へ >'; Shot $h '02_入れるもの.png'
if (-not $All) {
  Click $win 'ASP.NET 版'
  Click $win 'ブラウザ版 (React + Node.js)'
  Shot $h '02_入れるもの_フォーム版だけ.png'
}
Click $win '次へ >'; Shot $h '03_設定.png'
Click $win '次へ >'; Start-Sleep 2; Shot $h '04_環境の確認.png'
Click $win 'インストール'
# 起動中の確認が出たら OK
Start-Sleep 1
foreach ($w in $root.FindAll([System.Windows.Automation.TreeScope]::Children, [System.Windows.Automation.Condition]::TrueCondition)) {
  if ($w.Current.ProcessId -eq $win.Current.ProcessId -and $w.Current.NativeWindowHandle -ne $win.Current.NativeWindowHandle) { Click $w 'OK' }
}
for ($i = 0; $i -lt 1200; $i++) {
  $n = Button $win '次へ >'
  if ([W]::IsWindowEnabled($n)) { break }
  Start-Sleep -Milliseconds 500
}
Shot $h '05_インストール.png'
Click $win '次へ >'; Shot $h '06_完了.png'
Click $win '完了'

$app = FindWindow 'ログイン - ワークフロー型基幹システム*' 60
Start-Sleep 2
Shot ([IntPtr]$app.Current.NativeWindowHandle) '07_起動したフォーム版.png'
$dir = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\WorkflowKikan').InstallLocation
$proc = Get-Process ExpenseAccounting.App -ErrorAction SilentlyContinue | Where-Object { $_.Path -and $_.Path.StartsWith($dir, [StringComparison]::OrdinalIgnoreCase) }
if (-not $proc) { throw "インストール先 ($dir) の ExpenseAccounting.App.exe が動いていません" }
Write-Output "起動: $($app.Current.Name) ($($proc[0].Path))"
$proc | Stop-Process -Force
Write-Output 'OK'
