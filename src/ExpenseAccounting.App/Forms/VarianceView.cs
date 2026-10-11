using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 予実対比。予算と実績を並べ、差異と達成率を出す。
///
/// 差異の符号は科目の性質で意味が変わる (収益は多いほど良く、費用は少ないほど良い) ため、
/// 望ましくない方向に 10% 以上ずれた行だけ色を変えて目立たせる。
/// </summary>
public sealed class VarianceView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly ChartPanel _chart = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _year = Ui.Combo(100);
    private readonly ComboBox _dept = Ui.Combo(160);
    private readonly ComboBox _from = Ui.Combo(110);
    private readonly ComboBox _to = Ui.Combo(110);
    private readonly CheckBox _byDept = new() { Text = "部門でまとめる", Font = Ui.FontBase, AutoSize = true };
    private readonly CheckBox _attentionOnly = new() { Text = "要注意だけ", Font = Ui.FontBase, AutoSize = true };
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<VarianceRow> _rows = new();

    public VarianceView(Session session) : base(session)
    {
        _summary.SizeChanged += (_, _) => PerformLayout();   // 文字が変わったら並べ直す (狭い画面の折り返し)
        var header = Ui.PageHeader("予実対比",
            "予算と実績を並べます。望ましくない方向に 10% 以上ずれた行には色が付きます。");

        var card = Ui.Card("予算と実績");
        card.Dock = DockStyle.Fill;

        _grid.Columns.AddRange(
            Ui.Col("Dept", "部門", 110),
            Ui.Col("Account", "勘定科目", 180),
            Ui.Col("Behavior", "費用の性質", 90),
            Ui.MoneyCol("Budget", "予算", 130),
            Ui.MoneyCol("Actual", "実績", 130),
            Ui.MoneyCol("Diff", "差異", 130),
            Ui.Col("Rate", "達成率", 80, rightAlign: true),
            Ui.Col("Judge", "評価", 90));
        card.Controls.Add(_grid);

        var chartCard = Ui.Card("月次の推移 (予算 vs 実績)");
        _chartCard = chartCard;
        chartCard.Dock = DockStyle.Bottom;
        chartCard.Height = 300;
        chartCard.Controls.Add(_chart);

        Controls.Add(card);
        Controls.Add(BuildBottom());
        Controls.Add(chartCard);
        Controls.Add(BuildFilter());
        Controls.Add(header);
    }

    private Panel BuildFilter()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface };
        _filter = panel;

        // 狭い画面では、見出しと入力欄のまとまりごとに次の段へ折り返す (OnLayout)
        var x = 0;
        void Add(Control c, int width)
        {
            c.Location = new Point(x, c is CheckBox ? 14 : 10);
            panel.Controls.Add(c);
            x += width;
            _filterGroups[^1].Add(new RowWrap.Item(c, width, c is CheckBox ? 14 : 10));
        }
        void Group() => _filterGroups.Add(new List<RowWrap.Item>());

        Group();
        Add(Ui.Caption("年度"), 40);
        _year.SelectedIndexChanged += (_, _) => ReloadData();
        Add(_year, 114);

        Group();
        Add(Ui.Caption("期間"), 40);
        _from.SelectedIndexChanged += (_, _) => ReloadData();
        Add(_from, 120);
        Add(Ui.Value("〜"), 24);
        _to.SelectedIndexChanged += (_, _) => ReloadData();
        Add(_to, 124);

        Group();
        Add(Ui.Caption("部門"), 40);
        _dept.SelectedIndexChanged += (_, _) => ReloadData();
        Add(_dept, 174);

        Group();
        _byDept.CheckedChanged += (_, _) => ReloadData();
        Add(_byDept, 130);

        Group();
        _attentionOnly.CheckedChanged += (_, _) => ReloadData();
        Add(_attentionOnly, 110);

        return panel;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var refresh = Ui.PrimaryButton("再集計", 100);
        refresh.Click += (_, _) => ReloadData();

        var csv = Ui.NormalButton("CSV出力", 100);
        csv.Click += (_, _) => Export();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { refresh, csv });

        _summary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 900, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);
        _bottom = bottom;
        _buttons = flow;
        _right = right;
        return bottom;
    }

    private Panel? _filter;
    private readonly List<List<RowWrap.Item>> _filterGroups = new();
    private Panel? _bottom;
    private Control? _buttons;
    private Panel? _right;
    private Panel? _chartCard;

    /// <summary>
    /// 狭い画面への対応 (C# 版の不具合を修正: 1440 幅前提の固定配置で、狭いと右端が切れて重なっていた)。
    /// 条件の行はまとまりごとに折り返し、合計の説明はボタンの下の段へ回し、
    /// グラフは表と高さを分け合う (最大は今までと同じ 300)。
    /// </summary>
    protected override void OnLayout(LayoutEventArgs e)
    {
        if (_filter is not null && _bottom is not null && _right is not null && _buttons is not null && _chartCard is not null)
        {
            var width = ClientSize.Width - Padding.Horizontal;
            var lines = RowWrap.Place(0, 0, width, 36, 0, _filterGroups);
            RowWrap.Height(_filter, 10 + lines * 36);
            var narrow = RowWrap.Stack(_bottom, _right, 900, _summary.Width, _buttons, 48, 32, width);
            RowWrap.Move(_summary, 0, narrow ? 6 : 16);
            var rest = ClientSize.Height - Padding.Vertical - 62 - _filter.Height - _bottom.Height;
            RowWrap.Height(_chartCard, RowWrap.Share(rest, 160, 300));
        }
        base.OnLayout(e);
    }

    public override void ReloadData()
    {
        if (_year.Items.Count == 0)
        {
            foreach (var y in Session.Master.ListFiscalYears().Select(f => f.Year).OrderByDescending(y => y))
                _year.Items.Add(y);
            if (_year.Items.Count == 0) _year.Items.Add(DateTime.Today.Year);
            _year.SelectedIndex = 0;

            for (var i = 1; i <= 12; i++)
            {
                _from.Items.Add($"第{i}期間");
                _to.Items.Add($"第{i}期間");
            }
            _from.SelectedIndex = 0;
            _to.SelectedIndex = 11;

            _dept.Items.Add("すべて");
            foreach (var dept in Session.Master.ListDepartments()) _dept.Items.Add(dept);
            _dept.SelectedIndex = 0;
        }

        var filter = new VarianceFilter
        {
            FiscalYear = (int)(_year.SelectedItem ?? DateTime.Today.Year),
            FromPeriod = _from.SelectedIndex + 1,
            ToPeriod = _to.SelectedIndex + 1,
            DeptCode = _dept.SelectedItem is Department d ? d.DeptCode : null,
            GroupByDept = _byDept.Checked,
        };

        _rows = Ui.BusyResult(this, () => Session.Management.GetVariance(filter));
        if (_attentionOnly.Checked) _rows = _rows.Where(r => r.NeedsAttention).ToList();

        _grid.Rows.Clear();
        foreach (var r in _rows)
        {
            var i = _grid.Rows.Add(
                r.DeptName, r.IsRevenue || !_byDept.Checked ? $"{r.AccountCode} {r.AccountName}" : r.AccountName,
                Codes.CostBehaviorName(r.CostBehavior),
                r.BudgetAmount, r.ActualAmount, r.Difference,
                r.BudgetAmount == 0m ? "-" : $"{r.AchievementRate:0.0}%",
                r.BudgetAmount == 0m ? "予算なし" : r.IsFavorable ? "良" : "要注意");

            if (r.NeedsAttention)
            {
                _grid.Rows[i].DefaultCellStyle.BackColor = Color.FromArgb(255, 244, 232);
                _grid.Rows[i].DefaultCellStyle.ForeColor = Ui.Warning;
            }
            else if (r.BudgetAmount == 0m)
            {
                _grid.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
            }
        }

        UpdateSummary();
        LoadChart(filter);
    }

    private void UpdateSummary()
    {
        var budgetRevenue = _rows.Where(r => r.IsRevenue).Sum(r => r.BudgetAmount);
        var actualRevenue = _rows.Where(r => r.IsRevenue).Sum(r => r.ActualAmount);
        var budgetExpense = _rows.Where(r => r.IsExpense).Sum(r => r.BudgetAmount);
        var actualExpense = _rows.Where(r => r.IsExpense).Sum(r => r.ActualAmount);
        var attention = _rows.Count(r => r.NeedsAttention);

        // 「予算 → 実績」の形にすると、金額が並んでも読み違えにくい
        _summary.Text =
            $"収益 {budgetRevenue:N0} → {actualRevenue:N0}　"
            + $"費用 {budgetExpense:N0} → {actualExpense:N0}　"
            + $"利益 {budgetRevenue - budgetExpense:N0} → {actualRevenue - actualExpense:N0} (円)"
            + (attention > 0 ? $"　要注意 {attention} 件" : "");
    }

    private void LoadChart(VarianceFilter filter)
    {
        var trend = Session.Management.GetMonthlyTrend(filter.FiscalYear, filter.DeptCode);

        _chart.Kind = ChartKind.Bar;
        _chart.Title = "";
        _chart.SetData(
            trend.Select(t => t.PeriodName),
            new ChartSeries("収益 (実績)", ChartPanel.PaletteAt(0), trend.Select(t => t.Revenue)),
            new ChartSeries("費用 (実績)", ChartPanel.PaletteAt(2), trend.Select(t => t.Expense)),
            new ChartSeries("収益 (予算)", ChartPanel.PaletteAt(1), trend.Select(t => t.BudgetRevenue)) { AsLine = true });
    }

    private void Export()
    {
        if (_rows.Count == 0)
        {
            Ui.Warn(this, "出力するデータがありません。");
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"予実対比_{_year.SelectedItem}.csv",
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        Ui.ExportGridToCsv(_grid, dialog.FileName);
        Ui.Info(this, "CSV に出力しました。");
    }
}
