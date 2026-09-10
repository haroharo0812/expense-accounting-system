namespace ExpenseAccounting.Core.Models;

/*====================================================================
 * 予算
 *==================================================================*/

/// <summary>
/// 予算。年度 × 部門で 1 件持ち、明細は勘定科目ごとに 12 か月分を横に並べる。
/// 部門 <c>*</c> は、どの部門にも配賦しない全社共通の予算を表す。
/// </summary>
public sealed class Budget
{
    public int BudgetId { get; set; }
    public int FiscalYear { get; set; } = DateTime.Today.Year;
    public string DeptCode { get; set; } = Codes.DeptCommon;
    public string? DeptName { get; set; }
    public string Title { get; set; } = "";
    public string Status { get; set; } = Codes.BudgetDraft;
    public decimal TotalAmount { get; set; }
    public string? Remarks { get; set; }
    public DateTime? FixedAt { get; set; }
    public int? FixedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }
    public byte[]? RowVer { get; set; }

    public List<BudgetLine> Lines { get; set; } = new();

    public string StatusName => Codes.BudgetStatusName(Status);
    public bool IsFixed => Status == Codes.BudgetFixed;

    /// <summary>確定した予算は編集しない。組み替えるときは解除してから直す。</summary>
    public bool IsEditable => !IsFixed;

    /// <summary>収益の予算 (売上高・完成工事高など)。</summary>
    public decimal RevenueTotal => Lines.Where(l => l.IsRevenue).Sum(l => l.TotalAmount);

    /// <summary>費用の予算。</summary>
    public decimal ExpenseTotal => Lines.Where(l => l.IsExpense).Sum(l => l.TotalAmount);

    /// <summary>予算上の利益 (収益 − 費用)。</summary>
    public decimal ProfitTotal => RevenueTotal - ExpenseTotal;

    public override string ToString() => Title;
}

/// <summary>予算明細。勘定科目 1 つにつき 1 行で、12 か月分の金額を持つ。</summary>
public sealed class BudgetLine
{
    public int BudgetLineId { get; set; }
    public int BudgetId { get; set; }
    public string AccountCode { get; set; } = "";
    public string? AccountName { get; set; }

    /// <summary>勘定科目の区分 (1=資産 … 5=費用)。収益か費用かの判定に使う。</summary>
    public byte AccountType { get; set; }

    public string? CostBehavior { get; set; }

    /// <summary>会計期間 1〜12 か月分の金額。添字 0 が第 1 期間 (期首の月)。</summary>
    public decimal[] Months { get; set; } = new decimal[12];

    public decimal TotalAmount { get; set; }
    public string? Remarks { get; set; }

    public bool IsRevenue => AccountType == Codes.TypeRevenue;
    public bool IsExpense => AccountType == Codes.TypeExpense;
    public bool IsVariable => CostBehavior == Codes.CostVariable;
    public bool IsFixedCost => CostBehavior == Codes.CostFixed;

    public string CostBehaviorName => Codes.CostBehaviorName(CostBehavior);

    /// <summary>12 か月の合計を計算し直す。</summary>
    public decimal Recalculate()
    {
        TotalAmount = Months.Sum();
        return TotalAmount;
    }

    /// <summary>月額を 12 か月へ均等に割り振る。端数は最後の月で調整する。</summary>
    public void SpreadEvenly(decimal annualAmount)
    {
        var monthly = Math.Floor(annualAmount / 12m);
        for (var i = 0; i < 12; i++) Months[i] = monthly;
        Months[11] = annualAmount - monthly * 11m;
        Recalculate();
    }
}

/*====================================================================
 * 予実対比
 *==================================================================*/

/// <summary>
/// 予実対比の 1 行。予算と実績を並べ、差異と達成率を出す。
///
/// 差異の符号は科目の性質で意味が変わるため、
/// 「良い方向か」を <see cref="IsFavorable"/> で持たせている
/// (収益は実績が多いほど良く、費用は少ないほど良い)。
/// </summary>
public sealed class VarianceRow
{
    public string DeptCode { get; set; } = "";
    public string DeptName { get; set; } = "";
    public string AccountCode { get; set; } = "";
    public string AccountName { get; set; } = "";
    public byte AccountType { get; set; }
    public string? CostBehavior { get; set; }

