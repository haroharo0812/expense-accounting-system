using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Bi;

/// <summary>
/// 経営ダッシュボード (WinForms 版 BiDashboardView)。数字は他の画面にもあるので、
/// ここは「ひと目で傾向が分かる」ことに寄せる。
///
/// 何を・どの形で・何枚並べるかは、[表示設定] (/Bi/DashboardLayout) から変えられる
/// (m_bi_layout / m_bi_layout_card)。
/// 設定が 1 つも無ければ BiMetricCatalog.DefaultCards() の 4 枚を出すので、
/// 何もしなくても今までと同じ画面になる。
/// </summary>
[Feature(Codes.Features.BiDashboard)]
public sealed class DashboardModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int? Year { get; set; }
    [BindProperty(SupportsGet = true)] public string? Dept { get; set; }

    public List<int> Years { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();

    public BiLayout Setting { get; private set; } = new();

    /*--- 上の KPI ---*/
    public string KpiRevenue { get; private set; } = "";
    public string KpiProfit { get; private set; } = "";
    public bool KpiProfitable { get; private set; }
    public string KpiNote { get; private set; } = "";

    /// <summary>並べるカード 1 枚。グラフか表のどちらか。</summary>
    public sealed class CardView
    {
        public string Title { get; init; } = "";
        public int Span { get; init; } = 1;
        public ChartSvg? Chart { get; init; }
        public GridModel? Table { get; init; }
    }

    public List<CardView> Cards { get; } = new();

    /// <summary>横に並べる枚数 (1 以上)。</summary>
    public int ColumnCount => Math.Max(1, Setting.ColumnCount);

    public void OnGet()
    {
        Years = S.Master.ListFiscalYears().Select(f => f.Year).OrderByDescending(y => y).ToList();
        if (Years.Count == 0) Years.Add(DateTime.Today.Year);
        if (Year is null || !Years.Contains(Year.Value)) Year = Years[0];

        Departments = S.Master.ListDepartments();

        Setting = ResolveLayout();

        var year = Year.Value;
        var dept = Departments.FirstOrDefault(d => d.DeptCode == Dept)?.DeptCode;

        var trend = S.Management.GetMonthlyTrend(year, dept);
        var byDept = S.Management.GetProfitByDept(year, null, null);
        var breakdown = S.Management.GetExpenseBreakdown(year, null, null, dept);
        var total = S.Management.GetProfitTotal(year, null, null);

        DrawKpi(trend, total);
        DrawBoard(trend, byDept, breakdown);
    }

    private BiLayout ResolveLayout()
    {
        try
        {
            return S.Layouts.ResolveBiLayout(Me.UserId);
        }
        catch (Exception)
        {
            /* 設定の表がまだ無いデータベース (07_layout_schema.sql が未適用) でも、
               画面そのものは今までどおり出す */
            return new BiLayout { LayoutName = "既定", Cards = BiMetricCatalog.DefaultCards() };
        }
    }

    private void DrawKpi(List<MonthlyTrend> trend, ManagementProfit total)
    {
        if (!Setting.ShowKpi) return;

        KpiRevenue = $"{total.Revenue:N0} 円";
        KpiProfit = $"{total.OperatingProfit:N0} 円";
        KpiProfitable = total.IsProfitable;

        var budgetRevenue = trend.Sum(t => t.BudgetRevenue);
        var rate = budgetRevenue == 0m ? 0m : Math.Round(total.Revenue / budgetRevenue * 100m, 1);

        KpiNote = budgetRevenue == 0m
            ? "この年度の収益予算が登録されていません。"
            : $"売上予算 {budgetRevenue:N0} 円 に対する達成率 {rate:0.0}%　"
              + $"限界利益率 {total.MarginalRate:0.0}%";
    }

    private void DrawBoard(List<MonthlyTrend> trend, List<ManagementProfit> byDept, List<(string Name, decimal Amount)> breakdown)
    {
        var columns = ColumnCount;
        var no = 0;
        foreach (var card in Setting.VisibleCards)
        {
            no++;
            var span = Math.Min(Math.Max(1, card.ColumnSpan), columns);
            var data = BuildMetric(card, trend, byDept, breakdown);

            if (card.ChartKind == ChartKinds.Table)
            {
                Cards.Add(new CardView { Title = card.EffectiveTitle, Span = span, Table = BuildTable(data, "card" + no) });
                continue;
            }

            var chart = new ChartSvg
            {
                Kind = ToChartKind(card.ChartKind),
                ShowLegend = card.ShowLegend,
                ShowValues = card.ShowValue,
                EmptyText = "この条件では表示するデータがありません。",
                Width = 560 * span,
                Height = Math.Max(100, Setting.CardHeight - 50),
            };

            if (data.IsRate) chart.ValueSuffix = "%";

            chart.SetData(data.Labels, data.Series.Select(s =>
                new ChartSeries(s.Name, ChartSvg.PaletteAt(s.ColorIndex), s.Values) { AsLine = s.AsLine })
                .ToArray());

            Cards.Add(new CardView { Title = card.EffectiveTitle, Span = span, Chart = chart });
        }
    }

    private static ChartKind ToChartKind(string kind) => kind switch
    {
        ChartKinds.Line => ChartKind.Line,
        ChartKinds.HorizontalBar => ChartKind.HorizontalBar,
        ChartKinds.Pie => ChartKind.Pie,
        _ => ChartKind.Bar,
    };

    /// <summary>「表」で出すときの中身。グラフと同じ数字を、そのまま並べる。</summary>
    private static GridModel BuildTable(MetricData data, string id)
    {
        var grid = new GridModel(id) { Selectable = false };
        grid.Col("Label", "項目", 150);

        foreach (var s in data.Series)
        {
            if (data.IsRate) grid.Col("S" + grid.Columns.Count, s.Name, 110, rightAlign: true, format: "#,##0.0");
            else grid.Money("S" + grid.Columns.Count, s.Name, 120);
        }

        for (var i = 0; i < data.Labels.Count; i++)
        {
            var values = new object?[data.Series.Count + 1];
            values[0] = data.Labels[i];
            for (var s = 0; s < data.Series.Count; s++)
                values[s + 1] = i < data.Series[s].Values.Count ? data.Series[s].Values[i] : null;

            grid.Add(null, values);
        }

        return grid;
    }

    /*================================================================
     * 指標ごとの数字
     *==============================================================*/

    /// <summary>グラフ 1 枚ぶんの数字。表で出すときも同じものを使う。</summary>
    private sealed class MetricData
    {
        public List<string> Labels { get; } = new();
        public List<MetricSeries> Series { get; } = new();

        /// <summary>金額ではなく率か (縦軸の単位を変える)。</summary>
        public bool IsRate { get; set; }
    }

    private sealed class MetricSeries
    {
        public string Name { get; init; } = "";
        public int ColorIndex { get; init; }
        public bool AsLine { get; init; }
        public List<decimal> Values { get; init; } = new();
    }

    private static MetricData BuildMetric(
        BiLayoutCard card,
        List<MonthlyTrend> trend,
        List<ManagementProfit> byDept,
        List<(string Name, decimal Amount)> breakdown)
    {
        var data = new MetricData();

        switch (card.MetricKey)
        {
            case BiMetricCatalog.MonthlyRevenueExpense:
                data.Labels.AddRange(trend.Select(t => t.PeriodName));
                data.Series.Add(new MetricSeries { Name = "収益", ColorIndex = 0, Values = trend.Select(t => t.Revenue).ToList() });
                data.Series.Add(new MetricSeries { Name = "費用", ColorIndex = 2, Values = trend.Select(t => t.Expense).ToList() });
                data.Series.Add(new MetricSeries { Name = "収益 (予算)", ColorIndex = 1, AsLine = true, Values = trend.Select(t => t.BudgetRevenue).ToList() });
                break;

            case BiMetricCatalog.MonthlyProfit:
                data.Labels.AddRange(trend.Select(t => t.PeriodName));
                data.Series.Add(new MetricSeries { Name = "利益 (実績)", ColorIndex = 1, AsLine = card.ChartKind == ChartKinds.Line, Values = trend.Select(t => t.Profit).ToList() });
                data.Series.Add(new MetricSeries { Name = "利益 (予算)", ColorIndex = 4, AsLine = card.ChartKind == ChartKinds.Line, Values = trend.Select(t => t.BudgetProfit).ToList() });
                break;

            case BiMetricCatalog.MonthlyRevenueCumulative:
                data.Labels.AddRange(trend.Select(t => t.PeriodName));
                data.Series.Add(new MetricSeries { Name = "売上高 (累計)", ColorIndex = 0, AsLine = card.ChartKind == ChartKinds.Line, Values = Cumulative(trend.Select(t => t.Revenue)) });
                data.Series.Add(new MetricSeries { Name = "予算 (累計)", ColorIndex = 1, AsLine = card.ChartKind == ChartKinds.Line, Values = Cumulative(trend.Select(t => t.BudgetRevenue)) });
                break;

            case BiMetricCatalog.BudgetAchievement:
                data.IsRate = true;
                data.Labels.AddRange(trend.Select(t => t.PeriodName));
                data.Series.Add(new MetricSeries { Name = "達成率", ColorIndex = 1, AsLine = card.ChartKind == ChartKinds.Line, Values = trend.Select(t => t.RevenueRate).ToList() });
                break;

            case BiMetricCatalog.DeptRevenue:
                Fill(data, card, byDept.Select(p => (p.DeptName, p.Revenue)), "売上高", 0);
                break;

            case BiMetricCatalog.DeptProfit:
                Fill(data, card, byDept.Select(p => (p.DeptName, p.OperatingProfit)), "営業利益", 1);
                break;

            case BiMetricCatalog.DeptMarginRate:
                data.IsRate = true;
                Fill(data, card, byDept.Where(p => p.Revenue != 0m).Select(p => (p.DeptName, p.MarginalRate)), "限界利益率", 3);
                break;

            case BiMetricCatalog.ExpenseBreakdown:
                Fill(data, card, breakdown.Select(b => (b.Name, b.Amount)), "費用", 0);
                break;
        }

        return data;
    }

    /// <summary>期首からの積み上げ。</summary>
    private static List<decimal> Cumulative(IEnumerable<decimal> values)
    {
        var list = new List<decimal>();
        var sum = 0m;
        foreach (var v in values) { sum += v; list.Add(sum); }
        return list;
    }

    /// <summary>
    /// 区分別の指標 (部門別・科目別) を、並べ替えと上位 N 件の設定どおりに詰める。
    /// 金額が 0 のものは、並べても読み取れる情報が無いので落とす。
    /// </summary>
    private static void Fill(
        MetricData data, BiLayoutCard card,
        IEnumerable<(string Name, decimal Value)> source, string seriesName, int colorIndex)
    {
        var rows = source.Where(r => r.Value != 0m).ToList();

        rows = card.SortMode switch
        {
            SortModes.Desc => rows.OrderByDescending(r => r.Value).ToList(),
            SortModes.Asc => rows.OrderBy(r => r.Value).ToList(),
            _ => rows,
        };

        if (card.TopN > 0 && rows.Count > card.TopN) rows = rows.Take(card.TopN).ToList();

        data.Labels.AddRange(rows.Select(r => r.Name));
        data.Series.Add(new MetricSeries
        {
            Name = seriesName,
            ColorIndex = colorIndex,
            Values = rows.Select(r => r.Value).ToList(),
        });
    }
}
