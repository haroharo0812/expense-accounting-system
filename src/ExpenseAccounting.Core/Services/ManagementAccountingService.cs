using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 管理会計。
///
/// 財務会計 (試算表・財務諸表) が「制度に沿って外へ出す数字」なのに対し、
/// こちらは「社内で判断するための数字」を出す。
///
///   ・予実対比      : 予算と実績を並べ、差異と達成率を見る
///   ・限界利益      : 費用を変動費と固定費に分け、売上に対する伸びしろを見る
///   ・損益分岐点    : 固定費を賄うのに必要な売上高を求める
///   ・月次の推移    : グラフに載せる 12 か月分の数字
///
/// 実績は転記済みの仕訳だけを集計する。
/// 決算振替 (TRANSFER) と繰越 (CARRY) は、期中の損益を二重に数えないため除く。
/// </summary>
public sealed class ManagementAccountingService
{
    private readonly Database _db;
    private readonly MasterService _master;

    public ManagementAccountingService(Database db, MasterService master)
    {
        _db = db;
        _master = master;
    }

    /// <summary>勘定科目区分から見た表示上の符号 (収益は貸方プラス、費用は借方プラス)。</summary>
    private static decimal Signed(byte accountType, decimal debitMinusCredit) =>
        accountType is Codes.TypeAsset or Codes.TypeExpense ? debitMinusCredit : -debitMinusCredit;

    /// <summary>期中の損益を集める共通の条件。</summary>
    private const string ActualWhere = @"
WHERE v.Status = @Posted
  AND v.FiscalYear = @Year
  AND v.JournalType NOT IN (@Transfer, @Carry)
  AND v.StatementType = N'PL'
  AND (v.PlCategory IS NULL OR v.PlCategory <> N'SUMM')
  AND (@FromP IS NULL OR v.PeriodNo >= @FromP)
  AND (@ToP IS NULL OR v.PeriodNo <= @ToP)
  AND (@Dept IS NULL OR v.DeptCode = @Dept)";

    private (string, object?)[] ActualParams(VarianceFilter f) => new (string, object?)[]
    {
        ("@Posted", Codes.JnlPosted), ("@Year", f.FiscalYear),
        ("@Transfer", Codes.JnlTransfer), ("@Carry", Codes.JnlCarry),
        ("@FromP", f.FromPeriod), ("@ToP", f.ToPeriod), ("@Dept", f.DeptCode),
    };

    /*================================================================
     * 予実対比
     *==============================================================*/

    /// <summary>
    /// 予算と実績を突き合わせる。
    ///
    /// 予算は月ごとの列を持つので、指定された期間の列だけを足す。
    /// 予算にしかない科目・実績にしかない科目のどちらも落とさないよう、
    /// 科目コードで突き合わせてから片側が無い分を 0 として扱う。
    /// </summary>
    public List<VarianceRow> GetVariance(VarianceFilter f)
    {
        var months = MonthColumns(f.FromPeriod, f.ToPeriod);

        var budget = _db.Query($@"
SELECT b.DeptCode, d.DeptName, l.AccountCode, a.AccountName, a.AccountType, a.CostBehavior,
       {months} AS Amount
FROM dbo.t_budget_line l
INNER JOIN dbo.t_budget b ON b.BudgetId = l.BudgetId
INNER JOIN dbo.m_department d ON d.DeptCode = b.DeptCode
INNER JOIN dbo.m_account a ON a.AccountCode = l.AccountCode
WHERE b.FiscalYear = @Year
  AND (@Dept IS NULL OR b.DeptCode = @Dept);",
            r => new VarianceRow
            {
                DeptCode = Database.GetString(r, "DeptCode"),
                DeptName = Database.GetString(r, "DeptName"),
                AccountCode = Database.GetString(r, "AccountCode"),
                AccountName = Database.GetString(r, "AccountName"),
                AccountType = Database.GetByte(r, "AccountType"),
                CostBehavior = Database.GetStringOrNull(r, "CostBehavior"),
                BudgetAmount = Database.GetDecimal(r, "Amount"),
            }, ("@Year", f.FiscalYear), ("@Dept", f.DeptCode));

        var actual = _db.Query(@"
SELECT v.DeptCode, d.DeptName, v.AccountCode, v.AccountName, v.AccountType, v.CostBehavior,
       SUM(v.DebitAmount) - SUM(v.CreditAmount) AS Raw
FROM dbo.v_journal_line_ext v
INNER JOIN dbo.m_department d ON d.DeptCode = v.DeptCode
" + ActualWhere + @"
GROUP BY v.DeptCode, d.DeptName, v.AccountCode, v.AccountName, v.AccountType, v.CostBehavior;",
            r => new VarianceRow
            {
                DeptCode = Database.GetString(r, "DeptCode"),
                DeptName = Database.GetString(r, "DeptName"),
                AccountCode = Database.GetString(r, "AccountCode"),
                AccountName = Database.GetString(r, "AccountName"),
                AccountType = Database.GetByte(r, "AccountType"),
                CostBehavior = Database.GetStringOrNull(r, "CostBehavior"),
                ActualAmount = Signed(Database.GetByte(r, "AccountType"), Database.GetDecimal(r, "Raw")),
            }, ActualParams(f));

        return f.GroupByDept ? MergeByDept(budget, actual) : MergeByAccount(budget, actual);
    }

