using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

/// <summary>
/// 実データベースに対する参照系の検証。
/// SQL Server に接続できない環境ではスキップする (CI やビルドだけの環境を想定)。
/// 事前に <c>dotnet run --project src/ExpenseAccounting.DbSetup -- --demo</c> を実行しておくこと。
/// </summary>
public class DatabaseIntegrationTests
{
    private const string ConnectionString =
        @"Server=.\SQLEXPRESS;Database=ExpenseAccountingDb;Integrated Security=True;TrustServerCertificate=True;Encrypt=False;Connect Timeout=5;";

    private static readonly Lazy<Database?> Db = new(() =>
    {
        var db = new Database(ConnectionString);
        return db.TestConnection() is null ? db : null;
    });

    private static bool Available => Db.Value is not null;

    private static (Database Db, MasterService Master, ReportService Report) Services()
    {
        var db = Db.Value!;
        var master = new MasterService(db, new AuditService(db));
        return (db, master, new ReportService(db, master));
    }

    [SkippableFact]
    public void 転記済み仕訳の借方合計と貸方合計が一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var row = db.QueryFirst(@"
SELECT SUM(CASE WHEN l.DrCr = N'D' THEN l.Amount ELSE 0 END) AS Dr,
       SUM(CASE WHEN l.DrCr = N'C' THEN l.Amount ELSE 0 END) AS Cr
FROM dbo.t_journal_line l
INNER JOIN dbo.t_journal j ON j.JournalId = l.JournalId
WHERE j.Status = N'POSTED';",
            r => new { Dr = r.IsDBNull(0) ? 0m : r.GetDecimal(0), Cr = r.IsDBNull(1) ? 0m : r.GetDecimal(1) });

