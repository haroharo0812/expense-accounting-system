using System.Runtime.CompilerServices;
using ExpenseAccounting.Core.Data;
using Microsoft.Data.SqlClient;

namespace ExpenseAccounting.Tests;

/// <summary>
/// テストが使うデータベース。
///
/// 環境変数 KIKAN_CS_TESTDB に名前 (例: ExpenseAccountingDb_CsTest_G1a) を入れて実行すると、
/// 本番 (ExpenseAccountingDb・子会社 3 社・統制 DB) をバックアップから複製し、
/// すべてのテストをその複製に向ける (本番のデータを書き換えないため)。
///   本体   : &lt;名前&gt;
///   子会社 : &lt;名前&gt;_C002 / _C003 / _D004
///   統制   : &lt;名前&gt;_Ctl (m_company の DatabaseName を複製の名前に書き換える)
/// 環境変数が無ければ、これまでどおり本番を使う。
///
/// AppSettings.Load() を使うテストのため、テストの実行フォルダの appsettings.json も複製向けに書き換える。
/// テストが読み込まれた時点 (モジュール初期化子) で準備する。
/// </summary>
public static class TestDatabases
{
    private const string Production = "ExpenseAccountingDb";
    private const string ProductionControl = "ExpenseAccountingCtlDb";

    public const string Server =
        @"Server=.\SQLEXPRESS;Integrated Security=True;TrustServerCertificate=True;Encrypt=False;Connect Timeout=60;";

    /// <summary>複製の名前 (環境変数)。null なら本番を使う。</summary>
    public static string? CopyName { get; } = Environment.GetEnvironmentVariable("KIKAN_CS_TESTDB") is { Length: > 0 } n ? n : null;

    public static string MainDatabase => CopyName ?? Production;
    public static string ControlDatabase => CopyName is null ? ProductionControl : CopyName + "_Ctl";

    /// <summary>本体のデータベースへの接続文字列 (Connect Timeout=5 は従来のテストと同じ)。</summary>
    public static string ConnectionString => ConnectionStrings.WithDatabase(Server, MainDatabase);
    public static string ControlConnectionString => ConnectionStrings.WithDatabase(Server, ControlDatabase);

    private static bool _prepared;

    [ModuleInitializer]
    internal static void Initialize()
    {
        if (CopyName is null || _prepared) return;
        _prepared = true;
        Prepare();
    }

    private static readonly (string Source, string Suffix)[] Companies =
    {
        ("ExpenseAccountingDb_C002", "_C002"),
        ("ExpenseAccountingDb_C003", "_C003"),
        ("ExpenseAccountingDb_Db_004", "_D004"),
    };

    private static void Prepare()
    {
        SqlConnection.ClearAllPools();
        var master = new Database(ConnectionStrings.WithDatabase(Server, "master"));
        Copy(master, Production, CopyName!);
        foreach (var (src, suffix) in Companies)
        {
            if (master.Scalar("SELECT DB_ID(@N);", ("@N", src)) is null) continue;
            Copy(master, src, CopyName + suffix);
        }
        Copy(master, ProductionControl, CopyName + "_Ctl");

        // 統制 DB の会社一覧を複製の名前に向ける
        var ctl = new Database(ControlConnectionString);
        ctl.Execute("UPDATE dbo.m_company SET DatabaseName = @D WHERE DatabaseName = @S;", ("@D", CopyName), ("@S", Production));
        foreach (var (src, suffix) in Companies)
            ctl.Execute("UPDATE dbo.m_company SET DatabaseName = @D WHERE DatabaseName = @S;", ("@D", CopyName + suffix), ("@S", src));

        // AppSettings.Load() を使うテストのため、実行フォルダの設定を複製向けにする
        var settings = AppSettings.Load();
        settings.ConnectionString = ConnectionStrings.WithDatabase(settings.ConnectionString, CopyName!);
        settings.ControlDatabase = CopyName + "_Ctl";
        settings.Save();
    }

    /// <summary>本番をバックアップ (COPY_ONLY) から複製する。既にあれば作り直す。</summary>
    private static void Copy(Database master, string source, string target)
    {
        var dir = (string)master.Scalar("SELECT CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS NVARCHAR(4000));")!;
        var data = (string)master.Scalar("SELECT CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS NVARCHAR(4000));")!;
        var file = Path.Combine(dir, $"kikan_cs_{target}.bak");
        master.Execute($"BACKUP DATABASE [{source}] TO DISK = @F WITH COPY_ONLY, INIT, FORMAT;", ("@F", file));
        master.Execute($"IF DB_ID(N'{target}') IS NOT NULL BEGIN ALTER DATABASE [{target}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{target}]; END");
        var files = master.Query("RESTORE FILELISTONLY FROM DISK = @F;",
            r => (Logical: r.GetString(r.GetOrdinal("LogicalName")), Type: r.GetString(r.GetOrdinal("Type"))), ("@F", file));
        var moves = string.Join(", ", files.Select((f, i) =>
            $"MOVE N'{f.Logical.Replace("'", "''")}' TO N'{Path.Combine(data, target + (f.Type == "L" ? $"_log{i}.ldf" : $"_{i}.mdf"))}'"));
        master.Execute($"RESTORE DATABASE [{target}] FROM DISK = @F WITH REPLACE, {moves};", ("@F", file));

        // 復元した DB は元の DB の設定を引き継ぐ（AUTO_CLOSE ON の頃のバックアップなら ON のまま）ので、OFF にし直す
        master.Execute($"ALTER DATABASE [{target}] SET AUTO_CLOSE OFF;");
        try { File.Delete(file); } catch { /* SQL Server のフォルダは消せないことがある */ }
    }

    /// <summary>複製をすべて消す (テストの後片付け。手で呼ぶ)。</summary>
    public static void DropCopies()
    {
        if (CopyName is null) return;
        SqlConnection.ClearAllPools();
        var master = new Database(ConnectionStrings.WithDatabase(Server, "master"));
        foreach (var name in new[] { CopyName, CopyName + "_Ctl" }.Concat(Companies.Select(c => CopyName + c.Suffix)))
            master.Execute($"IF DB_ID(N'{name}') IS NOT NULL BEGIN ALTER DATABASE [{name}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{name}]; END");
    }
}
