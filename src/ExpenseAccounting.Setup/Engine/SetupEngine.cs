using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace ExpenseAccounting.Setup.Engine;

/// <summary>インストールの結果。</summary>
public enum SetupOutcome
{
    /// <summary>すべて完了。</summary>
    Succeeded,

    /// <summary>アプリは入ったが、一部 (SQL Server・データベースなど) が終わっていない。</summary>
    Partial,

    /// <summary>途中で止まった (ファイルの展開ができない等)。</summary>
    Failed,

    /// <summary>利用者が取り消した。</summary>
    Canceled,
}

/// <summary>
/// インストールの本体。手順は従来の install.ps1 と同じ 5 段階 + 登録。
///   1. 展開      : 埋め込んだ配布物 (payload.zip) をインストール先へ。既存の appsettings.json は残す
///   2. SQL Server : 無ければ導入 (管理者の確認)、止まっていれば開始
///   3. データベース : DbSetup --status で状態を見て、未作成なら作る (作成済みは -Reinitialize のときだけ作り直す)
///   4. ショートカット : デスクトップ・スタートメニュー
///   5. 登録      : アンインストーラーを置き、「アプリと機能」に載せる
/// 画面からはバックグラウンドで呼び、進み具合は <see cref="Progress"/> と <see cref="Log"/> で受け取る。
/// </summary>
public sealed class SetupEngine
{
    public const string AppName = "ワークフロー型基幹システム";
    public const string AppExe = "ExpenseAccounting.App.exe";
    public const string DbSetupExe = "ExpenseAccounting.DbSetup.exe";
    public const string SettingsFile = "appsettings.json";
    public const string UninstallKeyName = "WorkflowKikan";
    public const string Publisher = "ワークフロー型基幹システム 導入推進担当";

    private readonly SetupOptions _options;
    private readonly Func<Stream?> _openPayload;
    private bool _partial;

    /// <param name="openPayload">配布物 (zip) を開く。既定はこの EXE に埋め込んだもの。</param>
    public SetupEngine(SetupOptions options, Func<Stream?>? openPayload = null)
    {
        _options = options;
        _openPayload = openPayload ?? OpenEmbeddedPayload;
    }

    /// <summary>進み具合 (0〜100) と、いまの手順の名前。</summary>
    public event Action<int, string>? Progress;

    /// <summary>詳細のログ 1 行。</summary>
    public event Action<string>? Log;

    /// <summary>表示用の版数 (インストーラーのアセンブリから)。</summary>
    public static string Version
    {
        get
        {
            var v = typeof(SetupEngine).Assembly.GetName().Version;
            return v is null ? "" : v.Major + "." + v.Minor + "." + v.Build;
        }
    }

    /// <summary>埋め込んだ配布物を開く。無ければ null (開発時にビルドしただけの EXE)。</summary>
    public static Stream? OpenEmbeddedPayload() =>
        Assembly.GetExecutingAssembly().GetManifestResourceStream("payload.zip");

    public static bool HasEmbeddedPayload
    {
        get
        {
            using (var s = OpenEmbeddedPayload()) return s is not null;
        }
    }

    private void Report(int percent, string step)
    {
        Progress?.Invoke(percent, step);
        Write("");
        Write("■ " + step);
    }

    private void Write(string line) => Log?.Invoke(line);

    /*================================================================
     * 本体
     *==============================================================*/

