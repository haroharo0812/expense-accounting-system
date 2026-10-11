using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Group;

/// <summary>
/// 統合 BI (WinForms 版 GroupBiView)。
///
/// グループ全社の売上・利益・予実を 1 つの画面にまとめる。
/// 連結の消去は通していないので、各社の実力をそのまま比べられる。
/// 会社ごとにそのデータベースへ接続して読み出す。
/// </summary>
[Feature(Codes.Features.ConsolBi)]
public sealed class BiModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int? Year { get; set; }

    /// <summary>年度の候補 (今年度 + 1 から 5 年前まで。既定は今年度)。</summary>
    public List<int> Years { get; private set; } = new();

    public GridModel Grid { get; } = new() { Selectable = false };
    public ChartSvg SalesChart { get; } = new() { Kind = ChartKind.Bar, Height = 300 };
    public ChartSvg TrendChart { get; } = new() { Kind = ChartKind.Line, Height = 300 };
    public string Summary { get; private set; } = "";

    public void OnGet() => Load();

    private void Load()
    {
        var current = S.CurrentFiscalYear;
        for (var y = current + 1; y >= current - 4; y--) Years.Add(y);
        var year = Year is { } v && Years.Contains(v) ? v : current;
        Year = year;

        var rows = TryGet(() => S.GroupBi.GetPerformance(year)) ?? new List<GroupPerformanceRow>();

        Grid.Col("Code", "会社", 80).Col("Name", "会社名", 200)
            .Money("Sales", "売上高", 140).Money("Cogs", "売上原価", 140).Money("Gross", "売上総利益", 140)
            .Col("GrossRate", "粗利率", 80, rightAlign: true).Money("Sga", "販管費", 130)
            .Money("Operating", "営業利益", 140).Money("Budget", "売上予算", 140)
            .Col("Achieve", "達成率", 80, rightAlign: true).Col("Note", "メモ", 200);

        foreach (var r in rows)
        {
            var row = Grid.Add(null, r.CompanyCode, r.CompanyName, r.Sales, r.CostOfSales,
                r.GrossProfit, $"{r.GrossMarginRate:0.0}%", r.Sga, r.OperatingProfit,
                r.BudgetSales, r.BudgetSales == 0 ? "" : $"{r.SalesAchievementRate:0.0}%",
                r.Error ?? "");

            if (r.Error is not null) row.RowClass = "text-danger";
            else if (r.OperatingProfit < 0) row.Css("Operating", "text-danger");

            if (r.BudgetSales > 0 && r.SalesAchievementRate < 90) row.Css("Achieve", "text-warning");
        }

        var ok = rows.Where(r => r.Error is null).ToList();
        if (ok.Count > 0)
        {
            var total = Grid.Add(null, "", "グループ合計",
                ok.Sum(r => r.Sales), ok.Sum(r => r.CostOfSales), ok.Sum(r => r.GrossProfit),
                "", ok.Sum(r => r.Sga), ok.Sum(r => r.OperatingProfit),
                ok.Sum(r => r.BudgetSales), "", "");
            total.RowClass = "total";
        }

        /* グラフ */
        SalesChart.SetData(
            ok.Select(r => r.CompanyName),
            new ChartSeries("売上高", ChartSvg.PaletteAt(0), ok.Select(r => r.Sales)),
            new ChartSeries("営業利益", ChartSvg.PaletteAt(2), ok.Select(r => r.OperatingProfit)));

        var trend = TryGet(() => S.GroupBi.GetMonthlyTrend(year)) ?? new List<GroupMonthlyRow>();
        TrendChart.SetData(
            trend.Select(t => t.Label),
            // C# 版の不具合を修正: 種類を Line にしても系列が AsLine でないと棒で描かれていた。線として描く
            new ChartSeries("グループ売上", ChartSvg.PaletteAt(0), trend.Select(t => t.TotalSales)) { AsLine = true },
            new ChartSeries("グループ利益", ChartSvg.PaletteAt(2), trend.Select(t => t.TotalProfit)) { AsLine = true });

        var failed = rows.Count(r => r.Error is not null);
        Summary = $"{year}年度 ／ 対象 {rows.Count} 社" +
                  (failed > 0 ? $" (うち {failed} 社は読めませんでした)" : "") +
                  $" ／ グループ売上 {ok.Sum(r => r.Sales):N0} 円";
    }
}
