using System.Text;
using System.Text.RegularExpressions;
using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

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
            var demoNotesOnly = args.Contains("--demo-notes", StringComparer.OrdinalIgnoreCase);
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
                var applied = LinkEntraForAllCompanies(
                    appConnection, settings.ControlDatabase, loginId, upn, objectId);
                return applied ? 0 : 1;
            }

            if (statusOnly)
            {
                // インストーラーが判断できるよう、終了コードで状態を返す
                //   0 = 初期化済み / 3 = 未作成 (SQL Server には接続できる)
                //
                // グループ会社に対応してからは、会社ごとにデータベースがある。
                // 親会社のぶんだけを見ると、旧版からの入れ替えで
                // 「子会社のデータベースが無いのに初期化済み」と判定してしまう。
                // そのため、統制データベースと全社ぶんをまとめて確かめる。
                Console.WriteLine();
                return ReportStatus(appConnection, settings.ControlDatabase);
            }

            if (checkOnly)
            {
                Console.WriteLine();
                Console.WriteLine("接続確認のみ実行しました。");
                return 0;
            }

            if (demoNotesOnly)
            {
                Console.WriteLine();
                return AddDemoNotes(appConnection, settings.ControlDatabase,
                                    GetOption(args, "--company"));
            }

            /*============================================================
             * 1. 統制データベース (グループ会社・分散処理)
             *
             *   業務データは 1 行も入らない。
             *   「どの会社が、どのデータベースを使うか」だけを持つ。
             *==========================================================*/
            Console.WriteLine();
            Console.WriteLine("--- 00_control.sql (統制データベース) ---");

            // 00_control.sql は m_company を作り直すため、
            // あとから足した会社がそのままでは消える。先に控えておく。
            var controlConnectionBefore = ReplaceDatabase(appConnection, settings.ControlDatabase);
            var kept = ReadExistingCompanies(controlConnectionBefore);

            RunScript(masterConnection, Path.Combine(scriptsDir, "00_control.sql"));

            var controlConnection = ReplaceDatabase(appConnection, settings.ControlDatabase);

            var restored = RestoreCompanies(controlConnection, kept);
            if (restored > 0)
                Console.WriteLine($"  あとから足した会社 {restored} 社を戻しました。");
            var companyFilter = GetOption(args, "--company");

            var companies = new Database(controlConnection).Query(@"
SELECT CompanyCode, CompanyName, DatabaseName, ServerName, IsParent
FROM dbo.m_company
WHERE IsActive = 1
ORDER BY DisplayOrder, CompanyCode;",
                r => (Code: r.GetString(0), Name: r.GetString(1), Db: r.GetString(2),
                      Server: r.IsDBNull(3) ? null : r.GetString(3), IsParent: r.GetBoolean(4)));

            if (companyFilter is not null)
            {
                companies = companies
                    .Where(c => string.Equals(c.Code, companyFilter, StringComparison.OrdinalIgnoreCase))
                    .ToList();
                if (companies.Count == 0)
                    throw new InvalidOperationException($"会社コード '{companyFilter}' は m_company にありません。");
            }

            Console.WriteLine();
            Console.WriteLine($"  グループ会社 : {companies.Count} 社");
            foreach (var c in companies)
                Console.WriteLine($"    {c.Code}  {c.Name,-30} → {c.Db}{(c.IsParent ? "  (親会社)" : "")}");

            /*============================================================
             * 2. 会社ごとの業務データベース
             *
             *   同じスクリプトを、データベース名だけ差し替えて実行する。
             *   会社ごとにデータベースが分かれるため、データは構造として
             *   完全に独立する。誤って他社の行を読むことが起こり得ない。
             *==========================================================*/
            // 作る手順そのものは CompanyProvisioner が持つ。
            // 画面 (グループ会社 → データベースを作成) も同じものを呼ぶため、
            // コンソールと画面で手順が食い違うことがない。
            var provisioner = new CompanyProvisioner(appConnection, scriptsDir);

            foreach (var company in companies)
            {
                Console.WriteLine();
                Console.WriteLine("=====================================================");
                Console.WriteLine($" {company.Code}  {company.Name}");
                Console.WriteLine($" データベース : {company.Db}");
                Console.WriteLine("=====================================================");

                // setup-database.cmd は毎回作り直す。既にあっても止めない。
                provisioner.Provision(
                    new Company
                    {
                        CompanyCode = company.Code,
                        CompanyName = company.Name,
                        DatabaseName = company.Db,
                        ServerName = company.Server,
                    },
                    recreate: true,
                    progress: step => Console.WriteLine($"  --- {step} ---"));

                if (withDemo)
                {
                    var companyConnection = company.Server is null
                        ? ReplaceDatabase(appConnection, company.Db)
                        : ReplaceDatabase(ReplaceServer(appConnection, company.Server), company.Db);

                    Console.WriteLine("  --- デモデータ ---");
                    new DemoDataGenerator(new Database(companyConnection)).Run();
                }
            }

            // 以降の確認は親会社 (または --company で指定した会社) を見る
            var mainCompany = companies.FirstOrDefault(c => c.IsParent);
            if (mainCompany.Code is null && companies.Count > 0) mainCompany = companies[0];
            if (mainCompany.Db is not null)
                appConnection = ReplaceDatabase(appConnection, mainCompany.Db);

            /*--- Entra ID の紐づけを復元する ---*/
            // データベースを作り直すと m_user は初期値に戻るため、
            // appsettings.json に紐づけ先が書いてあれば毎回入れ直す。
            if (settings.EntraId.HasLinkTarget)
            {
                Console.WriteLine();
                Console.WriteLine("--- Entra ID の紐づけ ---");

                // 利用者マスタは会社ごとにあるため、作った会社すべてに入れ直す。
                // 親会社だけに入れると、別の会社を選んでサインインしたときに
                // 「利用者と結び付いていません」になる。
                foreach (var company in companies)
                {
                    var target = company.Server is null
                        ? ReplaceDatabase(appConnection, company.Db)
                        : ReplaceDatabase(ReplaceServer(appConnection, company.Server), company.Db);

                    Console.Write($"  {company.Code}  ");
                    LinkEntra(target,
                        settings.EntraId.LinkLoginId,
                        settings.EntraId.LinkUserPrincipalName,
                        settings.EntraId.LinkObjectId);
                }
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
        RunSql(connectionString, File.ReadAllText(path), Path.GetFileName(path));
    }

    private static void RunSql(string connectionString, string sql, string label)
    {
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
                    $"{label} のバッチ {index} で失敗しました。\n{ex.Message}\n--- SQL ---\n{head}", ex);
            }
        }

        Console.WriteLine($"  {batches.Count} バッチを実行しました。");
    }

    /// <summary>
    /// --status の判定。統制データベースと会社ごとのデータベースをまとめて見る。
    /// 1 つでも足りなければ「未作成」として 3 を返す。
    /// </summary>
    /// <summary>
    /// 手形・でんさいのデモだけを、既にあるデータベースへ足す。
    /// データベースは作り直さない (業務データを消さないため)。
    /// 既に証書がある会社は飛ばす。
    /// </summary>
    private static int AddDemoNotes(string appConnection, string controlDatabase, string? companyFilter)
    {
        var controlConnection = ReplaceDatabase(appConnection, controlDatabase);
        if (new Database(controlConnection).TestConnection() is not null)
        {
            Console.WriteLine($"[エラー] 統制データベースがありません ({controlDatabase})。");
            return 3;
        }

        var companies = new Database(controlConnection).Query(
            "SELECT CompanyCode, CompanyName, DatabaseName, ServerName FROM dbo.m_company ORDER BY CompanyCode;",
            r => (Code: Database.GetString(r, "CompanyCode"),
                  Name: Database.GetString(r, "CompanyName"),
                  Db: Database.GetString(r, "DatabaseName"),
                  Server: Database.GetStringOrNull(r, "ServerName")));

        if (companyFilter is not null)
            companies = companies
                .Where(c => string.Equals(c.Code, companyFilter, StringComparison.OrdinalIgnoreCase))
                .ToList();

        if (companies.Count == 0)
        {
            Console.WriteLine("[エラー] 対象の会社が見つかりません。");
            return 3;
        }

        Console.WriteLine("--- 手形・でんさいのデモ ---");

        foreach (var company in companies)
        {
            var target = string.IsNullOrWhiteSpace(company.Server)
                ? ReplaceDatabase(appConnection, company.Db)
                : ReplaceDatabase(ReplaceServer(appConnection, company.Server), company.Db);

            var db = new Database(target);
            if (db.TestConnection() is string error)
            {
                Console.WriteLine($"  {company.Code} : 接続できません ({error})");
                return 2;
            }

            var already = Convert.ToInt32(db.Scalar("SELECT COUNT(*) FROM dbo.t_note;"));
            if (already > 0)
            {
                Console.WriteLine($"  {company.Code} {company.Name} : 既に {already} 件あるため飛ばしました。");
                continue;
            }

            var added = new DemoDataGenerator(db).RunNotesOnly();
            Console.WriteLine($"  {company.Code} {company.Name} : {added} 件");
        }

        Console.WriteLine();
        Console.WriteLine("完了しました。");
        return 0;
    }

    /// <summary>
    /// 統制データベースにいま入っている会社を控える。
    ///
    /// 00_control.sql は m_company を作り直すため、
    /// 画面から足した会社はそのままでは消えてしまう。
    /// 会社の一覧は統制データベースの設定そのものなので、失わせない。
    /// 統制データベースがまだ無ければ、空を返す。
    /// </summary>
    private static List<Company> ReadExistingCompanies(string controlConnection)
    {
        try
        {
            var db = new Database(controlConnection);
            if (db.TestConnection() is not null) return new List<Company>();

            var hasTable = Convert.ToInt32(db.Scalar(
                "SELECT COUNT(*) FROM sys.tables WHERE name = N'm_company';")) > 0;
            if (!hasTable) return new List<Company>();

            return db.Query(@"
SELECT CompanyCode, CompanyName, ShortName, DatabaseName, ServerName, ParentCompanyCode,
       IsParent, OwnershipRatio, ConsolidationScope, CorporateNumber, InvoiceRegNo,
       FiscalMonth, Address, Remarks, DisplayOrder, IsActive
FROM dbo.m_company;", r => new Company
            {
                CompanyCode = Database.GetString(r, "CompanyCode"),
                CompanyName = Database.GetString(r, "CompanyName"),
                ShortName = Database.GetString(r, "ShortName"),
                DatabaseName = Database.GetString(r, "DatabaseName"),
                ServerName = Database.GetStringOrNull(r, "ServerName"),
                ParentCompanyCode = Database.GetStringOrNull(r, "ParentCompanyCode"),
                IsParent = Database.GetBool(r, "IsParent"),
                OwnershipRatio = Database.GetDecimal(r, "OwnershipRatio"),
                ConsolidationScope = Database.GetString(r, "ConsolidationScope"),
                CorporateNumber = Database.GetStringOrNull(r, "CorporateNumber"),
                InvoiceRegNo = Database.GetStringOrNull(r, "InvoiceRegNo"),
                FiscalMonth = Database.GetByte(r, "FiscalMonth"),
                Address = Database.GetStringOrNull(r, "Address"),
                Remarks = Database.GetStringOrNull(r, "Remarks"),
                DisplayOrder = Database.GetInt(r, "DisplayOrder"),
                IsActive = Database.GetBool(r, "IsActive"),
            });
        }
        catch (Exception)
        {
            // 控えられなくても初期化そのものは進める
            return new List<Company>();
        }
    }

    /// <summary>
    /// 控えておいた会社のうち、作り直しで消えたものを戻す。
    /// スクリプトが入れ直したサンプル 3 社には触らない。
    /// </summary>
    private static int RestoreCompanies(string controlConnection, List<Company> kept)
    {
        if (kept.Count == 0) return 0;

        var db = new Database(controlConnection);
        var restored = 0;

        // 親会社への外部キーがあるので、親を持たない会社から先に入れる
        foreach (var c in kept.OrderBy(c => c.ParentCompanyCode is null ? 0 : 1)
                              .ThenBy(c => c.DisplayOrder))
        {
            var exists = Convert.ToInt32(db.Scalar(
                "SELECT COUNT(*) FROM dbo.m_company WHERE CompanyCode = @Code;",
                ("@Code", c.CompanyCode))) > 0;
            if (exists) continue;

            db.Execute(@"
INSERT INTO dbo.m_company
 (CompanyCode, CompanyName, ShortName, DatabaseName, ServerName, ParentCompanyCode,
  IsParent, OwnershipRatio, ConsolidationScope, CorporateNumber, InvoiceRegNo,
  FiscalMonth, Address, Remarks, DisplayOrder, IsActive)
VALUES (@Code, @Name, @Short, @Db, @Server, @Parent, @IsParent, @Ratio, @Scope,
        @CorpNo, @InvNo, @FM, @Addr, @Remarks, @Order, @Active);",
                ("@Code", c.CompanyCode), ("@Name", c.CompanyName), ("@Short", c.ShortName),
                ("@Db", c.DatabaseName), ("@Server", c.ServerName),
                ("@Parent", c.ParentCompanyCode), ("@IsParent", c.IsParent),
                ("@Ratio", c.OwnershipRatio), ("@Scope", c.ConsolidationScope),
                ("@CorpNo", c.CorporateNumber), ("@InvNo", c.InvoiceRegNo),
                ("@FM", c.FiscalMonth), ("@Addr", c.Address), ("@Remarks", c.Remarks),
                ("@Order", c.DisplayOrder), ("@Active", c.IsActive));

            restored++;
        }

        return restored;
    }

    private static int ReportStatus(string appConnection, string controlDatabase)
    {
        var controlConnection = ReplaceDatabase(appConnection, controlDatabase);

        if (new Database(controlConnection).TestConnection() is not null)
        {
            Console.WriteLine($"統制データベース : 未作成 ({controlDatabase})");
            return 3;
        }

        List<(string Code, string Name, string Db, string? Server)> companies;
        try
        {
            companies = new Database(controlConnection).Query(
                "SELECT CompanyCode, CompanyName, DatabaseName, ServerName FROM dbo.m_company ORDER BY CompanyCode;",
                r => (Database.GetString(r, "CompanyCode"),
                      Database.GetString(r, "CompanyName"),
                      Database.GetString(r, "DatabaseName"),
                      Database.GetStringOrNull(r, "ServerName")));
        }
        catch (Exception)
        {
            Console.WriteLine($"統制データベース : 作成済みだがテーブルがありません ({controlDatabase})");
            return 3;
        }

        Console.WriteLine($"統制データベース : 初期化済み ({controlDatabase} / 会社 {companies.Count} 社)");

        var missing = 0;
        foreach (var (code, name, db, server) in companies)
        {
            var target = string.IsNullOrWhiteSpace(server)
                ? ReplaceDatabase(appConnection, db)
                : ReplaceDatabase(ReplaceServer(appConnection, server), db);

            if (new Database(target).TestConnection() is not null)
            {
                Console.WriteLine($"  {code}  {name} : 未作成 ({db})");
                missing++;
                continue;
            }

            try
            {
                var journals = new Database(target).Scalar("SELECT COUNT(*) FROM dbo.t_journal;");
                Console.WriteLine($"  {code}  {name} : 初期化済み (仕訳 {journals} 件)");
            }
            catch (Exception)
            {
                Console.WriteLine($"  {code}  {name} : 作成済みだがテーブルがありません ({db})");
                missing++;
            }
        }

        if (missing > 0)
        {
            Console.WriteLine();
            Console.WriteLine($"[未完了] {missing} 社ぶんのデータベースが足りません。");
            return 3;
        }

        return 0;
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
    /// <summary>
    /// Entra ID の紐づけを、統制データベースに登録されている全会社へ入れる。
    ///
    /// 利用者マスタは会社ごとのデータベースにあるため、親会社だけに紐づけても
    /// 別の会社を選んでサインインしたときに利用者が見つからない。
    /// 1 社でも入れられれば成功として扱い、入れられなかった会社は理由を出す。
    /// </summary>
    private static bool LinkEntraForAllCompanies(
        string appConnection, string controlDatabase, string loginId, string upn, string objectId)
    {
        var controlConnection = ReplaceDatabase(appConnection, controlDatabase);

        List<(string Code, string Name, string Db, string? Server)> companies;
        try
        {
            companies = new Database(controlConnection).Query(@"
SELECT CompanyCode, CompanyName, DatabaseName, ServerName
FROM dbo.m_company
WHERE IsActive = 1
ORDER BY DisplayOrder, CompanyCode;",
                r => (Database.GetString(r, "CompanyCode"),
                      Database.GetString(r, "CompanyName"),
                      Database.GetString(r, "DatabaseName"),
                      Database.GetStringOrNull(r, "ServerName")));
        }
        catch (Exception)
        {
            // 統制データベースが無い (旧い構成) 場合は、接続先のデータベースだけに入れる
            Console.WriteLine("  統制データベースを読めないため、接続先のデータベースだけに紐づけます。");
            Console.Write("  ");
            return LinkEntra(appConnection, loginId, upn, objectId);
        }

        Console.WriteLine($"--- Entra ID の紐づけ ({companies.Count} 社) ---");

        var applied = 0;
        foreach (var (code, _, db, server) in companies)
        {
            var target = server is null
                ? ReplaceDatabase(appConnection, db)
                : ReplaceDatabase(ReplaceServer(appConnection, server), db);

            Console.Write($"  {code}  ");
            if (LinkEntra(target, loginId, upn, objectId)) applied++;
        }

        Console.WriteLine();
        Console.WriteLine(applied == companies.Count
            ? $"{applied} 社すべてに紐づけました。"
            : $"{applied} / {companies.Count} 社に紐づけました。上の警告を確認してください。");

        return applied > 0;
    }

    private static bool LinkEntra(string connectionString, string loginId, string upn, string objectId)
    {
        var db = new Database(connectionString);

        var exists = db.QueryFirst("SELECT UserName FROM dbo.m_user WHERE LoginId = @Id;",
            r => r.GetString(0), ("@Id", loginId));

        if (exists is null)
        {
            Console.WriteLine($"[警告] 利用者 '{loginId}' が見つかりません。紐づけをスキップしました。");
            return false;
        }

        var duplicated = string.IsNullOrWhiteSpace(objectId) ? null : db.QueryFirst(
            "SELECT LoginId FROM dbo.m_user WHERE EntraObjectId = @Oid AND LoginId <> @Id;",
            r => r.GetString(0), ("@Oid", objectId), ("@Id", loginId));

        if (duplicated is not null)
        {
            Console.WriteLine($"[警告] このオブジェクトID は既に '{duplicated}' に紐づいています。");
            return false;
        }

        db.Execute(@"
UPDATE dbo.m_user
SET Email = CASE WHEN @Upn = N'' THEN Email ELSE @Upn END,
    EntraObjectId = CASE WHEN @Oid = N'' THEN EntraObjectId ELSE @Oid END
WHERE LoginId = @Id;",
            ("@Id", loginId), ("@Upn", upn ?? ""), ("@Oid", objectId ?? ""));

        Console.WriteLine($"{loginId} ({exists}) に紐づけました。");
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