    public decimal BudgetAmount { get; set; }
    public decimal ActualAmount { get; set; }

    public bool IsRevenue => AccountType == Codes.TypeRevenue;
    public bool IsExpense => AccountType == Codes.TypeExpense;

    /// <summary>実績 − 予算。</summary>
    public decimal Difference => ActualAmount - BudgetAmount;

    /// <summary>予算に対する実績の割合 (%)。予算が 0 なら 0 とする。</summary>
    public decimal AchievementRate =>
        BudgetAmount == 0m ? 0m : Math.Round(ActualAmount / BudgetAmount * 100m, 1);

    /// <summary>望ましい方向の差異か。収益は超過が良く、費用は未消化が良い。</summary>
    public bool IsFavorable => IsRevenue ? Difference >= 0m : Difference <= 0m;

    /// <summary>注意して見るべき行か (予算があり、望ましくない方向に 10% 以上ずれている)。</summary>
    public bool NeedsAttention =>
        BudgetAmount != 0m && !IsFavorable && Math.Abs(Difference) > Math.Abs(BudgetAmount) * 0.1m;
}

/// <summary>予実対比の絞り込み条件。</summary>
public sealed class VarianceFilter
{
    public int FiscalYear { get; set; } = DateTime.Today.Year;

    /// <summary>集計する期間 (第 1〜12 期間)。省略すると年度累計。</summary>
    public int? FromPeriod { get; set; }
    public int? ToPeriod { get; set; }

    public string? DeptCode { get; set; }

    /// <summary>科目ではなく部門でまとめるか。</summary>
    public bool GroupByDept { get; set; }
}

/*====================================================================
 * 管理会計
 *==================================================================*/

/// <summary>
/// 変動費と固定費に分けた損益。
///
///   売上高 − 変動費 = 限界利益
///   限界利益 − 固定費 = 営業利益
///   固定費 ÷ 限界利益率 = 損益分岐点売上高
/// </summary>
public sealed class ManagementProfit
{
    public string DeptCode { get; set; } = "";
    public string DeptName { get; set; } = "";

    public decimal Revenue { get; set; }
    public decimal VariableCost { get; set; }
    public decimal FixedCost { get; set; }

    /// <summary>変動費にも固定費にも区分していない費用。</summary>
    public decimal UnclassifiedCost { get; set; }

    /// <summary>限界利益 = 売上高 − 変動費。</summary>
    public decimal MarginalProfit => Revenue - VariableCost;

    /// <summary>限界利益率 (%)。売上が 0 なら 0 とする。</summary>
    public decimal MarginalRate =>
        Revenue == 0m ? 0m : Math.Round(MarginalProfit / Revenue * 100m, 1);

    /// <summary>営業利益 = 限界利益 − 固定費 − 未分類の費用。</summary>
    public decimal OperatingProfit => MarginalProfit - FixedCost - UnclassifiedCost;

    public decimal OperatingRate =>
        Revenue == 0m ? 0m : Math.Round(OperatingProfit / Revenue * 100m, 1);

    /// <summary>
    /// 損益分岐点売上高 = 固定費 ÷ 限界利益率。
    /// 限界利益が出ていない (売上より変動費が多い) ときは求められないので null。
    /// </summary>
    public decimal? BreakEvenSales
    {
        get
        {
            if (Revenue <= 0m || MarginalProfit <= 0m) return null;
            return Math.Round((FixedCost + UnclassifiedCost) / (MarginalProfit / Revenue), 0);
        }
    }

    /// <summary>
    /// 安全余裕率 (%)。売上が損益分岐点をどれだけ上回っているか。
    /// 大きいほど売上が落ちても赤字になりにくい。
    /// </summary>
    public decimal? SafetyMarginRate
    {
        get
        {
            if (BreakEvenSales is not { } bep || Revenue <= 0m) return null;
            return Math.Round((Revenue - bep) / Revenue * 100m, 1);
        }
    }

