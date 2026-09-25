using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 請求業務。請求書を作成し、発行することで売上と売掛金を計上する。
/// 発行した請求書は入金業務で消し込む。
/// </summary>
public sealed class InvoiceListView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly ComboBox _status = Ui.Combo(130);
    private readonly ComboBox _partner = Ui.Combo(200);
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly TextBox _keyword = Ui.Text(170);
    private readonly CheckBox _overdue = new() { Text = "期日超過のみ", AutoSize = true, Font = Ui.FontBase };
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<Invoice> _rows = new();

    public InvoiceListView(Session session) : base(session)
    {
        var header = Ui.PageHeader("請求業務",
            "得意先への請求書を作成し、発行すると売上と売掛金を計上します。発行済みの請求書は入金業務で消し込みます。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("状態"), x, 14); x += 40;
        _status.Items.AddRange(new object[] { "すべて", "未発行", "発行済", "一部入金", "入金済", "取消" });
        _status.SelectedIndex = 0;
        Add(filter, _status, x, 10); x += 142;

        Add(filter, Ui.Caption("得意先"), x, 14); x += 52;
        Add(filter, _partner, x, 10); x += 212;

        Add(filter, Ui.Caption("請求日"), x, 14); x += 52;
        _from.Value = new DateTime(DateTime.Today.Year, 1, 1);
        Add(filter, _from, x, 10); x += 138;
        Add(filter, Ui.Value("〜"), x, 14); x += 22;
        _to.Value = DateTime.Today.AddMonths(3);
        Add(filter, _to, x, 10); x += 142;

        Add(filter, Ui.Caption("キーワード"), x, 14); x += 70;
        _keyword.PlaceholderText = "件名・請求番号";
        Add(filter, _keyword, x, 10); x += 180;

        Add(filter, _overdue, x, 14); x += 110;

        var search = Ui.PrimaryButton("検索", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => ReloadData();
        filter.Controls.Add(search);

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        _grid.Columns.AddRange(
            Ui.Col("InvoiceNo", "請求番号", 134),
            Ui.Col("Partner", "得意先", 158),
            Ui.Col("Title", "件名", 196),
            Ui.Col("InvoiceDate", "請求日", 88),
            Ui.Col("DueDate", "入金期日", 88),
            Ui.MoneyCol("Amount", "請求額 (税込)", 118),
            Ui.MoneyCol("Received", "入金済", 108),
            Ui.MoneyCol("Outstanding", "残額", 108),
            Ui.Col("Dept", "計上部門", 92),
            Ui.Col("Journal", "仕訳", 128),
            Ui.Col("Status", "状態", 76));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Edit(); };
        card.Controls.Add(_grid);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("請求書を作成", 120);
        newBtn.Click += (_, _) => NewInvoice();

        var editBtn = Ui.NormalButton("編集", 80);
        editBtn.Click += (_, _) => Edit();

        var copyBtn = Ui.NormalButton("複製", 80);
        copyBtn.Click += (_, _) => Copy();

        var issueBtn = Ui.NormalButton("発行", 80);
        issueBtn.Click += (_, _) => Issue();

        var cancelIssueBtn = Ui.NormalButton("発行取消", 100);
        cancelIssueBtn.Click += (_, _) => CancelIssue();

        var cancelBtn = Ui.NormalButton("請求取消", 100);
        cancelBtn.Click += (_, _) => Cancel();

        var deleteBtn = Ui.NormalButton("削除", 80);
        deleteBtn.Click += (_, _) => Delete();

        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportCsv();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[]
        {
            newBtn, editBtn, copyBtn, issueBtn, cancelIssueBtn, cancelBtn, deleteBtn, csvBtn,
        });
        flow.Controls.AddRange(ReportOutput.Buttons(
            this, Session, _grid, ReportCatalog.InvoiceList,
            () => "請求一覧",
            () => $"{_from.Value:yyyy/MM/dd} 〜 {_to.Value:yyyy/MM/dd}　{_status.Text}　{_partner.Text}"));

        _summary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 380, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);

        Controls.Add(card);
        Controls.Add(bottom);
        Controls.Add(filter);
        Controls.Add(header);
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    private string? SelectedStatus => _status.SelectedIndex switch
    {
        1 => Codes.InvDraft,
        2 => Codes.InvIssued,
        3 => Codes.InvPartial,
        4 => Codes.InvPaid,
        5 => Codes.InvCanceled,
        _ => null,
    };

    public override void ReloadData()
    {
        if (_partner.Items.Count == 0)
        {
            _partner.Items.Add("すべて");
            foreach (var p in Session.Master.ListPartners()) _partner.Items.Add(p);
            _partner.SelectedIndex = 0;
        }

        _rows = Session.Invoice.Search(new BillingFilter
        {
            From = _from.Value.Date,
            To = _to.Value.Date,
            Status = SelectedStatus,
            PartnerCode = (_partner.SelectedItem as Partner)?.PartnerCode,
            Keyword = _keyword.Text.Trim(),
            OverdueOnly = _overdue.Checked,
        });

        _grid.Rows.Clear();
        foreach (var inv in _rows)
        {
            var i = _grid.Rows.Add(
                inv.InvoiceNo, inv.PartnerName ?? "", inv.Title,
                inv.InvoiceDate.ToString("yyyy/MM/dd"), inv.DueDate.ToString("yyyy/MM/dd"),
                inv.Amount, inv.ReceivedAmount, inv.OutstandingAmount,
                inv.DeptName ?? "", inv.JournalNo ?? "", inv.StatusName);
            _grid.Rows[i].Tag = inv.InvoiceId;

            _grid.Rows[i].Cells["Status"].Style.ForeColor = inv.Status switch
            {
                Codes.InvIssued => Ui.Warning,
                Codes.InvPartial => Ui.Warning,
                Codes.InvPaid => Ui.Accent,
                Codes.InvCanceled => Ui.TextSub,
                _ => Ui.TextMain,
            };
            if (inv.IsOverdue) _grid.Rows[i].Cells["DueDate"].Style.ForeColor = Ui.Danger;
        }

        var open = _rows.Where(r => r.IsOpen).ToList();
        var overdue = open.Where(r => r.IsOverdue).ToList();
        _summary.Text = $"{_rows.Count} 件   未入金 {open.Count} 件 / {open.Sum(r => r.OutstandingAmount):N0} 円"
            + (overdue.Count > 0 ? $"   (うち期日超過 {overdue.Count} 件 / {overdue.Sum(r => r.OutstandingAmount):N0} 円)" : "");
    }

    private Invoice? Selected()
    {
        if (_grid.CurrentRow?.Tag is not int id)
        {
            Ui.Warn(this, "対象の請求書を選択してください。");
            return null;
        }
        return _rows.FirstOrDefault(r => r.InvoiceId == id);
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void NewInvoice()
    {
        Run(() =>
        {
            var user = Session.CurrentUser;
            var inv = new Invoice
            {
                DeptCode = user.DeptCode,
                DeptName = user.DeptName,
                InvoiceDate = DateTime.Today,
                DueDate = DateTime.Today.AddMonths(1),
                Status = Codes.InvDraft,
            };

            using var f = new InvoiceEditForm(Session, inv);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void Edit()
    {
        if (Selected() is not { } inv) return;

        if (!inv.IsEditable)
        {
            Ui.Warn(this, $"ステータスが「{inv.StatusName}」の請求書は編集できません。"
                + (inv.Status == Codes.InvIssued ? "\n内容を直すには、先に「発行取消」を実行してください。" : ""));
            return;
        }

        Run(() =>
        {
            var full = Session.Invoice.Get(inv.InvoiceId);
            if (full is null) return;

            using var f = new InvoiceEditForm(Session, full);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    /// <summary>同じ内容の請求書を新規で起こす (月次の定額請求などを想定)。</summary>
    private void Copy()
    {
        if (Selected() is not { } inv) return;

        Run(() =>
        {
            var src = Session.Invoice.Get(inv.InvoiceId);
            if (src is null) return;

            var copy = new Invoice
            {
                PartnerCode = src.PartnerCode,
                PartnerName = src.PartnerName,
                DeptCode = src.DeptCode,
                DeptName = src.DeptName,
                Title = src.Title,
                InvoiceDate = DateTime.Today,
                DueDate = Session.Invoice.CalculateDueDate(src.PartnerCode, DateTime.Today),
                Remarks = src.Remarks,
                Status = Codes.InvDraft,
            };

            foreach (var l in src.Lines)
            {
                copy.Lines.Add(new InvoiceLine
                {
                    /* 商品と仕入単価も写す (毎月の定額請求を複製しても原価・粗利が出るように) */
                    ProductCode = l.ProductCode,
                    CostUnitPrice = l.CostUnitPrice,
                    ItemName = l.ItemName,
                    Spec = l.Spec,
                    Quantity = l.Quantity,
                    UnitName = l.UnitName,
                    UnitPrice = l.UnitPrice,
                    AccountCode = l.AccountCode,
                    DeptCode = l.DeptCode,
                    TaxCode = l.TaxCode,
                    Remarks = l.Remarks,
                });
            }

            using var f = new InvoiceEditForm(Session, copy);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void Issue()
    {
        if (Selected() is not { } inv) return;

        if (inv.Status != Codes.InvDraft)
        {
            Ui.Warn(this, $"ステータスが「{inv.StatusName}」の請求書は発行できません。");
            return;
        }

        Run(() =>
        {
            var full = Session.Invoice.Get(inv.InvoiceId);
            if (full is null) return;

            using var f = new IssueInvoiceForm(Session, full);
            if (f.ShowDialog(this) == DialogResult.OK)
            {
                Ui.Info(this, "発行しました。売上と売掛金を計上しました。\n入金は「入金業務」から登録します。");
                ReloadData();
            }
        });
    }

    private void CancelIssue()
    {
        if (Selected() is not { } inv) return;

        using var dlg = new CommentForm("発行の取消",
            $"{inv.InvoiceNo} {inv.PartnerName}\n\n発行を取り消して「未発行」に戻します。\n"
            + "仕訳が転記済みの場合は赤伝を作成します。理由を入力してください。", required: true);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.Invoice.CancelIssue(Session.CurrentUser, inv.InvoiceId, dlg.Comment)))
        {
            Ui.Info(this, "発行を取り消しました。");
            ReloadData();
        }
    }

    private void Cancel()
    {
        if (Selected() is not { } inv) return;

        using var dlg = new CommentForm("請求の取消",
            $"{inv.InvoiceNo} {inv.PartnerName}\n\nこの請求書を取り消します。理由を入力してください。", required: true);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.Invoice.Cancel(Session.CurrentUser, inv.InvoiceId, dlg.Comment)))
            ReloadData();
    }

    private void Delete()
    {
        if (Selected() is not { } inv) return;
        if (!Ui.Confirm(this, $"{inv.InvoiceNo} {inv.PartnerName}\n\nこの請求書を削除しますか? 元に戻せません。")) return;

        if (TryRun(() => Session.Invoice.Delete(Session.CurrentUser, inv.InvoiceId)))
            ReloadData();
    }

    private void ExportCsv()
    {
        if (_grid.Rows.Count == 0) { Ui.Warn(this, "出力する明細がありません。"); return; }

        using var dlg = new SaveFileDialog
        {
            Title = "CSV出力",
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"請求一覧_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。\n{dlg.FileName}");
    }
}
