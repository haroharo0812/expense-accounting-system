using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 経営ダッシュボード。数字は他の画面にもあるので、
/// ここは「ひと目で傾向が分かる」ことに寄せる。
///
/// 何を・どの形で・何枚並べるかは、[表示設定] から変えられる
/// (m_bi_layout / m_bi_layout_card)。
/// 設定が 1 つも無ければ BiMetricCatalog.DefaultCards() の 4 枚を出すので、
/// 何もしなくても今までと同じ画面になる。
/// </summary>
public sealed class BiDashboardView : ViewBase
{
    private readonly ComboBox _year = Ui.Combo(100);
    private readonly ComboBox _dept = Ui.Combo(160);

    private readonly Panel _kpi;
    private readonly Label _kpiRevenue = new() { Font = Ui.FontBigNum, ForeColor = Ui.Primary, AutoSize = true };
    private readonly Label _kpiProfit = new() { Font = Ui.FontBigNum, ForeColor = Ui.Accent, AutoSize = true };
    private readonly Label _kpiNote = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private readonly Panel _board = new() { Dock = DockStyle.Fill, BackColor = Ui.Surface, AutoScroll = true };

    private BiLayout _layout = new();

    public BiDashboardView(Session session) : base(session)
    {
        _kpiNote.SizeChanged += (_, _) => PerformLayout();   // 文字が変わったら並べ直す (狭い画面の折り返し)
        var header = Ui.PageHeader("経営ダッシュボード",
            "売上・利益・予実・部門別の採算をグラフで見ます。"
            + "出す指標とグラフの形は [表示設定] で変えられます。");

        _kpi = BuildKpi();

        Controls.Add(_board);
        Controls.Add(_kpi);
        Controls.Add(BuildFilter());
        Controls.Add(header);
    }

    /*================================================================
     * 上の部分
     *==============================================================*/