    public SetupOutcome Run(CancellationToken cancel)
    {
        try
        {
            var dir = Path.GetFullPath(_options.InstallDir);
            Write($"{AppName} {Version} のインストール");
            Write("インストール先 : " + dir);
            Write("SQL Server     : " + _options.Server);

            // --- 1. 展開 ---------------------------------------------
            Report(2, "アプリケーションを展開しています");
            StopRunningApp(dir);
            ExtractPayload(dir, cancel, (done, total) =>
                Progress?.Invoke(2 + (int)(48.0 * done / Math.Max(1, total)), "アプリケーションを展開しています"));
            EnsureSettings(dir, _options.Server);
            foreach (var sub in new[] { "receipts", "export" })
                Directory.CreateDirectory(Path.Combine(dir, sub));
            WriteUninstaller(dir);
            Write("展開しました。");
            cancel.ThrowIfCancellationRequested();

            // --- 2. SQL Server ----------------------------------------
            Report(52, "SQL Server を確認しています");
            var sqlReady = PrepareSqlServer(dir);
            cancel.ThrowIfCancellationRequested();

            // --- 3. データベース --------------------------------------
            Report(70, "データベースを準備しています");
            if (sqlReady) PrepareDatabase(dir);
            else
            {
                _partial = true;
                Write("SQL Server が使えないため、データベースの作成を飛ばしました。");
                Write($"後から {Path.Combine(dir, DbSetupExe)} --demo を実行してください。");
            }
            cancel.ThrowIfCancellationRequested();

            // --- 4. ショートカット ------------------------------------
            Report(92, "ショートカットを作成しています");
            CreateShortcuts(dir);

            // --- 5. 登録 ----------------------------------------------
            Report(96, "「アプリと機能」に登録しています");
            RegisterUninstall(dir);

            Progress?.Invoke(100, _partial ? "一部の手順が完了していません" : "インストールが完了しました");
            Write("");
            Write(_partial ? "一部の手順が完了していません。上のログを確認してください。" : "インストールが完了しました。");
            return _partial ? SetupOutcome.Partial : SetupOutcome.Succeeded;
        }
        catch (OperationCanceledException)
        {
            Write("取り消しました。");
            return SetupOutcome.Canceled;
        }
        catch (Exception ex)
        {
            Write("");
            Write("[エラー] " + ex.Message);
            return SetupOutcome.Failed;
        }
    }

    /*================================================================
     * 1. 展開
     *==============================================================*/

    /// <summary>
    /// 起動中のアプリがあると DLL を上書きできないため、インストール先から動いているものだけ止める。
    /// (画面ではその前に確認を出している)
    /// </summary>
    private void StopRunningApp(string dir)
    {
        foreach (var name in new[] { "ExpenseAccounting.App", "ExpenseAccounting.EdiRunner" })
        {
            foreach (var p in Process.GetProcessesByName(name))
            {
                try
                {
                    var path = p.MainModule?.FileName ?? "";
                    if (!path.StartsWith(dir, StringComparison.OrdinalIgnoreCase)) continue;
                    Write("起動中のため終了します : " + path);
                    p.Kill();
                    p.WaitForExit(5000);
                }
                catch
                {
                    // 別の利用者のプロセスなどは触れない
                }
                finally
                {
                    p.Dispose();
                }
            }
        }
    }

    /// <summary>インストール先で起動中の本体があるか (画面で確認を出すため)。</summary>
    public static bool IsAppRunning(string installDir)
    {
        var dir = Path.GetFullPath(installDir);
        foreach (var p in Process.GetProcessesByName("ExpenseAccounting.App"))
        {
            try
            {
                if ((p.MainModule?.FileName ?? "").StartsWith(dir, StringComparison.OrdinalIgnoreCase)) return true;
            }
            catch
            {
                // 権限の無いプロセスは無視
            }
            finally
            {
                p.Dispose();
            }
        }
        return false;
    }

