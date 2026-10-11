using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>損益計算書・貸借対照表。</summary>
public sealed class StatementView : ViewBase
{
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Font = Ui.FontBase };
    private readonly DataGridView _pl = Ui.Grid();
    private readonly DataGridView _bs = Ui.Grid();
    private readonly ComboBox _year = Ui.Combo(120);
    private readonly ComboBox _toPeriod = Ui.Combo(180);
    private readonly ComboBox _dept = Ui.Combo(160);
    private readonly Label _caption = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };

    private List<Department> _departments = new();

    public StatementView(Session session) : base(session)
    {
        var header = Ui.PageHeader("損益計算書・貸借対照表",
            "期首から指定期間末までの累計で作成します。損益振替仕訳は除外し、当期純利益を純資産に加算して表示します。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("会計年度"), x, 14); x += 62;
        Add(filter, _year, x, 10); x += 130;
        Add(filter, Ui.Caption("集計期間末"), x, 14); x += 78;
        Add(filter, _toPeriod, x, 10); x += 192;
        Add(filter, Ui.Caption("部門"), x, 14); x += 40;
        Add(filter, _dept, x, 10); x += 172;

        var build = Ui.PrimaryButton("表示", 80);
        build.Location = new Point(x, 9);
        build.Click += (_, _) => Build();
        filter.Controls.Add(build);
        x += 92;

        _caption.Location = new Point(x, 16);
        filter.Controls.Add(_caption);
        /* 幅が足りないときは条件を次の行へ送る (今までは右へはみ出していた) */
        G2Layout.WrapFilter(filter, 2, 2, 2, 1, 1);

        /*--- 損益計算書 ---*/
        SetupStatementGrid(_pl);
        var plPage = new TabPage("損益計算書 (P/L)") { BackColor = Color.White, Padding = new Padding(10) };
        plPage.Controls.Add(_pl);

        /*--- 貸借対照表 ---*/
        SetupStatementGrid(_bs);
        var bsPage = new TabPage("貸借対照表 (B/S)") { BackColor = Color.White, Padding = new Padding(10) };
        bsPage.Controls.Add(_bs);

        _tabs.TabPages.Add(plPage);
        _tabs.TabPages.Add(bsPage);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };
        var csv = Ui.NormalButton("CSV出力", 100);
        csv.Click += (_, _) => ExportCsv();
        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.Add(csv);
        flow.Controls.AddRange(ReportOutput.Buttons(
            this, Session,
            () => _tabs.SelectedIndex == 0 ? _pl : _bs,
            () => _tabs.SelectedIndex == 0 ? ReportCatalog.ProfitAndLoss : ReportCatalog.BalanceSheet,
            () => _tabs.SelectedIndex == 0 ? "損益計算書" : "貸借対照表",
            () => FilterNote()));
        bottom.Controls.Add(flow);

        Controls.Add(_tabs);
        Controls.Add(bottom);
        Controls.Add(filter);
        Controls.Add(header);

        _year.SelectedIndexChanged += (_, _) => LoadPeriods();
    }

    /// <summary>出力した紙に、どの年度・どこまでの期間かを残す。</summary>
    private string FilterNote()
    {
        var dept = _dept.SelectedItem is Department d ? d.DeptName : "全部門";
        // C# 版の不具合を修正: 年度の ToString (「2026年度 (期間)」) に「年度」を重ねて付けていたので、年だけにする
        return $"{(_year.SelectedItem as FiscalYear)?.Year} 年度　{_toPeriod.Text} まで　{dept}";
    }

    private static void SetupStatementGrid(DataGridView g)
    {
        g.Columns.AddRange(
            Ui.Col("Label", "科目", 420),
            Ui.MoneyCol("Amount", "金額", 170),
            Ui.Col("Code", "コード", 80));
        g.ColumnHeadersVisible = true;
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    public override void ReloadData()
    {
        if (_year.Items.Count == 0)
        {
            var years = Session.Master.ListFiscalYears();
            foreach (var fy in years) _year.Items.Add(fy);
            _year.DisplayMember = nameof(FiscalYear.Year);
            var idx = years.FindIndex(f => f.Year == Session.CurrentFiscalYear);
            _year.SelectedIndex = idx >= 0 ? idx : Math.Max(0, _year.Items.Count - 1);

            _departments = Session.Master.ListDepartments();
            _dept.Items.Add("(全社)");
            foreach (var d in _departments) _dept.Items.Add(d);
            _dept.SelectedIndex = 0;
        }

        Build();
    }

    private void LoadPeriods()
    {
        if (_year.SelectedItem is not FiscalYear fy) return;

        var periods = Session.Master.ListPeriods(fy.Year);
        _toPeriod.Items.Clear();
        foreach (var p in periods) _toPeriod.Items.Add(p);

        if (_toPeriod.Items.Count == 0) return;

        var today = DateTime.Today;
        var current = periods.FindIndex(p => p.PeriodNo <= 12 && today >= p.StartDate && today <= p.EndDate);
        _toPeriod.SelectedIndex = current >= 0 ? current : _toPeriod.Items.Count - 1;
    }

    private void Build()
    {
        if (_year.SelectedItem is not FiscalYear fy) return;
        if (_toPeriod.SelectedItem is not FiscalPeriod to) return;

        var deptCode = (_dept.SelectedItem as Department)?.DeptCode;
        var deptLabel = deptCode is null ? "全社" : ((Department)_dept.SelectedItem!).DeptName;

        List<StatementRow> pl, bs;
        try
        {
            pl = Session.Report.GetProfitAndLoss(fy.Year, to.PeriodNo, deptCode);
            bs = Session.Report.GetBalanceSheet(fy.Year, to.PeriodNo, deptCode);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        Fill(_pl, pl);
        Fill(_bs, bs);

        _caption.Text = $"{Session.CompanyName}   {fy.StartDate:yyyy/MM/dd} 〜 {to.EndDate:yyyy/MM/dd}   ({deptLabel})";
    }

    private static void Fill(DataGridView grid, List<StatementRow> rows)
    {
        grid.Rows.Clear();

        foreach (var r in rows)
        {
            if (r.Kind == StatementRowKind.Blank)
            {
                var b = grid.Rows.Add("", "", "");
                grid.Rows[b].Height = 8;
                grid.Rows[b].DefaultCellStyle.BackColor = Color.White;
                grid.Rows[b].DefaultCellStyle.SelectionBackColor = Color.White;
                continue;
            }

            var i = grid.Rows.Add(
                r.IndentedLabel,
                r.Kind == StatementRowKind.Section ? "" : (object)r.Amount,
                r.AccountCode ?? "");

            var style = grid.Rows[i].DefaultCellStyle;

            switch (r.Kind)
            {
                case StatementRowKind.Section:
                    style.Font = Ui.FontBold;
                    style.ForeColor = Ui.PrimaryDark;
                    break;
                case StatementRowKind.Subtotal:
                    style.Font = Ui.FontBold;
                    style.BackColor = Color.FromArgb(245, 248, 252);
                    style.SelectionBackColor = Color.FromArgb(245, 248, 252);
                    break;
                case StatementRowKind.Total:
                    style.Font = Ui.FontBold;
                    style.BackColor = Ui.PrimaryLight;
                    style.ForeColor = Ui.PrimaryDark;
                    style.SelectionBackColor = Ui.PrimaryLight;
                    break;
            }

            if (r.Kind != StatementRowKind.Section && r.Amount < 0)
                grid.Rows[i].Cells["Amount"].Style.ForeColor = Ui.Danger;
        }
    }

    private void ExportCsv()
    {
        var grid = _tabs.SelectedIndex == 0 ? _pl : _bs;
        var name = _tabs.SelectedIndex == 0 ? "損益計算書" : "貸借対照表";

        if (grid.Rows.Count == 0) { Ui.Warn(this, "出力する内容がありません。"); return; }

        using var dlg = new SaveFileDialog
        {
            Title = "CSV出力",
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"{name}_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。\n{dlg.FileName}");
    }
}
