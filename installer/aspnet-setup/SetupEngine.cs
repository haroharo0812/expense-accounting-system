using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net.NetworkInformation;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using Microsoft.Win32;

namespace WorkflowKikanAspNet.Setup;

internal enum SetupOutcome { Succeeded, Failed, Canceled }

/// <summary>インストールの指定 (画面またはコマンドラインから)。</summary>
internal sealed class SetupOptions
{
    public const string DefaultServer = @".\SQLEXPRESS";
    public string InstallDir = SetupEngine.DefaultInstallDir;
    public string Server = DefaultServer;
    public bool DesktopShortcut = true;
    public bool StartMenuShortcut = true;
    public bool Silent;
    public bool LaunchAfter;

    public bool IsDefaultServer =>
        string.Equals(Server.Trim(), DefaultServer, StringComparison.OrdinalIgnoreCase)
        || string.Equals(Server.Trim(), @"(local)\SQLEXPRESS", StringComparison.OrdinalIgnoreCase)
        || string.Equals(Server.Trim(), @"localhost\SQLEXPRESS", StringComparison.OrdinalIgnoreCase);

    public static SetupOptions Parse(string[] args)
    {
        var o = new SetupOptions();
        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            string Value()
            {
                if (i + 1 >= args.Length) throw new ArgumentException(a + " の後に値を指定してください。");
                return args[++i];
            }
            switch (a.ToLowerInvariant())
            {
                case "/s": case "/silent": case "--silent": o.Silent = true; break;
                case "--dir": o.InstallDir = Value(); break;
                case "--server": o.Server = Value(); break;
                case "--no-shortcut": o.DesktopShortcut = false; o.StartMenuShortcut = false; break;
                case "--no-desktop": o.DesktopShortcut = false; break;
                case "--launch": o.LaunchAfter = true; break;
                default: throw new ArgumentException("知らない指定です : " + a);
            }
        }
        return o;
    }

    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(InstallDir)) return "インストール先を指定してください。";
        if (string.IsNullOrWhiteSpace(Server)) return "SQL Server のインスタンスを指定してください。";
        try
        {
            var full = Path.GetFullPath(InstallDir);
            if (Path.GetPathRoot(full)!.TrimEnd('\\').Length == full.TrimEnd('\\').Length)
                return "ドライブの直下にはインストールできません。フォルダを指定してください。";
        }
        catch (Exception ex)
        {
            return "インストール先が正しくありません : " + ex.Message;
        }
        return null;
    }
}

/// <summary>
/// インストールの本体 (画面を持たない)。
///   1. インストール先から起動中のサーバー (ExpenseAccounting.Web.exe) を止める
///   2. 前の版のファイルを片付ける (設定 appsettings.json・データ保護の鍵・証憑・出力は残す)
///   3. 配布物 (.NET ランタイムを同梱して発行した ASP.NET 版) を展開する
///   4. 接続先が既定以外なら appsettings.json の接続文字列を書き換える (新しく入れたときだけ)
///   5. ショートカット・アンインストーラー・「インストールされているアプリ」への登録
/// データベースは C# 版と共有するため、ここでは作らない (C# 版のセットアップが作る)。
/// </summary>
internal sealed class SetupEngine
{
    public const string AppName = "ワークフロー型基幹システム (ASP.NET版)";
    public const string Publisher = "ワークフロー型基幹システム";
    public const string UninstallKeyName = "WorkflowKikanAspNet";
    public const string LinkName = AppName + ".lnk";
    public const string StartCmd = "start.cmd";
    public const string ServerExe = "ExpenseAccounting.Web.exe";
    public const string SettingsFile = "appsettings.json";
    public const string Url = "http://localhost:5190/";
    public const int Port = 5190;

    /// <summary>
    /// 更新しても残すもの。接続先などの設定・データ保護の鍵 (ログインの Cookie を引き続き使えるように)・証憑・出力。
    /// </summary>
    public static readonly string[] Preserved = { SettingsFile, "keys", "receipts", "export" };