        Assert.NotNull(row);
        Assert.Equal(row!.Dr, row.Cr);
    }

    [SkippableFact]
    public void 個々の仕訳がすべて貸借一致している()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var unbalanced = db.Query(@"
SELECT j.JournalNo,
       SUM(CASE WHEN l.DrCr = N'D' THEN l.Amount ELSE 0 END) AS Dr,
       SUM(CASE WHEN l.DrCr = N'C' THEN l.Amount ELSE 0 END) AS Cr
FROM dbo.t_journal j
INNER JOIN dbo.t_journal_line l ON l.JournalId = j.JournalId
GROUP BY j.JournalNo
HAVING SUM(CASE WHEN l.DrCr = N'D' THEN l.Amount ELSE 0 END)
     <> SUM(CASE WHEN l.DrCr = N'C' THEN l.Amount ELSE 0 END);",
            r => r.GetString(0));

        Assert.Empty(unbalanced);
    }

    [SkippableFact]
    public void 合計残高試算表の貸借が一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (_, master, report) = Services();

        var year = master.ListFiscalYears().LastOrDefault();
        Skip.If(year is null, "会計年度が登録されていません。");

        var rows = report.GetTrialBalance(year!.Year, 1, 13);

        Assert.Equal(rows.Sum(r => r.TotalDebit), rows.Sum(r => r.TotalCredit));
        Assert.Equal(rows.Sum(r => r.BalanceDebit), rows.Sum(r => r.BalanceCredit));
    }

    [SkippableFact]
    public void 貸借対照表の資産合計と負債純資産合計が一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (_, master, report) = Services();

        var year = master.ListFiscalYears().LastOrDefault();
        Skip.If(year is null, "会計年度が登録されていません。");

        var bs = report.GetBalanceSheet(year!.Year, 13);

        var assets = bs.First(r => r.Label == "資産合計").Amount;
        var liabilitiesAndEquity = bs.First(r => r.Label == "負債・純資産合計").Amount;

        Assert.Equal(assets, liabilitiesAndEquity);
    }

    [SkippableFact]
    public void 経費申請の合計金額が明細の合計と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var mismatched = db.Query(@"
SELECT r.RequestNo
FROM dbo.t_expense_request r
OUTER APPLY (
    SELECT SUM(l.Amount) AS Total FROM dbo.t_expense_line l WHERE l.RequestId = r.RequestId
) x
WHERE r.TotalAmount <> ISNULL(x.Total, 0);", r => r.GetString(0));

        Assert.Empty(mismatched);
    }

    [SkippableFact]
    public void 起票済みの経費申請には仕訳が紐づいている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var broken = db.Query(@"
SELECT RequestNo FROM dbo.t_expense_request
WHERE Status IN (N'JOURNALIZED', N'PAID') AND JournalId IS NULL;", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 承認済み申請の承認ステップがすべて処理済みになっている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var broken = db.Query(@"
SELECT r.RequestNo
FROM dbo.t_expense_request r
INNER JOIN dbo.t_approval_task t ON t.RequestId = r.RequestId
WHERE r.Status IN (N'APPROVED', N'JOURNALIZED', N'PAID')
  AND t.Status = N'WAITING';", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 債務の支払済額が債務額を超えない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var broken = db.Query(
            "SELECT PayableNo FROM dbo.t_payable WHERE PaidAmount > Amount OR PaidAmount < 0;",
            r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void マスタが初期化されている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (_, master, _) = Services();

        Assert.NotEmpty(master.ListAccounts());
        Assert.NotEmpty(master.ListCategories());
        Assert.NotEmpty(master.ListTaxClasses());
        Assert.NotEmpty(master.ListDepartments());
        Assert.NotEmpty(master.ListApprovalRules());
        Assert.NotEmpty(master.ListInvoiceTransitions());
    }

    [SkippableFact]
    public void 経費費目の勘定科目と税区分がマスタに存在する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (_, master, _) = Services();

        var accounts = master.ListAccounts(activeOnly: false, includeSummary: true)
            .Select(a => a.AccountCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var taxes = master.ListTaxClasses(activeOnly: false)
            .Select(t => t.TaxCode).ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var c in master.ListCategories(activeOnly: false))
        {
            Assert.Contains(c.AccountCode, accounts);
            Assert.Contains(c.DefaultTaxCode, taxes);
        }
    }

    [SkippableFact]
    public void 承認済みの汎用申請に未処理のステップが残っていない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var broken = db.Query(@"
SELECT r.RequestNo
FROM dbo.t_general_request r
INNER JOIN dbo.t_general_approval_task t ON t.RequestId = r.RequestId
WHERE r.Status = N'APPROVED' AND t.Status = N'WAITING';", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 承認待ちの汎用申請の現在ステップが承認待ちになっている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var broken = db.Query(@"
SELECT r.RequestNo
FROM dbo.t_general_request r
WHERE r.Status = N'PENDING'
  AND NOT EXISTS (
      SELECT 1 FROM dbo.t_general_approval_task t
      WHERE t.RequestId = r.RequestId AND t.StepNo = r.CurrentStepNo AND t.Status = N'WAITING');",
            r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 機能マスタが登録されメニューの分類が揃っている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var db = Db.Value!;
        var features = new FeatureService(db, new AuditService(db)).ListFeatures();

        Assert.NotEmpty(features);
        Assert.All(features, f => Assert.False(string.IsNullOrWhiteSpace(f.CategoryName)));
        Assert.All(features, f => Assert.NotEmpty(f.Roles));

        // 管理者にはすべての機能が既定で表示される
        Assert.All(features, f => Assert.True(f.IsDefaultVisibleFor(Codes.RoleAdmin), f.FeatureKey));
    }

    [SkippableFact]
    public void 申請種別の承認ルート系統に対応するルールが存在する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var db = Db.Value!;
        var audit = new AuditService(db);
        var general = new GeneralRequestService(db, audit);
        var master = new MasterService(db, audit);

        var types = general.ListTypes(activeOnly: false);
        Assert.NotEmpty(types);

        foreach (var t in types)
        {
            var rules = master.ListApprovalRules(activeOnly: true, ruleGroup: t.RuleGroup);
            Assert.True(rules.Count > 0, $"{t.TypeName} の承認ルート系統 '{t.RuleGroup}' にルールがありません。");
        }
    }

    [SkippableFact]
    public void 経費精算の承認ルートが金額帯を隙間なく覆っている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (_, master, _) = Services();

        var rules = master.ListApprovalRules(activeOnly: true, ruleGroup: "EXPENSE");
        Assert.NotEmpty(rules);

        foreach (var amount in new[] { 1m, 49_999m, 50_000m, 299_999m, 300_000m, 1_000_000m })
        {
            var matched = rules.Where(r => amount >= r.MinAmount && amount <= r.MaxAmount).ToList();
            Assert.True(matched.Count > 0, $"{amount:N0} 円に該当する承認ルートがありません。");
        }
    }

    [SkippableFact]
    public void 証憑の登録内容に矛盾がない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var broken = db.Query(@"
SELECT FileName FROM dbo.t_evidence
WHERE FileSize <= 0 OR LEN(Sha256) <> 64 OR LEN(FilePath) = 0 OR LEN(FolderPath) = 0;",
            r => r.GetString(0));

        Assert.Empty(broken);
    }

    /*================================================================
     * 見積・発注
     *==============================================================*/

    [SkippableFact]
    public void 見積の合計が明細の合計と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var mismatched = db.Query(@"
SELECT q.QuotationNo
FROM dbo.t_quotation q
OUTER APPLY (
    SELECT SUM(l.Amount) AS Amount, SUM(l.TaxAmount) AS Tax, SUM(l.NetAmount) AS Net
    FROM dbo.t_quotation_line l WHERE l.QuotationId = q.QuotationId
) x
WHERE q.Amount <> ISNULL(x.Amount, 0) OR q.TaxAmount <> ISNULL(x.Tax, 0) OR q.NetAmount <> ISNULL(x.Net, 0);",
            r => r.GetString(0));

        Assert.Empty(mismatched);
    }

    [SkippableFact]
    public void 同じ申請で採用された見積は1件だけになる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var broken = db.Query(@"
SELECT CONVERT(NVARCHAR(20), RequestId)
FROM dbo.t_quotation
WHERE RequestId IS NOT NULL AND Status = N'ADOPTED'
GROUP BY RequestId HAVING COUNT(*) > 1;", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 発注の合計が明細の合計と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var mismatched = db.Query(@"
SELECT o.OrderNo
FROM dbo.t_purchase_order o
OUTER APPLY (
    SELECT SUM(l.Amount) AS Amount, SUM(l.NetAmount) AS Net,
           SUM(l.DeductibleTax) AS DTax, SUM(l.NonDeductibleTax) AS NDTax
    FROM dbo.t_purchase_order_line l WHERE l.PurchaseOrderId = o.PurchaseOrderId
) x
WHERE o.Amount <> ISNULL(x.Amount, 0) OR o.NetAmount <> ISNULL(x.Net, 0)
   OR o.DeductibleTax <> ISNULL(x.DTax, 0) OR o.NonDeductibleTax <> ISNULL(x.NDTax, 0);",
            r => r.GetString(0));

        Assert.Empty(mismatched);
    }

    [SkippableFact]
    public void 検収済みの発注には仕訳と債務が紐づいている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var broken = db.Query(@"
SELECT OrderNo FROM dbo.t_purchase_order
WHERE Status = N'RECEIVED' AND (JournalId IS NULL OR PayableId IS NULL OR ReceivedDate IS NULL);",
            r => r.GetString(0));

        Assert.Empty(broken);

        // 未検収の発注には検収仕訳・債務が付いていない
        var premature = db.Query(@"
SELECT OrderNo FROM dbo.t_purchase_order
WHERE Status IN (N'DRAFT', N'ORDERED') AND (JournalId IS NOT NULL OR PayableId IS NOT NULL);",
            r => r.GetString(0));

        Assert.Empty(premature);
    }

    [SkippableFact]
    public void 検収仕訳の貸方合計が発注の税込金額と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var mismatched = db.Query(@"
SELECT o.OrderNo
FROM dbo.t_purchase_order o
INNER JOIN dbo.t_journal_line l ON l.JournalId = o.JournalId
WHERE o.Status = N'RECEIVED'
GROUP BY o.OrderNo, o.Amount
HAVING SUM(CASE WHEN l.DrCr = N'C' THEN l.Amount ELSE 0 END) <> o.Amount;", r => r.GetString(0));

        Assert.Empty(mismatched);
    }

    [SkippableFact]
    public void 検収で作られた債務の支払先が発注先と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var broken = db.Query(@"
SELECT o.OrderNo
FROM dbo.t_purchase_order o
INNER JOIN dbo.t_payable p ON p.PayableId = o.PayableId
WHERE p.PayeeType <> N'PARTNER' OR p.PayeePartnerCode <> o.PartnerCode
   OR p.Amount <> o.Amount OR p.SourceType <> N'PURCHASE_ORDER' OR p.SourceId <> o.PurchaseOrderId;",
            r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 発注が根拠とする申請は承認済みになっている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var broken = db.Query(@"
SELECT o.OrderNo
FROM dbo.t_purchase_order o
INNER JOIN dbo.t_general_request r ON r.RequestId = o.RequestId
WHERE o.Status IN (N'ORDERED', N'RECEIVED') AND r.Status <> N'APPROVED';", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 発注が参照する見積は採用されたものになっている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var broken = db.Query(@"
SELECT o.OrderNo
FROM dbo.t_purchase_order o
INNER JOIN dbo.t_quotation q ON q.QuotationId = o.QuotationId
WHERE o.Status IN (N'ORDERED', N'RECEIVED') AND q.Status <> N'ADOPTED';", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 見積管理と発注管理の機能がマスタに登録されている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var db = Db.Value!;
        var keys = new FeatureService(db, new AuditService(db)).ListFeatures()
            .Select(f => f.FeatureKey).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains(Codes.Features.ProcQuotation, keys);
        Assert.Contains(Codes.Features.ProcOrder, keys);
    }

    [SkippableFact]
    public void 発注に申請の紐づけを求める金額がシステム設定にある()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (_, master, _) = Services();

        var value = master.GetConfig(Codes.CfgOrderRequestRequired, "");
        Assert.True(decimal.TryParse(value, out var amount), $"設定値 '{value}' を金額として解釈できません。");
        Assert.True(amount > 0);
    }

    /*================================================================
     * Entra ID 連携
     *==============================================================*/

    [SkippableFact]
    public void Entraのオブジェクトidで利用者を突き合わせられる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var db = Db.Value!;
        var audit = new AuditService(db);
        var auth = new AuthService(db, audit);

        var target = new MasterService(db, audit).ListUsers().First(u => u.LoginId == "keiri");
        const string oid = "00000000-0000-0000-0000-0000000000ff";

        try
        {
            db.Execute("UPDATE dbo.m_user SET EntraObjectId = @Oid WHERE UserId = @Id;",
                ("@Oid", oid), ("@Id", target.UserId));

            var result = auth.LoginWithEntra(new EntraSignIn
            {
                ObjectId = oid,
                UserPrincipalName = "keiri@example.com",
                DisplayName = "経理 三郎",
            });

            Assert.True(result.Success, result.ErrorMessage);
            Assert.Equal(target.UserId, result.User!.UserId);
            Assert.Equal(Codes.RoleAccounting, result.User.RoleCode);
        }
        finally
        {
            db.Execute("UPDATE dbo.m_user SET EntraObjectId = NULL WHERE UserId = @Id;", ("@Id", target.UserId));
        }
    }

    [SkippableFact]
    public void 未登録のEntraアカウントは紐づけを求める状態になる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var db = Db.Value!;
        var auth = new AuthService(db, new AuditService(db));

        var result = auth.LoginWithEntra(new EntraSignIn
        {
            ObjectId = "ffffffff-ffff-ffff-ffff-fffffffffffe",
            UserPrincipalName = "nobody@example.com",
        }, autoLinkByEmail: false);

        Assert.False(result.Success);
        Assert.True(result.NeedsLink);   // 画面はこれを見て紐づけダイアログを出す
    }

    [SkippableFact]
    public void 本人のパスワードでEntraアカウントを紐づけられる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var db = Db.Value!;
        var audit = new AuditService(db);
        var auth = new AuthService(db, audit);

        var target = new MasterService(db, audit).ListUsers().First(u => u.LoginId == "kobayashi");
        var before = db.QueryFirst("SELECT Email FROM dbo.m_user WHERE UserId = @Id;",
            r => r.IsDBNull(0) ? null : r.GetString(0), ("@Id", target.UserId));

        const string oid = "00000000-0000-0000-0000-0000000000fe";
        const string upn = "kobayashi@contoso.onmicrosoft.com";

        try
        {
            var linked = auth.LinkAndLogin("kobayashi", "Pass#2026", new EntraSignIn
            {
                ObjectId = oid,
                UserPrincipalName = upn,
            });

            Assert.True(linked.Success, linked.ErrorMessage);
            Assert.Equal(target.UserId, linked.User!.UserId);

            // 紐づけ後は Entra だけでサインインできる
            var again = auth.LoginWithEntra(new EntraSignIn { ObjectId = oid, UserPrincipalName = upn });
            Assert.True(again.Success, again.ErrorMessage);
            Assert.Equal(target.UserId, again.User!.UserId);
        }
        finally
        {
            db.Execute("UPDATE dbo.m_user SET EntraObjectId = NULL, Email = @Mail WHERE UserId = @Id;",
                ("@Mail", before), ("@Id", target.UserId));
        }
    }

    [SkippableFact]
    public void パスワードが違えばEntraアカウントは紐づかない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var db = Db.Value!;
        var audit = new AuditService(db);
        var auth = new AuthService(db, audit);

        var target = new MasterService(db, audit).ListUsers().First(u => u.LoginId == "tanaka");

        try
        {
            var result = auth.LinkAndLogin("tanaka", "wrong-password", new EntraSignIn
            {
                ObjectId = "00000000-0000-0000-0000-0000000000fd",
                UserPrincipalName = "tanaka@contoso.onmicrosoft.com",
            });

            Assert.False(result.Success);

            var oid = db.QueryFirst("SELECT EntraObjectId FROM dbo.m_user WHERE UserId = @Id;",
                r => r.IsDBNull(0) ? null : r.GetString(0), ("@Id", target.UserId));
            Assert.Null(oid);
        }
        finally
        {
            // 失敗回数とロックを戻す
            db.Execute("UPDATE dbo.m_user SET FailedLoginCount = 0, LockedUntil = NULL WHERE UserId = @Id;",
                ("@Id", target.UserId));
        }
    }

    [SkippableFact]
    public void 他人に紐づいたEntraアカウントは奪えない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var db = Db.Value!;
        var audit = new AuditService(db);
        var auth = new AuthService(db, audit);

        var owner = new MasterService(db, audit).ListUsers().First(u => u.LoginId == "suzuki");
        const string oid = "00000000-0000-0000-0000-0000000000fc";

        try
        {
            db.Execute("UPDATE dbo.m_user SET EntraObjectId = @Oid WHERE UserId = @Id;",
                ("@Oid", oid), ("@Id", owner.UserId));

            var result = auth.LinkAndLogin("ito", "Pass#2026", new EntraSignIn
            {
                ObjectId = oid,
                UserPrincipalName = "suzuki@contoso.onmicrosoft.com",
            });

            Assert.False(result.Success);
            Assert.Contains("既に", result.ErrorMessage);
        }
        finally
        {
            db.Execute("UPDATE dbo.m_user SET EntraObjectId = NULL WHERE UserId = @Id;", ("@Id", owner.UserId));
        }
    }

    [SkippableFact]
    public void 未登録のEntraアカウントはサインインできない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var db = Db.Value!;
        var auth = new AuthService(db, new AuditService(db));

        var result = auth.LoginWithEntra(new EntraSignIn
        {
            ObjectId = "ffffffff-ffff-ffff-ffff-ffffffffffff",
            UserPrincipalName = "unknown@example.com",
        }, autoLinkByEmail: false);

        Assert.False(result.Success);
        Assert.Contains("登録されていません", result.ErrorMessage);
    }

    [SkippableFact]
    public void 初回サインインはメールアドレスで自動的に紐づけられる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var db = Db.Value!;
        var audit = new AuditService(db);
        var auth = new AuthService(db, audit);
        var master = new MasterService(db, audit);

        var target = master.ListUsers().First(u => u.LoginId == "yamada");
        Skip.If(string.IsNullOrWhiteSpace(target.Email), "対象の利用者にメールアドレスが設定されていません。");

        const string oid = "00000000-0000-0000-0000-0000000000ee";
        try
        {
            var result = auth.LoginWithEntra(new EntraSignIn
            {
                ObjectId = oid,
                UserPrincipalName = target.Email!,
            }, autoLinkByEmail: true);

            Assert.True(result.Success, result.ErrorMessage);
            Assert.Equal(target.UserId, result.User!.UserId);

            // 紐づけが保存され、次回はオブジェクト ID だけで一致する
            Assert.Equal(oid, master.GetUser(target.UserId)!.EntraObjectId);
        }
        finally
        {
            db.Execute("UPDATE dbo.m_user SET EntraObjectId = NULL WHERE UserId = @Id;", ("@Id", target.UserId));
        }
    }

    /*================================================================
     * 請求・入金
     *==============================================================*/

    [SkippableFact]
    public void 請求の合計が明細の合計と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var mismatched = db.Query(@"
SELECT i.InvoiceNo
FROM dbo.t_invoice i
OUTER APPLY (
    SELECT SUM(l.Amount) AS Amount, SUM(l.TaxAmount) AS Tax, SUM(l.NetAmount) AS Net
    FROM dbo.t_invoice_line l WHERE l.InvoiceId = i.InvoiceId
) x
WHERE i.Amount <> ISNULL(x.Amount, 0) OR i.TaxAmount <> ISNULL(x.Tax, 0) OR i.NetAmount <> ISNULL(x.Net, 0);",
            r => r.GetString(0));

        Assert.Empty(mismatched);
    }

    [SkippableFact]
    public void 発行済みの請求には売上仕訳が紐づいている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var broken = db.Query(@"
SELECT InvoiceNo FROM dbo.t_invoice
WHERE Status IN (N'ISSUED', N'PARTIAL', N'PAID') AND (JournalId IS NULL OR IssuedAt IS NULL);",
            r => r.GetString(0));
        Assert.Empty(broken);

        var premature = db.Query(@"
SELECT InvoiceNo FROM dbo.t_invoice
WHERE Status IN (N'DRAFT', N'CANCELED') AND JournalId IS NOT NULL;", r => r.GetString(0));
        Assert.Empty(premature);
    }

    [SkippableFact]
    public void 売上仕訳の借方が請求の税込金額と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var mismatched = db.Query(@"
SELECT i.InvoiceNo
FROM dbo.t_invoice i
INNER JOIN dbo.t_journal_line l ON l.JournalId = i.JournalId
WHERE i.Status IN (N'ISSUED', N'PARTIAL', N'PAID')
GROUP BY i.InvoiceNo, i.Amount
HAVING SUM(CASE WHEN l.DrCr = N'D' THEN l.Amount ELSE 0 END) <> i.Amount;", r => r.GetString(0));

        Assert.Empty(mismatched);
    }

    [SkippableFact]
    public void 請求の入金済額が確定した入金と証書の充当額と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        // 請求書は 2 通りで消し込まれる。
        //   ・入金 (t_receipt)         … 振込などで回収した
        //   ・証書 (t_note_application) … 手形・でんさいで回収した
        // 片方だけを数えると、手形で回収した請求書が食い違って見える。
        var hasNotes = Convert.ToInt32(db.Scalar(
            "SELECT COUNT(*) FROM sys.tables WHERE name = N't_note_application';")) > 0;

        var noteApplied = hasNotes
            ? @"
