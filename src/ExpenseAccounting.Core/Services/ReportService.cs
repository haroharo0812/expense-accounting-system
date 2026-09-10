using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 会計帳票。
///
/// 集計の考え方
///  ・期首残高 : t_opening_balance (前期繰越)
///  ・期中増減 : 転記済み (POSTED) の仕訳明細
///  ・次期繰越仕訳 (CARRY) は期首残高と二重計上になるため常に除外する
///  ・損益振替仕訳 (TRANSFER) は損益計算書・貸借対照表からは除外し、
///    当期純利益を別途 PL から算出して純資産に加算する
/// </summary>
public sealed class ReportService
{
    private readonly Database _db;
    private readonly MasterService _master;

    public ReportService(Database db, MasterService master)
    {
        _db = db;
        _master = master;
    }

    /// <summary>勘定科目区分から見た表示上の符号 (資産・費用は借方プラス)。</summary>
    private static decimal Signed(byte accountType, decimal rawBalance) =>
        accountType is Codes.TypeAsset or Codes.TypeExpense ? rawBalance : -rawBalance;

    /*================================================================
     * 合計残高試算表
     *==============================================================*/

    /// <summary>
    /// 合計残高試算表。
    /// 期首列には「会計期首残高 + 開始期間より前の仕訳」を集計する。
    /// </summary>
    public List<TrialBalanceRow> GetTrialBalance(
        int fiscalYear, int fromPeriod, int toPeriod, string? deptCode = null, bool includeTransfer = false)
    {
        const string sql = @"
WITH ob AS (
    SELECT AccountCode,
           SUM(DebitAmount)  AS Dr,
           SUM(CreditAmount) AS Cr
    FROM dbo.t_opening_balance
    WHERE FiscalYear = @Fy
      AND (@Dept IS NULL OR DeptCode = @Dept)
    GROUP BY AccountCode
),
prior AS (
    SELECT AccountCode,
           SUM(DebitAmount)  AS Dr,
           SUM(CreditAmount) AS Cr
    FROM dbo.v_journal_line_ext
    WHERE Status = @Posted
      AND FiscalYear = @Fy
      AND PeriodNo < @FromP
      AND JournalType <> @Carry
      AND (@IncludeTransfer = 1 OR JournalType <> @Transfer)
      AND (@Dept IS NULL OR DeptCode = @Dept)
    GROUP BY AccountCode
),
cur AS (
    SELECT AccountCode,
           SUM(DebitAmount)  AS Dr,
           SUM(CreditAmount) AS Cr
    FROM dbo.v_journal_line_ext
    WHERE Status = @Posted
      AND FiscalYear = @Fy
      AND PeriodNo BETWEEN @FromP AND @ToP
      AND JournalType <> @Carry
      AND (@IncludeTransfer = 1 OR JournalType <> @Transfer)
      AND (@Dept IS NULL OR DeptCode = @Dept)
    GROUP BY AccountCode
)
SELECT a.AccountCode, a.AccountName, a.AccountType, a.NormalBalance, a.StatementType,
       a.BsCategory, a.PlCategory, a.DisplayOrder,
       ISNULL(ob.Dr, 0) + ISNULL(prior.Dr, 0) AS OpeningDebit,
       ISNULL(ob.Cr, 0) + ISNULL(prior.Cr, 0) AS OpeningCredit,
       ISNULL(cur.Dr, 0) AS PeriodDebit,
       ISNULL(cur.Cr, 0) AS PeriodCredit
FROM dbo.m_account a
LEFT JOIN ob    ON ob.AccountCode = a.AccountCode
LEFT JOIN prior ON prior.AccountCode = a.AccountCode
LEFT JOIN cur   ON cur.AccountCode = a.AccountCode
ORDER BY a.DisplayOrder, a.AccountCode;";

        return _db.Query(sql, r => new TrialBalanceRow
        {
            AccountCode = Database.GetString(r, "AccountCode"),
            AccountName = Database.GetString(r, "AccountName"),
            AccountType = Database.GetByte(r, "AccountType"),
            NormalBalance = Database.GetChar(r, "NormalBalance"),
            StatementType = Database.GetString(r, "StatementType"),
            BsCategory = Database.GetStringOrNull(r, "BsCategory"),
            PlCategory = Database.GetStringOrNull(r, "PlCategory"),
            DisplayOrder = Database.GetInt(r, "DisplayOrder"),
            OpeningDebit = Database.GetDecimal(r, "OpeningDebit"),
            OpeningCredit = Database.GetDecimal(r, "OpeningCredit"),
            PeriodDebit = Database.GetDecimal(r, "PeriodDebit"),
            PeriodCredit = Database.GetDecimal(r, "PeriodCredit"),
        },
        ("@Fy", fiscalYear), ("@FromP", fromPeriod), ("@ToP", toPeriod),
        ("@Dept", string.IsNullOrWhiteSpace(deptCode) ? null : deptCode),
        ("@Posted", Codes.JnlPosted), ("@Carry", Codes.JnlCarry),
        ("@Transfer", Codes.JnlTransfer), ("@IncludeTransfer", includeTransfer));
    }

