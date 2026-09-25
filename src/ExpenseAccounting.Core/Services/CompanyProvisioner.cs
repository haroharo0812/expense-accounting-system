using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 会社のデータベースを作る。
///
/// グループ会社は会社ごとに別のデータベースを使う。
/// m_company に行を足しただけでは中身が無いため、この処理で
/// 同じスキーマと初期マスタを作って、使える状態にする。
///
/// もともと DbSetup (コンソール) の中だけにあったが、
/// 「画面から会社を足したのにデータベースが無い」という行き止まりができるので、
/// 画面からも同じ手順を呼べるようにここへ出した。
/// DbSetup もこのクラスを通す。手順が 2 つに分かれないようにするため。
/// </summary>
public sealed class CompanyProvisioner
{
    /// <summary>スクリプトに書かれている既定のデータベース名。会社ごとの名前に差し替える。</summary>
    public const string DefaultDatabaseName = "ExpenseAccountingDb";

    /// <summary>会社のデータベースに流すスクリプト。この順に実行する。</summary>
    public static readonly string[] CompanyScripts =
    {
        "01_schema.sql", "02_master_seed.sql",
        "03_group_schema.sql", "04_industry_schema.sql", "05_extension_seed.sql",
        "06_notes_schema.sql",
        "07_layout_schema.sql",
        "08_eb_schema.sql",
        "09_dbstat_schema.sql",
        "10_spa_schema.sql",
        "11_opening_schema.sql",
        "12_demo_schema.sql",
    };

    private readonly string _baseConnectionString;
    private readonly string _scriptsDirectory;

    public CompanyProvisioner(AppSettings settings, string? scriptsDirectory = null)
        : this(settings.ConnectionString, scriptsDirectory) { }

    /// <summary>接続文字列を直接渡す形。DbSetup は --server で差し替えた値を使う。</summary>
    public CompanyProvisioner(string baseConnectionString, string? scriptsDirectory = null)
    {
        _baseConnectionString = baseConnectionString;
        _scriptsDirectory = scriptsDirectory ?? FindScriptsDirectory();
    }

    public string ScriptsDirectory => _scriptsDirectory;

    /*================================================================
     * スクリプトの置き場所
     *==============================================================*/