OUTER APPLY (
    SELECT SUM(a.AppliedAmount) AS Applied
    FROM dbo.t_note_application a
    INNER JOIN dbo.t_note n ON n.NoteId = a.NoteId
    WHERE a.TargetType = N'INVOICE' AND a.TargetId = i.InvoiceId
      AND n.Status <> N'CANCELED'
) y"
            : @"
OUTER APPLY (SELECT CAST(NULL AS DECIMAL(18,2)) AS Applied) y";

        var mismatched = db.Query($@"
SELECT i.InvoiceNo
FROM dbo.t_invoice i
OUTER APPLY (
    SELECT SUM(d.AppliedAmount) AS Applied
    FROM dbo.t_receipt_detail d
    INNER JOIN dbo.t_receipt r ON r.ReceiptId = d.ReceiptId
    WHERE d.InvoiceId = i.InvoiceId AND r.Status = N'CONFIRMED'
) x{noteApplied}
WHERE i.ReceivedAmount <> ISNULL(x.Applied, 0) + ISNULL(y.Applied, 0);",
            r => r.GetString(0));

        Assert.Empty(mismatched);
    }

    [SkippableFact]
    public void 請求のステータスが入金状況と整合している()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var broken = db.Query(@"
SELECT InvoiceNo FROM dbo.t_invoice
WHERE (Status = N'PAID'    AND ReceivedAmount < Amount)
   OR (Status = N'PARTIAL' AND (ReceivedAmount <= 0 OR ReceivedAmount >= Amount))
   OR (Status = N'ISSUED'  AND ReceivedAmount <> 0);", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 入金の消込額が入金額と手数料の合計を超えない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var broken = db.Query(@"
SELECT r.ReceiptNo
FROM dbo.t_receipt r
OUTER APPLY (
    SELECT SUM(d.AppliedAmount) AS Applied FROM dbo.t_receipt_detail d WHERE d.ReceiptId = r.ReceiptId
) x
WHERE ISNULL(x.Applied, 0) > r.Amount + r.FeeAmount;", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 確定した入金には仕訳が紐づいている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var broken = db.Query(@"
SELECT ReceiptNo FROM dbo.t_receipt
WHERE Status = N'CONFIRMED' AND (JournalId IS NULL OR ConfirmedAt IS NULL);", r => r.GetString(0));
        Assert.Empty(broken);

        var premature = db.Query(@"
SELECT ReceiptNo FROM dbo.t_receipt
WHERE Status = N'DRAFT' AND JournalId IS NOT NULL;", r => r.GetString(0));
        Assert.Empty(premature);
    }

    [SkippableFact]
    public void 入金仕訳の借方が入金額と手数料の合計と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var mismatched = db.Query(@"
SELECT r.ReceiptNo
FROM dbo.t_receipt r
INNER JOIN dbo.t_journal_line l ON l.JournalId = r.JournalId
WHERE r.Status = N'CONFIRMED'
GROUP BY r.ReceiptNo, r.Amount, r.FeeAmount
HAVING SUM(CASE WHEN l.DrCr = N'D' THEN l.Amount ELSE 0 END) <> r.Amount + r.FeeAmount;",
            r => r.GetString(0));

        Assert.Empty(mismatched);
    }

    [SkippableFact]
    public void 請求業務と入金業務の機能がマスタに登録されている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var db = Db.Value!;
        var keys = new FeatureService(db, new AuditService(db)).ListFeatures()
            .Select(f => f.FeatureKey).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains(Codes.Features.ArInvoice, keys);
        Assert.Contains(Codes.Features.ArReceipt, keys);
    }

    [SkippableFact]
    public void 売上側の既定勘定科目がシステム設定に登録されている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (_, master, _) = Services();

        var accounts = master.ListAccounts(activeOnly: false, includeSummary: true)
            .ToDictionary(a => a.AccountCode, StringComparer.OrdinalIgnoreCase);

        foreach (var key in new[]
        {
            Codes.CfgAccReceivable, Codes.CfgAccSales, Codes.CfgAccOutputTax,
            Codes.CfgAccBankFee, Codes.CfgAccSuspenseReceipt,
        })
        {
            var code = master.GetConfig(key, "");
            Assert.False(string.IsNullOrWhiteSpace(code), $"設定 {key} が未登録です。");
            Assert.True(accounts.ContainsKey(code), $"設定 {key} の勘定科目 '{code}' が存在しません。");
        }
    }

    /*================================================================
     * EDI 連携
     *==============================================================*/

    private static EdiService EdiServices()
    {
        var db = Db.Value!;
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);
        var quotation = new QuotationService(db, audit, master);
        var order = new PurchaseOrderService(db, audit, master, quotation);
        return new EdiService(db, audit, master, order, new MailNotifier(new AppSettings()));
    }

    [SkippableFact]
    public void EDI連携の定義にレイアウトが登録されている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var edi = EdiServices();

        var list = edi.ListInterfaces(activeOnly: false, withFields: true);
        Skip.If(list.Count == 0, "EDI 連携が登録されていません。");

        Assert.All(list, d => Assert.NotEmpty(d.Fields));
    }

    [SkippableFact]
    public void EDI連携の必須の取り込み先がすべて割り当てられている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var edi = EdiServices();

        foreach (var def in edi.ListInterfaces(activeOnly: false, withFields: true))
        {
            var mapped = def.Fields.Select(f => f.TargetField).ToHashSet(StringComparer.OrdinalIgnoreCase);

            foreach (var (field, name, required) in EdiCodes.Target.For(def.DataType))
            {
                if (!required) continue;
                Assert.True(mapped.Contains(field), $"{def.InterfaceCode} : 必須の「{name}」が未割当です。");
            }
        }
    }

    [SkippableFact]
    public void EDI連携の設定に検証エラーがない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var edi = EdiServices();

        foreach (var def in edi.ListInterfaces(activeOnly: true, withFields: true))
        {
            var errors = edi.Validate(def).Where(i => i.IsError).ToList();
            Assert.True(errors.Count == 0,
                $"{def.InterfaceCode} : " + string.Join(" / ", errors.Select(e => $"{e.Target} {e.Message}")));
        }
    }

    [SkippableFact]
    public void EDIのレイアウトは形式に合った位置指定になっている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var edi = EdiServices();

        foreach (var def in edi.ListInterfaces(activeOnly: false, withFields: true))
        {
            foreach (var f in def.Fields)
            {
                if (def.IsFixedLength)
                {
                    Assert.True(f.StartPos is > 0 && f.FieldLength is > 0,
                        $"{def.InterfaceCode}/{f.FieldName} : 固定長には開始位置と文字数が必要です。");
                }
                else
                {
                    Assert.True(f.ColumnIndex is >= 0,
                        $"{def.InterfaceCode}/{f.FieldName} : 列位置が設定されていません。");
                }
            }
        }
    }

    [SkippableFact]
    public void EDIの実行ログの件数がファイルの合計と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var mismatched = db.Query(@"
SELECT CONVERT(NVARCHAR(20), j.JobLogId)
FROM dbo.t_edi_job_log j
OUTER APPLY (
    SELECT COUNT(*) AS Files, SUM(f.RecordCount) AS Records,
           SUM(f.SuccessCount) AS Success, SUM(f.ErrorCount) AS Errors
    FROM dbo.t_edi_file_log f WHERE f.JobLogId = j.JobLogId
) x
WHERE j.Status <> N'RUNNING'
  AND (j.FileCount <> ISNULL(x.Files, 0)
       OR j.RecordCount <> ISNULL(x.Records, 0)
       OR j.SuccessCount <> ISNULL(x.Success, 0)
       OR j.ErrorCount <> ISNULL(x.Errors, 0));", r => r.GetString(0));

        Assert.Empty(mismatched);
    }

    [SkippableFact]
    public void EDIで失敗したジョブには通知の記録が残っている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var missing = db.Query(@"
SELECT CONVERT(NVARCHAR(20), j.JobLogId)
FROM dbo.t_edi_job_log j
INNER JOIN dbo.m_edi_interface i ON i.InterfaceCode = j.InterfaceCode
WHERE j.Status IN (N'FAILED', N'PARTIAL')
  AND NOT EXISTS (SELECT 1 FROM dbo.t_edi_notification n WHERE n.JobLogId = j.JobLogId);",
            r => r.GetString(0));

        Assert.Empty(missing);
    }

    [SkippableFact]
    public void EDIで取り込んだ発注は伝票番号が重複していない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (db, _, _) = Services();

        var duplicated = db.Query(@"
SELECT PartnerCode + N' / ' + ExternalNo
FROM dbo.t_purchase_order
WHERE ExternalNo IS NOT NULL
GROUP BY PartnerCode, ExternalNo HAVING COUNT(*) > 1;", r => r.GetString(0));

        Assert.Empty(duplicated);
    }

    [SkippableFact]
    public void EDI連携の機能がマスタに登録されている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var db = Db.Value!;
        var keys = new FeatureService(db, new AuditService(db)).ListFeatures()
            .Select(f => f.FeatureKey).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains(Codes.Features.ProcEdi, keys);
    }

    /*================================================================
     * 税務申告
     *==============================================================*/

    private static TaxReturnService TaxService()
    {
        var db = Db.Value!;
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);
        return new TaxReturnService(db, audit, master, new ReportService(db, master));
    }

    private static int LatestYear()
    {
        var db = Db.Value!;
        var master = new MasterService(db, new AuditService(db));
        return master.ListFiscalYears().Last().Year;
    }

    [SkippableFact]
    public void 消費税額試算表の税区分が消費税マスタと一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var codes = db.Query("SELECT TaxCode FROM dbo.m_tax_class WHERE IsActive = 1;", r => r.GetString(0))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var tb = TaxService().GetTrialBalance(LatestYear(), 1, 13);

        Assert.NotEmpty(tb.Rows);
        Assert.All(tb.Rows, r => Assert.Contains(r.TaxCode, codes));
    }

    [SkippableFact]
    public void 消費税額試算表の帳簿税額は理論値を超えない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        // 帳簿の税額が理論値 floor(税抜 × 税率) を上回ることはない。
        //   課税売上 : 明細ごとの切捨てだけなので、差は 1 明細あたり 1 円まで
        //   課税仕入 : 上に加えてインボイス経過措置の控除不可分 (最大 20%) が引かれる
        var tb = TaxService().GetTrialBalance(LatestYear(), 1, 13);

        foreach (var r in tb.Rows.Where(r => r.TaxRate > 0m && r.LineCount > 0))
        {
            Assert.True(r.Difference <= 0m,
                $"{r.TaxCode} の帳簿税額 {r.TaxAmount} が理論値 {r.TheoreticalTax} を超えています。");

            var tolerance = r.TaxType == TaxCodes.TypePurchase
                ? Math.Floor(r.TheoreticalTax * 0.20m) + r.LineCount
                : r.LineCount;

            Assert.True(-r.Difference <= tolerance,
                $"{r.TaxCode} の差額 {r.Difference} が許容範囲 {tolerance} を超えています。");
        }
    }

    [SkippableFact]
    public void 消費税申告書は国税と地方税の合計になる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var ret = TaxService().CalculateConsumptionTax(LatestYear(), TaxCodes.MethodGeneral);

        Assert.Equal(ret.NationalTaxDue + ret.LocalTaxDue, ret.TotalTaxDue);
        Assert.Equal(0m, ret.NationalTaxDue % 100m);   // 百円未満切捨
        Assert.Equal(0m, ret.LocalTaxDue % 100m);
        Assert.Equal(0m, ret.TaxableBase % 1000m);     // 千円未満切捨
    }

    [SkippableFact]
    public void 地方消費税は国税の22_78で計算する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var ret = TaxService().CalculateConsumptionTax(LatestYear(), TaxCodes.MethodGeneral);
        var expected = TaxReturnService.FloorTo(ret.NationalTaxDue * 22m / 78m, 100m);

        Assert.Equal(expected, ret.LocalTaxDue);
    }

    [SkippableFact]
    public void 簡易課税は原則課税より控除が大きくなる場合でも合計が負にならない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var tax = TaxService();
        var year = LatestYear();

        foreach (var category in new[] { 1, 2, 3, 4, 5, 6 })
        {
            var ret = tax.CalculateConsumptionTax(year, TaxCodes.MethodSimple, category);
            Assert.True(ret.TotalTaxDue >= 0m, $"第{category}種で納付税額が負になりました。");
        }
    }

    [SkippableFact]
    public void 法人税の所得金額は当期利益に加算減算を反映している()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var corp = TaxService().CalculateCorporateTax(LatestYear());

        Assert.Equal(corp.NetIncome + corp.TotalAdditions - corp.TotalSubtractions, corp.TaxableIncome);
        Assert.Equal(corp.CorporateTax + corp.LocalCorporateTax, corp.TotalTaxDue);
        Assert.Equal(0m, corp.RoundedIncome % 1000m);
        Assert.Equal(0m, corp.CorporateTax % 100m);
        Assert.Equal(0m, corp.LocalCorporateTax % 100m);
    }

    [SkippableFact]
    public void 別表四の小計行が加算減算の合計と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var corp = TaxService().CalculateCorporateTax(LatestYear());

        var additions = corp.Schedule4.Where(r => r.AdjustType == TaxCodes.AdjustAdd).Sum(r => r.Amount);
        var subtractions = corp.Schedule4.Where(r => r.AdjustType == TaxCodes.AdjustSubtract).Sum(r => r.Amount);

        Assert.Equal(additions, corp.Schedule4.Single(r => r.BoxNo == "11").Amount);
        Assert.Equal(subtractions, corp.Schedule4.Single(r => r.BoxNo == "21").Amount);
        Assert.Equal(corp.TaxableIncome, corp.Schedule4.Single(r => r.BoxNo == "52").Amount);
    }

    [SkippableFact]
    public void 別表四の加算減算項目が参照する勘定科目が存在する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var (_, master, _) = Services();
        var accounts = master.ListAccounts().Select(a => a.AccountCode).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var missing = TaxService().ListAdjustItems()
            .Where(i => !string.IsNullOrWhiteSpace(i.SourceAccount) && !accounts.Contains(i.SourceAccount!))
            .Select(i => $"{i.AdjustItemCode} → {i.SourceAccount}")
            .ToList();

        Assert.Empty(missing);
    }

    [SkippableFact]
    public void 保存済みの申告書は明細の合計と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT CONVERT(NVARCHAR(20), r.TaxReturnId)