    /*================================================================
     * 総勘定元帳
     *==============================================================*/

    /// <summary>総勘定元帳。相手勘定を含む明細と累計残高を返す。</summary>
    public List<LedgerRow> GetLedger(int fiscalYear, string accountCode, int fromPeriod, int toPeriod, string? deptCode = null)
    {
        var account = _master.GetAccount(accountCode)
            ?? throw new BusinessException($"勘定科目 '{accountCode}' が見つかりません。");

        // 期首残高 + 開始期間より前の累計
        const string openingSql = @"
SELECT
  ISNULL((SELECT SUM(DebitAmount) - SUM(CreditAmount)
          FROM dbo.t_opening_balance
          WHERE FiscalYear = @Fy AND AccountCode = @Acc
            AND (@Dept IS NULL OR DeptCode = @Dept)), 0)
+ ISNULL((SELECT SUM(DebitAmount) - SUM(CreditAmount)
          FROM dbo.v_journal_line_ext
          WHERE Status = @Posted AND FiscalYear = @Fy AND AccountCode = @Acc
            AND PeriodNo < @FromP AND JournalType <> @Carry
            AND (@Dept IS NULL OR DeptCode = @Dept)), 0) AS Opening;";

        var opening = Convert.ToDecimal(_db.Scalar(openingSql,
            ("@Fy", fiscalYear), ("@Acc", accountCode), ("@FromP", fromPeriod),
            ("@Dept", string.IsNullOrWhiteSpace(deptCode) ? null : deptCode),
            ("@Posted", Codes.JnlPosted), ("@Carry", Codes.JnlCarry)) ?? 0m);

        const string sql = @"
SELECT l.JournalDate, l.JournalId, l.JournalNo, l.JournalType, l.[LineNo],
       ISNULL(NULLIF(l.LineDescription, N''), l.JournalDescription) AS Description,
       l.DeptCode, d.DeptName, p.PartnerName,
       l.DebitAmount, l.CreditAmount,
       ISNULL(STUFF((
           SELECT N' / ' + a2.AccountName
           FROM dbo.t_journal_line c
           INNER JOIN dbo.m_account a2 ON a2.AccountCode = c.AccountCode
           WHERE c.JournalId = l.JournalId AND c.DrCr <> l.DrCr
           GROUP BY a2.AccountName
           FOR XML PATH(N''), TYPE).value(N'.', N'NVARCHAR(MAX)'), 1, 3, N''), N'諸口') AS CounterAccount
FROM dbo.v_journal_line_ext l
LEFT JOIN dbo.m_department d ON d.DeptCode = l.DeptCode
LEFT JOIN dbo.m_partner p ON p.PartnerCode = l.PartnerCode
WHERE l.Status = @Posted
  AND l.FiscalYear = @Fy
  AND l.AccountCode = @Acc
  AND l.PeriodNo BETWEEN @FromP AND @ToP
  AND l.JournalType <> @Carry
  AND (@Dept IS NULL OR l.DeptCode = @Dept)
ORDER BY l.JournalDate, l.JournalId, l.[LineNo];";

        var rows = _db.Query(sql, r => new LedgerRow
        {
            JournalDate = Database.GetDate(r, "JournalDate"),
            JournalId = Database.GetInt(r, "JournalId"),
            JournalNo = Database.GetString(r, "JournalNo"),
            JournalType = Database.GetString(r, "JournalType"),
            LineNo = Database.GetInt(r, "LineNo"),
            Description = Database.GetStringOrNull(r, "Description") ?? "",
            DeptCode = Database.GetString(r, "DeptCode"),
            DeptName = Database.GetStringOrNull(r, "DeptName"),
            PartnerName = Database.GetStringOrNull(r, "PartnerName"),
            DebitAmount = Database.GetDecimal(r, "DebitAmount"),
            CreditAmount = Database.GetDecimal(r, "CreditAmount"),
            CounterAccount = Database.GetStringOrNull(r, "CounterAccount") ?? "諸口",
        },
        ("@Fy", fiscalYear), ("@Acc", accountCode), ("@FromP", fromPeriod), ("@ToP", toPeriod),
        ("@Dept", string.IsNullOrWhiteSpace(deptCode) ? null : deptCode),
        ("@Posted", Codes.JnlPosted), ("@Carry", Codes.JnlCarry));

        // 先頭に前期繰越行を入れて累計残高を計算する
        var result = new List<LedgerRow>(rows.Count + 1)
        {
            new()
            {
                JournalDate = DateTime.MinValue,
                JournalNo = "",
                Description = "前期繰越",
                CounterAccount = "",
                DebitAmount = opening > 0 ? opening : 0m,
                CreditAmount = opening < 0 ? -opening : 0m,
                RunningBalance = opening,
                DisplayBalance = Signed(account.AccountType, opening),
            }
        };

        var running = opening;
        foreach (var row in rows)
        {
            running += row.DebitAmount - row.CreditAmount;
            row.RunningBalance = running;
            row.DisplayBalance = Signed(account.AccountType, running);
            result.Add(row);
        }

        return result;
    }