    private Panel BuildFilter()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface };

        var x = 0;
        void Add(Control c, int width)
        {
            c.Location = new Point(x, 10);
            panel.Controls.Add(c);
            x += width;
        }

        Add(Ui.Caption("年度"), 40);
        _year.SelectedIndexChanged += (_, _) => ReloadData();
        Add(_year, 114);

        Add(Ui.Caption("部門"), 40);
        _dept.SelectedIndexChanged += (_, _) => ReloadData();
        Add(_dept, 174);

        var refresh = Ui.NormalButton("再集計", 100);
        refresh.Click += (_, _) => ReloadData();
        Add(refresh, 110);

        var settings = Ui.NormalButton("表示設定", 100);
        settings.Click += (_, _) => OpenSettings();
        Add(settings, 110);

        return panel;
    }

    /// <summary>
    /// 狭い画面への対応 (C# 版の不具合を修正: KPI の注記を x=700 に固定していて、狭いと切れていた)。
    /// 入りきらないときは、注記を売上高の下の段へ回す。
    /// </summary>
    protected override void OnLayout(LayoutEventArgs e)
    {
        if (_kpi is not null)
        {
            var width = ClientSize.Width - Padding.Horizontal;
            var narrow = 700 + _kpiNote.Width + 16 > width;
            RowWrap.Move(_kpiNote, narrow ? 16 : 700, narrow ? 72 : 32);
            RowWrap.Height(_kpi, narrow ? 98 : 78);
        }
        base.OnLayout(e);
    }

    private Panel BuildKpi()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 78, BackColor = Color.White, Padding = new Padding(14, 8, 14, 8) };
        panel.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var revenueLabel = Ui.Caption("年度累計の売上高");
        revenueLabel.Location = new Point(16, 10);
        _kpiRevenue.Location = new Point(16, 28);

        var profitLabel = Ui.Caption("営業利益");
        profitLabel.Location = new Point(360, 10);
        _kpiProfit.Location = new Point(360, 28);

        _kpiNote.Location = new Point(700, 32);

        panel.Controls.AddRange(new Control[] { revenueLabel, _kpiRevenue, profitLabel, _kpiProfit, _kpiNote });
        return panel;
    }

    private void OpenSettings()
    {
        using var form = new BiLayoutForm(Session);
        if (form.ShowDialog(this) != DialogResult.OK) return;

        ReloadData();
    }

    /*================================================================
     * 集計と描画
     *==============================================================*/

    public override void ReloadData()
    {
        if (_year.Items.Count == 0)
        {
            foreach (var y in Session.Master.ListFiscalYears().Select(f => f.Year).OrderByDescending(y => y))
                _year.Items.Add(y);
            if (_year.Items.Count == 0) _year.Items.Add(DateTime.Today.Year);
            _year.SelectedIndex = 0;

            _dept.Items.Add("すべて");
            foreach (var item in Session.Master.ListDepartments()) _dept.Items.Add(item);
            _dept.SelectedIndex = 0;
        }

        _layout = ResolveLayout();

        var year = (int)(_year.SelectedItem ?? DateTime.Today.Year);
        var dept = _dept.SelectedItem is Department d ? d.DeptCode : null;

        var trend = Ui.BusyResult(this, () => Session.Management.GetMonthlyTrend(year, dept));
        var byDept = Session.Management.GetProfitByDept(year, null, null);
        var breakdown = Session.Management.GetExpenseBreakdown(year, null, null, dept);
        var total = Session.Management.GetProfitTotal(year, null, null);

        DrawKpi(trend, total);
        DrawBoard(trend, byDept, breakdown);
    }

    private BiLayout ResolveLayout()
    {
        try
        {
            return Session.Layouts.ResolveBiLayout(Session.CurrentUser.UserId);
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
        _kpi.Visible = _layout.ShowKpi;
        if (!_layout.ShowKpi) return;

        _kpiRevenue.Text = $"{total.Revenue:N0} 円";
        _kpiProfit.Text = $"{total.OperatingProfit:N0} 円";
        _kpiProfit.ForeColor = total.IsProfitable ? Ui.Accent : Ui.Danger;

        var budgetRevenue = trend.Sum(t => t.BudgetRevenue);
        var rate = budgetRevenue == 0m ? 0m : Math.Round(total.Revenue / budgetRevenue * 100m, 1);

        _kpiNote.Text = budgetRevenue == 0m
            ? "この年度の収益予算が登録されていません。"
            : $"売上予算 {budgetRevenue:N0} 円 に対する達成率 {rate:0.0}%　"
              + $"限界利益率 {total.MarginalRate:0.0}%";
        PerformLayout();
    }

    private void DrawBoard(
        List<MonthlyTrend> trend,
        List<ManagementProfit> byDept,
        List<(string Name, decimal Amount)> breakdown)
    {
        _board.SuspendLayout();
        foreach (Control c in _board.Controls) c.Dispose();
        _board.Controls.Clear();

        var cards = _layout.VisibleCards;

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = Ui.Surface,
            ColumnCount = Math.Max(1, _layout.ColumnCount),
            AutoScroll = true,
        };

        for (var i = 0; i < grid.ColumnCount; i++)
            grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / grid.ColumnCount));

        /* 何行必要かを、占める列数から先に数える */
        var used = 0;
        foreach (var card in cards) used += Math.Min(card.ColumnSpan, grid.ColumnCount);
        var rows = Math.Max(1, (int)Math.Ceiling((double)used / grid.ColumnCount));

        grid.RowCount = rows;
        for (var i = 0; i < rows; i++)
            grid.RowStyles.Add(new RowStyle(SizeType.Absolute, _layout.CardHeight));

        foreach (var card in cards)
        {
            var span = Math.Min(Math.Max(1, card.ColumnSpan), grid.ColumnCount);
            var content = BuildCardContent(card, trend, byDept, breakdown);

            var panel = Ui.Card(card.EffectiveTitle);
            panel.Dock = DockStyle.Fill;
            panel.Margin = new Padding(0, 0, 10, 10);
            panel.Controls.Add(content);

            grid.Controls.Add(panel);
            grid.SetColumnSpan(panel, span);
        }

        _board.Controls.Add(grid);
        _board.ResumeLayout();
    }

    /*================================================================
     * カード 1 枚
     *==============================================================*/

    private Control BuildCardContent(
        BiLayoutCard card,
        List<MonthlyTrend> trend,
        List<ManagementProfit> byDept,
        List<(string Name, decimal Amount)> breakdown)
    {
        var data = BuildMetric(card, trend, byDept, breakdown);

        if (card.ChartKind == ChartKinds.Table) return BuildTable(data);

        var chart = new ChartPanel
        {
            Dock = DockStyle.Fill,
            Kind = ToChartKind(card.ChartKind),
            ShowLegend = card.ShowLegend,
            ShowValues = card.ShowValue,
            EmptyText = "この条件では表示するデータがありません。",
        };

        if (data.IsRate) chart.ValueSuffix = "%";

        chart.SetData(data.Labels, data.Series.Select((s, i) =>
            new ChartSeries(s.Name, ChartPanel.PaletteAt(s.ColorIndex), s.Values) { AsLine = s.AsLine })
            .ToArray());

        return chart;
    }

    private static ChartKind ToChartKind(string kind) => kind switch
    {
        ChartKinds.Line => ChartKind.Line,
        ChartKinds.HorizontalBar => ChartKind.HorizontalBar,
        ChartKinds.Pie => ChartKind.Pie,
        _ => ChartKind.Bar,
    };

    /// <summary>「表」で出すときの中身。グラフと同じ数字を、そのまま並べる。</summary>
    private static Control BuildTable(MetricData data)
    {
        var grid = Ui.Grid();
        grid.Columns.Add(Ui.Col("Label", "項目", 150));

        foreach (var s in data.Series)
        {
            var col = data.IsRate
                ? Ui.Col("S" + grid.Columns.Count, s.Name, 110, rightAlign: true, format: "#,##0.0")
                : Ui.MoneyCol("S" + grid.Columns.Count, s.Name, 120);
            grid.Columns.Add(col);
        }

        for (var i = 0; i < data.Labels.Count; i++)
        {
            var values = new object?[data.Series.Count + 1];
            values[0] = data.Labels[i];
            for (var s = 0; s < data.Series.Count; s++)
                values[s + 1] = i < data.Series[s].Values.Count ? data.Series[s].Values[i] : null;

            Ui.AddRow(grid, values);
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