    /// <summary>黒字か。</summary>
    public bool IsProfitable => OperatingProfit > 0m;
}

/// <summary>月ごとの推移 (グラフの元データ)。</summary>
public sealed class MonthlyTrend
{
    public int PeriodNo { get; set; }
    public string PeriodName { get; set; } = "";
    public decimal Revenue { get; set; }
    public decimal Expense { get; set; }
    public decimal BudgetRevenue { get; set; }
    public decimal BudgetExpense { get; set; }

    public decimal Profit => Revenue - Expense;
    public decimal BudgetProfit => BudgetRevenue - BudgetExpense;

    /// <summary>売上の予算達成率 (%)。</summary>
    public decimal RevenueRate =>
        BudgetRevenue == 0m ? 0m : Math.Round(Revenue / BudgetRevenue * 100m, 1);
}

/*====================================================================
 * 分析用データのコピー
 *==================================================================*/

/// <summary>分析用データのコピー先。</summary>
public sealed class BiTarget
{
    public string Server { get; set; } = @".\SQLEXPRESS";
    public string Database { get; set; } = "ExpenseAccountingBiDb";

    /// <summary>INTEGRATED = Windows 認証 / SQL = SQL Server 認証。</summary>
    public string Auth { get; set; } = "INTEGRATED";

    public string? UserId { get; set; }
    public string? Password { get; set; }

    /// <summary>コピーする対象 (テーブル名・ビュー名)。</summary>
    public List<string> Tables { get; set; } = new();

    public bool IsIntegrated => !string.Equals(Auth, "SQL", StringComparison.OrdinalIgnoreCase);

    /// <summary>コピー先の接続文字列。データベース名を差し替えられるようにしている。</summary>
    public string ConnectionString(string? database = null)
    {
        var db = database ?? Database;
        var auth = IsIntegrated
            ? "Integrated Security=True;"
            : $"User ID={UserId};Password={Password};";

        return $"Server={Server};Database={db};{auth}TrustServerCertificate=True;Encrypt=False;";
    }

    public string Description => $"{Server} / {Database} ({(IsIntegrated ? "Windows 認証" : "SQL Server 認証")})";
}

/// <summary>コピーの実行記録。</summary>
public sealed class BiSnapshot
{
    public int SnapshotId { get; set; }
    public DateTime StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string TargetServer { get; set; } = "";
    public string TargetDatabase { get; set; } = "";
    public int? FiscalYear { get; set; }
    public int TableCount { get; set; }
    public long RowCountTotal { get; set; }
    public string Status { get; set; } = Codes.SnapRunning;
    public string? ErrorMessage { get; set; }
    public int CreatedByUserId { get; set; }
    public string? CreatedByName { get; set; }

    public List<BiSnapshotTable> Tables { get; set; } = new();

    public string StatusName => Codes.SnapshotStatusName(Status);
    public bool IsSuccess => Status == Codes.SnapSuccess;

    /// <summary>かかった時間。実行中なら null。</summary>
    public TimeSpan? Elapsed => FinishedAt is { } f ? f - StartedAt : null;

    public string ElapsedText => Elapsed is { } e ? $"{e.TotalSeconds:0.0} 秒" : "実行中";

    public string TargetText => $"{TargetServer} / {TargetDatabase}";
}

/// <summary>コピーしたテーブル 1 つの記録。</summary>
public sealed class BiSnapshotTable
{
    public int SnapshotTableId { get; set; }
    public int SnapshotId { get; set; }
    public string TableName { get; set; } = "";
    public long RowCountCopied { get; set; }
    public int ElapsedMs { get; set; }
    public string? ErrorMessage { get; set; }

    public bool IsSuccess => ErrorMessage is null;
    public string ResultText => IsSuccess ? $"{RowCountCopied:N0} 行" : "失敗";
}