    /*================================================================
     * 補助元帳 (部門別 / 取引先別)
     *==============================================================*/

    public List<SubLedgerRow> GetSubLedgerByDept(int fiscalYear, int fromPeriod, int toPeriod, string? accountCode = null)
    {
        const string sql = @"
SELECT l.DeptCode AS KeyCode, ISNULL(d.DeptName, l.DeptCode) AS KeyName,
       l.AccountCode, l.AccountName,
       SUM(l.DebitAmount) AS Dr, SUM(l.CreditAmount) AS Cr
FROM dbo.v_journal_line_ext l
LEFT JOIN dbo.m_department d ON d.DeptCode = l.DeptCode
WHERE l.Status = @Posted AND l.FiscalYear = @Fy
  AND l.PeriodNo BETWEEN @FromP AND @ToP
  AND l.JournalType NOT IN (@Carry, @Transfer)
  AND (@Acc IS NULL OR l.AccountCode = @Acc)
GROUP BY l.DeptCode, d.DeptName, l.AccountCode, l.AccountName
HAVING SUM(l.DebitAmount) <> 0 OR SUM(l.CreditAmount) <> 0
ORDER BY l.DeptCode, l.AccountCode;";

        return _db.Query(sql, MapSubLedger,
            ("@Fy", fiscalYear), ("@FromP", fromPeriod), ("@ToP", toPeriod),
            ("@Acc", string.IsNullOrWhiteSpace(accountCode) ? null : accountCode),
            ("@Posted", Codes.JnlPosted), ("@Carry", Codes.JnlCarry), ("@Transfer", Codes.JnlTransfer));
    }

