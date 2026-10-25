param([string]$Exe, [string]$Out, [string]$Prefix, [int]$Clicks)
Add-Type -AssemblyName System.Drawing, UIAutomationClient, UIAutomationTypes, System.Windows.Forms
Add-Type -Namespace SS -Name N -MemberDefinition @'
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool PrintWindow(System.IntPtr h, System.IntPtr hdc, uint f);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool GetWindowRect(System.IntPtr h, out RECT r);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetForegroundWindow(System.IntPtr h);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
[System.Runtime.InteropServices.DllImport("user32.dll")] public static extern void mouse_event(uint f, uint dx, uint dy, uint d, System.IntPtr e);
public struct RECT { public int Left, Top, Right, Bottom; }
'@
$AE = [System.Windows.Automation.AutomationElement]; $TS = [System.Windows.Automation.TreeScope]
function Save([IntPtr]$h, $name) {
  $r = New-Object SS.N+RECT; [SS.N]::GetWindowRect($h, [ref]$r) | Out-Null
  $bmp = New-Object System.Drawing.Bitmap(($r.Right - $r.Left), ($r.Bottom - $r.Top))
  $g = [System.Drawing.Graphics]::FromImage($bmp); $hdc = $g.GetHdc(); [SS.N]::PrintWindow($h, $hdc, 2) | Out-Null; $g.ReleaseHdc($hdc); $g.Dispose()
  $bmp.Save((Join-Path $Out "$Prefix$name.png")); $bmp.Dispose(); Write-Host "saved $name"
}
$p = Start-Process $Exe -PassThru
try {
  $main = $null
  for ($i = 0; $i -lt 240 -and -not $main; $i++) { Start-Sleep -Milliseconds 500; $p.Refresh(); if ($p.MainWindowHandle -ne 0) { $main = $AE::FromHandle($p.MainWindowHandle) } }
  Start-Sleep 3
  $h = [IntPtr]$main.Current.NativeWindowHandle
  Save $h "01"
  for ($k = 1; $k -le $Clicks; $k++) {
    $cond = [System.Windows.Automation.Condition]::TrueCondition
    $btn = $null
    foreach ($b in $main.FindAll($TS::Descendants, $cond)) { if ($b.Current.Name -like '次へ*') { $btn = $b } }
    if (-not $btn) { Write-Host "no next button"; break }
    $rc = $btn.Current.BoundingRectangle
    [SS.N]::SetForegroundWindow($h) | Out-Null; Start-Sleep -Milliseconds 300
    [SS.N]::SetCursorPos([int]($rc.X + $rc.Width / 2), [int]($rc.Y + $rc.Height / 2)) | Out-Null
    [SS.N]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); [SS.N]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero)
    Start-Sleep 5
    Save $h ("{0:D2}" -f ($k + 1))
  }
} finally { if (-not $p.HasExited) { $p.Kill() } }
