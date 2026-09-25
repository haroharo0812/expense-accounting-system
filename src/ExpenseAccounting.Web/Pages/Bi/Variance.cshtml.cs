using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Bi;

/// <summary>
/// 予実対比 (WinForms 版 VarianceView)。予算と実績を並べ、差異と達成率を出す。
///
/// 差異の符号は科目の性質で意味が変わる (収益は多いほど良く、費用は少ないほど良い) ため、
/// 望ましくない方向に 10% 以上ずれた行だけ色を変えて目立たせる。
/// </summary>
[Feature(Codes.Features.BiVariance)]
public sealed class VarianceModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int? Year { get; set; }
    [BindProperty(SupportsGet = true)] public int From { get; set; } = 1;
    [BindProperty(SupportsGet = true)] public int To { get; set; } = 12;
    [BindProperty(SupportsGet = true)] public string? Dept { get; set; }
    [BindProperty(SupportsGet = true)] public bool ByDept { get; set; }
    [BindProperty(SupportsGet = true)] public bool AttentionOnly { get; set; }

    public List<int> Years { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public List<VarianceRow> Rows { get; private set; } = new();

    public GridModel Grid { get; } = new() { Selectable = false };
    public ChartSvg Chart { get; private set; } = new();
    public string Summary { get; private set; } = "";

    public void OnGet() => Load();

    private void Load()
    {
        Years = S.Master.ListFiscalYears().Select(f => f.Year).OrderByDescending(y => y).ToList();
        if (Years.Count == 0) Years.Add(DateTime.Today.Year);
        if (Year is null || !Years.Contains(Year.Value)) Year = Years[0];

        From = Math.Clamp(From, 1, 12);
        To = Math.Clamp(To, 1, 12);

        Departments = S.Master.ListDepartments();
        var dept = Departments.FirstOrDefault(d => d.DeptCode == Dept);

        var filter = new VarianceFilter
        {
            FiscalYear = Year.Value,
            FromPeriod = From,
            ToPeriod = To,
            DeptCode = dept?.DeptCode,
            GroupByDept = ByDept,
        };

        Rows = S.Management.GetVariance(filter);
        if (AttentionOnly) Rows = Rows.Where(r => r.NeedsAttention).ToList();

        Grid.Col("Dept", "部門", 110).Col("Account", "勘定科目", 180).Col("Behavior", "費用の性質", 90)
            .Money("Budget", "予算", 130).Money("Actual", "実績", 130).Money("Diff", "差異", 130)
            .Col("Rate", "達成率", 80, rightAlign: true).Col("Judge", "評価", 90);

        foreach (var r in Rows)
        {
            var row = Grid.Add(null,
                r.DeptName, r.IsRevenue || !ByDept ? $"{r.AccountCode} {r.AccountName}" : r.AccountName,
                Codes.CostBehaviorName(r.CostBehavior),
                r.BudgetAmount, r.ActualAmount, r.Difference,
                r.BudgetAmount == 0m ? "-" : $"{r.AchievementRate:0.0}%",
                r.BudgetAmount == 0m ? "予算なし" : r.IsFavorable ? "良" : "要注意");

            if (r.NeedsAttention) row.RowClass = "attention";
            else if (r.BudgetAmount == 0m) row.RowClass = "muted";
        }

        UpdateSummary();
        LoadChart(filter);
    }

    private void UpdateSummary()
    {
        var budgetRevenue = Rows.Where(r => r.IsRevenue).Sum(r => r.BudgetAmount);
        var actualRevenue = Rows.Where(r => r.IsRevenue).Sum(r => r.ActualAmount);
        var budgetExpense = Rows.Where(r => r.IsExpense).Sum(r => r.BudgetAmount);
        var actualExpense = Rows.Where(r => r.IsExpense).Sum(r => r.ActualAmount);
        var attention = Rows.Count(r => r.NeedsAttention);

        // 「予算 → 実績」の形にすると、金額が並んでも読み違えにくい
        Summary =
            $"収益 {budgetRevenue:N0} → {actualRevenue:N0}　"
            + $"費用 {budgetExpense:N0} → {actualExpense:N0}　"
            + $"利益 {budgetRevenue - budgetExpense:N0} → {actualRevenue - actualExpense:N0} (円)"
            + (attention > 0 ? $"　要注意 {attention} 件" : "");
    }

    private void LoadChart(VarianceFilter filter)
    {
        var trend = S.Management.GetMonthlyTrend(filter.FiscalYear, filter.DeptCode);

        Chart = new ChartSvg { Kind = ChartKind.Bar, Title = "", Height = 280, Width = 1100 }.SetData(
            trend.Select(t => t.PeriodName),
            new ChartSeries("収益 (実績)", ChartSvg.PaletteAt(0), trend.Select(t => t.Revenue)),
            new ChartSeries("費用 (実績)", ChartSvg.PaletteAt(2), trend.Select(t => t.Expense)),
            new ChartSeries("収益 (予算)", ChartSvg.PaletteAt(1), trend.Select(t => t.BudgetRevenue)) { AsLine = true });
    }

    public IActionResult OnGetCsv()
    {
        Load();
        if (Rows.Count == 0)
        {
            FlashWarn = "出力するデータがありません。";
            return ReturnToSelf();
        }
        return Csv(Grid, $"予実対比_{Year}");
    }
}