    public List<SubLedgerRow> GetSubLedgerByPartner(int fiscalYear, int fromPeriod, int toPeriod, string? accountCode = null)
    {
        const string sql = @"
SELECT l.PartnerCode AS KeyCode, ISNULL(p.PartnerName, N'(取引先なし)') AS KeyName,
       l.AccountCode, l.AccountName,
       SUM(l.DebitAmount) AS Dr, SUM(l.CreditAmount) AS Cr
FROM dbo.v_journal_line_ext l
LEFT JOIN dbo.m_partner p ON p.PartnerCode = l.PartnerCode
WHERE l.Status = @Posted AND l.FiscalYear = @Fy
  AND l.PeriodNo BETWEEN @FromP AND @ToP
  AND l.JournalType NOT IN (@Carry, @Transfer)
  AND (@Acc IS NULL OR l.AccountCode = @Acc)
GROUP BY l.PartnerCode, p.PartnerName, l.AccountCode, l.AccountName
HAVING SUM(l.DebitAmount) <> 0 OR SUM(l.CreditAmount) <> 0
ORDER BY l.PartnerCode, l.AccountCode;";

        return _db.Query(sql, MapSubLedger,
            ("@Fy", fiscalYear), ("@FromP", fromPeriod), ("@ToP", toPeriod),
            ("@Acc", string.IsNullOrWhiteSpace(accountCode) ? null : accountCode),
            ("@Posted", Codes.JnlPosted), ("@Carry", Codes.JnlCarry), ("@Transfer", Codes.JnlTransfer));
    }

    private static SubLedgerRow MapSubLedger(SqlDataReader r) => new()
    {
        KeyCode = Database.GetStringOrNull(r, "KeyCode") ?? "",
        KeyName = Database.GetString(r, "KeyName"),
        AccountCode = Database.GetString(r, "AccountCode"),
        AccountName = Database.GetString(r, "AccountName"),
        DebitAmount = Database.GetDecimal(r, "Dr"),
        CreditAmount = Database.GetDecimal(r, "Cr"),
    };

    /*================================================================
     * 損益計算書
     *==============================================================*/

    /// <summary>損益計算書。期首から toPeriod までの累計で作成する。</summary>
    public List<StatementRow> GetProfitAndLoss(int fiscalYear, int toPeriod, string? deptCode = null)
    {
        var tb = GetTrialBalance(fiscalYear, 1, toPeriod, deptCode, includeTransfer: false)
            .Where(x => x.StatementType == Codes.StPl && x.PlCategory != "SUMM")
            .ToList();

        decimal Sum(string category) => tb
            .Where(x => x.PlCategory == category)
            .Sum(x => Signed(x.AccountType, x.RawBalance));

        var rows = new List<StatementRow>();

        void AddSection(string title, string category)
        {
            rows.Add(new StatementRow(title, 0m, StatementRowKind.Section));
            var details = tb.Where(x => x.PlCategory == category && x.HasActivity)
                            .OrderBy(x => x.DisplayOrder);
            foreach (var d in details)
            {
                rows.Add(new StatementRow(d.AccountName, Signed(d.AccountType, d.RawBalance), StatementRowKind.Detail, 1)
                {
                    AccountCode = d.AccountCode,
                });
            }
            rows.Add(new StatementRow($"{title} 計", Sum(category), StatementRowKind.Subtotal, 1));
            rows.Add(new StatementRow("", 0m, StatementRowKind.Blank));
        }

        var sales = Sum("SALES");
        var cogs = Sum("COGS");
        var sga = Sum("SGA");
        var noi = Sum("NOI");
        var noe = Sum("NOE");
        var exi = Sum("EXI");
        var exe = Sum("EXE");
        var tax = Sum("TAX");

        var grossProfit = sales - cogs;
        var operatingIncome = grossProfit - sga;
        var ordinaryIncome = operatingIncome + noi - noe;
        var pretaxIncome = ordinaryIncome + exi - exe;
        var netIncome = pretaxIncome - tax;

        AddSection("売上高", "SALES");
        AddSection("売上原価", "COGS");
        rows.Add(new StatementRow("売上総利益", grossProfit, StatementRowKind.Total));
        rows.Add(new StatementRow("", 0m, StatementRowKind.Blank));

        AddSection("販売費及び一般管理費", "SGA");
        rows.Add(new StatementRow("営業利益", operatingIncome, StatementRowKind.Total));
        rows.Add(new StatementRow("", 0m, StatementRowKind.Blank));

        AddSection("営業外収益", "NOI");
        AddSection("営業外費用", "NOE");
        rows.Add(new StatementRow("経常利益", ordinaryIncome, StatementRowKind.Total));
        rows.Add(new StatementRow("", 0m, StatementRowKind.Blank));

        AddSection("特別利益", "EXI");
        AddSection("特別損失", "EXE");
        rows.Add(new StatementRow("税引前当期純利益", pretaxIncome, StatementRowKind.Total));
        rows.Add(new StatementRow("", 0m, StatementRowKind.Blank));

        AddSection("法人税、住民税及び事業税", "TAX");
        rows.Add(new StatementRow("当期純利益", netIncome, StatementRowKind.Total));

        return rows;
    }