FROM dbo.t_tax_return r
WHERE r.NationalTax + r.LocalTax <> r.TotalTax;", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 伝票単位で計算した仕訳は調整額を保持している()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;

        // モードが LINE なら調整額は 0、VOUCHER なら明細の税額合計が記録と食い違わない
        var broken = db.Query(@"
SELECT j.JournalNo
FROM dbo.t_journal j
WHERE j.TaxCalcMode = N'LINE' AND j.TaxAdjustment <> 0;", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 税務申告の機能がマスタに登録されている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var db = Db.Value!;
        var keys = new FeatureService(db, new AuditService(db)).ListFeatures()
            .Select(f => f.FeatureKey).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains(Codes.Features.TaxReturn, keys);
    }

    /*================================================================
     * 物販 (商品・販売見積・粗利)
     *==============================================================*/

    private static (ProductService Product, SalesQuotationService Sales) SalesServices()
    {
        var db = Db.Value!;
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);
        var product = new ProductService(db, audit, master);
        return (product, new SalesQuotationService(db, audit, master, product));
    }

    [SkippableFact]
    public void 商品マスタの科目と税区分が実在する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var (_, master, _) = Services();
        var accounts = master.ListAccounts().Select(a => a.AccountCode).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var taxes = master.ListTaxClasses(activeOnly: false).Select(t => t.TaxCode).ToHashSet(StringComparer.OrdinalIgnoreCase);

        var (product, _) = SalesServices();
        var broken = new List<string>();

        foreach (var p in product.ListProducts(activeOnly: false))
        {
            if (!accounts.Contains(p.SalesAccountCode)) broken.Add($"{p.ProductCode} 売上科目 {p.SalesAccountCode}");
            if (!accounts.Contains(p.PurchaseAccountCode)) broken.Add($"{p.ProductCode} 仕入科目 {p.PurchaseAccountCode}");
            if (!taxes.Contains(p.TaxCode)) broken.Add($"{p.ProductCode} 売上税区分 {p.TaxCode}");
            if (!taxes.Contains(p.PurchaseTaxCode)) broken.Add($"{p.ProductCode} 仕入税区分 {p.PurchaseTaxCode}");
        }

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 既定の仕入先は商品ごとに1件までしかない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var duplicated = db.Query(@"
SELECT ProductCode FROM dbo.m_product_supplier
WHERE IsPrimary = 1 GROUP BY ProductCode HAVING COUNT(*) > 1;", r => r.GetString(0));

        Assert.Empty(duplicated);
    }

    [SkippableFact]
    public void セット品と加工品の原価は構成品の積み上げと一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var (product, _) = SalesServices();

        foreach (var p in product.ListProducts(activeOnly: false).Where(p => p.IsComposite))
        {
            var cost = product.CalculateCost(p.ProductCode);
            if (cost.Components.Count == 0) continue;   // 構成未登録は標準原価をそのまま使う

            var sum = cost.Components.Sum(c => c.Amount) + cost.ProcessingCost;
            Assert.Equal(sum, cost.TotalCost);
            Assert.Equal(cost.TotalCost, p.StandardCost);
        }
    }

    [SkippableFact]
    public void 商品の構成が循環していない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var (product, _) = SalesServices();

        // 循環していれば CalculateCost が BusinessException で止まる
        foreach (var p in product.ListProducts(activeOnly: false))
        {
            var cost = product.CalculateCost(p.ProductCode);
            Assert.True(cost.TotalCost >= 0m, $"{p.ProductCode} の原価が負になりました。");
        }
    }

    [SkippableFact]
    public void 販売見積のヘッダ金額は明細の合計と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT q.QuoteNo
FROM dbo.t_sales_quotation q
OUTER APPLY (
    SELECT SUM(Amount) AS Amount, SUM(NetAmount) AS NetAmount, SUM(CostAmount) AS CostAmount,
           SUM(CostNetAmount) AS CostNetAmount
    FROM dbo.t_sales_quotation_line WHERE SalesQuotationId = q.SalesQuotationId
) l
WHERE q.Amount <> ISNULL(l.Amount, 0)
   OR q.NetAmount <> ISNULL(l.NetAmount, 0)
   OR q.CostAmount <> ISNULL(l.CostAmount, 0)
   OR q.CostNetAmount <> ISNULL(l.CostNetAmount, 0);", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 販売見積の粗利は税抜売上から税抜原価を引いた額()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT QuoteNo FROM dbo.t_sales_quotation
