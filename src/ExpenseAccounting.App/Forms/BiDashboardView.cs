using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 経営ダッシュボード。数字は他の画面にもあるので、
/// ここは「ひと目で傾向が分かる」ことに寄せ、4 つのグラフを並べる。
///
///   ・月次の収益と費用 (棒) + 予算の収益 (折れ線)
///   ・月次の利益の推移 (折れ線)
///   ・部門別の売上高 (横棒)
///   ・費用の内訳 (円)
/// </summary>
public sealed class BiDashboardView : ViewBase
{
    private readonly ChartPanel _trend = new() { Dock = DockStyle.Fill };
    private readonly ChartPanel _profit = new() { Dock = DockStyle.Fill };
    private readonly ChartPanel _byDept = new() { Dock = DockStyle.Fill };
    private readonly ChartPanel _breakdown = new() { Dock = DockStyle.Fill };

    private readonly ComboBox _year = Ui.Combo(100);
    private readonly ComboBox _dept = Ui.Combo(160);

    private readonly Label _kpiRevenue = new() { Font = Ui.FontBigNum, ForeColor = Ui.Primary, AutoSize = true };
    private readonly Label _kpiProfit = new() { Font = Ui.FontBigNum, ForeColor = Ui.Accent, AutoSize = true };
    private readonly Label _kpiNote = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    public BiDashboardView(Session session) : base(session)
    {
        var header = Ui.PageHeader("経営ダッシュボード",
            "売上・利益・予実・部門別の採算をグラフで見ます。数字の内訳は予実対比と管理会計の画面で確認します。");

        var grid = new TableLayoutPanel
        {
            Dock = DockStyle.Fill, BackColor = Ui.Surface, ColumnCount = 2, RowCount = 2,
        };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55f));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45f));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));
        grid.RowStyles.Add(new RowStyle(SizeType.Percent, 50f));

        Panel Card(string title, ChartPanel chart)
        {
            var card = Ui.Card(title);
            card.Dock = DockStyle.Fill;
            card.Controls.Add(chart);
            return card;
        }

        grid.Controls.Add(Card("月次の収益と費用", _trend), 0, 0);
        grid.Controls.Add(Card("費用の内訳", _breakdown), 1, 0);
        grid.Controls.Add(Card("月次の利益の推移", _profit), 0, 1);
        grid.Controls.Add(Card("部門別の売上高", _byDept), 1, 1);

        Controls.Add(grid);
        Controls.Add(BuildKpi());
        Controls.Add(BuildFilter());
        Controls.Add(header);
    }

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

        return panel;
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

        var year = (int)(_year.SelectedItem ?? DateTime.Today.Year);
        var dept = _dept.SelectedItem is Department d ? d.DeptCode : null;

        var trend = Ui.BusyResult(this, () => Session.Management.GetMonthlyTrend(year, dept));
        var byDept = Session.Management.GetProfitByDept(year, null, null);
        var breakdown = Session.Management.GetExpenseBreakdown(year, null, null, dept);
        var total = Session.Management.GetProfitTotal(year, null, null);

        /*--- KPI ---*/
        _kpiRevenue.Text = $"{total.Revenue:N0} 円";
        _kpiProfit.Text = $"{total.OperatingProfit:N0} 円";
        _kpiProfit.ForeColor = total.IsProfitable ? Ui.Accent : Ui.Danger;

        var budgetRevenue = trend.Sum(t => t.BudgetRevenue);
        var rate = budgetRevenue == 0m ? 0m : Math.Round(total.Revenue / budgetRevenue * 100m, 1);

        _kpiNote.Text = budgetRevenue == 0m
            ? "この年度の収益予算が登録されていません。"
            : $"売上予算 {budgetRevenue:N0} 円 に対する達成率 {rate:0.0}%　"
              + $"限界利益率 {total.MarginalRate:0.0}%";

        /*--- 月次の収益と費用 ---*/
        _trend.Kind = ChartKind.Bar;
        _trend.SetData(
            trend.Select(t => t.PeriodName),
            new ChartSeries("収益", ChartPanel.PaletteAt(0), trend.Select(t => t.Revenue)),
            new ChartSeries("費用", ChartPanel.PaletteAt(2), trend.Select(t => t.Expense)),
            new ChartSeries("収益 (予算)", ChartPanel.PaletteAt(1), trend.Select(t => t.BudgetRevenue)) { AsLine = true });

        /*--- 月次の利益 ---*/
        _profit.Kind = ChartKind.Line;
        _profit.SetData(
            trend.Select(t => t.PeriodName),
            new ChartSeries("利益 (実績)", ChartPanel.PaletteAt(1), trend.Select(t => t.Profit)) { AsLine = true },
            new ChartSeries("利益 (予算)", ChartPanel.PaletteAt(4), trend.Select(t => t.BudgetProfit)) { AsLine = true });

        /*--- 部門別の売上高 ---*/
        var withSales = byDept.Where(p => p.Revenue != 0m).OrderByDescending(p => p.Revenue).ToList();
        _byDept.Kind = ChartKind.HorizontalBar;
        _byDept.EmptyText = "売上のある部門がありません。";
        _byDept.SetData(
            withSales.Select(p => p.DeptName),
            new ChartSeries("売上高", ChartPanel.PaletteAt(0), withSales.Select(p => p.Revenue)));

        /*--- 費用の内訳 ---*/
        _breakdown.Kind = ChartKind.Pie;
        _breakdown.EmptyText = "費用の実績がありません。";
        _breakdown.SetData(
            breakdown.Select(b => b.Name),
            new ChartSeries("費用", ChartPanel.PaletteAt(0), breakdown.Select(b => b.Amount)));
    }
}
