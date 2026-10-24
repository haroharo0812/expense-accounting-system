using ExpenseAccounting.Core.Data;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ExpenseAccounting.Web.Tests;

/// <summary>
/// 登録・申請・承認・転記など、データを変える操作を試すための環境。
///
/// 本番 (デモ) のデータベース ExpenseAccountingDb を <b>バックアップして別名で復元した複製</b>
/// (ExpenseAccountingDb_WebTest) に対して Web 版を起動する。本物のデータには一切触れない。
/// 統制データベースは存在しない名前を指定し、「単独のデータベース」として動かす
/// (ログイン画面の会社選択が出ない、従来どおりの動き)。
/// </summary>
public sealed class WorkflowFixture : IDisposable
{
    public const string TestDb = "ExpenseAccountingDb_WebTest";

    public WebApplicationFactory<Program>? Factory { get; }
    public string? SkipReason { get; }

    public string ConnectionString { get; } =
        $@"Server=.\SQLEXPRESS;Database={TestDb};Integrated Security=True;TrustServerCertificate=True;Encrypt=False;Connect Timeout=5;";

    public WorkflowFixture()
    {
        if (!WebFixture.DbAvailable)
        {
            SkipReason = "SQL Server に接続できないためスキップします。";
            return;
        }

        try
        {
            CopyDatabase();
        }
        catch (Exception ex)
        {
            SkipReason = "試験用のデータベースを作れませんでした : " + ex.Message;
            return;
        }

        /* Program は起動時に環境変数から設定を読むので、起動 (CreateClient) の間だけ差し替える */
        var saved = new Dictionary<string, string?>();
        void Set(string k, string v) { saved[k] = Environment.GetEnvironmentVariable(k); Environment.SetEnvironmentVariable(k, v); }

        Set("kikan__connectionString", ConnectionString);
        Set("kikan__controlDatabase", "ExpenseAccountingCtlDb_NoSuch_WebTest");
        Set("web__ediScheduler", "false");
        Set("web__urls", "");
        Set("ASPNETCORE_ENVIRONMENT", "Development");
        try
        {
            Factory = new WebApplicationFactory<Program>();
            using var _ = Factory.CreateClient();
        }
        finally
        {
            foreach (var (k, v) in saved) Environment.SetEnvironmentVariable(k, v);
        }
    }

    /// <summary>デモのデータベースを複製する (毎回作り直すので、試験の順番や回数に左右されない)。</summary>
    private static void CopyDatabase()
    {
        var master = new Database(WebFixture.ConnectionString.Replace("Database=ExpenseAccountingDb", "Database=master"));
        master.Execute($@"
DECLARE @dir nvarchar(400) = CAST(SERVERPROPERTY('InstanceDefaultBackupPath') AS nvarchar(400));
DECLARE @data nvarchar(400) = CAST(SERVERPROPERTY('InstanceDefaultDataPath') AS nvarchar(400));
DECLARE @bak nvarchar(500) = @dir + N'\kikan_webtest.bak';
BACKUP DATABASE ExpenseAccountingDb TO DISK = @bak WITH INIT, COPY_ONLY;
IF DB_ID(N'{TestDb}') IS NOT NULL
BEGIN
    EXEC(N'ALTER DATABASE [{TestDb}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE');
    EXEC(N'DROP DATABASE [{TestDb}]');
END
DECLARE @d nvarchar(200), @l nvarchar(200);
SELECT @d = name FROM sys.master_files WHERE database_id = DB_ID(N'ExpenseAccountingDb') AND type = 0;
SELECT @l = name FROM sys.master_files WHERE database_id = DB_ID(N'ExpenseAccountingDb') AND type = 1;
DECLARE @mdf nvarchar(500) = @data + N'{TestDb}.mdf', @ldf nvarchar(500) = @data + N'{TestDb}_log.ldf';
RESTORE DATABASE [{TestDb}] FROM DISK = @bak WITH MOVE @d TO @mdf, MOVE @l TO @ldf;
-- 復元した DB は元の DB の設定（AUTO_CLOSE ON など）を引き継ぐので、OFF にし直す
ALTER DATABASE [{TestDb}] SET AUTO_CLOSE OFF;");
    }

    public Database Db => new(ConnectionString);

    public async Task<HttpClient> LoginAsync(string loginId, string password = "Pass#2026")
    {
        var client = Factory!.CreateClient(new WebApplicationFactoryClientOptions { AllowAutoRedirect = false, HandleCookies = true });
        var (ok, body) = await WebFixture.TryLoginAsync(client, loginId, password, company: "");
        if (!ok) throw new InvalidOperationException($"{loginId} でログインできませんでした。\n{body[..Math.Min(body.Length, 500)]}");
        return client;
    }

    public void Dispose()
    {
        Factory?.Dispose();
        Microsoft.Data.SqlClient.SqlConnection.ClearAllPools();
    }
}

[CollectionDefinition("workflow")]
public sealed class WorkflowCollection : ICollectionFixture<WorkflowFixture> { }