    /// <summary>部門 × 科目で突き合わせる。</summary>
    private static List<VarianceRow> MergeByAccount(List<VarianceRow> budget, List<VarianceRow> actual)
    {
        var map = new Dictionary<(string, string), VarianceRow>();

        foreach (var b in budget)
        {
            map[(b.DeptCode, b.AccountCode)] = b;
        }

        foreach (var a in actual)
        {
            if (map.TryGetValue((a.DeptCode, a.AccountCode), out var row)) row.ActualAmount = a.ActualAmount;
            else map[(a.DeptCode, a.AccountCode)] = a;
        }

        return map.Values
            .Where(r => r.BudgetAmount != 0m || r.ActualAmount != 0m)
            .OrderBy(r => r.DeptCode).ThenBy(r => r.AccountCode)
            .ToList();
    }

    /// <summary>部門ごとにまとめる (科目は「収益」「費用」の 2 行に集約する)。</summary>
    private static List<VarianceRow> MergeByDept(List<VarianceRow> budget, List<VarianceRow> actual)
    {
        var map = new Dictionary<(string, byte), VarianceRow>();

        VarianceRow Row(string deptCode, string deptName, byte type)
        {
            if (map.TryGetValue((deptCode, type), out var existing)) return existing;

            var row = new VarianceRow
            {
                DeptCode = deptCode,
                DeptName = deptName,
                AccountCode = type == Codes.TypeRevenue ? "REVENUE" : "EXPENSE",
                AccountName = type == Codes.TypeRevenue ? "収益" : "費用",
                AccountType = type,
            };
            map[(deptCode, type)] = row;
            return row;
        }

        foreach (var b in budget) Row(b.DeptCode, b.DeptName, b.AccountType).BudgetAmount += b.BudgetAmount;
        foreach (var a in actual) Row(a.DeptCode, a.DeptName, a.AccountType).ActualAmount += a.ActualAmount;

        return map.Values
            .Where(r => r.BudgetAmount != 0m || r.ActualAmount != 0m)
            .OrderBy(r => r.DeptCode).ThenBy(r => r.AccountType)
            .ToList();
    }

    /// <summary>期間に当たる予算の月列を足し合わせる SQL 式を作る。</summary>
    private static string MonthColumns(int? fromPeriod, int? toPeriod)
    {
        var from = Math.Clamp(fromPeriod ?? 1, 1, 12);
        var to = Math.Clamp(toPeriod ?? 12, 1, 12);
        if (to < from) (from, to) = (to, from);

        return string.Join(" + ", Enumerable.Range(from, to - from + 1).Select(i => $"l.M{i:00}"));
    }

    /*================================================================
     * 限界利益・損益分岐点
     *==============================================================*/

