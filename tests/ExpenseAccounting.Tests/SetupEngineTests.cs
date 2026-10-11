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
     * 3 つの版 (コンポーネント)
     *==============================================================*/

    [Theory]
    [InlineData("core/ExpenseAccounting.App.exe", "core", @"ExpenseAccounting.App.exe")]
    [InlineData("core/db/01_schema.sql", "core", @"db\01_schema.sql")]
    [InlineData("aspnet/ExpenseAccounting.Web.exe", "aspnet", @"aspnet\ExpenseAccounting.Web.exe")]
    [InlineData("react/server/src/index.js", "react", @"react\server\src\index.js")]
    [InlineData(@"react\node\node.exe", "react", @"react\node\node.exe")]
    [InlineData("README.md", "core", "README.md")]                     // フォルダ分けする前の配布物
    [InlineData("db/01_schema.sql", "core", @"db\01_schema.sql")]
    public void 配布物の項目をコンポーネントとインストール先に振り分ける(string entry, string component, string relative)
    {
        var (c, r) = SetupEngine.MapEntry(entry);
        Assert.Equal(component, c);
        Assert.Equal(relative, r);
    }

    [Fact]
    public void 選んだ版だけを展開する()
    {
        var zip = Zip(("core/ExpenseAccounting.App.exe", "forms"), ("aspnet/ExpenseAccounting.Web.exe", "web"),
                      ("react/server/src/index.js", "node"), ("react/node/node.exe", "node.exe"));

        new SetupEngine(new SetupOptions { InstallDir = _dir, InstallAspNet = false, InstallReact = true }, zip)
            .ExtractPayload(_dir, CancellationToken.None);

        Assert.True(File.Exists(Path.Combine(_dir, "ExpenseAccounting.App.exe")));
        Assert.False(Directory.Exists(Path.Combine(_dir, "aspnet")));
        Assert.Equal("node", File.ReadAllText(Path.Combine(_dir, "react", "server", "src", "index.js")));
        Assert.True(File.Exists(Path.Combine(_dir, "react", "node", "node.exe")));
    }

    [Fact]
    public void 各版の設定ファイルは引き継ぐ()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "aspnet"));
        Directory.CreateDirectory(Path.Combine(_dir, "react", "server"));
        File.WriteAllText(Path.Combine(_dir, "aspnet", "appsettings.json"), "利用者の ASP.NET 版の設定");
        File.WriteAllText(Path.Combine(_dir, "react", "server", "config.json"), "利用者のブラウザ版の設定");

        new SetupEngine(new SetupOptions { InstallDir = _dir },
                Zip(("aspnet/appsettings.json", "雛形"), ("aspnet/ExpenseAccounting.Web.exe", "web"), ("react/server/config.json", "雛形")))
            .ExtractPayload(_dir, CancellationToken.None);

        Assert.Equal("利用者の ASP.NET 版の設定", File.ReadAllText(Path.Combine(_dir, "aspnet", "appsettings.json")));
        Assert.Equal("利用者のブラウザ版の設定", File.ReadAllText(Path.Combine(_dir, "react", "server", "config.json")));
        Assert.Equal("web", File.ReadAllText(Path.Combine(_dir, "aspnet", "ExpenseAccounting.Web.exe")));
    }

    [Fact]
    public void 版を選ぶ引数とショートカット()
    {
        var o = SetupOptions.Parse(new[] { "--no-aspnet", "--no-odbc" });
        Assert.False(o.InstallAspNet);
        Assert.True(o.InstallReact);
        Assert.False(o.InstallOdbc);
        Assert.Equal(new[] { "Windows フォーム版", "ブラウザ版 (React + Node.js)" }, SetupEngine.ComponentNames(o));

        var all = SetupEngine.ShortcutTargets(@"C:\WK", new SetupOptions());
        Assert.Equal(new[] { SetupEngine.AppName, SetupEngine.AspNetLinkName, SetupEngine.ReactLinkName }, all.Select(t => t.Name));
        Assert.Equal(@"C:\WK\ExpenseAccounting.App.exe", all[0].Target);
        Assert.Equal(@"C:\WK\aspnet\start.cmd", all[1].Target);
        Assert.Equal(@"C:\WK\react", all[2].WorkDir);
        Assert.Single(SetupEngine.ShortcutTargets(@"C:\WK", new SetupOptions { InstallAspNet = false, InstallReact = false }));
    }

    [Fact]
    public void ASPNET版の雛形の接続先を差し替える()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "aspnet"));
        var path = Path.Combine(_dir, "aspnet", "appsettings.json");
        File.Copy(Path.Combine(RepoRoot, "installer", "templates", "aspnet.appsettings.json"), path);

        Assert.False(SetupEngine.ApplyAspNetServer(_dir, @".\SQLEXPRESS"));
        Assert.True(SetupEngine.ApplyAspNetServer(_dir, @"SRV01\PROD"));

        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(path));
        Assert.StartsWith(@"Server=SRV01\PROD;Database=ExpenseAccountingDb;",
            doc.RootElement.GetProperty("kikan").GetProperty("connectionString").GetString());
    }

    [Fact]
    public void ブラウザ版の設定は別のインスタンスのときだけ書く()
    {
        Directory.CreateDirectory(Path.Combine(_dir, "react", "server"));
        Assert.False(SetupEngine.EnsureReactConfig(_dir, @".\SQLEXPRESS"));
        Assert.True(SetupEngine.EnsureReactConfig(_dir, @"SRV01\PROD"));

        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(Path.Combine(_dir, "react", "server", "config.json")));
        Assert.Equal(@"SRV01\PROD", doc.RootElement.GetProperty("sqlServer").GetString());
        Assert.False(SetupEngine.EnsureReactConfig(_dir, @"OTHER\X"));
    }

    [Theory]
    [InlineData("ODBC Driver 17 for SQL Server", true)]
    [InlineData("ODBC Driver 18 for SQL Server", true)]
    [InlineData("SQL Server", false)]
    [InlineData("ODBC Driver 13 for SQL Server", false)]
    [InlineData("Microsoft Access Driver (*.mdb, *.accdb)", false)]
    public void ブラウザ版が使えるODBCドライバー(string name, bool usable)
    {
        Assert.Equal(usable, SetupEngine.IsUsableOdbcDriver(name));
    }

    [Fact]
    public void 配布するASPNET版の設定にシークレットを入れない()
    {
        var json = File.ReadAllText(Path.Combine(RepoRoot, "installer", "templates", "aspnet.appsettings.json"));
        using var doc = System.Text.Json.JsonDocument.Parse(json);
        var kikan = doc.RootElement.GetProperty("kikan");
        Assert.False(kikan.GetProperty("entraId").GetProperty("enabled").GetBoolean());
        Assert.Equal("", kikan.GetProperty("entraId").GetProperty("tenantId").GetString());
        Assert.Equal("", doc.RootElement.GetProperty("web").GetProperty("entraClientSecret").GetString());
        Assert.Equal("", kikan.GetProperty("smtp").GetProperty("password").GetString());
        Assert.DoesNotMatch(@"8Q~", json);

        var script = File.ReadAllText(Path.Combine(RepoRoot, "installer", "build-setup.ps1"));
        Assert.Contains("aspnet.appsettings.json", script);
        Assert.Contains("'keys'", script);
        Assert.Contains("config.json", script);
    }

    [Fact]
    public void 起動用のcmdはCRLFでUTF8に切り替えてから日本語を出す()
    {
        foreach (var name in new[] { "aspnet.start.cmd", "react.start.cmd" })
        {
            var bytes = File.ReadAllBytes(Path.Combine(RepoRoot, "installer", "templates", name));
            var text = Encoding.UTF8.GetString(bytes);
            Assert.DoesNotContain("\n", text.Replace("\r\n", ""));
            Assert.True(text.IndexOf("chcp 65001", StringComparison.Ordinal) < text.IndexOf("title", StringComparison.Ordinal), name);
        }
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
        Assert.Contains("Remove-Item $coreSettings", script);
        Assert.Contains("@('_setup')", script);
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
