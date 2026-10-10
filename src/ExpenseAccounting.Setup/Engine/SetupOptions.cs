using System;
using System.Collections.Generic;
using System.IO;

namespace ExpenseAccounting.Setup.Engine;

/// <summary>
/// インストールの指定。画面 (ウィザード) とコマンドライン (/S) のどちらからも同じものを作る。
///
/// このフォルダ (Engine) のコードは .NET Framework 4.8 (インストーラー本体) と
/// .NET 10 (テスト) の両方でコンパイルする。record や新しい API は使わない。
/// </summary>
public sealed class SetupOptions
{
    public const string DefaultServer = @".\SQLEXPRESS";

    /// <summary>インストール先。既定は %LOCALAPPDATA%\Programs\WorkflowKikan (昇格不要)。</summary>
    public string InstallDir { get; set; } = DefaultInstallDir;

    /// <summary>SQL Server のインスタンス名。</summary>
    public string Server { get; set; } = DefaultServer;

    /// <summary>デモデータを投入する (新しくデータベースを作るときだけ効く)。</summary>
    public bool WithDemo { get; set; } = true;

    /// <summary>作成済みのデータベースを作り直す (既存のデータは消える)。</summary>
    public bool Reinitialize { get; set; }

    /// <summary>SQL Server が無ければ導入する (管理者の確認が出る)。</summary>
    public bool InstallSqlServer { get; set; } = true;

    /// <summary>ASP.NET 版 (ブラウザで使う・http://localhost:5190) を入れる。</summary>
    public bool InstallAspNet { get; set; } = true;

    /// <summary>ブラウザ版 (React + Node.js・http://localhost:5180) を入れる。Node.js は同梱。</summary>
    public bool InstallReact { get; set; } = true;

    /// <summary>ブラウザ版が使う ODBC Driver for SQL Server が無ければ winget で入れる。</summary>
    public bool InstallOdbc { get; set; } = true;

    public bool DesktopShortcut { get; set; } = true;
    public bool StartMenuShortcut { get; set; } = true;

    /// <summary>確認を出さずに進める (/S)。</summary>
    public bool Silent { get; set; }

    /// <summary>終わったらアプリを起動する。</summary>
    public bool LaunchAfter { get; set; }

    public static string DefaultInstallDir =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "WorkflowKikan");

    /// <summary>既定のインスタンス (このPCの SQLEXPRESS) を使うか。サービスの確認・導入はこのときだけ行う。</summary>
    public bool IsLocalExpress =>
        string.Equals(Normalize(Server), Normalize(DefaultServer), StringComparison.OrdinalIgnoreCase);

    private static string Normalize(string server)
    {
        var s = (server ?? "").Trim();
        foreach (var prefix in new[] { "localhost\\", "(local)\\", "127.0.0.1\\", Environment.MachineName + "\\" })
        {
            if (s.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                return ".\\" + s.Substring(prefix.Length);
        }
        return s;
    }

    /// <summary>
    /// コマンドラインを読む。
    ///   /S または --silent      確認なしで進める
    ///   --dir &lt;パス&gt;          インストール先
    ///   --server &lt;名前&gt;       SQL Server のインスタンス
    ///   --demo / --no-demo      デモデータの投入
    ///   --reinit                データベースを作り直す
    ///   --no-sql                SQL Server を導入しない
    ///   --no-aspnet             ASP.NET 版を入れない
    ///   --no-react              ブラウザ版 (React + Node.js) を入れない
    ///   --no-odbc               ODBC Driver を入れない
    ///   --no-shortcut           ショートカットを作らない
    ///   --launch                終わったら起動する
    /// </summary>
    public static SetupOptions Parse(IList<string> args)
    {
        var o = new SetupOptions();
        for (var i = 0; i < args.Count; i++)
        {
            var a = args[i];
            string Next()
            {
                if (i + 1 >= args.Count) throw new ArgumentException(a + " の後ろに値を指定してください。");
                return args[++i];
            }

            switch (a.ToLowerInvariant())
            {
                case "/s":
                case "-s":
                case "--silent": o.Silent = true; break;
                case "--dir": o.InstallDir = Next(); break;
                case "--server": o.Server = Next(); break;
                case "--demo": o.WithDemo = true; break;
                case "--no-demo": o.WithDemo = false; break;
                case "--reinit": o.Reinitialize = true; break;
                case "--no-sql": o.InstallSqlServer = false; break;
                case "--no-aspnet": o.InstallAspNet = false; break;
                case "--no-react": o.InstallReact = false; break;
                case "--no-odbc": o.InstallOdbc = false; break;
                case "--no-shortcut": o.DesktopShortcut = false; o.StartMenuShortcut = false; break;
                case "--launch": o.LaunchAfter = true; break;
                default: throw new ArgumentException("不明な指定です : " + a);
            }
        }
        return o;
    }

    /// <summary>入力の誤りを返す。問題が無ければ null。</summary>
    public string? Validate()
    {
        if (string.IsNullOrWhiteSpace(InstallDir)) return "インストール先を入力してください。";

        string full;
        try
        {
            full = Path.GetFullPath(InstallDir);
        }
        catch (Exception ex)
        {
            return "インストール先のパスが正しくありません : " + ex.Message;
        }

        if (!Path.IsPathRooted(InstallDir)) return "インストール先はドライブから始まる絶対パスで指定してください。";

        var root = Path.GetPathRoot(full) ?? "";
        if (string.Equals(full.TrimEnd('\\'), root.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
            return "ドライブの直下には入れられません。フォルダを指定してください。";

        // 書き込み権限が要る (appsettings.json・証憑・出力ファイルをアプリが書く) ため、Program Files は避ける
        foreach (var protectedDir in new[]
                 {
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
                     Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
                     Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                 })
        {
            if (string.IsNullOrEmpty(protectedDir)) continue;
            if (full.StartsWith(protectedDir.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)
                || string.Equals(full.TrimEnd('\\'), protectedDir.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                return "このフォルダはアプリが設定や証憑を書き込めないため使えません : " + protectedDir;
        }

        if (string.IsNullOrWhiteSpace(Server)) return "SQL Server のインスタンス名を入力してください。";
        return null;
    }
}
