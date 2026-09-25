using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Bi;

/// <summary>
/// 管理会計 (WinForms 版 ManagementView)。費用を変動費と固定費に分け、限界利益と損益分岐点を出す。
///
///   売上高 − 変動費 = 限界利益
///   限界利益 − 固定費 = 営業利益
///   固定費 ÷ 限界利益率 = 損益分岐点売上高
///
/// 変動費・固定費に区分していない費用があると数字が合わないため、
/// その場合は画面に注意を出す (区分は勘定科目マスタの CostBehavior)。
/// 「費用の区分を確認」のダイアログは、同じ画面の下に表を開く形 (<see cref="Behavior"/>=true) にした。
/// </summary>
[Feature(Codes.Features.BiManagement)]
public sealed class ManagementModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int? Year { get; set; }
    [BindProperty(SupportsGet = true)] public int From { get; set; } = 1;
    [BindProperty(SupportsGet = true)] public int To { get; set; } = 12;

    /// <summary>費用の性質の一覧を開くか (WinForms 版 ShowBehavior のダイアログ)。</summary>
    [BindProperty(SupportsGet = true)] public bool Behavior { get; set; }

    public List<int> Years { get; private set; } = new();
    public List<ManagementProfit> Rows { get; private set; } = new();
    public ManagementProfit? Company { get; private set; }

    public GridModel Grid { get; } = new() { Selectable = false };
    public GridModel BehaviorGrid { get; } = new("behavior") { Selectable = false, MaxHeight = 480 };
    public ChartSvg Chart { get; private set; } = new();

    public string TotalText { get; private set; } = "";
    public bool TotalProfitable { get; private set; } = true;
    public string DetailText { get; private set; } = "";
    public string WarningText { get; private set; } = "";

    public void OnGet()
    {
        Load();
        if (Behavior) LoadBehavior();
    }

    private void Load()
    {
        Years = S.Master.ListFiscalYears().Select(f => f.Year).OrderByDescending(y => y).ToList();
        if (Years.Count == 0) Years.Add(DateTime.Today.Year);
        if (Year is null || !Years.Contains(Year.Value)) Year = Years[0];

        From = Math.Clamp(From, 1, 12);
        To = Math.Clamp(To, 1, 12);

        Rows = S.Management.GetProfitByDept(Year.Value, From, To);
        Company = S.Management.GetProfitTotal(Year.Value, From, To);

        Grid.Col("Dept", "部門", 130).Money("Revenue", "売上高", 130).Money("Variable", "変動費", 125)
            .Money("Marginal", "限界利益", 130).Col("MarginalRate", "限界利益率", 95, rightAlign: true)
            .Money("Fixed", "固定費", 125).Money("Operating", "営業利益", 130)
            .Col("OperatingRate", "営業利益率", 95, rightAlign: true)
            .Col("BreakEven", "損益分岐点売上高", 150, rightAlign: true)
            .Col("Safety", "安全余裕率", 95, rightAlign: true);

        foreach (var p in Rows)
        {
            var row = Grid.Add(null,
                p.DeptName, p.Revenue, p.VariableCost, p.MarginalProfit,
                p.Revenue == 0m ? "-" : $"{p.MarginalRate:0.0}%",
                p.FixedCost + p.UnclassifiedCost, p.OperatingProfit,
                p.Revenue == 0m ? "-" : $"{p.OperatingRate:0.0}%",
                p.BreakEvenSales is { } b ? b.ToString("N0") : "-",
                p.SafetyMarginRate is { } s ? $"{s:0.0}%" : "-");

            if (!p.IsProfitable) row.RowClass = "text-danger";
        }

        UpdateSummary();
        LoadChart();
    }

    private void UpdateSummary()
    {
        if (Company is not { } c) return;

        TotalText = $"営業利益 {c.OperatingProfit:N0} 円";
        TotalProfitable = c.IsProfitable;

        var bep = c.BreakEvenSales is { } b ? $"{b:N0} 円" : "求められません (限界利益が出ていません)";
        var safety = c.SafetyMarginRate is { } s ? $"{s:0.0}%" : "-";

        DetailText =
            $"売上高 {c.Revenue:N0} − 変動費 {c.VariableCost:N0} = 限界利益 {c.MarginalProfit:N0} 円 ({c.MarginalRate:0.0}%)　"
            + $"固定費 {c.FixedCost:N0} 円　損益分岐点売上高 {bep}　安全余裕率 {safety}";

        var target = S.Management.TargetMarginRate();
        var unclassified = S.Management.ListUnclassifiedAccounts();

        var notes = new List<string>();
        if (c.Revenue > 0m && c.MarginalRate < target)
            notes.Add($"限界利益率が目標 {target:0.0}% を下回っています。");

        if (c.UnclassifiedCost != 0m)
            notes.Add($"区分していない費用が {c.UnclassifiedCost:N0} 円あります ({unclassified.Count} 科目)。");

        WarningText = string.Join("  ", notes);
    }

    private void LoadChart()
    {
        Chart = new ChartSvg { Kind = ChartKind.HorizontalBar, Title = "", Width = 1100, Height = 270 };
        if (Rows.Count == 0) return;

        Chart.SetData(
            Rows.Select(p => p.DeptName),
            new ChartSeries("営業利益", ChartSvg.PaletteAt(0), Rows.Select(p => p.OperatingProfit)));
    }

    /// <summary>費用の性質の一覧。どの科目が未区分かをその場で確かめられるようにする。</summary>
    private void LoadBehavior()
    {
        var accounts = S.Master.ListAccounts()
            .Where(a => a.AccountType == Codes.TypeExpense)
            .OrderBy(a => a.DisplayOrder)
            .ToList();

        BehaviorGrid.Col("Code", "コード", 80).Col("Name", "勘定科目", 180).Col("Behavior", "性質", 100);

        foreach (var a in accounts)
        {
            var row = BehaviorGrid.Add(null, a.AccountCode, a.AccountName,
                a.CostBehavior == Codes.CostNone ? "(未区分)" : a.CostBehaviorName);

            if (a.CostBehavior == Codes.CostNone) row.RowClass = "text-warning";
        }
    }

    public IActionResult OnGetCsv()
    {
        Load();
        if (Rows.Count == 0)
        {
            FlashWarn = "出力するデータがありません。";
            return ReturnToSelf();
        }
        return Csv(Grid, $"管理会計_{Year}");
    }
}
