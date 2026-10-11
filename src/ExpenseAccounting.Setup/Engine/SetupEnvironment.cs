using System;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace ExpenseAccounting.Setup.Engine;

/// <summary>SQL Server (SQLEXPRESS) のサービスの状態。</summary>
public enum SqlServiceState
{
    NotInstalled,
    Stopped,
    Running,
    Unknown,
}

/// <summary>インストール前の環境の確認。画面の「環境の確認」と本体の両方で使う。</summary>
public static class SetupEnvironment
{
    public const string SqlServiceName = "MSSQL$SQLEXPRESS";

    /// <summary>アプリ本体 (ランタイム同梱) と DB スクリプトに要る空き容量の目安。</summary>
    public const long RequiredBytes = 600L * 1024 * 1024;

    /// <summary>ASP.NET 版 (ランタイム同梱) の空き容量の目安。</summary>
    public const long AspNetBytes = 250L * 1024 * 1024;

    /// <summary>ブラウザ版 (Node.js 同梱) の空き容量の目安。</summary>
    public const long ReactBytes = 150L * 1024 * 1024;

    /// <summary>SQL Server を新しく入れるときに追加で要る空き容量の目安 (導入メディア込み)。</summary>
    public const long SqlServerBytes = 2500L * 1024 * 1024;

    public static SqlServiceState GetSqlServiceState()
    {
        try
        {
            using (var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + SqlServiceName))
            {
                if (key is null) return SqlServiceState.NotInstalled;
            }

            var output = Run("sc.exe", "query " + SqlServiceName, Encoding.Default, out var exitCode);
            if (exitCode != 0) return SqlServiceState.Unknown;
            return ParseScState(output);
        }
        catch
        {
            return SqlServiceState.Unknown;
        }
    }

    /// <summary>
    /// sc query の出力から状態を読む。
    /// 表示言語によって状態名の訳が変わるため、「STATE : 4 RUNNING」の数字だけを見る (1=停止 / 4=実行中)。
    /// </summary>
    public static SqlServiceState ParseScState(string output)
    {
        foreach (var line in (output ?? "").Split('\n'))
        {
            if (line.IndexOf("STATE", StringComparison.OrdinalIgnoreCase) < 0) continue;
            var m = Regex.Match(line, @":\s*(\d+)");
            if (!m.Success) continue;
            switch (m.Groups[1].Value)
            {
                case "4": return SqlServiceState.Running;
                case "1": return SqlServiceState.Stopped;
                default: return SqlServiceState.Unknown;   // 開始中・停止中など
            }
        }
        return SqlServiceState.Unknown;
    }

    public static string Describe(SqlServiceState state)
    {
        switch (state)
        {
            case SqlServiceState.Running: return "動作しています";
            case SqlServiceState.Stopped: return "停止しています (インストール時に開始します)";
            case SqlServiceState.NotInstalled: return "見つかりません";
            default: return "状態を確認できません";
        }
    }

    /// <summary>
    /// Windows の名前とビルド番号。Environment.OSVersion は互換モードで 6.2 を返すことがあるため、レジストリから読む。
    /// (ProductName は Windows 11 でも "Windows 10" のままなので、ビルド 22000 以上を 11 とみなす)
    /// </summary>
    public static string DescribeWindows()
    {
        try
        {
            using (var key = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
            {
                var build = int.TryParse(key?.GetValue("CurrentBuildNumber") as string, out var b) ? b : 0;
                var edition = key?.GetValue("EditionID") as string ?? "";
                var name = build >= 22000 ? "Windows 11" : build >= 10240 ? "Windows 10" : "Windows";
                return (name + " " + edition).Trim() + (build > 0 ? " (ビルド " + build + ")" : "");
            }
        }
        catch
        {
            return "Windows";
        }
    }

    /// <summary>インストール先のドライブの空き容量 (取れなければ -1)。</summary>
    public static long GetFreeBytes(string installDir)
    {
        try
        {
            var root = Path.GetPathRoot(Path.GetFullPath(installDir));
            if (string.IsNullOrEmpty(root)) return -1;
            return new DriveInfo(root).AvailableFreeSpace;
        }
        catch
        {
            return -1;
        }
    }

    /// <summary>以前のインストールがあるか (本体の実行ファイルで判定)。</summary>
    public static bool IsInstalled(string installDir) =>
        File.Exists(Path.Combine(installDir, SetupEngine.AppExe));

    public static string FormatBytes(long bytes)
    {
        if (bytes < 0) return "-";
        if (bytes >= 1024L * 1024 * 1024) return (bytes / 1024d / 1024 / 1024).ToString("0.0") + " GB";
        return (bytes / 1024d / 1024).ToString("0") + " MB";
    }

    internal static string Run(string file, string arguments, Encoding encoding, out int exitCode)
    {
        var psi = new ProcessStartInfo(file, arguments)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            StandardOutputEncoding = encoding,
            StandardErrorEncoding = encoding,
        };
        using (var p = Process.Start(psi)!)
        {
            var stdout = p.StandardOutput.ReadToEnd();
            var stderr = p.StandardError.ReadToEnd();
            p.WaitForExit();
            exitCode = p.ExitCode;
            return stdout + stderr;
        }
    }
}