    /// <summary>当期純利益 (貸借対照表の純資産に加算するために使う)。</summary>
    public decimal GetNetIncome(int fiscalYear, int toPeriod, string? deptCode = null)
    {
        // 収益 (貸方残) − 費用 (借方残) = −Σ(借方 − 貸方)
        return -GetTrialBalance(fiscalYear, 1, toPeriod, deptCode, includeTransfer: false)
            .Where(x => x.StatementType == Codes.StPl && x.PlCategory != "SUMM")
            .Sum(x => x.RawBalance);
    }

    /*================================================================
     * 貸借対照表
     *==============================================================*/

    /// <summary>貸借対照表。指定期間末時点で作成する。</summary>
    public List<StatementRow> GetBalanceSheet(int fiscalYear, int toPeriod, string? deptCode = null)
    {
        var tb = GetTrialBalance(fiscalYear, 1, toPeriod, deptCode, includeTransfer: false)
            .Where(x => x.StatementType == Codes.StBs)
            .ToList();

        var netIncome = GetNetIncome(fiscalYear, toPeriod, deptCode);
        var rows = new List<StatementRow>();

        decimal AddCategory(string title, string category, int indent)
        {
            rows.Add(new StatementRow(title, 0m, StatementRowKind.Section, indent));
            var details = tb.Where(x => x.BsCategory == category && x.HasActivity)
                            .OrderBy(x => x.DisplayOrder);
            decimal total = 0m;
            foreach (var d in details)
            {
                var v = Signed(d.AccountType, d.RawBalance);
                total += v;
                rows.Add(new StatementRow(d.AccountName, v, StatementRowKind.Detail, indent + 1)
                {
                    AccountCode = d.AccountCode,
                });
            }
            rows.Add(new StatementRow($"{title}合計", total, StatementRowKind.Subtotal, indent + 1));
            return total;
        }

        rows.Add(new StatementRow("【資産の部】", 0m, StatementRowKind.Section));
        var ca = AddCategory("流動資産", "CA", 0);
        rows.Add(new StatementRow("", 0m, StatementRowKind.Blank));
        var fa = AddCategory("固定資産", "FA", 0);
        rows.Add(new StatementRow("", 0m, StatementRowKind.Blank));
        rows.Add(new StatementRow("資産合計", ca + fa, StatementRowKind.Total));
        rows.Add(new StatementRow("", 0m, StatementRowKind.Blank));

        rows.Add(new StatementRow("【負債の部】", 0m, StatementRowKind.Section));
        var cl = AddCategory("流動負債", "CL", 0);
        rows.Add(new StatementRow("", 0m, StatementRowKind.Blank));
        var fl = AddCategory("固定負債", "FL", 0);
        rows.Add(new StatementRow("", 0m, StatementRowKind.Blank));
        rows.Add(new StatementRow("負債合計", cl + fl, StatementRowKind.Total));
        rows.Add(new StatementRow("", 0m, StatementRowKind.Blank));

        rows.Add(new StatementRow("【純資産の部】", 0m, StatementRowKind.Section));
        decimal na = 0m;
        foreach (var d in tb.Where(x => x.BsCategory == "NA" && x.HasActivity).OrderBy(x => x.DisplayOrder))
        {
            var v = Signed(d.AccountType, d.RawBalance);
            na += v;
            rows.Add(new StatementRow(d.AccountName, v, StatementRowKind.Detail, 1) { AccountCode = d.AccountCode });
        }
        rows.Add(new StatementRow("当期純利益", netIncome, StatementRowKind.Detail, 1));
        rows.Add(new StatementRow("純資産合計", na + netIncome, StatementRowKind.Subtotal, 1));
        rows.Add(new StatementRow("", 0m, StatementRowKind.Blank));
        rows.Add(new StatementRow("負債・純資産合計", cl + fl + na + netIncome, StatementRowKind.Total));

        var diff = (ca + fa) - (cl + fl + na + netIncome);
        if (diff != 0m)
        {
            rows.Add(new StatementRow("", 0m, StatementRowKind.Blank));
            rows.Add(new StatementRow($"※ 貸借差額 {diff:N0} 円 : 仕訳の整合性を確認してください", diff, StatementRowKind.Total));
        }

        return rows;
    }

