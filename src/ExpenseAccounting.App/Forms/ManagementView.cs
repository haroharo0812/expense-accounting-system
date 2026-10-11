using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 管理会計。費用を変動費と固定費に分け、限界利益と損益分岐点を出す。
///
///   売上高 − 変動費 = 限界利益
///   限界利益 − 固定費 = 営業利益
///   固定費 ÷ 限界利益率 = 損益分岐点売上高
///
/// 変動費・固定費に区分していない費用があると数字が合わないため、
/// その場合は画面に注意を出す (区分は勘定科目マスタの CostBehavior)。
/// </summary>
public sealed class ManagementView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly ChartPanel _chart = new() { Dock = DockStyle.Fill };
    private readonly ComboBox _year = Ui.Combo(100);
    private readonly ComboBox _from = Ui.Combo(110);
    private readonly ComboBox _to = Ui.Combo(110);
    private readonly Label _total = new() { Font = Ui.FontBigNum, ForeColor = Ui.Primary, AutoSize = true };
    private readonly Label _detail = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly Label _warning = new() { Font = Ui.FontBase, ForeColor = Ui.Warning, AutoSize = true };

    private List<ManagementProfit> _rows = new();
    private ManagementProfit? _company;

    public ManagementView(Session session) : base(session)
    {
        _warning.SizeChanged += (_, _) => PerformLayout();   // 文字が変わったら並べ直す (狭い画面の折り返し)
        var header = Ui.PageHeader("管理会計",
            "費用を変動費と固定費に分け、限界利益・営業利益・損益分岐点売上高を部門ごとに出します。");

        var card = Ui.Card("部門別の採算");
        card.Dock = DockStyle.Fill;

        _grid.Columns.AddRange(
            Ui.Col("Dept", "部門", 130),
            Ui.MoneyCol("Revenue", "売上高", 130),
            Ui.MoneyCol("Variable", "変動費", 125),
            Ui.MoneyCol("Marginal", "限界利益", 130),
            Ui.Col("MarginalRate", "限界利益率", 95, rightAlign: true),
            Ui.MoneyCol("Fixed", "固定費", 125),
            Ui.MoneyCol("Operating", "営業利益", 130),
            Ui.Col("OperatingRate", "営業利益率", 95, rightAlign: true),
            Ui.Col("BreakEven", "損益分岐点売上高", 150, rightAlign: true),
            Ui.Col("Safety", "安全余裕率", 95, rightAlign: true));
        card.Controls.Add(_grid);

        var chartCard = Ui.Card("部門別の営業利益");
        _chartCard = chartCard;
        chartCard.Dock = DockStyle.Bottom;
        chartCard.Height = 290;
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
            c.Location = new Point(x, 10);
            panel.Controls.Add(c);
            x += width;
            _filterGroups[^1].Add(new RowWrap.Item(c, width, 10));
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

        _warning.Location = new Point(x + 20, 14);
        panel.Controls.Add(_warning);
        // 注意は最後の部品の 20px 右
        _filterGroups[^1][^1] = _filterGroups[^1][^1] with { Advance = 124 + 20 };
        _filterGroups.Add(new List<RowWrap.Item> { new(_warning, 0, 14) });

        return panel;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 84, BackColor = Ui.Surface, Padding = new Padding(0, 8, 0, 0) };

        var csv = Ui.NormalButton("CSV出力", 100);
        csv.Click += (_, _) => Export();

        var accounts = Ui.NormalButton("費用の区分を確認", 150);
        accounts.Click += (_, _) => ShowBehavior();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { accounts, csv });

        _total.Location = new Point(4, 4);
        _detail.Location = new Point(6, 44);

        var left = new Panel { Dock = DockStyle.Fill, BackColor = Ui.Surface };
        left.Controls.Add(_detail);
        left.Controls.Add(_total);

        bottom.Controls.Add(left);
        bottom.Controls.Add(flow);
        _bottom = bottom;
        _buttons = flow;
        return bottom;
    }

    private Panel? _filter;
    private readonly List<List<RowWrap.Item>> _filterGroups = new();
    private Panel? _bottom;
    private Control? _buttons;
    private Panel? _chartCard;

    /// <summary>
    /// 狭い画面への対応 (C# 版の不具合を修正: 1440 幅前提の固定配置で、狭いと説明が切れていた)。
    /// 条件の行はまとまりごとに折り返し、採算の説明は幅に合わせて折り返し、
    /// グラフは表と高さを分け合う (最大は今までと同じ 290)。
    /// </summary>
    protected override void OnLayout(LayoutEventArgs e)
    {
        if (_filter is not null && _bottom is not null && _buttons is not null && _chartCard is not null)
        {
            var width = ClientSize.Width - Padding.Horizontal;
            var lines = RowWrap.Place(0, 0, width, 36, 0, _filterGroups);
            RowWrap.Height(_filter, 10 + lines * 36);

            var room = Math.Max(200, width - _buttons.Width - 12);
            if (_detail.MaximumSize.Width != room) _detail.MaximumSize = new Size(room, 0);
            RowWrap.Height(_bottom, Math.Max(84, 44 + _detail.Height + 12));

            var rest = ClientSize.Height - Padding.Vertical - 62 - _filter.Height - _bottom.Height;
            RowWrap.Height(_chartCard, RowWrap.Share(rest, 150, 290));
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
        }

        var year = (int)(_year.SelectedItem ?? DateTime.Today.Year);
        var from = _from.SelectedIndex + 1;
        var to = _to.SelectedIndex + 1;

        _rows = Ui.BusyResult(this, () => Session.Management.GetProfitByDept(year, from, to));
        _company = Session.Management.GetProfitTotal(year, from, to);

        _grid.Rows.Clear();
        foreach (var p in _rows)
        {
            var i = _grid.Rows.Add(
                p.DeptName, p.Revenue, p.VariableCost, p.MarginalProfit,
                p.Revenue == 0m ? "-" : $"{p.MarginalRate:0.0}%",
                p.FixedCost + p.UnclassifiedCost, p.OperatingProfit,
                p.Revenue == 0m ? "-" : $"{p.OperatingRate:0.0}%",
                p.BreakEvenSales is { } b ? b.ToString("N0") : "-",
                p.SafetyMarginRate is { } s ? $"{s:0.0}%" : "-");

            if (!p.IsProfitable) _grid.Rows[i].DefaultCellStyle.ForeColor = Ui.Danger;
        }

        UpdateSummary();
        LoadChart();
    }

    private void UpdateSummary()
    {
        if (_company is not { } c) return;

        _total.Text = $"営業利益 {c.OperatingProfit:N0} 円";
        _total.ForeColor = c.IsProfitable ? Ui.Primary : Ui.Danger;

        var bep = c.BreakEvenSales is { } b ? $"{b:N0} 円" : "求められません (限界利益が出ていません)";
        var safety = c.SafetyMarginRate is { } s ? $"{s:0.0}%" : "-";

        _detail.Text =
            $"売上高 {c.Revenue:N0} − 変動費 {c.VariableCost:N0} = 限界利益 {c.MarginalProfit:N0} 円 ({c.MarginalRate:0.0}%)　"
            + $"固定費 {c.FixedCost:N0} 円　損益分岐点売上高 {bep}　安全余裕率 {safety}";

        var target = Session.Management.TargetMarginRate();
        var unclassified = Session.Management.ListUnclassifiedAccounts();

        var notes = new List<string>();
        if (c.Revenue > 0m && c.MarginalRate < target)
            notes.Add($"限界利益率が目標 {target:0.0}% を下回っています。");

        if (c.UnclassifiedCost != 0m)
            notes.Add($"区分していない費用が {c.UnclassifiedCost:N0} 円あります ({unclassified.Count} 科目)。");

        _warning.Text = string.Join("  ", notes);
        PerformLayout();
    }

    private void LoadChart()
    {
        if (_rows.Count == 0)
        {
            _chart.Clear();
            return;
        }

        _chart.Kind = ChartKind.HorizontalBar;
        _chart.Title = "";
        _chart.SetData(
            _rows.Select(p => p.DeptName),
            new ChartSeries("営業利益", ChartPanel.PaletteAt(0), _rows.Select(p => p.OperatingProfit)));
    }

    /// <summary>費用の性質の一覧を出す。どの科目が未区分かをその場で確かめられるようにする。</summary>
    private void ShowBehavior()
    {
        var accounts = Session.Master.ListAccounts()
            .Where(a => a.AccountType == Codes.TypeExpense)
            .OrderBy(a => a.DisplayOrder)
            .ToList();

        using var form = new Form
        {
            Text = "費用の性質",
            StartPosition = FormStartPosition.CenterParent,
            Size = new Size(560, 620),
            BackColor = Ui.Surface,
            Font = Ui.FontBase,
        };
        Ui.ApplyIcon(form);

        var grid = Ui.Grid();
        grid.Columns.AddRange(
            Ui.Col("Code", "コード", 80),
            Ui.Col("Name", "勘定科目", 180),
            Ui.Col("Behavior", "性質", 100));

        foreach (var a in accounts)
        {
            var i = grid.Rows.Add(a.AccountCode, a.AccountName,
                a.CostBehavior == Codes.CostNone ? "(未区分)" : a.CostBehaviorName);

            if (a.CostBehavior == Codes.CostNone) grid.Rows[i].DefaultCellStyle.ForeColor = Ui.Warning;
        }

        var card = Ui.Card("費用の性質 (勘定科目マスタで変更できます)");
        card.Dock = DockStyle.Fill;
        card.Controls.Add(grid);

        var close = Ui.NormalButton("閉じる", 90);
        close.Click += (_, _) => form.Close();

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Ui.Surface, Padding = new Padding(12, 10, 12, 0) };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.Add(close);
        bottom.Controls.Add(flow);

        form.Controls.Add(card);
        form.Controls.Add(bottom);
        form.ShowDialog(this);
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
            FileName = $"管理会計_{_year.SelectedItem}.csv",
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        Ui.ExportGridToCsv(_grid, dialog.FileName);
        Ui.Info(this, "CSV に出力しました。");
    }
}
