using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

public sealed class LedgerView : ViewBase
{
    /// <summary>他の画面から科目を指定して遷移するための受け渡し。</summary>
    public static string? PendingAccountCode { get; set; }

    private readonly DataGridView _grid = Ui.Grid();
    private readonly ComboBox _year = Ui.Combo(120);
    private readonly ComboBox _account = Ui.Combo(260);
    private readonly ComboBox _fromPeriod = Ui.Combo(160);
    private readonly ComboBox _toPeriod = Ui.Combo(160);
    private readonly ComboBox _dept = Ui.Combo(150);
    private readonly Label _summary = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };

    private List<Account> _accounts = new();
    private List<Department> _departments = new();

    public LedgerView(Session session) : base(session)
    {
        var header = Ui.PageHeader("総勘定元帳", "勘定科目ごとの明細と累計残高を表示します。相手勘定も併せて確認できます。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("会計年度"), x, 14); x += 62;
        Add(filter, _year, x, 10); x += 130;
        Add(filter, Ui.Caption("勘定科目"), x, 14); x += 62;
        Add(filter, _account, x, 10); x += 272;
        Add(filter, Ui.Caption("期間"), x, 14); x += 40;
        Add(filter, _fromPeriod, x, 10); x += 168;
        Add(filter, Ui.Value("〜"), x, 14); x += 22;
        Add(filter, _toPeriod, x, 10); x += 172;
        Add(filter, Ui.Caption("部門"), x, 14); x += 40;
        Add(filter, _dept, x, 10); x += 162;

        var search = Ui.PrimaryButton("表示", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => Build();
        filter.Controls.Add(search);
        /* 幅が足りないときは条件を次の行へ送る (今までは右へはみ出していた) */
        G2Layout.WrapFilter(filter, 2, 2, 4, 2, 1);

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;

        _grid.Columns.AddRange(
            Ui.Col("Date", "計上日", 90),
            Ui.Col("JournalNo", "仕訳番号", 140),
            Ui.Col("CounterAccount", "相手勘定", 200),
            Ui.Col("Dept", "部門", 110),
            Ui.Col("Partner", "取引先", 140),
            Ui.Col("Description", "摘要", 320),
            Ui.MoneyCol("Debit", "借方", 120),
            Ui.MoneyCol("Credit", "貸方", 120),
            Ui.MoneyCol("Balance", "残高", 130));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) OpenJournal(); };
        card.Controls.Add(_grid);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var openBtn = Ui.NormalButton("仕訳を開く", 110);
        openBtn.Click += (_, _) => OpenJournal();
        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportCsv();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { openBtn, csvBtn });
        flow.Controls.AddRange(ReportOutput.Buttons(
            this, Session, _grid, ReportCatalog.Ledger,
            () => "総勘定元帳", () => FilterNote()));

        _summary.Location = new Point(0, 14);
        var right = new Panel { Dock = DockStyle.Right, Width = 560, BackColor = Ui.Surface };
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
            var years = Session.Master.ListFiscalYears();
            foreach (var fy in years) _year.Items.Add(fy);
            _year.DisplayMember = nameof(FiscalYear.Year);
            var idx = years.FindIndex(f => f.Year == Session.CurrentFiscalYear);
            _year.SelectedIndex = idx >= 0 ? idx : Math.Max(0, _year.Items.Count - 1);

            _accounts = Session.Master.ListAccounts(activeOnly: false, includeSummary: true);
            foreach (var a in _accounts) _account.Items.Add(a);
            if (_account.Items.Count > 0) _account.SelectedIndex = 0;

            _departments = Session.Master.ListDepartments(activeOnly: false, includeCommon: true);
            _dept.Items.Add("(全社)");
            foreach (var d in _departments) _dept.Items.Add(d);
            _dept.SelectedIndex = 0;
        }

        if (PendingAccountCode is { } code)
        {
            var idx = _accounts.FindIndex(a => a.AccountCode == code);
            if (idx >= 0) _account.SelectedIndex = idx;
            PendingAccountCode = null;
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
            _toPeriod.SelectedIndex = _toPeriod.Items.Count - 1;
        }
    }

    private void Build()
    {
        if (_year.SelectedItem is not FiscalYear fy) return;
        if (_account.SelectedItem is not Account acc) return;
        if (_fromPeriod.SelectedItem is not FiscalPeriod from || _toPeriod.SelectedItem is not FiscalPeriod to) return;

        var deptCode = (_dept.SelectedItem as Department)?.DeptCode;

        List<LedgerRow> rows;
        try
        {
            rows = Session.Report.GetLedger(fy.Year, acc.AccountCode, from.PeriodNo, to.PeriodNo, deptCode);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        _grid.Rows.Clear();
        foreach (var r in rows)
        {
            var isOpening = r.JournalDate == DateTime.MinValue;
            var i = _grid.Rows.Add(
                isOpening ? "" : r.JournalDate.ToString("yyyy/MM/dd"),
                r.JournalNo,
                r.CounterAccount,
                r.DeptName ?? r.DeptCode,
                r.PartnerName ?? "",
                r.Description,
                r.DebitAmount, r.CreditAmount, r.DisplayBalance);
            _grid.Rows[i].Tag = r.JournalId;

            if (isOpening)
            {
                _grid.Rows[i].DefaultCellStyle.BackColor = Ui.PrimaryLight;
                _grid.Rows[i].DefaultCellStyle.Font = Ui.FontBold;
            }
        }

        var lastBalance = rows.Count > 0 ? rows[^1].DisplayBalance : 0m;
        var dr = rows.Sum(r => r.DebitAmount);
        var cr = rows.Sum(r => r.CreditAmount);

        _summary.Text = $"{acc.AccountCode} {acc.AccountName}   借方計 {dr:N0} 円   貸方計 {cr:N0} 円   期末残高 {Ui.Yen(lastBalance)} 円";
    }

    private void OpenJournal()
    {
        if (_grid.CurrentRow?.Tag is not int journalId || journalId == 0) return;

        Run(() =>
        {
            var j = Session.Journal.Get(journalId);
            if (j is null) return;

            using var f = new JournalEditForm(Session, j, readOnly: true);
            f.ShowDialog(this);
        });
    }

    /// <summary>出力した紙に、どの科目・どの期間かを残す。</summary>
    private string FilterNote()
    {
        var dept = _dept.SelectedItem is Department d ? d.DeptName : "全部門";
        // C# 版の不具合を修正: 年度の ToString (「2026年度 (期間)」) に「年度」を重ねて付けていたので、年だけにする
        return $"{_account.Text}　{(_year.SelectedItem as FiscalYear)?.Year} 年度　{_fromPeriod.Text} 〜 {_toPeriod.Text}　{dept}";
    }

    private void ExportCsv()
    {
        if (_grid.Rows.Count == 0) { Ui.Warn(this, "出力する明細がありません。"); return; }

        var accName = (_account.SelectedItem as Account)?.AccountName ?? "元帳";

        using var dlg = new SaveFileDialog
        {
            Title = "CSV出力",
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"総勘定元帳_{accName}_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。\n{dlg.FileName}");
    }
}