    /*================================================================
     * ダッシュボード
     *==============================================================*/

    public DashboardSummary GetDashboard(User user)
    {
        var s = new DashboardSummary();

        var counts = _db.QueryFirst(@"
SELECT
  (SELECT COUNT(*) FROM dbo.t_expense_request WHERE ApplicantUserId = @Me AND Status = @Draft)    AS MyDraft,
  (SELECT COUNT(*) FROM dbo.t_expense_request WHERE ApplicantUserId = @Me AND Status = @Pending)  AS MyPending,
  (SELECT COUNT(*) FROM dbo.t_expense_request WHERE ApplicantUserId = @Me AND Status = @Returned) AS MyReturned,
  (SELECT COUNT(*) FROM dbo.t_approval_task t
     INNER JOIN dbo.t_expense_request r ON r.RequestId = t.RequestId
   WHERE t.Status = @Waiting AND r.Status = @Pending AND t.StepNo = r.CurrentStepNo
     AND r.ApplicantUserId <> @Me
     AND (t.ApproverUserId = @Me OR (t.ApproverType = @RoleType AND t.ApproverRole = @MyRole))) AS ApprovalWaiting,
  (SELECT COUNT(*) FROM dbo.t_expense_request WHERE Status = @Approved AND JournalId IS NULL)     AS Unjournalized,
  (SELECT ISNULL(SUM(TotalAmount), 0) FROM dbo.t_expense_request WHERE Status = @Approved AND JournalId IS NULL) AS UnjournalizedAmt,
  (SELECT COUNT(*) FROM dbo.t_journal WHERE Status = @JnlDraft)                                   AS UnpostedJournal,
  (SELECT COUNT(*) FROM dbo.t_payable WHERE Status IN (@POpen, @PPartial))                        AS OpenPayable,
  (SELECT ISNULL(SUM(Amount - PaidAmount), 0) FROM dbo.t_payable WHERE Status IN (@POpen, @PPartial)) AS OpenPayableAmt,
  (SELECT COUNT(*) FROM dbo.t_payable WHERE Status IN (@POpen, @PPartial) AND DueDate < CAST(GETDATE() AS DATE)) AS OverduePayable,
  (SELECT COUNT(*) FROM dbo.t_general_approval_task t
     INNER JOIN dbo.t_general_request r ON r.RequestId = t.RequestId
   WHERE t.Status = @Waiting AND r.Status = @Pending AND t.StepNo = r.CurrentStepNo
     AND r.ApplicantUserId <> @Me
     AND (t.ApproverUserId = @Me OR (t.ApproverType = @RoleType AND t.ApproverRole = @MyRole))) AS GeneralWaiting,
  (SELECT COUNT(*) FROM dbo.t_general_request WHERE ApplicantUserId = @Me AND Status = @Pending) AS MyGeneralPending,
  (SELECT COUNT(*) FROM dbo.t_general_request WHERE ApplicantUserId = @Me AND Status = @Draft)   AS MyGeneralDraft;",
            r => new DashboardSummary
            {
                MyDraftCount = r.GetInt32(0),
                MyPendingCount = r.GetInt32(1),
                MyReturnedCount = r.GetInt32(2),
                ApprovalWaitingCount = r.GetInt32(3),
                UnjournalizedCount = r.GetInt32(4),
                UnjournalizedAmount = r.GetDecimal(5),
                UnpostedJournalCount = r.GetInt32(6),
                OpenPayableCount = r.GetInt32(7),
                OpenPayableAmount = r.GetDecimal(8),
                OverduePayableCount = r.GetInt32(9),
                GeneralApprovalWaitingCount = r.GetInt32(10),
                MyGeneralPendingCount = r.GetInt32(11),
                MyGeneralDraftCount = r.GetInt32(12),
            },
            ("@Me", user.UserId), ("@Draft", Codes.ReqDraft), ("@Pending", Codes.ReqPending),
            ("@Returned", Codes.ReqReturned), ("@Waiting", Codes.TaskWaiting),
            ("@RoleType", Codes.ApproverRole), ("@MyRole", user.RoleCode),
            ("@Approved", Codes.ReqApproved), ("@JnlDraft", Codes.JnlDraft),
            ("@POpen", Codes.PayableOpen), ("@PPartial", Codes.PayablePartial));

        if (counts is not null) s = counts;

        var period = _master.FindPeriodByDate(DateTime.Today);
        if (period is not null)
        {
            s.CurrentPeriodLabel = period.DisplayName + (period.IsClosed ? " (締め済)" : " (オープン)");
            s.MonthExpenseAmount = Convert.ToDecimal(_db.Scalar(@"
SELECT ISNULL(SUM(TotalAmount), 0) FROM dbo.t_expense_request
WHERE RequestDate BETWEEN @From AND @To AND Status NOT IN (@Rejected, @Canceled, @Draft);",
                ("@From", period.StartDate), ("@To", period.EndDate),
                ("@Rejected", Codes.ReqRejected), ("@Canceled", Codes.ReqCanceled),
                ("@Draft", Codes.ReqDraft)) ?? 0m);
        }
        else
        {
            s.CurrentPeriodLabel = "会計期間が未登録です";
        }

        return s;
    }

