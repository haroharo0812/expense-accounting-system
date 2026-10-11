namespace ExpenseAccounting.App.Forms;

/// <summary>経費の費目別・部門別集計。</summary>
public sealed class ExpenseSummaryView : ViewBase
{
    private readonly DataGridView _byCategory = Ui.Grid();
    private readonly DataGridView _byDept = Ui.Grid();
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly Label _summary = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };

    public ExpenseSummaryView(Session session) : base(session)
    {
        var header = Ui.PageHeader("経費集計",
            "申請日を基準に、費目別・部門別の経費を集計します。下書き・却下・取下げの申請は含みません。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("申請日"), x, 14); x += 52;
        _from.Value = new DateTime(DateTime.Today.Year, 4, 1) > DateTime.Today
            ? new DateTime(DateTime.Today.Year - 1, 4, 1)
            : new DateTime(DateTime.Today.Year, 4, 1);
        Add(filter, _from, x, 10); x += 138;
        Add(filter, Ui.Value("〜"), x, 14); x += 22;
        _to.Value = DateTime.Today;
        Add(filter, _to, x, 10); x += 146;

        var build = Ui.PrimaryButton("集計", 80);
        build.Location = new Point(x, 9);
        build.Click += (_, _) => Build();
        filter.Controls.Add(build);
        x += 96;

        var thisMonth = Ui.NormalButton("今月", 70);
        thisMonth.Location = new Point(x, 9);
        thisMonth.Click += (_, _) =>
        {
            _from.Value = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            _to.Value = DateTime.Today;
            Build();
        };
        filter.Controls.Add(thisMonth);
        x += 82;

        _summary.Location = new Point(x, 16);
        filter.Controls.Add(_summary);
        /* 幅が足りないときは条件を次の行へ送る (今までは右へはみ出していた) */
        G2Layout.WrapFilter(filter, 4, 2, 1);

        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Ui.Surface,
            Padding = new Padding(0, 10, 0, 0),
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));

        var catCard = Ui.Card("費目別");
        catCard.Dock = DockStyle.Fill;
        catCard.Margin = new Padding(0, 0, 10, 0);
        _byCategory.Columns.AddRange(
            Ui.Col("Code", "コード", 70),
            Ui.Col("Name", "費目", 180),
            Ui.Col("Count", "件数", 70, rightAlign: true),
            Ui.MoneyCol("Amount", "金額 (税込)", 140),
            Ui.Col("Ratio", "構成比", 80, rightAlign: true),
            Ui.Col("Bar", "", 200));
        catCard.Controls.Add(_byCategory);

        var deptCard = Ui.Card("部門別");
        deptCard.Dock = DockStyle.Fill;
        _byDept.Columns.AddRange(
            Ui.Col("Code", "コード", 70),
            Ui.Col("Name", "部門", 140),
            Ui.Col("Count", "件数", 70, rightAlign: true),
            Ui.MoneyCol("Amount", "金額 (税込)", 140),
            Ui.Col("Ratio", "構成比", 80, rightAlign: true));
        deptCard.Controls.Add(_byDept);

        split.Controls.Add(catCard, 0, 0);
        split.Controls.Add(deptCard, 1, 0);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };
        var csv = Ui.NormalButton("CSV出力 (費目別)", 140);
        csv.Click += (_, _) => ExportCsv();
        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.Add(csv);
        bottom.Controls.Add(flow);

        Controls.Add(split);
        Controls.Add(bottom);
        Controls.Add(filter);
        Controls.Add(header);
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    public override void ReloadData() => Build();

    private void Build()
    {
        var from = _from.Value.Date;
        var to = _to.Value.Date;

        var byCat = Session.Report.GetExpenseByCategory(from, to);
        var byDept = Session.Report.GetExpenseByDept(from, to);

        var total = byCat.Sum(c => c.Amount);

        _byCategory.Rows.Clear();
        foreach (var (code, name, amount, count) in byCat.OrderByDescending(c => c.Amount))
        {
            var ratio = total == 0 ? 0 : amount / total;
            _byCategory.Rows.Add(code, name, count, amount, $"{ratio:P1}", Bar(ratio));
        }

        if (byCat.Count > 0)
        {
            var i = _byCategory.Rows.Add("", "合計", byCat.Sum(c => c.Count), total, "100.0%", "");
            _byCategory.Rows[i].DefaultCellStyle.Font = Ui.FontBold;
            _byCategory.Rows[i].DefaultCellStyle.BackColor = Ui.PrimaryLight;
            _byCategory.Rows[i].DefaultCellStyle.SelectionBackColor = Ui.PrimaryLight;
        }

        _byDept.Rows.Clear();
        var deptTotal = byDept.Sum(d => d.Amount);
        foreach (var (code, name, amount, count) in byDept.OrderByDescending(d => d.Amount))
        {
            var ratio = deptTotal == 0 ? 0 : amount / deptTotal;
            _byDept.Rows.Add(code, name, count, amount, $"{ratio:P1}");
        }

        if (byDept.Count > 0)
        {
            var i = _byDept.Rows.Add("", "合計", byDept.Sum(d => d.Count), deptTotal, "100.0%");
            _byDept.Rows[i].DefaultCellStyle.Font = Ui.FontBold;
            _byDept.Rows[i].DefaultCellStyle.BackColor = Ui.PrimaryLight;
            _byDept.Rows[i].DefaultCellStyle.SelectionBackColor = Ui.PrimaryLight;
        }

        _summary.Text = $"{from:yyyy/MM/dd} 〜 {to:yyyy/MM/dd}   合計 {total:N0} 円";
    }

    /// <summary>構成比を全角ブロックで簡易的に可視化する。</summary>
    private static string Bar(decimal ratio)
    {
        var n = (int)Math.Round(ratio * 20m, MidpointRounding.AwayFromZero);
        return new string('█', Math.Clamp(n, 0, 20));
    }

    private void ExportCsv()
    {
        if (_byCategory.Rows.Count == 0) { Ui.Warn(this, "出力する内容がありません。"); return; }

        using var dlg = new SaveFileDialog
        {
            Title = "CSV出力",
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"経費集計_費目別_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_byCategory, dlg.FileName)))
            Ui.Info(this, $"出力しました。\n{dlg.FileName}");
    }
}