    public static string DefaultInstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "WorkflowKikanAspNet");

    public static string Version
    {
        get
        {
            var v = Assembly.GetExecutingAssembly().GetName().Version;
            return v is null ? "1.0.0" : $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    public static Stream? OpenEmbeddedPayload() =>
        Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip");

    public static bool HasEmbeddedPayload
    {
        get
        {
            using var s = OpenEmbeddedPayload();
            return s is not null;
        }
    }

    private readonly SetupOptions _o;
    public event Action<int, string>? Progress;
    public event Action<string>? Log;

    public SetupEngine(SetupOptions options) => _o = options;

    private void Report(int percent, string step)
    {
        Progress?.Invoke(percent, step);
        Write("== " + step);
    }

    private void Write(string line) => Log?.Invoke(line);

    public SetupOutcome Run(CancellationToken cancel)
    {
        try
        {
            var dir = Path.GetFullPath(_o.InstallDir);
            Write("インストール先 : " + dir);

            Report(3, "起動中のサーバーを確認しています");
            StopRunningServer(dir);

            Report(6, "前の版のファイルを片付けています");
            var hadSettings = File.Exists(Path.Combine(dir, SettingsFile));
            CleanPrevious(dir);

            Report(10, "ファイルを展開しています");
            ExtractPayload(dir, cancel, (done, total) =>
            {
                if (done % 50 == 0 || done == total)
                    Progress?.Invoke(10 + (int)(78.0 * done / Math.Max(1, total)), $"ファイルを展開しています ({done:N0} / {total:N0})");
            });
            foreach (var sub in new[] { "receipts", "export" })
                Directory.CreateDirectory(Path.Combine(dir, sub));
            if (!hadSettings && ApplyServer(dir, _o.Server))
                Write("接続先を書きました : " + SettingsFile + " (" + _o.Server + ")");
            cancel.ThrowIfCancellationRequested();

            Report(92, "ショートカットを作成しています");
            CreateShortcuts(dir);

            Report(96, "アンインストールの登録をしています");
            WriteUninstaller(dir);
            RegisterUninstall(dir);

            Report(100, "完了しました");
            return SetupOutcome.Succeeded;
        }
        catch (OperationCanceledException)
        {
            Write("取り消しました。");
            return SetupOutcome.Canceled;
        }
        catch (Exception ex)
        {
            Write("[エラー] " + ex.Message);
            return SetupOutcome.Failed;
        }
    }

    /*================================================================
     * 1. 起動中のサーバー
     *==============================================================*/

    private static List<(Process Process, string Path)> RunningFromInstallDir(string installDir)
    {
        var dir = Path.GetFullPath(installDir).TrimEnd('\\') + "\\";
        var found = new List<(Process, string)>();
        foreach (var p in Process.GetProcessesByName(Path.GetFileNameWithoutExtension(ServerExe)))
        {
            string path;
            try { path = p.MainModule?.FileName ?? ""; }
            catch { p.Dispose(); continue; }   // 権限の無いプロセスは無視

            if (path.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) found.Add((p, path));
            else p.Dispose();
        }
        return found;
    }

    public static bool IsServerRunning(string installDir)
    {
        var list = RunningFromInstallDir(installDir);
        foreach (var p in list) p.Process.Dispose();
        return list.Count > 0;
    }

    private void StopRunningServer(string dir)
    {
        foreach (var p in RunningFromInstallDir(dir))
        {
            try
            {
                Write("起動中のため終了します : " + p.Path);
                p.Process.Kill();
                p.Process.WaitForExit(5000);
            }
            catch { /* 終了できなくても展開で分かる */ }
            finally { p.Process.Dispose(); }
        }
    }

    /// <summary>ポート 5190 を、インストール先以外のもの (開発用に起動したサーバーなど) が使っているか。</summary>
    public static bool IsPortInUse()
    {
        try
        {
            return IPGlobalProperties.GetIPGlobalProperties().GetActiveTcpListeners().Any(e => e.Port == Port);
        }
        catch
        {
            return false;
        }
    }

    /*================================================================
     * 2. 前の版の片付け
     *==============================================================*/

    /// <summary>
    /// 発行物 (DLL・ランタイム・wwwroot) は版で中身が変わるため、上書きでなく入れ替える。
    /// 設定・鍵・証憑・出力 (<see cref="Preserved"/>) だけは残す。
    /// </summary>
    private void CleanPrevious(string dir)
    {
        if (!Directory.Exists(dir)) return;
        if (!File.Exists(Path.Combine(dir, ServerExe)))
        {
            if (Directory.EnumerateFileSystemEntries(dir).Any())
                Write("インストール先にほかのファイルがあります。上書きします (消しはしません)。");
            return;
        }

        foreach (var entry in Directory.EnumerateFileSystemEntries(dir))
        {
            var name = Path.GetFileName(entry);
            if (Preserved.Contains(name, StringComparer.OrdinalIgnoreCase))
            {
                Write("引き継ぎます : " + name);
                continue;
            }
            Delete(entry);
        }
    }

    private static void Delete(string path)
    {
        if (Directory.Exists(path))
        {
            foreach (var f in Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories))
                File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(path, true);
        }
        else if (File.Exists(path))
        {
            File.SetAttributes(path, FileAttributes.Normal);
            File.Delete(path);
        }
    }

    /*================================================================
     * 3. 展開と設定
     *==============================================================*/

    public void ExtractPayload(string dir, CancellationToken cancel, Action<int, int>? onEntry = null)
    {
        using var stream = OpenEmbeddedPayload()
            ?? throw new InvalidOperationException("インストーラーに配布物が含まれていません。installer\\build-aspnet-setup.ps1 で作り直してください。");
        using var zip = new ZipArchive(stream, ZipArchiveMode.Read);

        Directory.CreateDirectory(dir);
        var root = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
        var files = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
        var done = 0;
        foreach (var entry in files)
        {
            cancel.ThrowIfCancellationRequested();
            var relative = entry.FullName.Replace('/', '\\');
            var target = Path.GetFullPath(Path.Combine(dir, relative));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("配布物に不正なパスが含まれています : " + entry.FullName);

            // 引き継いだ設定は上書きしない (配布物には雛形が入っている)
            if (relative.Equals(SettingsFile, StringComparison.OrdinalIgnoreCase) && File.Exists(target))
            {
                done++;
                continue;
            }

            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (File.Exists(target)) File.SetAttributes(target, FileAttributes.Normal);
            entry.ExtractToFile(target, overwrite: true);
            done++;
            onEntry?.Invoke(done, files.Count);
        }
        Write($"{done:N0} 個のファイルを展開しました。");
    }

    /// <summary>
    /// 雛形の接続文字列 (Server=.\SQLEXPRESS;) を、指定のインスタンスに書き換える。既定のインスタンスなら何もしない。
    /// </summary>
    public static bool ApplyServer(string dir, string server)
    {
        var path = Path.Combine(dir, SettingsFile);
        if (!File.Exists(path)) return false;
        if (new SetupOptions { Server = server }.IsDefaultServer) return false;

        var json = File.ReadAllText(path, Encoding.UTF8);
        var from = "Server=" + JsonEscape(SetupOptions.DefaultServer) + ";";
        if (json.IndexOf(from, StringComparison.Ordinal) < 0) return false;
        File.WriteAllText(path, json.Replace(from, "Server=" + JsonEscape(server.Trim()) + ";"), new UTF8Encoding(false));
        return true;
    }

    private static string JsonEscape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    /// <summary>既存の appsettings.json から接続先 (サーバー・統制 DB) を読む。無ければ null。</summary>
    public static (string? Server, string? Control) ReadSettings(string dir)
    {
        try
        {
            var path = Path.Combine(dir, SettingsFile);
            if (!File.Exists(path)) return (null, null);
            var json = File.ReadAllText(path);
            string? Value(string key)
            {
                var m = Regex.Match(json, "\"" + key + "\"\\s*:\\s*\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase);
                return m.Success && m.Groups[1].Value.Length > 0 ? Regex.Unescape(m.Groups[1].Value) : null;
            }
            var cs = Value("connectionString") ?? "";
            var sm = Regex.Match(cs, "(?:^|;)\\s*(?:Data Source|Server|Address|Addr|Network Address)\\s*=\\s*([^;]*)", RegexOptions.IgnoreCase);
            return (sm.Success && sm.Groups[1].Value.Trim().Length > 0 ? sm.Groups[1].Value.Trim() : null, Value("controlDatabase"));
        }
        catch
        {
            return (null, null);
        }
    }

    /*================================================================
     * 4. ショートカット
     *==============================================================*/

    public static string DesktopLinkPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), LinkName);

    public static string StartMenuLinkPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), LinkName);

    private void CreateShortcuts(string dir)
    {
        var target = Path.Combine(dir, StartCmd);
        var icon = Path.Combine(dir, "app.ico");
        var description = "ASP.NET 版のサーバーを起動し、ブラウザで " + Url + " を開きます (C# 版と同じデータベースを使う)";
        if (_o.DesktopShortcut)
        {
            CreateShortcut(DesktopLinkPath, target, dir, description, File.Exists(icon) ? icon + ",0" : null);
            Write("デスクトップ : " + DesktopLinkPath);
        }
        if (_o.StartMenuShortcut)
        {
            CreateShortcut(StartMenuLinkPath, target, dir, description, File.Exists(icon) ? icon + ",0" : null);
            Write("スタートメニュー : " + StartMenuLinkPath);
        }
    }

    /// <summary>WScript.Shell でショートカットを作る (参照を足さないよう遅延バインドで呼ぶ)。</summary>
    private static void CreateShortcut(string path, string target, string workDir, string description, string? icon)
    {
        var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("WScript.Shell が使えません。");
        var shell = Activator.CreateInstance(type)!;
        try
        {
            var link = type.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { path })!;
            var lt = link.GetType();
            lt.InvokeMember("TargetPath", BindingFlags.SetProperty, null, link, new object[] { target });
            lt.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, link, new object[] { workDir });
            lt.InvokeMember("Description", BindingFlags.SetProperty, null, link, new object[] { description });
            if (icon is not null) lt.InvokeMember("IconLocation", BindingFlags.SetProperty, null, link, new object[] { icon });
            lt.InvokeMember("Save", BindingFlags.InvokeMethod, null, link, null);
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(link);
        }
        finally
        {
            System.Runtime.InteropServices.Marshal.FinalReleaseComObject(shell);
        }
    }

    /*================================================================
     * 5. アンインストーラーと「インストールされているアプリ」
     *==============================================================*/

    private static void WriteUninstaller(string dir)
    {
        File.WriteAllText(Path.Combine(dir, "uninstall.ps1"), BuildUninstallScript(), new UTF8Encoding(true));
        // uninstall.ps1 はこのフォルダごと消すため、cmd が終わるのを待たずに別に起動する
        // (cmd の実行中にバッチファイルが消えると「指定されたパスが見つかりません」が出る)
        File.WriteAllText(Path.Combine(dir, "uninstall.cmd"),
            "@start \"\" powershell -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"%~dp0uninstall.ps1\" %*\r\n", Encoding.ASCII);
    }

    private static string UninstallCommand(string dir, bool silent) =>
        "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"" + Path.Combine(dir, "uninstall.ps1") + "\""
        + (silent ? " -Silent" : "");

    /// <summary>
    /// アンインストールの処理。データベースは C# 版と共有のため消さない。
    /// 設定・鍵・証憑を残したいときは確認で「いいえ」を選ぶ (-Silent のときはすべて消す)。
    /// </summary>
    public static string BuildUninstallScript() => @"# ワークフロー型基幹システム (ASP.NET版) のアンインストール