    /// <summary>
    /// 配布物をインストール先へ展開する。
    ///   - 既に appsettings.json があれば上書きしない (接続先・Entra ID・メールの設定を守る)
    ///   - インストール先の外へ出るパス (..\ を含む項目) は書かない
    /// </summary>
    public void ExtractPayload(string dir, CancellationToken cancel, Action<int, int>? onEntry = null)
    {
        using (var stream = _openPayload())
        {
            if (stream is null)
                throw new InvalidOperationException(
                    "インストーラーに配布物が含まれていません。build-setup.cmd で作り直してください。");

            using (var zip = new ZipArchive(stream, ZipArchiveMode.Read))
            {
                Directory.CreateDirectory(dir);
                var root = Path.GetFullPath(dir).TrimEnd('\\') + "\\";
                var keepSettings = File.Exists(Path.Combine(dir, SettingsFile));
                if (keepSettings) Write("既存の appsettings.json を引き継ぎます。");

                var files = zip.Entries.Where(e => !string.IsNullOrEmpty(e.Name)).ToList();
                var done = 0;
                foreach (var entry in files)
                {
                    cancel.ThrowIfCancellationRequested();

                    var target = Path.GetFullPath(Path.Combine(dir, entry.FullName.Replace('/', '\\')));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("配布物に不正なパスが含まれています : " + entry.FullName);

                    var isSettings = string.Equals(entry.FullName, SettingsFile, StringComparison.OrdinalIgnoreCase);
                    if (!(isSettings && keepSettings))
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                        if (File.Exists(target)) File.SetAttributes(target, FileAttributes.Normal);
                        entry.ExtractToFile(target, overwrite: true);
                    }

                    done++;
                    onEntry?.Invoke(done, files.Count);
                }
                Write($"{files.Count} 個のファイルを展開しました。");
            }
        }
    }

    /// <summary>
    /// 接続先が既定 (.\SQLEXPRESS) 以外なら、appsettings.json に接続文字列を書いておく。
    /// 既存の設定ファイルがあるときは何もしない。既定のときもアプリが初回起動時に作るので書かない。
    /// </summary>
    public static bool EnsureSettings(string dir, string server)
    {
        var path = Path.Combine(dir, SettingsFile);
        if (File.Exists(path)) return false;
        if (new SetupOptions { Server = server }.IsLocalExpress) return false;

        File.WriteAllText(path, BuildSettingsJson(server), new UTF8Encoding(false));
        return true;
    }

    /// <summary>接続先だけを持つ appsettings.json。残りの項目はアプリが初回起動時に補う。</summary>
    public static string BuildSettingsJson(string server)
    {
        var cs = "Server=" + server.Trim() + ";Database=ExpenseAccountingDb;Integrated Security=True;TrustServerCertificate=True;Encrypt=False;";
        return "{\r\n  \"connectionString\": \"" + JsonEscape(cs) + "\",\r\n  \"controlDatabase\": \"ExpenseAccountingCtlDb\"\r\n}\r\n";
    }

    private static string JsonEscape(string s) => s.Replace("\\", "\\\\").Replace("\"", "\\\"");

    /*================================================================
     * 2. SQL Server
     *==============================================================*/

    /// <returns>データベースの作成に進めるか。</returns>
    private bool PrepareSqlServer(string dir)
    {
        if (!_options.IsLocalExpress)
        {
            Write("指定のインスタンス (" + _options.Server + ") を使います。サービスの確認は行いません。");
            return true;
        }

        var state = SetupEnvironment.GetSqlServiceState();
        Write("SQLEXPRESS : " + SetupEnvironment.Describe(state));

        if (state == SqlServiceState.Running || state == SqlServiceState.Unknown) return true;

        if (state == SqlServiceState.Stopped)
        {
            Write("サービスを開始します (管理者の確認が出ます)。");
            var rc = RunElevated("cmd.exe", "/c net start " + SetupEnvironment.SqlServiceName);
            var after = SetupEnvironment.GetSqlServiceState();
            if (after == SqlServiceState.Running) { Write("開始しました。"); return true; }
            Write($"開始できませんでした (終了コード {rc})。サービスの管理画面から SQL Server (SQLEXPRESS) を開始してください。");
            return false;
        }

        // 未導入
        if (!_options.InstallSqlServer)
        {
            Write("SQL Server の導入は指定されていません。");
            Write("後で " + Path.Combine(dir, @"db\install-sqlexpress.cmd") + " を管理者として実行してください。");
            return false;
        }

        var script = Path.Combine(dir, @"db\install-sqlexpress.cmd");
        if (!File.Exists(script))
        {
            Write("導入スクリプトが見つかりません : " + script);
            return false;
        }

        Progress?.Invoke(55, "SQL Server 2022 Express を導入しています (10 分ほどかかります)");
        Write("SQL Server 2022 Express を導入します。管理者の確認画面が出ます。");
        Write("ダウンロード (約 300MB) を含めて 10 分ほどかかります。別の黒い画面に進み具合が出ます。");

        var code = RunElevated(script, "");
        if (code == int.MinValue)
        {
            Write("管理者の確認で取り消されたため、導入しませんでした。");
            return false;
        }

        var installed = SetupEnvironment.GetSqlServiceState();
        if (installed == SqlServiceState.Running)
        {
            Write("SQL Server を導入しました。");
            return true;
        }

        Write($"導入に失敗しました (終了コード {code})。ログ : " + Path.Combine(dir, @"db\_setup\install.log"));
        return false;
    }

    /// <summary>管理者として実行して終了を待つ。確認で取り消されたら int.MinValue。</summary>
    private static int RunElevated(string file, string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo(file, arguments)
            {
                UseShellExecute = true,
                Verb = "runas",
                WorkingDirectory = Path.GetDirectoryName(file) is { Length: > 0 } d ? d : Environment.CurrentDirectory,
            };
            using (var p = Process.Start(psi)!)
            {
                p.WaitForExit();
                return p.ExitCode;
            }
        }
        catch (System.ComponentModel.Win32Exception ex) when (ex.NativeErrorCode == 1223)
        {
            return int.MinValue;   // ERROR_CANCELLED : UAC で「いいえ」
        }
    }

    /*================================================================
     * 3. データベース
     *==============================================================*/

    /// <summary>DbSetup --status の終了コード。</summary>
    public enum DbStatus
    {
        Ready = 0,
        Unreachable = 2,
        Missing = 3,
    }

    private void PrepareDatabase(string dir)
    {
        var exe = Path.Combine(dir, DbSetupExe);
        if (!File.Exists(exe))
        {
            Write(DbSetupExe + " が見つかりません。");
            _partial = true;
            return;
        }

        var serverArg = _options.IsLocalExpress ? "" : " --server \"" + _options.Server + "\"";

        var status = RunDbSetup(exe, "--status" + serverArg, echo: false);
        if (status == (int)DbStatus.Unreachable)
        {
            Write("SQL Server へ接続できません。インスタンス名とサービスの状態を確認してください。");
            _partial = true;
            return;
        }

        if (status == (int)DbStatus.Ready && !_options.Reinitialize)
        {
            Write("データベースは作成済みです (統制 + 会社ごと)。そのまま使います。");
            return;
        }

        Write(status == (int)DbStatus.Ready
            ? "指定によりデータベースを作り直します (既存のデータは消えます)。"
            : "データベースを作成します (統制データベース + 登録された会社ごと)。");

        var progressArgs = (_options.WithDemo ? "--demo" : "") + serverArg;
        var code = RunDbSetup(exe, progressArgs.Trim(), echo: true);
        if (code != 0)
        {
            Write($"データベースの作成に失敗しました (終了コード {code})。");
            _partial = true;
            return;
        }

        if (RunDbSetup(exe, "--status" + serverArg, echo: false) != (int)DbStatus.Ready)
        {
            Write("会社ごとのデータベースが揃っていません。上のログを確認してください。");
            _partial = true;
            return;
        }

        Write("データベースを作成しました。");
    }

    /// <summary>DbSetup を動かし、出力をログへ流す。終了コードを返す。</summary>
    private int RunDbSetup(string exe, string arguments, bool echo)
    {
        var psi = new ProcessStartInfo(exe, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = Encoding.UTF8,   // DbSetup は UTF-8 で出力する
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(exe)!,
        };

        using (var p = new Process { StartInfo = psi })
        {
            var tick = 0;
            DataReceivedEventHandler handler = (_, e) =>
            {
                if (e.Data is null || !echo) return;
                Write("  " + e.Data);
                // 作成中は出力の行数でゆっくり進める (70 → 90)
                var n = Interlocked.Increment(ref tick);
                Progress?.Invoke(Math.Min(90, 72 + n / 12), "データベースを作成しています");
            };
            p.OutputDataReceived += handler;
            p.ErrorDataReceived += handler;
            p.Start();
            p.BeginOutputReadLine();
            p.BeginErrorReadLine();
            p.WaitForExit();
            return p.ExitCode;
        }
    }

    /*================================================================
     * 4. ショートカット
     *==============================================================*/

    public static string DesktopLinkPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), AppName + ".lnk");

    public static string StartMenuDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), AppName);

    private void CreateShortcuts(string dir)
    {
        var exe = Path.Combine(dir, AppExe);
        if (_options.DesktopShortcut)
        {
            CreateShortcut(DesktopLinkPath, exe, dir, AppName, exe + ",0");
            Write("デスクトップ : " + DesktopLinkPath);
        }

        if (_options.StartMenuShortcut)
        {
            Directory.CreateDirectory(StartMenuDir);
            CreateShortcut(Path.Combine(StartMenuDir, AppName + ".lnk"), exe, dir, AppName, exe + ",0");
            CreateShortcut(Path.Combine(StartMenuDir, AppName + " のアンインストール.lnk"),
                Path.Combine(dir, "uninstall.cmd"), dir, AppName + " を削除します", null);
            Write("スタートメニュー : " + StartMenuDir);
        }

        if (!_options.DesktopShortcut && !_options.StartMenuShortcut) Write("ショートカットは作成しません。");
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
     * 5. アンインストーラーと「アプリと機能」
     *==============================================================*/

    /// <summary>uninstall.cmd を置く (uninstall.ps1 は配布物に入っている)。</summary>
    public static void WriteUninstaller(string dir)
    {
        // cmd.exe は既定で CP932 として読むため、その文字コードで書く
        var text = BuildUninstallCmd();
        File.WriteAllText(Path.Combine(dir, "uninstall.cmd"), text, GetCp932());
    }

    public static string BuildUninstallCmd() =>
        "@echo off\r\n"
        + "powershell -NoProfile -ExecutionPolicy Bypass -File \"%~dp0uninstall.ps1\"\r\n";

    private static Encoding GetCp932()
    {
#if NETFRAMEWORK
        return Encoding.GetEncoding(932);
#else
        // .NET 10 (テスト) では追加のコードページ登録が要る。中身は ASCII だけなので UTF-8 と同じ
        return new UTF8Encoding(false);
#endif
    }

    /// <summary>「アプリと機能」に載せる値。</summary>
    public static Dictionary<string, object> BuildUninstallValues(string dir, long estimatedKb)
    {
        return new Dictionary<string, object>
        {
            ["DisplayName"] = AppName,
            ["DisplayVersion"] = Version,
            ["Publisher"] = Publisher,
            ["InstallLocation"] = dir,
            ["DisplayIcon"] = Path.Combine(dir, AppExe) + ",0",
            ["UninstallString"] = "\"" + Path.Combine(dir, "uninstall.cmd") + "\"",
            ["InstallDate"] = DateTime.Today.ToString("yyyyMMdd"),
            ["EstimatedSize"] = (int)Math.Min(int.MaxValue, estimatedKb),
            ["NoModify"] = 1,
            ["NoRepair"] = 1,
        };
    }

    /// <summary>利用者ごとのインストールなので HKCU に登録する (管理者権限は要らない)。</summary>
    private void RegisterUninstall(string dir)
    {
        long kb = 0;
        try
        {
            kb = new DirectoryInfo(dir).EnumerateFiles("*", SearchOption.AllDirectories).Sum(f => f.Length) / 1024;
        }
        catch
        {
            // サイズは目安なので取れなくてもよい
        }

        using (var key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + UninstallKeyName))
        {
            foreach (var kv in BuildUninstallValues(dir, kb))
            {
                if (kv.Value is int i) key.SetValue(kv.Key, i, RegistryValueKind.DWord);
                else key.SetValue(kv.Key, kv.Value.ToString()!, RegistryValueKind.String);
            }
        }
        Write("登録しました (設定 → アプリ → インストールされているアプリ から削除できます)。");
    }

    /*================================================================
     * 起動
     *==============================================================*/

    public static void LaunchApp(string installDir)
    {
        var exe = Path.Combine(Path.GetFullPath(installDir), AppExe);
        if (!File.Exists(exe)) return;
        Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe)! });
    }
}
