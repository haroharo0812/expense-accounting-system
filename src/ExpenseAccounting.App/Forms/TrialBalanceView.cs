using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

public sealed class TrialBalanceView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly ComboBox _year = Ui.Combo(120);
    private readonly ComboBox _fromPeriod = Ui.Combo(160);
    private readonly ComboBox _toPeriod = Ui.Combo(160);
    private readonly ComboBox _dept = Ui.Combo(160);
    private readonly CheckBox _hideZero = new() { Text = "残高0の科目を隠す", Font = Ui.FontBase, AutoSize = true, Checked = true };
    private readonly CheckBox _includeTransfer = new() { Text = "決算振替を含む", Font = Ui.FontBase, AutoSize = true };
    private readonly Label _summary = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };

    private List<Department> _departments = new();
    /* ドリルダウンで集計値と突き合わせるため、表示した行を持っておく */
    private List<TrialBalanceRow> _rows = new();

    public TrialBalanceView(Session session) : base(session)
    {
        var header = Ui.PageHeader("合計残高試算表",
            "期首残高と期間中の仕訳から、勘定科目ごとの合計と残高を集計します。転記済みの仕訳のみが対象です。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("会計年度"), x, 14); x += 62;
        Add(filter, _year, x, 10); x += 130;
        Add(filter, Ui.Caption("期間"), x, 14); x += 40;
        Add(filter, _fromPeriod, x, 10); x += 168;
        Add(filter, Ui.Value("〜"), x, 14); x += 22;
        Add(filter, _toPeriod, x, 10); x += 172;
        Add(filter, Ui.Caption("部門"), x, 14); x += 40;
        Add(filter, _dept, x, 10); x += 172;
        Add(filter, _hideZero, x, 15); x += 140;
        Add(filter, _includeTransfer, x, 15); x += 130;

        var search = Ui.PrimaryButton("表示", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => Build();
        filter.Controls.Add(search);
        /* 幅が足りないときは条件を次の行へ送る (今までは右へはみ出していた) */
        G2Layout.WrapFilter(filter, 2, 4, 2, 1, 1, 1);

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;

        _grid.Columns.AddRange(
            Ui.Col("AccountCode", "コード", 70),
            Ui.Col("AccountName", "勘定科目", 190),
            Ui.Col("Type", "区分", 70),
            Ui.MoneyCol("OpeningDebit", "前期繰越 借方", 120),
            Ui.MoneyCol("OpeningCredit", "前期繰越 貸方", 120),
            Ui.MoneyCol("PeriodDebit", "当期間 借方", 120),
            Ui.MoneyCol("PeriodCredit", "当期間 貸方", 120),
            Ui.MoneyCol("TotalDebit", "累計 借方", 120),
            Ui.MoneyCol("TotalCredit", "累計 貸方", 120),
            Ui.MoneyCol("BalanceDebit", "残高 借方", 120),
            Ui.MoneyCol("BalanceCredit", "残高 貸方", 120));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) OpenLedger(); };
        card.Controls.Add(_grid);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var ledgerBtn = Ui.NormalButton("元帳を表示", 110);
        ledgerBtn.Click += (_, _) => OpenLedger();
        var drillBtn = Ui.NormalButton("明細を見る", 110);
        drillBtn.Click += (_, _) => OpenDrillDown();
        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportCsv();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { ledgerBtn, drillBtn, csvBtn });
        flow.Controls.AddRange(ReportOutput.Buttons(
            this, Session, _grid, ReportCatalog.TrialBalance,
            () => "合計残高試算表", () => FilterNote()));

        _summary.Location = new Point(0, 14);
        var right = new Panel { Dock = DockStyle.Right, Width = 520, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);
        /* 幅が足りないときは集計の文字をボタンの下の行へ回す (今まではボタンと重なっていた) */
        G2Layout.WrapBottom(bottom, flow, right, 34);

        Controls.Add(card);
        Controls.Add(bottom);
        Controls.Add(filter);
        Controls.Add(header);

        _year.SelectedIndexChanged += (_, _) => LoadPeriods();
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
            foreach (var fy in Session.Master.ListFiscalYears()) _year.Items.Add(fy);
            _year.DisplayMember = nameof(FiscalYear.Year);

            var idx = Session.Master.ListFiscalYears().FindIndex(f => f.Year == Session.CurrentFiscalYear);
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

        _fromPeriod.Items.Clear();
        _toPeriod.Items.Clear();
        foreach (var p in periods)
        {
            _fromPeriod.Items.Add(p);
            _toPeriod.Items.Add(p);
        }

        if (_fromPeriod.Items.Count > 0)
        {
            _fromPeriod.SelectedIndex = 0;

            var today = DateTime.Today;
            var current = periods.FindIndex(p => p.PeriodNo <= 12 && today >= p.StartDate && today <= p.EndDate);
            _toPeriod.SelectedIndex = current >= 0 ? current : Math.Min(11, _toPeriod.Items.Count - 1);
        }
    }

    private void Build()
    {
        if (_year.SelectedItem is not FiscalYear fy) return;
        if (_fromPeriod.SelectedItem is not FiscalPeriod from || _toPeriod.SelectedItem is not FiscalPeriod to) return;

        var deptCode = (_dept.SelectedItem as Department)?.DeptCode;

        var rows = Session.Report.GetTrialBalance(fy.Year, from.PeriodNo, to.PeriodNo, deptCode, _includeTransfer.Checked);
        _rows = rows;

        _grid.Rows.Clear();
        decimal tDrOpen = 0, tCrOpen = 0, tDrPer = 0, tCrPer = 0, tDrBal = 0, tCrBal = 0;

        foreach (var r in rows)
        {
            if (_hideZero.Checked && !r.HasActivity) continue;

            var i = _grid.Rows.Add(
                r.AccountCode, r.AccountName,
                r.AccountType switch
                {
                    Codes.TypeAsset => "資産",
                    Codes.TypeLiability => "負債",
                    Codes.TypeEquity => "純資産",
                    Codes.TypeRevenue => "収益",
                    _ => "費用",
                },
                r.OpeningDebit, r.OpeningCredit, r.PeriodDebit, r.PeriodCredit,
                r.TotalDebit, r.TotalCredit, r.BalanceDebit, r.BalanceCredit);
            _grid.Rows[i].Tag = r.AccountCode;

            tDrOpen += r.OpeningDebit; tCrOpen += r.OpeningCredit;
            tDrPer += r.PeriodDebit; tCrPer += r.PeriodCredit;
            tDrBal += r.BalanceDebit; tCrBal += r.BalanceCredit;
        }

        // 合計行
        var total = _grid.Rows.Add("", "合計", "", tDrOpen, tCrOpen, tDrPer, tCrPer,
            tDrOpen + tDrPer, tCrOpen + tCrPer, tDrBal, tCrBal);
        // C# 版の不具合を修正: 合計行に印を付け、帳票 (印刷・Excel) の合計で二重に足さないようにする
        _grid.Rows[total].Tag = ReportOutput.SummaryRow;
        _grid.Rows[total].DefaultCellStyle.Font = Ui.FontBold;
        _grid.Rows[total].DefaultCellStyle.BackColor = Ui.PrimaryLight;
        _grid.Rows[total].DefaultCellStyle.SelectionBackColor = Ui.PrimaryLight;

        var balanced = tDrBal == tCrBal;
        _summary.Text = balanced
            ? $"貸借一致  残高借方 {tDrBal:N0} 円 = 残高貸方 {tCrBal:N0} 円"
            : $"※ 貸借不一致  借方 {tDrBal:N0} 円 / 貸方 {tCrBal:N0} 円 (差額 {tDrBal - tCrBal:N0} 円)";
        _summary.ForeColor = balanced ? Ui.Accent : Ui.Danger;
    }

    /// <summary>
    /// 選んでいる科目の明細を出す。
    ///
    /// 集計の数字を作っている仕訳明細をそのまま見せ、
    /// 合計が集計と一致するかも画面で確かめられるようにしている。
    /// </summary>
    private void OpenDrillDown()
    {
        using var f = CreateDrillDown();
        f?.ShowDialog(this);
    }

    /// <summary>明細の画面を作る (開かない。画面のテストからも呼ぶ)。選んでいなければ null。</summary>
    private DetailDrillForm? CreateDrillDown()
    {
        if (_grid.CurrentRow?.Tag is not string code) return null;
        if (_year.SelectedItem is not FiscalYear fy) return null;
        if (_fromPeriod.SelectedItem is not FiscalPeriod from
            || _toPeriod.SelectedItem is not FiscalPeriod to) return null;

        var row = _rows.FirstOrDefault(r => r.AccountCode == code);
        if (row is null) return null;

        return new DetailDrillForm(Session, new DetailFilter
        {
            FiscalYear = fy.Year,
            FromPeriod = from.PeriodNo,
            ToPeriod = to.PeriodNo,
            AccountCode = code,
            DeptCode = (_dept.SelectedItem as Department)?.DeptCode,
            /* C# 版の不具合を修正: 試算表は転記済みの仕訳だけを集計するのに、明細は未転記の仕訳も出していたため
               「集計との差」が出ていた。明細も転記済みに絞る */
            Status = Codes.JnlPosted,
        },
        $"{row.AccountCode} {row.AccountName}",
        /* 仕訳明細は借方を正・貸方を負で返すため、集計側も同じ向きにそろえる */
        row.PeriodDebit - row.PeriodCredit,
        /* C# 版の不具合を修正: 「決算振替を含む」を外しているときは、明細からも損益振替の仕訳を除く (集計と同じ条件) */
        _includeTransfer.Checked);
    }

    private void OpenLedger()
    {
        if (_grid.CurrentRow?.Tag is not string code) return;

        // 遷移先の ReloadData で参照されるため、先に指定しておく
        LedgerView.PendingAccountCode = code;
        RequestNavigate("rep.ledger");
    }

    /// <summary>出力した紙に、どの条件で集計したかを残す。</summary>
    private string FilterNote()
    {
        var dept = _dept.SelectedItem is Department d ? d.DeptName : "全部門";
        // C# 版の不具合を修正: 年度の ToString (「2026年度 (期間)」) に「年度」を重ねて付けていたので、年だけにする
        return $"{(_year.SelectedItem as FiscalYear)?.Year} 年度　{_fromPeriod.Text} 〜 {_toPeriod.Text}　{dept}"
             + (_includeTransfer.Checked ? "　決算振替を含む" : "");
    }

    private void ExportCsv()
    {
        if (_grid.Rows.Count == 0) { Ui.Warn(this, "出力する明細がありません。"); return; }

        using var dlg = new SaveFileDialog
        {
            Title = "CSV出力",
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"合計残高試算表_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。\n{dlg.FileName}");
    }
}