    /// <summary>
    /// db フォルダを、実行ファイルの位置から上へたどって探す。
    /// 配布では実行ファイルの隣、開発中はリポジトリの直下にある。
    /// </summary>
    public static string FindScriptsDirectory()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "db");
            if (Directory.Exists(candidate) && File.Exists(Path.Combine(candidate, "01_schema.sql")))
                return candidate;
            dir = dir.Parent;
        }
        return Path.Combine(AppContext.BaseDirectory, "db");
    }

    /// <summary>スクリプトが一式そろっているか。足りなければその名前を返す。</summary>
    public List<string> MissingScripts() =>
        CompanyScripts
            .Where(name => !File.Exists(Path.Combine(_scriptsDirectory, name)))
            .ToList();

    /*================================================================
     * 状態
     *==============================================================*/

    /// <summary>その会社のデータベースが、もう使える状態にあるか。</summary>
    public bool IsReady(Company company)
    {
        try
        {
            var db = new Database(ConnectionFor(company));
            if (db.TestConnection() is not null) return false;
            return Convert.ToInt32(db.Scalar(
                "SELECT COUNT(*) FROM sys.tables WHERE name = N'm_user';")) > 0;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /*================================================================
     * 作成
     *==============================================================*/

    /// <summary>
    /// 会社のデータベースを作る。
    ///
    /// 既にテーブルがある場合は、<paramref name="recreate"/> が true のときだけ作り直す。
    /// 作り直すと<b>その会社の業務データは消える</b>ため、呼ぶ側で必ず確認を取ること。
    /// </summary>
    /// <param name="progress">進み具合の通知。画面に出すために使う。</param>
    public void Provision(Company company, bool recreate = false, Action<string>? progress = null)
    {
        if (string.IsNullOrWhiteSpace(company.DatabaseName))
            throw new BusinessException("データベース名が設定されていません。");

        var missing = MissingScripts();
        if (missing.Count > 0)
        {
            throw new BusinessException(
                $"データベースを作るスクリプトが見つかりません。\n" +
                $"探した場所 : {_scriptsDirectory}\n" +
                $"足りないもの : {string.Join(" / ", missing)}");
        }

        if (!recreate && IsReady(company))
        {
            throw new BusinessException(
                $"データベース '{company.DatabaseName}' には、もうテーブルがあります。\n" +
                "作り直すと、その会社の業務データは消えます。");
        }

        // スクリプトは master に繋いで流す (CREATE DATABASE を含むため)
        var master = ConnectionFor(company, "master");

        foreach (var name in CompanyScripts)
        {
            progress?.Invoke(name);
            RunScriptFor(master, Path.Combine(_scriptsDirectory, name), company.DatabaseName);
        }

        progress?.Invoke("会社コードの記録");
        var target = new Database(ConnectionFor(company));

        // 会社コードを、その会社のデータベース自身にも書いておく。
        // 画面がどの会社を開いているかを、接続先だけで判断できるようにするため。
        target.Execute(@"
MERGE dbo.m_system_config AS t
USING (SELECT @Key AS ConfigKey) AS s ON t.ConfigKey = s.ConfigKey
WHEN MATCHED THEN UPDATE SET ConfigValue = @Value, UpdatedAt = SYSDATETIME()
WHEN NOT MATCHED THEN INSERT (ConfigKey, ConfigValue, Description)
     VALUES (@Key, @Value, N'この データベースが属する会社コード');",
            ("@Key", "COMPANY_CODE"), ("@Value", company.CompanyCode));

        // 自社を指す取引先の行からはグループ会社の印を外す (内部取引の相手にはならない)
        target.Execute(
            "UPDATE dbo.m_partner SET GroupCompanyCode = NULL WHERE GroupCompanyCode = @Code;",
            ("@Code", company.CompanyCode));

        progress?.Invoke("完了");
    }

    /*================================================================
     * 中身
     *==============================================================*/

    private string ConnectionFor(Company company, string? database = null) =>
        ConnectionStrings.For(_baseConnectionString, company.ServerName,
                              database ?? company.DatabaseName);

    /// <summary>
    /// スクリプトの中の既定のデータベース名を、その会社の名前へ差し替えてから流す。
    /// 会社ごとに同じ形のデータベースを作るための仕組み。
    /// </summary>
    private static void RunScriptFor(string connectionString, string path, string database)
    {
        var sql = File.ReadAllText(path);
        if (!string.Equals(database, DefaultDatabaseName, StringComparison.Ordinal))
            sql = sql.Replace(DefaultDatabaseName, database, StringComparison.Ordinal);

        RunSql(connectionString, sql, Path.GetFileName(path));
    }

    /// <summary>GO で区切って順に流す。ADO.NET は GO を知らないため、ここで割る。</summary>
    public static void RunSql(string connectionString, string sql, string label,
                              Action<string>? message = null)
    {
        var batches = Regex.Split(sql, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)
                           .Where(b => !string.IsNullOrWhiteSpace(b))
                           .ToList();

        using var con = new SqlConnection(connectionString);
        con.Open();

        if (message is not null)
        {
            con.InfoMessage += (_, e) =>
            {
                foreach (SqlError err in e.Errors)
                    if (!string.IsNullOrWhiteSpace(err.Message)) message(err.Message);
            };
        }

        var index = 0;
        foreach (var batch in batches)
        {
            index++;
            try
            {
                using var cmd = new SqlCommand(batch, con) { CommandTimeout = 300 };
                cmd.ExecuteNonQuery();
            }
            catch (SqlException ex)
            {
                var head = batch.Trim();
                if (head.Length > 200) head = head[..200] + " ...";
                throw new InvalidOperationException(
                    $"{label} のバッチ {index} で失敗しました。\n{ex.Message}\n--- SQL ---\n{head}", ex);
            }
        }

        message?.Invoke($"{batches.Count} バッチを実行しました。");
    }
}
