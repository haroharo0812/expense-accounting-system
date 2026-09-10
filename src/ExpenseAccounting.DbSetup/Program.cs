using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;

namespace ExpenseAccounting.DbSetup;

/// <summary>
/// データベース初期化ツール。
///
///   ExpenseAccounting.DbSetup [オプション]
///     --server &lt;名前&gt;   接続先インスタンス (既定 .\SQLEXPRESS)
///     --scripts &lt;パス&gt;  SQL スクリプトのフォルダ (既定 ..\db)
///     --demo             デモデータ (経費申請・仕訳・支払) も投入する
///     --check            接続確認のみ行う
///     --status           初期化済みかを終了コードで返す (0=済 / 3=未作成 / 2=接続不可)
///     --link-entra &lt;ログインID&gt; &lt;UPN&gt; [オブジェクトID]
///                        Entra ID の紐づけを設定する (データベースは作り直さない)
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        try
        {
            var server = GetOption(args, "--server");
            var scriptsDir = GetOption(args, "--scripts") ?? FindScriptsDir();
            var withDemo = args.Contains("--demo", StringComparer.OrdinalIgnoreCase);
            var checkOnly = args.Contains("--check", StringComparer.OrdinalIgnoreCase);
            var statusOnly = args.Contains("--status", StringComparer.OrdinalIgnoreCase);
            var linkArgs = GetLinkArgs(args);

            var settings = AppSettings.Load();
            var appConnection = server is null
                ? settings.ConnectionString
                : ReplaceServer(settings.ConnectionString, server);

            Header();
            Console.WriteLine($"接続先       : {DescribeConnection(appConnection)}");
            Console.WriteLine($"スクリプト   : {scriptsDir}");
            Console.WriteLine($"デモデータ   : {(withDemo ? "投入する" : "投入しない")}");
            Console.WriteLine();

            var masterConnection = ReplaceDatabase(appConnection, "master");

            Console.Write("SQL Server への接続を確認しています ... ");
            var probe = new Database(masterConnection).TestConnection();
            if (probe is not null)
            {
                Console.WriteLine("失敗");
                Console.WriteLine();
                Console.WriteLine("[エラー] SQL Server へ接続できません。");
                Console.WriteLine($"         {probe}");
                Console.WriteLine();
                Console.WriteLine("確認事項:");
                Console.WriteLine("  1. SQL Server がインストールされ、サービスが起動しているか");
                Console.WriteLine("     (db\\install-sqlexpress.cmd を管理者として実行)");
                Console.WriteLine("  2. appsettings.json の接続文字列が正しいか");
                Console.WriteLine($"     {AppSettings.SettingsPath}");
                return 2;
            }
            Console.WriteLine("OK");

            if (linkArgs is not null)
            {
                Console.WriteLine();
                var (loginId, upn, objectId) = linkArgs.Value;
                var applied = LinkEntra(appConnection, loginId, upn, objectId);
                return applied ? 0 : 1;
            }

            if (statusOnly)
            {
                // インストーラーが判断できるよう、終了コードで状態を返す
                //   0 = 初期化済み / 3 = 未作成 (SQL Server には接続できる)
                Console.WriteLine();
                var status = new Database(appConnection).TestConnection();
                if (status is not null)
                {
                    Console.WriteLine("データベース : 未作成");
                    return 3;
                }

                try
                {
                    var journals = new Database(appConnection).Scalar("SELECT COUNT(*) FROM dbo.t_journal;");
                    Console.WriteLine($"データベース : 初期化済み (仕訳 {journals} 件)");
                    return 0;
                }
                catch (Exception)
                {
                    Console.WriteLine("データベース : 作成済みだがテーブルがありません");
                    return 3;
                }
            }

            if (checkOnly)
            {
                Console.WriteLine();
                Console.WriteLine("接続確認のみ実行しました。");
                return 0;
            }

            var scripts = new[] { "01_schema.sql", "02_master_seed.sql" };

            foreach (var name in scripts)
            {
                var path = Path.Combine(scriptsDir, name);
                if (!File.Exists(path))
                    throw new FileNotFoundException($"スクリプトが見つかりません: {path}");

                Console.WriteLine();
                Console.WriteLine($"--- {name} ---");
                RunScript(masterConnection, path);
            }

            if (withDemo)
            {
                Console.WriteLine();
                Console.WriteLine("--- デモデータ ---");
                new DemoDataGenerator(new Database(appConnection)).Run();
            }

            /*--- Entra ID の紐づけを復元する ---*/
            // データベースを作り直すと m_user は初期値に戻るため、
            // appsettings.json に紐づけ先が書いてあれば毎回入れ直す。
            if (settings.EntraId.HasLinkTarget)
            {
                Console.WriteLine();
                Console.WriteLine("--- Entra ID の紐づけ ---");
                LinkEntra(appConnection,
                    settings.EntraId.LinkLoginId,
                    settings.EntraId.LinkUserPrincipalName,
                    settings.EntraId.LinkObjectId);
            }

            /*--- 結果の確認 ---*/
            Console.WriteLine();
            Console.WriteLine("--- 登録結果 ---");
            var db = new Database(appConnection);
            foreach (var (label, sql) in new[]
            {
                ("勘定科目", "SELECT COUNT(*) FROM dbo.m_account"),
                ("利用者",   "SELECT COUNT(*) FROM dbo.m_user"),
                ("部門",     "SELECT COUNT(*) FROM dbo.m_department"),
                ("経費費目", "SELECT COUNT(*) FROM dbo.m_expense_category"),
                ("取引先",   "SELECT COUNT(*) FROM dbo.m_partner"),
                ("会計期間", "SELECT COUNT(*) FROM dbo.m_fiscal_period"),
                ("経費申請", "SELECT COUNT(*) FROM dbo.t_expense_request"),
                ("仕訳",     "SELECT COUNT(*) FROM dbo.t_journal"),
            })
            {
                Console.WriteLine($"  {label,-8} : {db.Scalar(sql),6} 件");
            }

            Console.WriteLine();
            Console.WriteLine("=====================================================");
            Console.WriteLine(" データベースの初期化が完了しました。");
            Console.WriteLine();
            Console.WriteLine(" ログイン (初期パスワード)");
            Console.WriteLine("   admin     / Admin#2026   システム管理者");
            Console.WriteLine("   yamada    / Pass#2026    営業部 一般");
            Console.WriteLine("   suzuki    / Pass#2026    営業部 部門長");
            Console.WriteLine("   tanaka    / Pass#2026    工事部 一般");
            Console.WriteLine("   ito       / Pass#2026    工事部 部門長");
            Console.WriteLine("   kobayashi / Pass#2026    技術部 一般");
            Console.WriteLine("   keiri     / Pass#2026    経理部 経理");
            Console.WriteLine("   kbucho    / Pass#2026    経理部 部門長");
            Console.WriteLine("   yakuin    / Pass#2026    管理本部 役員");
            Console.WriteLine("=====================================================");
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine();
            Console.WriteLine("[エラー] " + ex.Message);
            if (ex.InnerException is not null)
                Console.WriteLine("         " + ex.InnerException.Message);
            return 1;
        }
    }

    private static void Header()
    {
        Console.WriteLine("=====================================================");
        Console.WriteLine(" ワークフロー型基幹システム");
        Console.WriteLine(" データベース初期化ツール");
        Console.WriteLine("=====================================================");
    }

    /// <summary>GO で区切って順に実行する。</summary>
    private static void RunScript(string connectionString, string path)
    {
        var sql = File.ReadAllText(path);
        var batches = Regex.Split(sql, @"^\s*GO\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase)
                           .Where(b => !string.IsNullOrWhiteSpace(b))
                           .ToList();

        using var con = new SqlConnection(connectionString);
        con.Open();

        con.InfoMessage += (_, e) =>
        {
            foreach (SqlError err in e.Errors)
            {
                if (!string.IsNullOrWhiteSpace(err.Message))
                    Console.WriteLine("  " + err.Message);
            }
        };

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
                    $"{Path.GetFileName(path)} のバッチ {index} で失敗しました。\n{ex.Message}\n--- SQL ---\n{head}", ex);
            }
        }

        Console.WriteLine($"  {batches.Count} バッチを実行しました。");
    }

    private static string? GetOption(string[] args, string name)
    {
        for (var i = 0; i < args.Length - 1; i++)
        {
            if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
                return args[i + 1];
        }
        return null;
    }

    /// <summary>実行ファイルから db フォルダを探す。</summary>
    /// <summary>--link-entra の引数を取り出す。指定がなければ null。</summary>
    private static (string LoginId, string Upn, string ObjectId)? GetLinkArgs(string[] args)
    {
        for (var i = 0; i < args.Length; i++)
        {
            if (!string.Equals(args[i], "--link-entra", StringComparison.OrdinalIgnoreCase)) continue;

            var loginId = i + 1 < args.Length ? args[i + 1] : "";
            var upn = i + 2 < args.Length ? args[i + 2] : "";
            var objectId = i + 3 < args.Length && !args[i + 3].StartsWith("--") ? args[i + 3] : "";

            if (string.IsNullOrWhiteSpace(loginId) || loginId.StartsWith("--"))
                throw new ArgumentException("--link-entra にはログインIDを指定してください。");

            return (loginId, upn.StartsWith("--") ? "" : upn, objectId);
        }
        return null;
    }

    /// <summary>
    /// 利用者に Entra ID のアカウントを紐づける。
    /// UPN はメールアドレス欄にも入れるので、オブジェクトID が分からない場合でも
    /// 初回サインイン時の自動紐づけ (Email = UPN) で拾える。
    /// </summary>
    private static bool LinkEntra(string connectionString, string loginId, string upn, string objectId)
    {
        var db = new Database(connectionString);

        var exists = db.QueryFirst("SELECT UserName FROM dbo.m_user WHERE LoginId = @Id;",
            r => r.GetString(0), ("@Id", loginId));

        if (exists is null)
        {
            Console.WriteLine($"  [警告] 利用者 '{loginId}' が見つかりません。紐づけをスキップしました。");
            return false;
        }

        var duplicated = string.IsNullOrWhiteSpace(objectId) ? null : db.QueryFirst(
            "SELECT LoginId FROM dbo.m_user WHERE EntraObjectId = @Oid AND LoginId <> @Id;",
            r => r.GetString(0), ("@Oid", objectId), ("@Id", loginId));

        if (duplicated is not null)
        {
            Console.WriteLine($"  [警告] このオブジェクトID は既に '{duplicated}' に紐づいています。");
            return false;
        }

        db.Execute(@"
UPDATE dbo.m_user
SET Email = CASE WHEN @Upn = N'' THEN Email ELSE @Upn END,
    EntraObjectId = CASE WHEN @Oid = N'' THEN EntraObjectId ELSE @Oid END
WHERE LoginId = @Id;",
            ("@Id", loginId), ("@Upn", upn ?? ""), ("@Oid", objectId ?? ""));

        Console.WriteLine($"  {loginId} ({exists}) に紐づけました。");
        if (!string.IsNullOrWhiteSpace(upn)) Console.WriteLine($"    UPN          : {upn}");
        if (!string.IsNullOrWhiteSpace(objectId)) Console.WriteLine($"    オブジェクトID : {objectId}");
        else Console.WriteLine("    オブジェクトID : (未指定。初回サインイン時に自動で登録されます)");

        return true;
    }

    private static string FindScriptsDir()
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

    private static string ReplaceDatabase(string connectionString, string database)
    {
        var b = new SqlConnectionStringBuilder(connectionString) { InitialCatalog = database };
        return b.ConnectionString;
    }

    private static string ReplaceServer(string connectionString, string server)
    {
        var b = new SqlConnectionStringBuilder(connectionString) { DataSource = server };
        return b.ConnectionString;
    }

    private static string DescribeConnection(string connectionString)
    {
        var b = new SqlConnectionStringBuilder(connectionString);
        return $"{b.DataSource} / {b.InitialCatalog}";
    }
}