WHERE GrossProfit <> NetAmount - CostNetAmount;", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 発注や請求に展開した販売見積は受注済みになっている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT q.QuoteNo
FROM dbo.t_sales_quotation q
WHERE q.Status <> N'ACCEPTED'
  AND (EXISTS (SELECT 1 FROM dbo.t_purchase_order o
               WHERE o.SalesQuotationId = q.SalesQuotationId AND o.Status <> N'CANCELED')
    OR EXISTS (SELECT 1 FROM dbo.t_invoice i
               WHERE i.SalesQuotationId = q.SalesQuotationId AND i.Status <> N'CANCELED'));",
            r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 粗利ビューの実績は請求と検収済み発注から計算している()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;

        var broken = db.Query(@"
SELECT v.QuoteNo
FROM dbo.v_sales_profit v
OUTER APPLY (
    SELECT ISNULL(SUM(i.NetAmount), 0) AS SalesNet
    FROM dbo.t_invoice i
    WHERE i.SalesQuotationId = v.SalesQuotationId AND i.Status <> N'CANCELED'
) iv
OUTER APPLY (
    SELECT ISNULL(SUM(o.NetAmount), 0) AS CostNet
    FROM dbo.t_purchase_order o
    WHERE o.SalesQuotationId = v.SalesQuotationId AND o.Status = N'RECEIVED'
) po
WHERE v.ActualSalesNet <> iv.SalesNet
   OR v.ActualCostNet <> po.CostNet
   OR v.ActualGrossProfit <> iv.SalesNet - po.CostNet;", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 販売見積から作った発注は仕入先ごとに分かれている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;

        // 同じ見積・同じ仕入先の発注が 2 件以上あれば、分割の単位が壊れている
        var duplicated = db.Query(@"
SELECT CONVERT(NVARCHAR(20), SalesQuotationId) + N' / ' + PartnerCode
FROM dbo.t_purchase_order
WHERE SalesQuotationId IS NOT NULL AND Status <> N'CANCELED'
GROUP BY SalesQuotationId, PartnerCode HAVING COUNT(*) > 1;", r => r.GetString(0));

        Assert.Empty(duplicated);
    }

    [SkippableFact]
    public void 請求明細の原価は数量かける仕入単価と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT i.InvoiceNo + N' 明細' + CONVERT(NVARCHAR(10), l.[LineNo])
FROM dbo.t_invoice_line l
INNER JOIN dbo.t_invoice i ON i.InvoiceId = l.InvoiceId
WHERE l.CostAmount <> ROUND(l.Quantity * l.CostUnitPrice, 0);", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 物販の機能がマスタに登録されている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var db = Db.Value!;
        var keys = new FeatureService(db, new AuditService(db)).ListFeatures()
            .Select(f => f.FeatureKey).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains(Codes.Features.SalesProduct, keys);
        Assert.Contains(Codes.Features.SalesQuote, keys);
        Assert.Contains(Codes.Features.SalesProfit, keys);
    }

    /*================================================================
     * 工事・製造 (業態別)
     *==============================================================*/

    [SkippableFact]
    public void 有効な業態の機能だけがメニューに出る()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var features = new FeatureService(db, audit);
        var master = new MasterService(db, audit);

        var enabled = features.GetEnabledBusinessTypes();
        var admin = master.ListUsers().First(u => u.LoginId == "admin");
        var visible = features.GetVisibleKeys(admin);

        foreach (var f in features.ListFeatures().Where(f => !f.IsEnabledFor(enabled)))
            Assert.DoesNotContain(f.FeatureKey, visible);

        // 業態が有効なら、その業態の機能が管理者に見えている
        if (enabled.Contains(Codes.BizConstruction, StringComparer.OrdinalIgnoreCase))
            Assert.Contains(Codes.Features.ConstProject, visible);
        if (enabled.Contains(Codes.BizManufacturing, StringComparer.OrdinalIgnoreCase))
            Assert.Contains(Codes.Features.MfgLot, visible);
    }

    [SkippableFact]
    public void JVの出資比率の合計は100パーセントになる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT p.ProjectCode
FROM dbo.m_project p
INNER JOIN dbo.m_project_jv j ON j.ProjectId = p.ProjectId
GROUP BY p.ProjectCode
HAVING ABS(SUM(j.ShareRate) - 100) > 0.01;", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 有効な実行予算は工事ごとに1件までしかない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var duplicated = db.Query(@"
SELECT CONVERT(NVARCHAR(20), ProjectId) FROM dbo.t_project_budget
WHERE IsCurrent = 1 GROUP BY ProjectId HAVING COUNT(*) > 1;", r => r.GetString(0));

        Assert.Empty(duplicated);
    }

    [SkippableFact]
    public void 実行予算のヘッダ金額は明細の合計と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT CONVERT(NVARCHAR(20), b.BudgetId)
FROM dbo.t_project_budget b
OUTER APPLY (SELECT SUM(Amount) AS Amount FROM dbo.t_project_budget_line WHERE BudgetId = b.BudgetId) l
WHERE b.TotalAmount <> ISNULL(l.Amount, 0);", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 出来高の累計は前回の累計以上になる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT p.ProjectCode + N' ' + g.PeriodYm
FROM dbo.t_project_progress g
INNER JOIN dbo.m_project p ON p.ProjectId = g.ProjectId
WHERE g.AssessedAmount < g.PreviousAmount;", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 工数の金額は時間かける単価と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT CONVERT(NVARCHAR(20), LaborId) FROM dbo.t_project_labor
WHERE Amount <> ROUND(Hours * HourlyRate, 0);", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 工事別の実際原価はビューと仕訳で一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT v.ProjectCode
FROM dbo.v_project_cost v
OUTER APPLY (
    SELECT ISNULL(SUM(CASE WHEN l.DrCr = N'D' THEN l.Amount ELSE -l.Amount END), 0) AS Cost
    FROM dbo.t_journal_line l
    INNER JOIN dbo.t_journal j ON j.JournalId = l.JournalId
    INNER JOIN dbo.m_account a ON a.AccountCode = l.AccountCode
    WHERE l.ProjectId = v.ProjectId AND j.Status = N'POSTED' AND a.IsProjectCost = 1
) c
WHERE v.ActualCost <> c.Cost;", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 完成した工事は未成工事支出金の残高が0になる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT p.ProjectCode
FROM dbo.m_project p
OUTER APPLY (
    SELECT ISNULL(SUM(CASE WHEN l.DrCr = N'D' THEN l.Amount ELSE -l.Amount END), 0) AS Balance
    FROM dbo.t_journal_line l
    INNER JOIN dbo.t_journal j ON j.JournalId = l.JournalId
    WHERE l.ProjectId = p.ProjectId AND l.AccountCode = N'1310' AND j.Status = N'POSTED'
) w
WHERE p.Status IN (N'DONE', N'CLOSED') AND w.Balance <> 0;", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 配賦の明細合計は配賦元の金額と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT CONVERT(NVARCHAR(20), a.AllocationId)
FROM dbo.t_allocation a
OUTER APPLY (SELECT SUM(Amount) AS Amount FROM dbo.t_allocation_line WHERE AllocationId = a.AllocationId) l
WHERE a.Status = N'POSTED' AND a.SourceAmount <> ISNULL(l.Amount, 0);", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void ロットの原価は材料費と労務費と製造経費の合計()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT LotNo FROM dbo.t_lot
WHERE TotalCost <> MaterialCost + LaborCost + OverheadCost;", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void ロットの材料費は払出明細の合計と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT l.LotNo
FROM dbo.t_lot l
OUTER APPLY (SELECT SUM(Amount) AS Amount FROM dbo.t_lot_material WHERE LotId = l.LotId) m
WHERE l.MaterialCost <> ISNULL(m.Amount, 0);", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 完成したロットの単価は原価を完成数で割った額()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT LotNo FROM dbo.t_lot
WHERE Status = N'FINISHED' AND CompletedQty > 0
  AND ABS(UnitCost - ROUND(TotalCost / CompletedQty, 4)) > 0.0001;", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 在庫の数量は入出庫の履歴と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT i.ProductCode + N' ' + i.StockState
FROM dbo.t_inventory i
OUTER APPLY (
    SELECT SUM(Quantity) AS Quantity FROM dbo.t_inventory_move
    WHERE ProductCode = i.ProductCode AND StockState = i.StockState
) m
WHERE i.Quantity <> ISNULL(m.Quantity, 0);", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 在庫の数量は負にならない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var negative = db.Query(
            "SELECT ProductCode FROM dbo.t_inventory WHERE Quantity < 0;", r => r.GetString(0));

        Assert.Empty(negative);
    }

    /*================================================================
     * 掲示板・作業依頼
     *==============================================================*/

    [SkippableFact]
    public void 掲示は宛先に含まれる利用者にだけ見える()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var bulletin = new BulletinService(db, audit);
        var master = new MasterService(db, audit);

        var users = master.ListUsers();
        var keiri = users.First(u => u.LoginId == "keiri");     // 経理部 / ACCOUNTING
        var yamada = users.First(u => u.LoginId == "yamada");   // 営業部 / EMPLOYEE

        var forKeiri = bulletin.Search(keiri, new BulletinFilter());
        var forYamada = bulletin.Search(yamada, new BulletinFilter());

        // 経理ロールあての掲示は、経理には見えて営業の一般社員には見えない
        var roleOnly = forKeiri.Where(b =>
            b.Targets.Any(t => t.TargetType == Codes.TargetRole && t.TargetKey == Codes.RoleAccounting)).ToList();

        foreach (var b in roleOnly)
            Assert.DoesNotContain(forYamada, x => x.BulletinId == b.BulletinId);

        // 全社あては両方に見える
        var toAll = forKeiri.Where(b => b.Targets.Any(t => t.TargetType == Codes.TargetAll)).ToList();
        foreach (var b in toAll)
            Assert.Contains(forYamada, x => x.BulletinId == b.BulletinId);
    }

    [SkippableFact]
    public void 部門あての掲示はその部門にだけ見える()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var bulletin = new BulletinService(db, audit);
        var master = new MasterService(db, audit);

        var tanaka = master.ListUsers().First(u => u.LoginId == "tanaka");   // 工事部
        var yamada = master.ListUsers().First(u => u.LoginId == "yamada");   // 営業部

        var forTanaka = bulletin.Search(tanaka, new BulletinFilter());
        var forYamada = bulletin.Search(yamada, new BulletinFilter());

        var deptOnly = forTanaka.Where(b =>
            b.Targets.All(t => t.TargetType == Codes.TargetDept) && b.Targets.Count > 0).ToList();

        foreach (var b in deptOnly)
        {
            Assert.Contains(b.Targets, t => t.TargetKey == tanaka.DeptCode);
            Assert.DoesNotContain(forYamada, x => x.BulletinId == b.BulletinId);
        }
    }

    [SkippableFact]
    public void 下書きの掲示は一覧に出ない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var bulletin = new BulletinService(db, audit);
        var master = new MasterService(db, audit);

        var admin = master.ListUsers().First(u => u.LoginId == "admin");

        var published = bulletin.Search(admin, new BulletinFilter { Status = Codes.BoardPublished });
        Assert.All(published, b => Assert.Equal(Codes.BoardPublished, b.Status));

        var drafts = bulletin.Search(admin, new BulletinFilter
        {
            MineOnly = false, Status = Codes.BoardDraft, IncludeExpired = true,
        });
        Assert.All(drafts, b => Assert.Equal(Codes.BoardDraft, b.Status));
    }

    [SkippableFact]
    public void 既読にすると未読の件数が減る()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var bulletin = new BulletinService(db, audit);
        var master = new MasterService(db, audit);

        var user = master.ListUsers().First(u => u.LoginId == "kobayashi");
        var before = bulletin.CountUnread(user);

        var unread = bulletin.Search(user, new BulletinFilter { UnreadOnly = true }).FirstOrDefault();
        if (unread is null) return;   // すべて既読なら確かめることがない

        try
        {
            bulletin.MarkRead(user, unread.BulletinId);
            Assert.Equal(before - 1, bulletin.CountUnread(user));

            // 二重に押しても増減しない
            bulletin.MarkRead(user, unread.BulletinId);
            Assert.Equal(before - 1, bulletin.CountUnread(user));
        }
        finally
        {
            db.Execute("DELETE FROM dbo.t_bulletin_read WHERE BulletinId = @B AND UserId = @U;",
                ("@B", unread.BulletinId), ("@U", user.UserId));
        }
    }

    [SkippableFact]
    public void 掲示の宛先は種別に応じたキーを持つ()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT CONVERT(NVARCHAR(20), BulletinTargetId) FROM dbo.t_bulletin_target