    /// <summary>
    /// 部門ごとの採算。売上高・変動費・固定費を集計し、
    /// 限界利益と損益分岐点売上高を求める。
    /// </summary>
    public List<ManagementProfit> GetProfitByDept(int fiscalYear, int? fromPeriod, int? toPeriod)
    {
        var f = new VarianceFilter { FiscalYear = fiscalYear, FromPeriod = fromPeriod, ToPeriod = toPeriod };

        var rows = _db.Query(@"
SELECT v.DeptCode, d.DeptName, v.AccountType, v.CostBehavior,
       SUM(v.DebitAmount) - SUM(v.CreditAmount) AS Raw
FROM dbo.v_journal_line_ext v
INNER JOIN dbo.m_department d ON d.DeptCode = v.DeptCode
" + ActualWhere + @"
GROUP BY v.DeptCode, d.DeptName, v.AccountType, v.CostBehavior
ORDER BY v.DeptCode;",
            r => new
            {
                DeptCode = Database.GetString(r, "DeptCode"),
                DeptName = Database.GetString(r, "DeptName"),
                Type = Database.GetByte(r, "AccountType"),
                Behavior = Database.GetStringOrNull(r, "CostBehavior"),
                Amount = Signed(Database.GetByte(r, "AccountType"), Database.GetDecimal(r, "Raw")),
            }, ActualParams(f));

        var map = new Dictionary<string, ManagementProfit>();

        foreach (var r in rows)
        {
            if (!map.TryGetValue(r.DeptCode, out var p))
            {
                p = new ManagementProfit { DeptCode = r.DeptCode, DeptName = r.DeptName };
                map[r.DeptCode] = p;
            }

            if (r.Type == Codes.TypeRevenue) p.Revenue += r.Amount;
            else if (r.Behavior == Codes.CostVariable) p.VariableCost += r.Amount;
            else if (r.Behavior == Codes.CostFixed) p.FixedCost += r.Amount;
            else p.UnclassifiedCost += r.Amount;
        }

        return map.Values.OrderBy(p => p.DeptCode).ToList();
    }

    /// <summary>全社の採算 (部門別を合算したもの)。</summary>
    public ManagementProfit GetProfitTotal(int fiscalYear, int? fromPeriod, int? toPeriod)
    {
        var byDept = GetProfitByDept(fiscalYear, fromPeriod, toPeriod);

        return new ManagementProfit
        {
            DeptCode = Codes.DeptCommon,
            DeptName = "全社",
            Revenue = byDept.Sum(p => p.Revenue),
            VariableCost = byDept.Sum(p => p.VariableCost),
            FixedCost = byDept.Sum(p => p.FixedCost),
            UnclassifiedCost = byDept.Sum(p => p.UnclassifiedCost),
        };
    }

    /// <summary>変動費・固定費に区分していない費用科目 (画面で注意を出すのに使う)。</summary>
    public List<Account> ListUnclassifiedAccounts() =>
        _master.ListAccounts()
            .Where(a => a.AccountType == Codes.TypeExpense
                     && a.CostBehavior == Codes.CostNone
                     && a.PlCategory != "TAX")
            .ToList();

    /*================================================================
     * 月次の推移 (グラフの元データ)
     *==============================================================*/