    /*================================================================
     * 経費集計 (部門別 / 費目別)
     *==============================================================*/

    public List<(string Code, string Name, decimal Amount, int Count)> GetExpenseByCategory(DateTime from, DateTime to)
    {
        return _db.Query(@"
SELECT c.CategoryCode, c.CategoryName, SUM(l.Amount) AS Amount, COUNT(*) AS Cnt
FROM dbo.t_expense_line l
INNER JOIN dbo.t_expense_request r ON r.RequestId = l.RequestId
INNER JOIN dbo.m_expense_category c ON c.CategoryCode = l.CategoryCode
WHERE r.RequestDate BETWEEN @From AND @To
  AND r.Status NOT IN (@Rejected, @Canceled, @Draft)
GROUP BY c.CategoryCode, c.CategoryName, c.DisplayOrder
ORDER BY c.DisplayOrder;",
            r => (r.GetString(0), r.GetString(1), r.GetDecimal(2), r.GetInt32(3)),
            ("@From", from.Date), ("@To", to.Date),
            ("@Rejected", Codes.ReqRejected), ("@Canceled", Codes.ReqCanceled), ("@Draft", Codes.ReqDraft));
    }

    public List<(string Code, string Name, decimal Amount, int Count)> GetExpenseByDept(DateTime from, DateTime to)
    {
        return _db.Query(@"
SELECT d.DeptCode, d.DeptName, SUM(l.Amount) AS Amount, COUNT(*) AS Cnt
FROM dbo.t_expense_line l
INNER JOIN dbo.t_expense_request r ON r.RequestId = l.RequestId
INNER JOIN dbo.m_department d ON d.DeptCode = l.DeptCode
WHERE r.RequestDate BETWEEN @From AND @To
  AND r.Status NOT IN (@Rejected, @Canceled, @Draft)
GROUP BY d.DeptCode, d.DeptName, d.DisplayOrder
ORDER BY d.DisplayOrder;",
            r => (r.GetString(0), r.GetString(1), r.GetDecimal(2), r.GetInt32(3)),
            ("@From", from.Date), ("@To", to.Date),
            ("@Rejected", Codes.ReqRejected), ("@Canceled", Codes.ReqCanceled), ("@Draft", Codes.ReqDraft));
    }
}