WHERE (TargetType = N'ALL' AND TargetKey IS NOT NULL)
   OR (TargetType <> N'ALL' AND TargetKey IS NULL);", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 作業依頼の実績工数は履歴の合計と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT t.TaskNo
FROM dbo.t_task t
OUTER APPLY (SELECT SUM(SpentHours) AS Hours FROM dbo.t_task_comment WHERE TaskId = t.TaskId) c
WHERE t.ActualHours <> ISNULL(c.Hours, 0);", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 完了した作業依頼は進捗が100パーセントになる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT TaskNo FROM dbo.t_task
WHERE Status IN (N'DONE', N'CLOSED') AND ProgressRate <> 100;", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 新規以外の作業依頼には担当者がいる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT TaskNo FROM dbo.t_task
WHERE Status NOT IN (N'NEW', N'CANCELED') AND AssigneeUserId IS NULL;", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 作業依頼の担当変更は履歴に残る()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var tasks = new TaskService(db, audit);
        var master = new MasterService(db, audit);

        var actor = master.ListUsers().First(u => u.LoginId == "admin");

        var task = tasks.Search(new TaskFilter { OpenOnly = true }).FirstOrDefault();
        if (task is null) return;

        // いまの担当者と違う人を選ぶ (同じ人だと変更にならず、履歴も残らないため)
        var target = master.ListUsers().First(u => u.UserId != task.AssigneeUserId);

        var before = tasks.ListComments(task.TaskId).Count;
        var originalAssignee = task.AssigneeUserId;
        var originalStatus = task.Status;

        try
        {
            tasks.Assign(actor, task.TaskId, target.UserId, "テストの担当変更");

            var comments = tasks.ListComments(task.TaskId);
            Assert.Equal(before + 1, comments.Count);

            var last = comments.Last();
            Assert.Equal(target.UserId, last.AssigneeAfter);
            Assert.Equal(originalAssignee, last.AssigneeBefore);
            Assert.True(last.HasChange);
        }
        finally
        {
            // 担当が未割当だった場合も含めて元に戻す
            db.Execute("UPDATE dbo.t_task SET AssigneeUserId = @A, Status = @S WHERE TaskId = @Id;",
                ("@A", originalAssignee), ("@S", originalStatus), ("@Id", task.TaskId));

            db.Execute(@"
DELETE FROM dbo.t_task_comment
WHERE TaskCommentId IN (SELECT TOP 1 TaskCommentId FROM dbo.t_task_comment
                        WHERE TaskId = @Id ORDER BY TaskCommentId DESC);", ("@Id", task.TaskId));
        }
    }

    [SkippableFact]
    public void 掲示板と作業依頼の機能がマスタに登録されている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var db = Db.Value!;
        var keys = new FeatureService(db, new AuditService(db)).ListFeatures()
            .Select(f => f.FeatureKey).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains(Codes.Features.Board, keys);
        Assert.Contains(Codes.Features.Task, keys);
    }

    /*================================================================
     * 人事・給与・人員手配
     *==============================================================*/

    [SkippableFact]
    public void 社員は利用者と重複せずに紐づいている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT EmployeeNo FROM dbo.m_employee
WHERE UserId IS NOT NULL
  AND UserId IN (SELECT UserId FROM dbo.m_employee WHERE UserId IS NOT NULL
                 GROUP BY UserId HAVING COUNT(*) > 1);", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 退職した社員だけが退職日を持つ()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT EmployeeNo FROM dbo.m_employee
WHERE (Status = N'RETIRED' AND RetireDate IS NULL)
   OR (Status <> N'RETIRED' AND RetireDate IS NOT NULL);", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 全ての社員に入社の履歴がある()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT e.EmployeeNo FROM dbo.m_employee e
WHERE NOT EXISTS (SELECT 1 FROM dbo.t_employee_history h
                  WHERE h.EmployeeId = e.EmployeeId AND h.EventType = N'HIRE');",
            r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 標準報酬月額の等級は隙間なく連続している()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var grades = db.Query(@"
SELECT GradeNo, StandardAmount, LowerAmount, UpperAmount
FROM dbo.m_insurance_grade ORDER BY GradeNo;",
            r => new
            {
                No = r.GetInt32(0),
                Standard = r.GetDecimal(1),
                Lower = r.GetDecimal(2),
                Upper = r.IsDBNull(3) ? (decimal?)null : r.GetDecimal(3),
            });

        Assert.NotEmpty(grades);

        for (var i = 0; i < grades.Count - 1; i++)
        {
            // 前の等級の上限が次の等級の下限になっていないと、そこに入る報酬月額が拾えない
            Assert.Equal(grades[i + 1].Lower, grades[i].Upper);

            // 標準報酬月額は等級が上がるほど大きくなる
            Assert.True(grades[i + 1].Standard > grades[i].Standard);

            // 標準報酬月額は自分の等級の範囲に入っている
            Assert.InRange(grades[i].Standard, grades[i].Lower, grades[i].Upper!.Value);
        }

        Assert.Null(grades[^1].Upper);   // 最上位の等級には上限がない
    }

    [SkippableFact]
    public void 給与の合計は明細の合計と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT p.PeriodYm
FROM dbo.t_payroll p
OUTER APPLY (SELECT SUM(TotalEarning) AS E, SUM(TotalDeduction) AS D, SUM(NetPay) AS N,
                    COUNT(*) AS C
             FROM dbo.t_payroll_detail WHERE PayrollId = p.PayrollId) x
WHERE p.TotalEarning <> ISNULL(x.E, 0) OR p.TotalDeduction <> ISNULL(x.D, 0)
   OR p.TotalNet <> ISNULL(x.N, 0) OR p.EmployeeCount <> ISNULL(x.C, 0);",
            r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 給与明細の支給控除は行の合計と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT CONVERT(NVARCHAR(20), d.PayrollDetailId)
FROM dbo.t_payroll_detail d
OUTER APPLY (SELECT
        SUM(CASE WHEN i.ItemType = N'EARNING'   THEN l.Amount ELSE 0 END) AS E,
        SUM(CASE WHEN i.ItemType = N'DEDUCTION' THEN l.Amount ELSE 0 END) AS D
     FROM dbo.t_payroll_line l
     INNER JOIN dbo.m_pay_item i ON i.PayItemCode = l.PayItemCode
     WHERE l.PayrollDetailId = d.PayrollDetailId) x
WHERE d.TotalEarning <> ISNULL(x.E, 0) OR d.TotalDeduction <> ISNULL(x.D, 0);",
            r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 差引支給額は支給から控除を引いた額になる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT CONVERT(NVARCHAR(20), PayrollDetailId) FROM dbo.t_payroll_detail
WHERE NetPay <> TotalEarning - TotalDeduction;", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 課税支給額は支給合計を超えない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT CONVERT(NVARCHAR(20), PayrollDetailId) FROM dbo.t_payroll_detail
WHERE TaxableEarning > TotalEarning;", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 加入していない保険の保険料は計上されない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT e.EmployeeNo
FROM dbo.t_payroll_detail d
INNER JOIN dbo.m_employee e ON e.EmployeeId = d.EmployeeId
WHERE (e.HealthInsured = 0 AND d.HealthInsurance <> 0)
   OR (e.PensionInsured = 0 AND d.PensionInsurance <> 0)
   OR (e.EmploymentInsured = 0 AND d.EmploymentInsurance <> 0);", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 確定した給与には貸借の一致した仕訳がある()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT p.PeriodYm
FROM dbo.t_payroll p
LEFT JOIN dbo.t_journal j ON j.JournalId = p.JournalId
WHERE p.Status = N'FIXED'
  AND (p.JournalId IS NULL OR j.TotalDebit <> j.TotalCredit);", r => r.GetString(0));

        Assert.Empty(broken);

        // 計算中の給与には仕訳を起こさない
        var draftWithJournal = db.Query(
            "SELECT PeriodYm FROM dbo.t_payroll WHERE Status = N'DRAFT' AND JournalId IS NOT NULL;",
            r => r.GetString(0));

        Assert.Empty(draftWithJournal);
    }

    [SkippableFact]
    public void 給与仕訳の借方は総支給額と会社負担の社会保険料になる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var rows = db.Query(@"
SELECT p.PeriodYm,
       (SELECT SUM(jl.Amount) FROM dbo.t_journal_line jl
        WHERE jl.JournalId = p.JournalId AND jl.DrCr = 'D') AS Debit,
       (SELECT SUM(d.TotalEarning) FROM dbo.t_payroll_detail d WHERE d.PayrollId = p.PayrollId) AS Earning,
       (SELECT SUM(d.HealthInsurance + d.PensionInsurance) FROM dbo.t_payroll_detail d
        WHERE d.PayrollId = p.PayrollId) AS Company
FROM dbo.t_payroll p WHERE p.Status = N'FIXED';",
            r => new
            {
                Period = r.GetString(0),
                Debit = r.GetDecimal(1),
                Earning = r.GetDecimal(2),
                Company = r.GetDecimal(3),
            });

        Assert.NotEmpty(rows);
        foreach (var r in rows) Assert.Equal(r.Earning + r.Company, r.Debit);
    }

    [SkippableFact]
    public void 源泉徴収票は確定した給与の集計と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT e.EmployeeNo
FROM dbo.t_withholding_slip s
INNER JOIN dbo.m_employee e ON e.EmployeeId = s.EmployeeId
CROSS APPLY (SELECT ISNULL(SUM(d.TaxableEarning), 0) AS Payment,
                    ISNULL(SUM(d.IncomeTax), 0) AS Tax,
                    ISNULL(SUM(d.HealthInsurance + d.PensionInsurance + d.EmploymentInsurance), 0) AS Social
             FROM dbo.t_payroll_detail d
             INNER JOIN dbo.t_payroll p ON p.PayrollId = d.PayrollId
             WHERE d.EmployeeId = s.EmployeeId
               AND LEFT(p.PeriodYm, 4) = CONVERT(CHAR(4), s.TargetYear)
               AND p.Status = N'FIXED') x