    /// <summary>年度 12 か月分の収益・費用と、その月の予算。</summary>
    public List<MonthlyTrend> GetMonthlyTrend(int fiscalYear, string? deptCode = null)
    {
        var actual = _db.Query(@"
SELECT v.PeriodNo, v.AccountType, SUM(v.DebitAmount) - SUM(v.CreditAmount) AS Raw
FROM dbo.v_journal_line_ext v
WHERE v.Status = @Posted
  AND v.FiscalYear = @Year
  AND v.JournalType NOT IN (@Transfer, @Carry)
  AND v.StatementType = N'PL'
  AND (v.PlCategory IS NULL OR v.PlCategory <> N'SUMM')
  AND v.PeriodNo BETWEEN 1 AND 12
  AND (@Dept IS NULL OR v.DeptCode = @Dept)
GROUP BY v.PeriodNo, v.AccountType;",
            r => new
            {
                Period = Database.GetInt(r, "PeriodNo"),
                Type = Database.GetByte(r, "AccountType"),
                Amount = Signed(Database.GetByte(r, "AccountType"), Database.GetDecimal(r, "Raw")),
            },
            ("@Posted", Codes.JnlPosted), ("@Year", fiscalYear),
            ("@Transfer", Codes.JnlTransfer), ("@Carry", Codes.JnlCarry), ("@Dept", deptCode));

        var budget = _db.Query(@"
SELECT a.AccountType,
       SUM(l.M01) AS M01, SUM(l.M02) AS M02, SUM(l.M03) AS M03, SUM(l.M04) AS M04,
       SUM(l.M05) AS M05, SUM(l.M06) AS M06, SUM(l.M07) AS M07, SUM(l.M08) AS M08,
       SUM(l.M09) AS M09, SUM(l.M10) AS M10, SUM(l.M11) AS M11, SUM(l.M12) AS M12
FROM dbo.t_budget_line l
INNER JOIN dbo.t_budget b ON b.BudgetId = l.BudgetId
INNER JOIN dbo.m_account a ON a.AccountCode = l.AccountCode
WHERE b.FiscalYear = @Year AND (@Dept IS NULL OR b.DeptCode = @Dept)
GROUP BY a.AccountType;",
            r =>
            {
                var months = new decimal[12];
                for (var i = 0; i < 12; i++) months[i] = Database.GetDecimal(r, $"M{i + 1:00}");
                return new { Type = Database.GetByte(r, "AccountType"), Months = months };
            }, ("@Year", fiscalYear), ("@Dept", deptCode));

        var periods = _db.Query(@"
SELECT PeriodNo, StartDate FROM dbo.m_fiscal_period
WHERE FiscalYear = @Year AND PeriodNo BETWEEN 1 AND 12
ORDER BY PeriodNo;",
            r => new
            {
                No = Database.GetInt(r, "PeriodNo"),
                // 期首が 4 月とは限らないので、期間の開始日から「n月」を作る
                Name = Database.GetDate(r, "StartDate").ToString("M月"),
            }, ("@Year", fiscalYear));

        var list = new List<MonthlyTrend>();

        for (var no = 1; no <= 12; no++)
        {
            var name = periods.FirstOrDefault(p => p.No == no)?.Name ?? $"第{no}期間";

            list.Add(new MonthlyTrend
            {
                PeriodNo = no,
                PeriodName = name,
                Revenue = actual.Where(a => a.Period == no && a.Type == Codes.TypeRevenue).Sum(a => a.Amount),
                Expense = actual.Where(a => a.Period == no && a.Type == Codes.TypeExpense).Sum(a => a.Amount),
                BudgetRevenue = budget.Where(b => b.Type == Codes.TypeRevenue).Sum(b => b.Months[no - 1]),
                BudgetExpense = budget.Where(b => b.Type == Codes.TypeExpense).Sum(b => b.Months[no - 1]),
            });
        }

        return list;
    }

    /// <summary>費用の内訳 (円グラフ用)。金額の大きい順に返す。</summary>
    public List<(string Name, decimal Amount)> GetExpenseBreakdown(
        int fiscalYear, int? fromPeriod, int? toPeriod, string? deptCode, int topCount = 8)
    {
        var f = new VarianceFilter
        {
            FiscalYear = fiscalYear, FromPeriod = fromPeriod, ToPeriod = toPeriod, DeptCode = deptCode,
        };

        var rows = _db.Query(@"
SELECT v.AccountName, SUM(v.DebitAmount) - SUM(v.CreditAmount) AS Raw
FROM dbo.v_journal_line_ext v
" + ActualWhere + @"
  AND v.AccountType = 5
GROUP BY v.AccountName
ORDER BY SUM(v.DebitAmount) - SUM(v.CreditAmount) DESC;",
            r => (Name: Database.GetString(r, "AccountName"), Amount: Database.GetDecimal(r, "Raw")),
            ActualParams(f));

        var positive = rows.Where(x => x.Amount > 0m).ToList();
        if (positive.Count <= topCount) return positive;

        var top = positive.Take(topCount).ToList();
        top.Add(("その他", positive.Skip(topCount).Sum(x => x.Amount)));
        return top;
    }

    /// <summary>目標限界利益率(%)。設定から読む。</summary>
    public decimal TargetMarginRate()
    {
        var v = _master.GetConfig(Codes.CfgBiMarginRate, "35.0");
        return decimal.TryParse(v, out var d) ? d : 35.0m;
    }
}