# データベースは C# 版と共有しているため消しません。
param([switch]$Silent)
$ErrorActionPreference = 'Continue'
$dir = $PSScriptRoot
Start-Sleep -Seconds 1   # uninstall.cmd から呼ばれたとき、cmd が終わるのを待つ
$name = '" + AppName + @"'
if (-not $Silent) {
    Add-Type -AssemblyName System.Windows.Forms
    $r = [System.Windows.Forms.MessageBox]::Show(""$name を削除します。`n`nデータベース (C# 版と共有) は削除しません。`n設定ファイル (appsettings.json) と証憑フォルダも削除しますか?`n`n[はい] すべて削除 / [いいえ] 設定と証憑は残す / [キャンセル] 中止"", $name, 'YesNoCancel', 'Question')
    if ($r -eq 'Cancel') { exit 1 }
    $keepData = ($r -eq 'No')
} else { $keepData = $false }

Get-Process ExpenseAccounting.Web -ErrorAction SilentlyContinue |
    Where-Object { $_.Path -and $_.Path.StartsWith($dir, [StringComparison]::OrdinalIgnoreCase) } |
    Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 500

foreach ($l in @([IO.Path]::Combine([Environment]::GetFolderPath('DesktopDirectory'), '" + LinkName + @"'),
                 [IO.Path]::Combine([Environment]::GetFolderPath('Programs'), '" + LinkName + @"'))) {
    $sh = New-Object -ComObject WScript.Shell
    if ((Test-Path -LiteralPath $l) -and ($sh.CreateShortcut($l).TargetPath -like ""$dir\*"")) { Remove-Item -LiteralPath $l -Force }
}
Remove-Item 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\" + UninstallKeyName + @"' -Recurse -ErrorAction SilentlyContinue

Set-Location $env:TEMP
if ($keepData) {
    Get-ChildItem -LiteralPath $dir -Force |
        Where-Object { @('appsettings.json', 'keys', 'receipts', 'export') -notcontains $_.Name } | Remove-Item -Recurse -Force
    $msg = ""削除しました。設定と証憑は次のフォルダに残しています。`n$dir""
} else {
    Remove-Item -LiteralPath $dir -Recurse -Force
    $msg = '削除しました。'
}
if (-not $Silent) { [System.Windows.Forms.MessageBox]::Show($msg, $name) | Out-Null }
";

    private void RegisterUninstall(string dir)
    {
        long kb = 0;
        try { kb = new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024; }
        catch { /* 目安なので取れなくてもよい */ }

        var icon = Path.Combine(dir, "app.ico");
        using var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + UninstallKeyName);
        key.SetValue("DisplayName", AppName);
        key.SetValue("DisplayVersion", Version);
        key.SetValue("Publisher", Publisher);
        key.SetValue("InstallLocation", dir);
        if (File.Exists(icon)) key.SetValue("DisplayIcon", icon);
        key.SetValue("UninstallString", UninstallCommand(dir, false));
        key.SetValue("QuietUninstallString", UninstallCommand(dir, true));
        key.SetValue("InstallDate", DateTime.Today.ToString("yyyyMMdd"));
        key.SetValue("EstimatedSize", (int)Math.Min(int.MaxValue, kb), RegistryValueKind.DWord);
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        Write("登録しました (設定 → アプリ → インストールされているアプリ から削除できます)。");
    }

    /*================================================================
     * 環境の確認 (画面用)
     *==============================================================*/

    public static string DescribeWindows()
    {
        try
        {
            using var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
            var build = int.TryParse(key?.GetValue("CurrentBuildNumber") as string, out var b) ? b : 0;
            var edition = key?.GetValue("EditionID") as string ?? "";
            var name = build >= 22000 ? "Windows 11" : build >= 10240 ? "Windows 10" : "Windows";
            return (name + " " + edition).Trim() + (build > 0 ? " (ビルド " + build + ")" : "");
        }
        catch
        {
            return "Windows";
        }
    }

    public static long GetFreeBytes(string dir)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(dir));
            return string.IsNullOrEmpty(root) ? -1 : new DriveInfo(root).AvailableFreeSpace;
        }
        catch
        {
            return -1;
        }
    }

    public static string FormatBytes(long b) =>
        b >= 1L << 30 ? $"{b / (double)(1L << 30):0.0} GB" : $"{b / (double)(1L << 20):0} MB";

    public static long PayloadExpandedBytes()
    {
        try
        {
            using var s = OpenEmbeddedPayload();
            if (s is null) return 0;
            using var zip = new ZipArchive(s, ZipArchiveMode.Read);
            return zip.Entries.Sum(e => e.Length);
        }
        catch
        {
            return 0;
        }
    }

    /// <summary>配布物に入っている .NET ランタイムの版 (payload の RUNTIME.txt)。</summary>
    public static string? PayloadRuntimeVersion()
    {
        try
        {
            using var s = OpenEmbeddedPayload();
            if (s is null) return null;
            using var zip = new ZipArchive(s, ZipArchiveMode.Read);
            var e = zip.GetEntry("RUNTIME.txt");
            if (e is null) return null;
            using var r = new StreamReader(e.Open());
            return r.ReadToEnd().Trim();
        }
        catch
        {
            return null;
        }
    }

    /// <summary>
    /// 共有するデータベース (統制 DB) があるか。戻り値は (あったか, 説明)。
    /// ASP.NET 版はデータベースを作らないので、無ければ C# 版のセットアップで作るよう案内する。
    /// </summary>
    public static (bool Ok, string Text) CheckDatabase(string server, string control)
    {
        try
        {
            var b = new SqlConnectionStringBuilder
            {
                DataSource = server, InitialCatalog = "master", IntegratedSecurity = true,
                ConnectTimeout = 5, Encrypt = false, TrustServerCertificate = true,
            };
            using var cn = new SqlConnection(b.ConnectionString);
            cn.Open();
            using var cmd = new SqlCommand("SELECT DB_ID(@c);", cn);
            cmd.Parameters.AddWithValue("@c", control);
            var ok = cmd.ExecuteScalar() is not (null or DBNull);
            return ok
                ? (true, server + " の " + control + " (C# 版と共有) を使います。")
                : (false, server + " に " + control + " がありません。"
                          + "先に C# 版のセットアップでデータベースを作成してください (アプリは入れられます)。");
        }
        catch (Exception ex)
        {
            return (false, "SQL Server に接続できませんでした (" + ex.Message.Split('\n')[0].Trim()
                           + ")。アプリは入れられます。使う前に SQL Server と C# 版のデータベースを用意してください。");
        }
    }

    /// <summary>start.cmd を起動する (サーバーを起動し、ブラウザを開く)。</summary>
    public static void Launch(string installDir)
    {
        var dir = Path.GetFullPath(installDir);
        var cmd = Path.Combine(dir, StartCmd);
        if (!File.Exists(cmd)) return;
        Process.Start(new ProcessStartInfo(cmd) { UseShellExecute = true, WorkingDirectory = dir });
    }
}