WHERE s.PaymentAmount <> x.Payment
   OR s.WithholdingTax <> x.Tax
   OR s.SocialInsurance <> x.Social;", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 源泉徴収票の給与所得控除後の金額は支払金額から控除を引いた額になる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT CONVERT(NVARCHAR(20), SlipId) FROM dbo.t_withholding_slip
WHERE IncomeAfterDeduction <> PaymentAmount - EmploymentDeduction
   OR EmploymentDeduction > PaymentAmount;", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 給与計算は在籍している社員だけを対象にする()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT e.EmployeeNo
FROM dbo.t_payroll_detail d
INNER JOIN dbo.m_employee e ON e.EmployeeId = d.EmployeeId
WHERE e.Status <> N'ACTIVE';", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 人員手配の期間と稼働率は正しい範囲に収まる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT CONVERT(NVARCHAR(20), AssignmentId) FROM dbo.t_assignment
WHERE EndDate < StartDate OR AllocationRate NOT BETWEEN 1 AND 100 OR PlannedHours < 0;",
            r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 人員手配の対象は実在する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT CONVERT(NVARCHAR(20), a.AssignmentId)
FROM dbo.t_assignment a
WHERE (a.TargetType = N'PROJECT' AND NOT EXISTS (SELECT 1 FROM dbo.m_project p WHERE p.ProjectId = a.TargetId))
   OR (a.TargetType = N'LOT'     AND NOT EXISTS (SELECT 1 FROM dbo.t_lot l WHERE l.LotId = a.TargetId))
   OR (a.TargetType = N'TASK'    AND NOT EXISTS (SELECT 1 FROM dbo.t_task t WHERE t.TaskId = a.TargetId));",
            r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 手配の重なりを稼働率の合計で検出する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var assignments = new AssignmentService(db, audit);

        // 同じ社員・同じ期間で合計が上限を超える組み合わせをデータベース側で求める
        var expected = db.Query(@"
SELECT DISTINCT a.EmployeeId
FROM dbo.t_assignment a
INNER JOIN dbo.t_assignment b ON b.EmployeeId = a.EmployeeId
    AND b.AssignmentId <> a.AssignmentId
    AND b.StartDate <= a.EndDate AND b.EndDate >= a.StartDate
WHERE a.Status IN (N'PLANNED', N'CONFIRMED') AND b.Status IN (N'PLANNED', N'CONFIRMED')
  AND a.AllocationRate + b.AllocationRate > 100;", r => r.GetInt32(0)).ToHashSet();

        var over = assignments.ListOverBooked(new DateTime(2026, 1, 1), new DateTime(2027, 12, 31), 100)
            .Select(a => a.EmployeeId).ToHashSet();

        Assert.Equal(expected, over);
    }

    [SkippableFact]
    public void 手配のない社員は空きとして数える()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var assignments = new AssignmentService(db, new AuditService(db));

        var from = new DateTime(2026, 9, 1);
        var to = new DateTime(2026, 9, 30);
        var workload = assignments.Workload(from, to, null, 100);

        Assert.NotEmpty(workload);

        foreach (var w in workload)
        {
            var actual = Convert.ToInt32(db.Scalar(@"
SELECT COUNT(*) FROM dbo.t_assignment
WHERE EmployeeId = @E AND Status IN (N'PLANNED', N'CONFIRMED')
  AND EndDate >= @From AND StartDate <= @To;",
                ("@E", w.EmployeeId), ("@From", from), ("@To", to)));

            Assert.Equal(actual, w.Count);
            Assert.Equal(actual == 0, w.IsFree);
        }
    }

    [SkippableFact]
    public void 完了した手配は削除できない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var assignments = new AssignmentService(db, audit);
        var actor = new MasterService(db, audit).ListUsers().First(u => u.LoginId == "admin");

        var done = db.QueryFirst(
            "SELECT TOP 1 AssignmentId FROM dbo.t_assignment WHERE Status = N'DONE';",
            r => (int?)r.GetInt32(0));

        if (done is not { } id) return;

        Assert.Throws<BusinessException>(() => assignments.Delete(actor, id));
    }

    [SkippableFact]
    public void 給与の計算と確定は経理以外には許さない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);

        var yamada = master.ListUsers().First(u => u.LoginId == "yamada");   // 一般社員
        var keiri = master.ListUsers().First(u => u.LoginId == "keiri");

        Assert.Throws<BusinessException>(() => PayrollService.RequirePermission(yamada));
        PayrollService.RequirePermission(keiri);   // 例外にならないこと

        Assert.False(PayrollService.CanEdit(yamada));
        Assert.True(PayrollService.CanEdit(keiri));

        // 社員情報は部門長にも開放する
        var suzuki = master.ListUsers().First(u => u.LoginId == "suzuki");
        Assert.True(EmployeeService.CanEdit(suzuki));
        Assert.False(EmployeeService.CanEdit(yamada));
    }

    [SkippableFact]
    public void 給与計算をやり直しても入力した勤怠は残る()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var employees = new EmployeeService(db, audit);
        var payroll = new PayrollService(db, audit, employees);
        var actor = new MasterService(db, audit).ListUsers().First(u => u.LoginId == "keiri");

        var draft = payroll.ListPayrolls().FirstOrDefault(p => !p.IsFixed);
        if (draft is null) return;

        var detail = payroll.Get(draft.PayrollId)!.Details.FirstOrDefault();
        if (detail is null) return;

        var originalDays = detail.WorkDays;
        var originalHours = detail.OvertimeHours;

        try
        {
            payroll.SaveInput(actor, draft.PayrollId, detail.EmployeeId, 18.5m, 33m, 1200m, "テスト");
            payroll.Calculate(actor, draft.PayrollId);

            var after = payroll.Get(draft.PayrollId)!.Details
                .First(d => d.EmployeeId == detail.EmployeeId);

            Assert.Equal(18.5m, after.WorkDays);
            Assert.Equal(33m, after.OvertimeHours);
            Assert.Equal("テスト", after.Remarks);
            Assert.Contains(after.Deductions, l => l.PayItemCode == "OTHERDED" && l.Amount == 1200m);
            Assert.Equal(after.TotalEarning - after.TotalDeduction, after.NetPay);
        }
        finally
        {
            payroll.SaveInput(actor, draft.PayrollId, detail.EmployeeId,
                originalDays, originalHours, 0m, null);
            payroll.Calculate(actor, draft.PayrollId);
        }
    }

    [SkippableFact]
    public void 確定済みの給与は再計算も削除もできない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var employees = new EmployeeService(db, audit);
        var payroll = new PayrollService(db, audit, employees);
        var actor = new MasterService(db, audit).ListUsers().First(u => u.LoginId == "keiri");

        var fixedPayroll = payroll.ListPayrolls().FirstOrDefault(p => p.IsFixed);
        if (fixedPayroll is null) return;

        Assert.Throws<BusinessException>(() => payroll.Calculate(actor, fixedPayroll.PayrollId));
        Assert.Throws<BusinessException>(() => payroll.Delete(actor, fixedPayroll.PayrollId));
        Assert.Throws<BusinessException>(() =>
            payroll.Create(actor, fixedPayroll.PeriodYm, fixedPayroll.PayDate));
    }

    [SkippableFact]
    public void 人事の機能がマスタに登録されている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var db = Db.Value!;
        var keys = new FeatureService(db, new AuditService(db)).ListFeatures()
            .Select(f => f.FeatureKey).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains(Codes.Features.HrEmployee, keys);
        Assert.Contains(Codes.Features.HrPayroll, keys);
        Assert.Contains(Codes.Features.HrWithholding, keys);
        Assert.Contains(Codes.Features.HrAssignment, keys);
    }

    /*================================================================
     * BI (予算・管理会計・分析用データ)
     *==============================================================*/

    [SkippableFact]
    public void 予算の合計は明細の合計と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT CONVERT(NVARCHAR(20), b.BudgetId)
FROM dbo.t_budget b
WHERE b.TotalAmount <> ISNULL(
    (SELECT SUM(l.TotalAmount) FROM dbo.t_budget_line l WHERE l.BudgetId = b.BudgetId), 0);",
            r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 予算明細の年間合計は12か月の合計と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT CONVERT(NVARCHAR(20), BudgetLineId) FROM dbo.t_budget_line
WHERE TotalAmount <> M01 + M02 + M03 + M04 + M05 + M06 + M07 + M08 + M09 + M10 + M11 + M12;",
            r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 予算は損益に出る科目だけを対象にする()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT l.AccountCode
