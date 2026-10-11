using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>債務 (未払金) の一覧と支払データの作成・確定・全銀データ出力。</summary>
public sealed class PayableView : ViewBase
{
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Font = Ui.FontBase };

    private readonly DataGridView _payables = Ui.Grid();
    private readonly ComboBox _payableStatus = Ui.Combo(130);
    private readonly DateTimePicker _dueTo = Ui.DatePicker();
    private readonly CheckBox _useDueFilter = new() { Text = "支払期日で絞る", Font = Ui.FontBase, AutoSize = true };
    private readonly Label _payableSummary = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };

    private readonly DataGridView _payments = Ui.Grid();
    private readonly DataGridView _paymentDetail = Ui.Grid();
    private readonly DateTimePicker _payFrom = Ui.DatePicker();
    private readonly DateTimePicker _payTo = Ui.DatePicker();

    private List<Payable> _payableRows = new();

    /// <summary>未払一覧の検索条件の欄を、幅に合わせて 1 段 / 2 段にする (集計の文字が変わったときにも呼ぶ)。</summary>
    private Action _fitPayableFilter = () => { };
    private List<Payment> _paymentRows = new();

    public PayableView(Session session) : base(session)
    {
        var header = Ui.PageHeader("債務・支払管理",
            "経費精算などから発生した未払金を一覧し、支払データの作成・全銀フォーマット出力・支払消込を行います。");

        _tabs.TabPages.Add(BuildPayableTab());
        _tabs.TabPages.Add(BuildPaymentTab());

        Controls.Add(_tabs);
        Controls.Add(header);
    }

    /*================================================================
     * 債務タブ
     *==============================================================*/

    private TabPage BuildPayableTab()
    {
        var page = new TabPage("未払一覧") { BackColor = Ui.Surface, Padding = new Padding(10) };

        var filter = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("状態"), x, 12); x += 40;
        _payableStatus.Items.AddRange(new object[] { "未払 (OPEN・一部)", "すべて", "支払済", "取消" });
        _payableStatus.SelectedIndex = 0;
        Add(filter, _payableStatus, x, 8); x += 142;

        Add(filter, _useDueFilter, x, 13); x += 116;
        _dueTo.Value = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(2).AddDays(-1);
        Add(filter, _dueTo, x, 8); x += 142;

        var search = Ui.PrimaryButton("表示", 80);
        search.Location = new Point(x, 7);
        search.Click += (_, _) => LoadPayables();
        filter.Controls.Add(search);
        x += 92;

        _payableSummary.Location = new Point(x, 14);
        filter.Controls.Add(_payableSummary);

        // 集計が右端で切れるときは 2 段目へ (今までは 1 段のまま切れていた)
        var summaryX = x;
        _fitPayableFilter = () =>
        {
            if (filter.Width <= 0) return;
            var two = summaryX + _payableSummary.PreferredSize.Width + 14 > filter.Width;
            _payableSummary.Location = new Point(two ? 14 : summaryX, two ? 50 : 14);
            filter.Height = two ? 78 : 54;
        };
        filter.Resize += (_, _) => _fitPayableFilter();

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        card.Margin = new Padding(0, 8, 0, 0);

        _payables.MultiSelect = true;
        _payables.Columns.AddRange(
            Ui.Col("PayableNo", "債務番号", 130),
            Ui.Col("Payee", "支払先", 150),
            Ui.Col("PayeeType", "区分", 70),
            Ui.Col("Source", "発生元", 130),
            Ui.Col("Description", "内容", 240),
            Ui.Col("DueDate", "支払期日", 90),
            Ui.MoneyCol("Amount", "債務額"),
            Ui.MoneyCol("PaidAmount", "支払済"),
            Ui.MoneyCol("Remaining", "残額"),
            Ui.Col("Status", "状態", 80),
            Ui.Col("Bank", "振込先", 180));

        card.Controls.Add(_payables);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var createBtn = Ui.PrimaryButton("選択分の支払データを作成", 190);
        createBtn.Click += (_, _) => CreatePayment();

        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportGrid(_payables, "未払一覧");

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { createBtn, csvBtn });
        bottom.Controls.Add(flow);

        page.Controls.Add(card);
        page.Controls.Add(bottom);
        page.Controls.Add(filter);
        return page;
    }

    /*================================================================
     * 支払タブ
     *==============================================================*/

    private TabPage BuildPaymentTab()
    {
        var page = new TabPage("支払データ") { BackColor = Ui.Surface, Padding = new Padding(10) };

        var filter = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("支払日"), x, 12); x += 52;
        _payFrom.Value = DateTime.Today.AddMonths(-6);
        Add(filter, _payFrom, x, 8); x += 138;
        Add(filter, Ui.Value("〜"), x, 12); x += 22;
        _payTo.Value = DateTime.Today.AddMonths(1);
        Add(filter, _payTo, x, 8); x += 146;

        var search = Ui.PrimaryButton("表示", 80);
        search.Location = new Point(x, 7);
        search.Click += (_, _) => LoadPayments();
        filter.Controls.Add(search);

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterDistance = 260,
            SplitterWidth = 8,
            BackColor = Ui.Surface,
        };
        G1bLayoutFit.FitSplitter(split, 260, 120);

        var listCard = Ui.Card("支払データ");
        listCard.Dock = DockStyle.Fill;
        _payments.Columns.AddRange(
            Ui.Col("PaymentNo", "支払番号", 130),
            Ui.Col("PaymentDate", "支払日", 90),
            Ui.Col("Account", "出金元", 150),
            Ui.MoneyCol("TotalAmount", "支払金額", 130),
            Ui.Col("Status", "状態", 80),
            Ui.Col("JournalNo", "仕訳番号", 140),
            Ui.Col("FbFile", "全銀データ", 220),
            Ui.Col("Remarks", "備考", 200),
            Ui.Col("CreatedBy", "作成者", 100));
        _payments.SelectionChanged += (_, _) => ShowPaymentDetail();
        listCard.Controls.Add(_payments);

        var detailCard = Ui.Card("支払明細");
        detailCard.Dock = DockStyle.Fill;
        _paymentDetail.Columns.AddRange(
            Ui.Col("LineNo", "No", 40, rightAlign: true),
            Ui.Col("PayableNo", "債務番号", 130),
            Ui.Col("Payee", "支払先", 160),
            Ui.Col("Description", "内容", 280),
            Ui.MoneyCol("Amount", "支払額", 130),
            Ui.Col("Bank", "振込先", 220));
        detailCard.Controls.Add(_paymentDetail);

        split.Panel1.Controls.Add(listCard);
        split.Panel2.Controls.Add(detailCard);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var confirmBtn = Ui.PrimaryButton("支払を確定 (仕訳作成)", 170);
        confirmBtn.Click += (_, _) => ConfirmPayment();

        var fbBtn = Ui.NormalButton("全銀データ出力", 130);
        fbBtn.Click += (_, _) => ExportZengin();

        var deleteBtn = Ui.NormalButton("削除", 80);
        deleteBtn.Click += (_, _) => DeletePayment();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { confirmBtn, fbBtn, deleteBtn });
        bottom.Controls.Add(flow);

        page.Controls.Add(split);
        page.Controls.Add(bottom);
        page.Controls.Add(filter);
        return page;
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    public override void ReloadData()
    {
        LoadPayables();
        LoadPayments();
    }

    private void LoadPayables()
    {
        var dueTo = _useDueFilter.Checked ? _dueTo.Value.Date : (DateTime?)null;

        _payableRows = _payableStatus.SelectedIndex switch
        {
            1 => Session.Payment.ListPayables(null, dueTo),
            2 => Session.Payment.ListPayables(Codes.PayablePaid, dueTo),
            3 => Session.Payment.ListPayables(Codes.PayableCanceled, dueTo),
            _ => Session.Payment.ListOpenPayables(dueTo),
        };

        _payables.Rows.Clear();
        foreach (var p in _payableRows)
        {
            var bank = p.HasBankAccount
                ? $"{p.BankCode}-{p.BranchCode} {p.BankAccountType switch { "1" => "普通", "2" => "当座", _ => "" }} {p.BankAccountNo}"
                : "(未登録)";

            var i = _payables.Rows.Add(
                p.PayableNo, p.PayeeName ?? "", p.PayeeType == Codes.PayeeEmployee ? "従業員" : "取引先",
                p.SourceNo ?? p.SourceType, p.Description ?? "",
                p.DueDate.ToString("yyyy/MM/dd"),
                p.Amount, p.PaidAmount, p.RemainingAmount, p.StatusName, bank);
            _payables.Rows[i].Tag = p.PayableId;

            if (p.IsOverdue) _payables.Rows[i].Cells["DueDate"].Style.ForeColor = Ui.Danger;
            if (!p.HasBankAccount && p.Status == Codes.PayableOpen)
                _payables.Rows[i].Cells["Bank"].Style.ForeColor = Ui.Warning;
        }

        var open = _payableRows.Where(p => p.Status is Codes.PayableOpen or Codes.PayablePartial).ToList();
        _payableSummary.Text = $"{_payableRows.Count} 件   未払残高 {open.Sum(p => p.RemainingAmount):N0} 円   " +
                               $"期日超過 {open.Count(p => p.IsOverdue)} 件";
        _fitPayableFilter();
    }

    private void LoadPayments()
    {
        _paymentRows = Session.Payment.ListPayments(_payFrom.Value.Date, _payTo.Value.Date);

        _payments.Rows.Clear();
        foreach (var p in _paymentRows)
        {
            var i = _payments.Rows.Add(
                p.PaymentNo, p.PaymentDate.ToString("yyyy/MM/dd"),
                $"{p.PayFromAccount} {p.PayFromAccountName}", p.TotalAmount, p.StatusName,
                p.JournalNo ?? "", p.FbFileName ?? "", p.Remarks ?? "", p.CreatedByName ?? "");
            _payments.Rows[i].Tag = p.PaymentId;

            _payments.Rows[i].Cells["Status"].Style.ForeColor = p.Status switch
            {
                Codes.PaymentConfirmed => Ui.Accent,
                Codes.PaymentCanceled => Ui.Danger,
                _ => Ui.Warning,
            };
        }

        ShowPaymentDetail();
    }

    private Payment? SelectedPayment()
    {
        if (_payments.CurrentRow?.Tag is not int id) return null;
        return _paymentRows.FirstOrDefault(p => p.PaymentId == id);
    }

    private void ShowPaymentDetail()
    {
        _paymentDetail.Rows.Clear();
        if (SelectedPayment() is not { } sel) return;

        try
        {
            var full = Session.Payment.GetPayment(sel.PaymentId);
            if (full is null) return;

            foreach (var d in full.Details)
            {
                var p = d.Payable;
                var bank = p is { HasBankAccount: true }
                    ? $"{p.BankCode}-{p.BranchCode} {p.BankAccountNo} {p.BankAccountKana}"
                    : "(未登録)";

                _paymentDetail.Rows.Add(d.LineNo, p?.PayableNo ?? "", p?.PayeeName ?? "",
                    p?.Description ?? "", d.Amount, bank);
            }
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void CreatePayment()
    {
        var ids = _payables.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Tag).OfType<int>().ToList();
        if (ids.Count == 0)
        {
            Ui.Warn(this, "支払対象の債務を選択してください。(Ctrl キーで複数選択できます)");
            return;
        }

        var targets = _payableRows.Where(p => ids.Contains(p.PayableId)).ToList();
        var invalid = targets.Where(p => p.Status is Codes.PayablePaid or Codes.PayableCanceled).ToList();
        if (invalid.Count > 0)
        {
            Ui.Warn(this, "支払済み・取消済みの債務が含まれています。\n" +
                string.Join("\n", invalid.Select(p => $"・{p.PayableNo} {p.PayeeName}")));
            return;
        }

        using var dlg = new PaymentCreateForm(Session, targets);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        int paymentId = 0;
        if (!TryRun(() => paymentId = Session.Payment.CreatePayment(
            Session.CurrentUser, dlg.PaymentDate, dlg.PayFromAccount, ids, dlg.Remarks))) return;

        Ui.Info(this, $"支払データを作成しました。\n「支払データ」タブで内容を確認し、全銀データ出力と確定を行ってください。");

        ReloadData();
        _tabs.SelectedIndex = 1;

        foreach (DataGridViewRow row in _payments.Rows)
        {
            if (row.Tag is int id && id == paymentId)
            {
                _payments.CurrentCell = row.Cells[0];
                break;
            }
        }
    }

    private void ConfirmPayment()
    {
        if (SelectedPayment() is not { } sel)
        {
            Ui.Warn(this, "対象の支払データを選択してください。");
            return;
        }

        if (sel.Status != Codes.PaymentDraft)
        {
            Ui.Warn(this, "作成中の支払データのみ確定できます。");
            return;
        }

        if (!Ui.Confirm(this,
            $"{sel.PaymentNo}  {sel.PaymentDate:yyyy/MM/dd}  {sel.TotalAmount:N0} 円\n\n" +
            "支払を確定します。次の処理が行われます。\n" +
            "・支払仕訳 (借) 未払金 / (貸) 預金 を作成して転記\n" +
            "・対象の債務を消込\n" +
            "・経費精算から発生した債務は申請を「支払済」に更新\n\n" +
            "よろしいですか?", "支払確定")) return;

        if (!TryRun(() => Session.Payment.ConfirmPayment(Session.CurrentUser, sel.PaymentId))) return;

        Ui.Info(this, "支払を確定しました。支払仕訳を作成・転記しました。");
        ReloadData();
    }

    private void ExportZengin()
    {
        if (SelectedPayment() is not { } sel)
        {
            Ui.Warn(this, "対象の支払データを選択してください。");
            return;
        }

        (string Path, int Count, decimal Total, List<string> Warnings) result = ("", 0, 0m, new());

        if (!TryRun(() => result = Session.Payment.ExportZengin(
            Session.CurrentUser, sel.PaymentId, Session.Settings.ExportFolder, Session.Config))) return;

        var message = $"全銀フォーマット (総合振込) を出力しました。\n\n" +
                      $"{result.Path}\n\n件数 {result.Count} 件   合計 {result.Total:N0} 円";

        if (result.Warnings.Count > 0)
            message += "\n\n次の明細は除外されました。\n" + string.Join("\n", result.Warnings);

        Ui.Info(this, message);
        LoadPayments();
    }

    private void DeletePayment()
    {
        if (SelectedPayment() is not { } sel)
        {
            Ui.Warn(this, "対象の支払データを選択してください。");
            return;
        }

        if (!Ui.Confirm(this, $"{sel.PaymentNo} を削除しますか?")) return;

        if (TryRun(() => Session.Payment.DeletePayment(Session.CurrentUser, sel.PaymentId)))
            ReloadData();
    }

    private void ExportGrid(DataGridView grid, string name)
    {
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

/// <summary>支払データ作成のパラメータ入力。</summary>
public sealed class PaymentCreateForm : Form
{
    private readonly DateTimePicker _date = Ui.DatePicker(140);
    private readonly ComboBox _account = Ui.Combo(260);
    private readonly TextBox _remarks = Ui.Text(400);

    public DateTime PaymentDate => _date.Value.Date;
    public string PayFromAccount => (_account.SelectedItem as Account)?.AccountCode ?? "1120";
    public string Remarks => _remarks.Text.Trim();

    public PaymentCreateForm(Session session, List<Payable> targets)
    {
        Text = "支払データの作成";
        Font = Ui.FontBase;
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(560, 340);

        var y = 18;
        var head = Ui.Heading("支払データの作成");
        head.Location = new Point(20, y);
        Controls.Add(head);
        y += 42;

        var noBank = targets.Count(t => !t.HasBankAccount);
        var info = new Label
        {
            Text = $"対象 {targets.Count} 件   合計 {targets.Sum(t => t.RemainingAmount):N0} 円" +
                   (noBank > 0 ? $"\n※ 振込先口座が未登録の債務が {noBank} 件あります。全銀データからは除外されます。" : ""),
            Font = Ui.FontBase,
            ForeColor = noBank > 0 ? Ui.Warning : Ui.TextMain,
            AutoSize = false,
            Width = 500,
            Height = 44,
            Location = new Point(20, y),
        };
        Controls.Add(info);
        y += 54;

        var l1 = Ui.Caption("支払日");
        l1.Location = new Point(20, y + 4);
        Controls.Add(l1);
        _date.Location = new Point(120, y);
        _date.Value = DateTime.Today;
        Controls.Add(_date);
        y += 36;

        var l2 = Ui.Caption("出金元科目");
        l2.Location = new Point(20, y + 4);
        Controls.Add(l2);
        _account.Location = new Point(120, y);
        Controls.Add(_account);
        y += 36;

        var l3 = Ui.Caption("備考");
        l3.Location = new Point(20, y + 4);
        Controls.Add(l3);
        _remarks.Location = new Point(120, y);
        _remarks.Text = $"{DateTime.Today:yyyy年M月} 支払分";
        Controls.Add(_remarks);
        y += 50;

        var accounts = session.Master.ListAccounts()
            .Where(a => a.BsCategory == "CA" && a.AccountType == Codes.TypeAsset)
            .ToList();
        foreach (var a in accounts) _account.Items.Add(a);

        var defaultAcc = session.Config.TryGetValue(Codes.CfgAccBank, out var v) ? v : "1120";
        var idx = accounts.FindIndex(a => a.AccountCode == defaultAcc);
        _account.SelectedIndex = idx >= 0 ? idx : (accounts.Count > 0 ? 0 : -1);

        var ok = Ui.PrimaryButton("作成する", 110);
        ok.Location = new Point(320, y);
        ok.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };
        Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 100);
        cancel.Location = new Point(440, y);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;
    }
}
