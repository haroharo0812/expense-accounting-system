using System.IO.Compression;
using System.Text;
using ExpenseAccounting.Core.Services;
using ExpenseAccounting.Setup.Engine;

namespace ExpenseAccounting.Tests;

/// <summary>
/// インストーラー EXE (ExpenseAccounting.Setup) の処理部分。
/// 本体は .NET Framework 4.8 だが、Engine フォルダのファイルはここでも読み込んでコンパイルしている。
/// </summary>
public class SetupEngineTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "wk_setup_test_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { if (Directory.Exists(_dir)) Directory.Delete(_dir, true); } catch { /* 後始末の失敗は無視 */ }
    }

    private static string RepoRoot => Path.GetDirectoryName(CompanyProvisioner.FindScriptsDirectory())!;

    /*================================================================
     * 引数と入力チェック
     *==============================================================*/

    [Fact]
    public void 引数を読める()
    {
        var o = SetupOptions.Parse(new[] { "/S", "--dir", @"D:\Apps\WK", "--server", @"SRV01\PROD", "--no-demo", "--reinit", "--no-sql", "--no-shortcut", "--launch" });

        Assert.True(o.Silent);
        Assert.Equal(@"D:\Apps\WK", o.InstallDir);
        Assert.Equal(@"SRV01\PROD", o.Server);
        Assert.False(o.WithDemo);
        Assert.True(o.Reinitialize);
        Assert.False(o.InstallSqlServer);
        Assert.False(o.DesktopShortcut);
        Assert.False(o.StartMenuShortcut);
        Assert.True(o.LaunchAfter);
    }

    [Fact]
    public void 既定は利用者フォルダにデモ付きで入れる()
    {
        var o = SetupOptions.Parse(Array.Empty<string>());

        Assert.False(o.Silent);
        Assert.EndsWith(@"Programs\WorkflowKikan", o.InstallDir);
        Assert.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), o.InstallDir);
        Assert.True(o.WithDemo);
        Assert.False(o.Reinitialize);
        Assert.True(o.IsLocalExpress);
        Assert.Null(o.Validate());
    }

    [Theory]
    [InlineData("--bogus")]
    [InlineData("--dir")]
    public void 不明な引数や値の無い引数は誤り(string arg)
    {
        Assert.Throws<ArgumentException>(() => SetupOptions.Parse(new[] { arg }));
    }

    [Theory]
    [InlineData(@".\SQLEXPRESS", true)]
    [InlineData(@"localhost\SQLEXPRESS", true)]
    [InlineData(@"(local)\sqlexpress", true)]
    [InlineData(@"SRV01\SQLEXPRESS", false)]
    [InlineData(@".\PROD", false)]
    public void このPCのSQLEXPRESSかを判定する(string server, bool expected)
    {
        Assert.Equal(expected, new SetupOptions { Server = server }.IsLocalExpress);
    }

    [Fact]
    public void ProgramFilesやドライブ直下には入れない()
    {
        var pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        Assert.NotNull(new SetupOptions { InstallDir = Path.Combine(pf, "WorkflowKikan") }.Validate());
        Assert.NotNull(new SetupOptions { InstallDir = @"C:\" }.Validate());
        Assert.NotNull(new SetupOptions { InstallDir = @"relative\dir" }.Validate());
        Assert.NotNull(new SetupOptions { InstallDir = "" }.Validate());
        Assert.NotNull(new SetupOptions { InstallDir = _dir, Server = " " }.Validate());
        Assert.Null(new SetupOptions { InstallDir = _dir }.Validate());
    }

    /*================================================================
     * SQL Server の状態
     *==============================================================*/

    [Fact]
    public void scの出力から状態の数字だけを読む()
    {
        const string running = "SERVICE_NAME: MSSQL$SQLEXPRESS\r\n        TYPE               : 10  WIN32_OWN_PROCESS\r\n        STATE              : 4  RUNNING\r\n";
        const string stopped = "SERVICE_NAME: MSSQL$SQLEXPRESS\r\n        STATE              : 1  STOPPED\r\n";
        const string pending = "        STATE              : 2  START_PENDING\r\n";

        Assert.Equal(SqlServiceState.Running, SetupEnvironment.ParseScState(running));
        Assert.Equal(SqlServiceState.Stopped, SetupEnvironment.ParseScState(stopped));
        Assert.Equal(SqlServiceState.Unknown, SetupEnvironment.ParseScState(pending));
        Assert.Equal(SqlServiceState.Unknown, SetupEnvironment.ParseScState(""));
    }

    [Fact]
    public void 容量の表示()
    {
        Assert.Equal("600 MB", SetupEnvironment.FormatBytes(SetupEnvironment.RequiredBytes));
        Assert.Equal("2.0 GB", SetupEnvironment.FormatBytes(2L * 1024 * 1024 * 1024));
        Assert.Equal("-", SetupEnvironment.FormatBytes(-1));
    }

    /*================================================================
     * 展開
     *==============================================================*/

    private static Func<Stream?> Zip(params (string Name, string Text)[] entries) => () =>
    {
        var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (var (name, text) in entries)
            {
                using var w = new StreamWriter(zip.CreateEntry(name).Open(), new UTF8Encoding(false));
                w.Write(text);
            }
        }
        ms.Position = 0;
        return ms;
    };

    [Fact]
    public void 展開すると階層ごと置かれ_既存の設定ファイルは残る()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(Path.Combine(_dir, "appsettings.json"), "利用者の設定");
        File.WriteAllText(Path.Combine(_dir, "ExpenseAccounting.App.exe"), "旧版");
        File.SetAttributes(Path.Combine(_dir, "ExpenseAccounting.App.exe"), FileAttributes.ReadOnly);

        var engine = new SetupEngine(new SetupOptions { InstallDir = _dir },
            Zip(("ExpenseAccounting.App.exe", "新版"), ("db/01_schema.sql", "CREATE"), ("appsettings.json", "配布物の設定")));
        var progress = new List<(int, int)>();
        engine.ExtractPayload(_dir, CancellationToken.None, (d, t) => progress.Add((d, t)));

        Assert.Equal("新版", File.ReadAllText(Path.Combine(_dir, "ExpenseAccounting.App.exe")));
        Assert.Equal("CREATE", File.ReadAllText(Path.Combine(_dir, "db", "01_schema.sql")));
        Assert.Equal("利用者の設定", File.ReadAllText(Path.Combine(_dir, "appsettings.json")));
        Assert.Equal((3, 3), progress[^1]);
        Assert.True(SetupEnvironment.IsInstalled(_dir));
    }

    [Fact]
    public void 初回は配布物の設定ファイルも置く()
    {
        var engine = new SetupEngine(new SetupOptions { InstallDir = _dir }, Zip(("appsettings.json", "配布物の設定")));
        engine.ExtractPayload(_dir, CancellationToken.None);
        Assert.Equal("配布物の設定", File.ReadAllText(Path.Combine(_dir, "appsettings.json")));
    }

    [Fact]
    public void インストール先の外を指すパスは展開しない()
    {
        var engine = new SetupEngine(new SetupOptions { InstallDir = _dir }, Zip(("../evil.txt", "x")));

        Assert.Throws<InvalidDataException>(() => engine.ExtractPayload(_dir, CancellationToken.None));
        Assert.False(File.Exists(Path.Combine(Path.GetDirectoryName(_dir)!, "evil.txt")));
    }

    [Fact]
    public void 配布物が無いEXEは分かる言葉で止まる()
    {
        var engine = new SetupEngine(new SetupOptions { InstallDir = _dir }, () => null);
        var ex = Assert.Throws<InvalidOperationException>(() => engine.ExtractPayload(_dir, CancellationToken.None));
        Assert.Contains("build-setup.cmd", ex.Message);
    }

    [Fact]
    public void 取り消すと途中で止まる()
    {
        using var cts = new CancellationTokenSource();
        cts.Cancel();
        var engine = new SetupEngine(new SetupOptions { InstallDir = _dir }, Zip(("a.txt", "a")));
        Assert.Throws<OperationCanceledException>(() => engine.ExtractPayload(_dir, cts.Token));
    }

    /*================================================================
     * 設定ファイル
     *==============================================================*/

    [Fact]
    public void 既定のインスタンスなら設定ファイルを書かない()
    {
        Directory.CreateDirectory(_dir);
        Assert.False(SetupEngine.EnsureSettings(_dir, @".\SQLEXPRESS"));
        Assert.False(File.Exists(Path.Combine(_dir, "appsettings.json")));
    }

    [Fact]
    public void 別のインスタンスなら接続先だけを書き_既存は上書きしない()
    {
        Directory.CreateDirectory(_dir);
        Assert.True(SetupEngine.EnsureSettings(_dir, @"SRV01\PROD"));

        var json = File.ReadAllText(Path.Combine(_dir, "appsettings.json"));
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        Assert.StartsWith(@"Server=SRV01\PROD;Database=ExpenseAccountingDb;", doc.RootElement.GetProperty("connectionString").GetString());
        Assert.Equal("ExpenseAccountingCtlDb", doc.RootElement.GetProperty("controlDatabase").GetString());

        Assert.False(SetupEngine.EnsureSettings(_dir, @"OTHER\X"));
        Assert.Contains("SRV01", File.ReadAllText(Path.Combine(_dir, "appsettings.json")));
    }

    [Fact]
    public void 書いた設定ファイルはアプリの設定として読める()
    {
        var json = SetupEngine.BuildSettingsJson(@"SRV01\PROD");
        var s = System.Text.Json.JsonSerializer.Deserialize<ExpenseAccounting.Core.Data.AppSettings>(json)!;
        Assert.Contains(@"SRV01\PROD", s.ConnectionString);
        Assert.Equal("ExpenseAccountingCtlDb", s.ControlDatabase);
    }

    /*================================================================
     * アンインストール
     *==============================================================*/

    [Fact]
    public void アプリと機能に載せる値()
    {
        var v = SetupEngine.BuildUninstallValues(@"C:\Users\x\AppData\Local\Programs\WorkflowKikan", 150_000);

        Assert.Equal("ワークフロー型基幹システム", v["DisplayName"]);
        Assert.Equal("\"C:\\Users\\x\\AppData\\Local\\Programs\\WorkflowKikan\\uninstall.cmd\"", v["UninstallString"]);
        Assert.Equal(@"C:\Users\x\AppData\Local\Programs\WorkflowKikan\ExpenseAccounting.App.exe,0", v["DisplayIcon"]);
        Assert.Equal(150_000, v["EstimatedSize"]);
        Assert.Equal(1, v["NoModify"]);
        Assert.Matches(@"^\d{8}$", (string)v["InstallDate"]);
    }

    [Fact]
    public void アンインストーラーはps1を呼ぶcmd()
    {
        Directory.CreateDirectory(_dir);
        SetupEngine.WriteUninstaller(_dir);
        var text = File.ReadAllText(Path.Combine(_dir, "uninstall.cmd"));
        Assert.Contains("%~dp0uninstall.ps1", text);
        Assert.Contains("\r\n", text);
    }

    [Fact]
    public void アンインストールでアプリと機能の登録も消す()
    {
        var ps1 = File.ReadAllText(Path.Combine(RepoRoot, "installer", "uninstall.ps1"));
        Assert.Contains(@"CurrentVersion\Uninstall\" + SetupEngine.UninstallKeyName, ps1);
    }

    /*================================================================
     * 作成スクリプト
     *==============================================================*/

    [Fact]
    public void 配布物に開発機の設定とSQLServerの導入メディアを入れない()
    {
        var script = File.ReadAllText(Path.Combine(RepoRoot, "installer", "build-setup.ps1"));
        Assert.Contains("appsettings.json", script);
        Assert.Contains("Remove-Item $settings", script);
        Assert.Contains("$_.Name -ne '_setup'", script);
        Assert.Contains("uninstall.ps1", script);
    }

    [Fact]
    public void PowerShellのスクリプトはBOM付きUTF8()
    {
        foreach (var name in new[] { "build-setup.ps1", "uninstall.ps1", "install.ps1" })
        {
            var bytes = File.ReadAllBytes(Path.Combine(RepoRoot, "installer", name));
            Assert.True(bytes.Length > 3 && bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF, name + " に BOM がありません");
        }
    }
}