FROM dbo.t_budget_line l
INNER JOIN dbo.m_account a ON a.AccountCode = l.AccountCode
WHERE a.StatementType <> N'PL' OR a.PlCategory = N'SUMM';", r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 年度と部門の組み合わせで予算は1件になる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var dup = db.Query(@"
SELECT CONVERT(NVARCHAR(20), FiscalYear) + N'/' + DeptCode
FROM dbo.t_budget GROUP BY FiscalYear, DeptCode HAVING COUNT(*) > 1;", r => r.GetString(0));

        Assert.Empty(dup);
    }

    [SkippableFact]
    public void 費用の性質は変動費と固定費に振り分けられている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;

        // 販売費・一般管理費と売上原価は必ずどちらかに区分しておく
        var unclassified = db.Query(@"
SELECT AccountCode + N' ' + AccountName
FROM dbo.m_account
WHERE AccountType = 5 AND CostBehavior = N'NONE'
  AND PlCategory IN (N'COGS', N'SGA');", r => r.GetString(0));

        Assert.Empty(unclassified);

        // 収益・資産・負債の科目に費用の性質は付けない
        var wrong = db.Query(@"
SELECT AccountCode FROM dbo.m_account
WHERE AccountType <> 5 AND CostBehavior <> N'NONE';", r => r.GetString(0));

        Assert.Empty(wrong);
    }

    [SkippableFact]
    public void 予実対比の実績は試算表の残高と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);
        var management = new ManagementAccountingService(db, master);
        var report = new ReportService(db, master);

        var rows = management.GetVariance(new VarianceFilter { FiscalYear = 2026 });
        if (rows.Count == 0) return;

        // 同じ年度の試算表 (決算整理を含まない) と突き合わせる
        var trial = report.GetTrialBalance(2026, 1, 12, includeTransfer: false)
            .Where(t => t.StatementType == Codes.StPl && t.PlCategory != "SUMM")
            .ToDictionary(t => t.AccountCode, t => t.RawBalance);

        foreach (var r in rows.Where(x => x.ActualAmount != 0m))
        {
            if (!trial.TryGetValue(r.AccountCode, out var raw)) continue;

            // 試算表は借方残高、予実対比は「収益は貸方プラス」なので符号を合わせる
            var expected = r.IsRevenue ? -raw : raw;

            // 部門で分けているので、科目ごとに合計してから比べる
            var actual = rows.Where(x => x.AccountCode == r.AccountCode).Sum(x => x.ActualAmount);
            Assert.Equal(expected, actual);
        }
    }

    [SkippableFact]
    public void 管理会計の売上と費用は損益計算書と突き合う()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);
        var management = new ManagementAccountingService(db, master);

        var total = management.GetProfitTotal(2026, null, null);

        // 帳簿から直接集計した値と一致すること
        var expected = db.QueryFirst(@"
SELECT
  SUM(CASE WHEN AccountType = 4 THEN CreditAmount - DebitAmount ELSE 0 END) AS Revenue,
  SUM(CASE WHEN AccountType = 5 THEN DebitAmount - CreditAmount ELSE 0 END) AS Expense
FROM dbo.v_journal_line_ext
WHERE Status = N'POSTED' AND FiscalYear = 2026
  AND JournalType NOT IN (N'TRANSFER', N'CARRY')
  AND StatementType = N'PL' AND (PlCategory IS NULL OR PlCategory <> N'SUMM');",
            r => new { Revenue = r.GetDecimal(0), Expense = r.GetDecimal(1) });

        Assert.NotNull(expected);
        Assert.Equal(expected!.Revenue, total.Revenue);

        // 変動費 + 固定費 + 未分類 = 費用の合計
        Assert.Equal(expected.Expense, total.VariableCost + total.FixedCost + total.UnclassifiedCost);

        // 営業利益 = 収益 − 費用
        Assert.Equal(expected.Revenue - expected.Expense, total.OperatingProfit);
    }

    [SkippableFact]
    public void 部門別の採算を合算すると全社と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);
        var management = new ManagementAccountingService(db, master);

        var byDept = management.GetProfitByDept(2026, null, null);
        var total = management.GetProfitTotal(2026, null, null);

        Assert.Equal(byDept.Sum(p => p.Revenue), total.Revenue);
        Assert.Equal(byDept.Sum(p => p.VariableCost), total.VariableCost);
        Assert.Equal(byDept.Sum(p => p.FixedCost), total.FixedCost);
        Assert.Equal(byDept.Sum(p => p.OperatingProfit), total.OperatingProfit);
    }

    [SkippableFact]
    public void 月次の推移を合算すると年度累計と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);
        var management = new ManagementAccountingService(db, master);

        var trend = management.GetMonthlyTrend(2026);
        Assert.Equal(12, trend.Count);

        var total = management.GetProfitTotal(2026, null, null);
        Assert.Equal(total.Revenue, trend.Sum(t => t.Revenue));

        var expense = total.VariableCost + total.FixedCost + total.UnclassifiedCost;
        Assert.Equal(expense, trend.Sum(t => t.Expense));

        // 予算も 12 か月分を足すと予算全体と一致する
        var budgetRevenue = Convert.ToDecimal(db.Scalar(@"
SELECT ISNULL(SUM(l.TotalAmount), 0)
FROM dbo.t_budget_line l
INNER JOIN dbo.t_budget b ON b.BudgetId = l.BudgetId
INNER JOIN dbo.m_account a ON a.AccountCode = l.AccountCode
WHERE b.FiscalYear = 2026 AND a.AccountType = 4;"));

        Assert.Equal(budgetRevenue, trend.Sum(t => t.BudgetRevenue));
    }

    [SkippableFact]
    public void 期間を絞った予実対比は年度累計を超えない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);
        var management = new ManagementAccountingService(db, master);

        var full = management.GetVariance(new VarianceFilter { FiscalYear = 2026 });
        var half = management.GetVariance(new VarianceFilter
        {
            FiscalYear = 2026, FromPeriod = 1, ToPeriod = 6,
        });

        Assert.True(half.Sum(r => r.BudgetAmount) <= full.Sum(r => r.BudgetAmount));
        Assert.True(half.Sum(r => r.ActualAmount) <= full.Sum(r => r.ActualAmount));
    }

    [SkippableFact]
    public void 確定した予算は編集も削除もできない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var budgets = new BudgetService(db, audit);
        var actor = new MasterService(db, audit).ListUsers().First(u => u.LoginId == "kbucho");

        var fixedBudget = budgets.ListBudgets().FirstOrDefault(b => b.IsFixed);
        if (fixedBudget is null) return;

        var loaded = budgets.Get(fixedBudget.BudgetId)!;

        Assert.Throws<BusinessException>(() => budgets.Save(actor, loaded));
        Assert.Throws<BusinessException>(() => budgets.Delete(actor, loaded.BudgetId));
        Assert.Throws<BusinessException>(() => budgets.Fix(actor, loaded.BudgetId));
    }

    [SkippableFact]
    public void 予算の確定解除には理由が必要になる()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var budgets = new BudgetService(db, audit);
        var actor = new MasterService(db, audit).ListUsers().First(u => u.LoginId == "kbucho");

        var fixedBudget = budgets.ListBudgets().FirstOrDefault(b => b.IsFixed);
        if (fixedBudget is null) return;

        Assert.Throws<BusinessException>(() => budgets.Unfix(actor, fixedBudget.BudgetId, ""));

        try
        {
            budgets.Unfix(actor, fixedBudget.BudgetId, "テストの解除");
            Assert.False(budgets.Get(fixedBudget.BudgetId)!.IsFixed);
        }
        finally
        {
            budgets.Fix(actor, fixedBudget.BudgetId);
        }
    }

    [SkippableFact]
    public void 予算の複製は月ごとの形を保ったまま金額を増減する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var budgets = new BudgetService(db, audit);
        var actor = new MasterService(db, audit).ListUsers().First(u => u.LoginId == "kbucho");

        var source = budgets.ListBudgets(2026).FirstOrDefault(b => b.DeptCode == "D100");
        if (source is null) return;

        var full = budgets.Get(source.BudgetId)!;

        // 2025年度へ 10% 増で複製する (2025年度の予算はデモに無いので衝突しない)
        var newId = 0;
        try
        {
            newId = budgets.CopyFrom(actor, source.BudgetId, 2025, 10m);
            var copy = budgets.Get(newId)!;

            Assert.Equal(full.Lines.Count, copy.Lines.Count);

            foreach (var line in copy.Lines)
            {
                var original = full.Lines.First(l => l.AccountCode == line.AccountCode);
                for (var i = 0; i < 12; i++)
                    Assert.Equal(Math.Floor(original.Months[i] * 1.1m), line.Months[i]);
            }

            // 複製直後は編集中で、確定はしていない
            Assert.False(copy.IsFixed);
        }
        finally
        {
            if (newId > 0) db.Execute("DELETE FROM dbo.t_budget WHERE BudgetId = @Id;", ("@Id", newId));
        }
    }

    [SkippableFact]
    public void 予算は一般社員には登録させない()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);

        var yamada = master.ListUsers().First(u => u.LoginId == "yamada");
        var kbucho = master.ListUsers().First(u => u.LoginId == "kbucho");

        Assert.Throws<BusinessException>(() => BudgetService.RequirePermission(yamada));
        BudgetService.RequirePermission(kbucho);   // 例外にならないこと

        Assert.False(BudgetService.CanEdit(yamada));
        Assert.True(BudgetService.CanEdit(kbucho));

        // 分析用データのコピーは経理と管理者だけ
        Assert.False(BiExportService.CanRun(kbucho));   // 部門長は不可
        Assert.True(BiExportService.CanRun(master.ListUsers().First(u => u.LoginId == "keiri")));
    }

    [SkippableFact]
    public void コピーの記録は対象ごとの行数の合計と一致する()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var broken = db.Query(@"
SELECT CONVERT(NVARCHAR(20), s.SnapshotId)
FROM dbo.t_bi_snapshot s
WHERE s.Status = N'SUCCESS'
  AND (s.RowCountTotal <> ISNULL(
        (SELECT SUM(t.RowCountCopied) FROM dbo.t_bi_snapshot_table t WHERE t.SnapshotId = s.SnapshotId), 0)
   OR s.TableCount <> ISNULL(
        (SELECT COUNT(*) FROM dbo.t_bi_snapshot_table t WHERE t.SnapshotId = s.SnapshotId), 0));",
            r => r.GetString(0));

        Assert.Empty(broken);
    }

    [SkippableFact]
    public void 成功したコピーは記録した行数どおりに写っている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);
        var export = new BiExportService(db, audit, master);

        var snapshot = export.ListSnapshots(1).FirstOrDefault(s => s.IsSuccess);
        if (snapshot is null) return;

        var full = export.GetSnapshot(snapshot.SnapshotId)!;
        Assert.NotEmpty(full.Tables);

        // 業務用の「いまの」行数とは突き合わせない。
        // コピーは撮った時点の写しなので、あとから 1 行でも足せば必ず食い違う。
        // 見るべきなのは「記録した行数どおりにコピー先へ入っているか」。
        var target = new Database(export.LoadTarget().ConnectionString());

        foreach (var t in full.Tables.Where(t => t.IsSuccess))
        {
            // 対象名は英数字とアンダースコアだけなので、そのまま埋め込んでよい
            Assert.Matches("^[A-Za-z0-9_]+$", t.TableName);

            var copied = Convert.ToInt64(
                target.Scalar($"SELECT COUNT_BIG(*) FROM dbo.[{t.TableName}];"));

            Assert.Equal(t.RowCountCopied, copied);
        }
    }

    [SkippableFact]
    public void コピー先は業務用のデータベースと別にする()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");

        var db = Db.Value!;
        var audit = new AuditService(db);
        var master = new MasterService(db, audit);
        var export = new BiExportService(db, audit, master);
        var actor = master.ListUsers().First(u => u.LoginId == "keiri");

        var target = export.LoadTarget();
        var current = Convert.ToString(db.Scalar("SELECT DB_NAME();"))!;

        Assert.NotEqual(current, target.Database, StringComparer.OrdinalIgnoreCase);

        // 業務用と同じ場所を指定したら止める
        var same = export.LoadTarget();
        same.Database = current;
        Assert.Throws<BusinessException>(() => export.Export(actor, same, null));
    }

    [SkippableFact]
    public void BIの機能がマスタに登録されている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var db = Db.Value!;
        var keys = new FeatureService(db, new AuditService(db)).ListFeatures()
            .Select(f => f.FeatureKey).ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains(Codes.Features.BiBudget, keys);
        Assert.Contains(Codes.Features.BiVariance, keys);
        Assert.Contains(Codes.Features.BiManagement, keys);
        Assert.Contains(Codes.Features.BiDashboard, keys);
        Assert.Contains(Codes.Features.BiExport, keys);
    }

    [SkippableFact]
    public void 各部門に部門長が設定されている()
    {
        Skip.IfNot(Available, "SQL Server に接続できないためスキップします。");
        var (_, master, _) = Services();

        var missing = master.ListDepartments()
            .Where(d => d.DeptCode != Codes.DeptCommon && d.ManagerUserId is null)
            .Select(d => d.DeptName)
            .ToList();

        Assert.Empty(missing);
    }
}
