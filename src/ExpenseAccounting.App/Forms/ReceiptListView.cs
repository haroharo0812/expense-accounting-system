using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 入金業務。得意先からの入金を登録し、発行済みの請求書に充当して売掛金を消し込む。
/// 確定した時点で入金の仕訳を起票する。
/// </summary>
public sealed class ReceiptListView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly ComboBox _status = Ui.Combo(130);
    private readonly ComboBox _partner = Ui.Combo(200);
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly TextBox _keyword = Ui.Text(180);
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly Label _outstanding = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<Receipt> _rows = new();

    public ReceiptListView(Session session) : base(session)
    {
        var header = Ui.PageHeader("入金業務",
            "得意先からの入金を登録し、発行済みの請求書に充当して売掛金を消し込みます。確定すると入金の仕訳を起票します。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("状態"), x, 14); x += 40;
        _status.Items.AddRange(new object[] { "すべて", "未確定", "確定", "取消" });
        _status.SelectedIndex = 0;
        Add(filter, _status, x, 10); x += 142;

        Add(filter, Ui.Caption("得意先"), x, 14); x += 52;
        Add(filter, _partner, x, 10); x += 212;

        Add(filter, Ui.Caption("入金日"), x, 14); x += 52;
        _from.Value = new DateTime(DateTime.Today.Year, 1, 1);
        Add(filter, _from, x, 10); x += 138;
        Add(filter, Ui.Value("〜"), x, 14); x += 22;
        _to.Value = DateTime.Today.AddMonths(3);
        Add(filter, _to, x, 10); x += 142;

        Add(filter, Ui.Caption("キーワード"), x, 14); x += 70;
        _keyword.PlaceholderText = "入金番号・備考";
        Add(filter, _keyword, x, 10); x += 190;

        var search = Ui.PrimaryButton("検索", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => ReloadData();
        filter.Controls.Add(search);

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        _grid.Columns.AddRange(
            Ui.Col("ReceiptNo", "入金番号", 120),
            Ui.Col("Partner", "得意先", 170),
            Ui.Col("ReceiptDate", "入金日", 90),
            Ui.MoneyCol("Amount", "入金額", 120),
            Ui.MoneyCol("Fee", "振込手数料", 110),
            Ui.MoneyCol("Applied", "消込額", 120),
            Ui.Col("Account", "入金口座", 130),
            Ui.Col("Invoices", "消込した請求", 220),
            Ui.Col("Journal", "仕訳", 128),
            Ui.Col("Status", "状態", 76));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Edit(); };
        card.Controls.Add(_grid);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("入金を登録", 120);
        newBtn.Click += (_, _) => NewReceipt();

        var editBtn = Ui.NormalButton("編集", 80);
        editBtn.Click += (_, _) => Edit();

        var confirmBtn = Ui.NormalButton("確定", 80);
        confirmBtn.Click += (_, _) => Confirm();

        var cancelBtn = Ui.NormalButton("確定取消", 100);
        cancelBtn.Click += (_, _) => CancelConfirm();

        var deleteBtn = Ui.NormalButton("削除", 80);
        deleteBtn.Click += (_, _) => Delete();

        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportCsv();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { newBtn, editBtn, confirmBtn, cancelBtn, deleteBtn, csvBtn });

        _summary.Location = new Point(0, 6);
        _outstanding.Location = new Point(0, 24);
        var right = new Panel { Dock = DockStyle.Right, Width = 380, BackColor = Ui.Surface };
        right.Controls.Add(_summary);
        right.Controls.Add(_outstanding);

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
        1 => Codes.RcpDraft,
        2 => Codes.RcpConfirmed,
        3 => Codes.RcpCanceled,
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

        _rows = Session.Receipt.Search(new BillingFilter
        {
            From = _from.Value.Date,
            To = _to.Value.Date,
            Status = SelectedStatus,
            PartnerCode = (_partner.SelectedItem as Partner)?.PartnerCode,
            Keyword = _keyword.Text.Trim(),
        });

        _grid.Rows.Clear();
        foreach (var r in _rows)
        {
            var details = Session.Receipt.ListDetails(r.ReceiptId);
            r.Details = details;

            var invoices = details.Count == 0
                ? ""
                : string.Join(" / ", details.Select(d => d.InvoiceNo));

            var i = _grid.Rows.Add(
                r.ReceiptNo, r.PartnerName ?? "", r.ReceiptDate.ToString("yyyy/MM/dd"),
                r.Amount, r.FeeAmount, r.AppliedTotal, r.DepositAccountName ?? "",
                invoices, r.JournalNo ?? "", r.StatusName);
            _grid.Rows[i].Tag = r.ReceiptId;

            _grid.Rows[i].Cells["Status"].Style.ForeColor = r.Status switch
            {
                Codes.RcpConfirmed => Ui.Accent,
                Codes.RcpCanceled => Ui.TextSub,
                _ => Ui.Warning,
            };
        }

        var confirmed = _rows.Where(r => r.Status == Codes.RcpConfirmed).ToList();
        _summary.Text = $"{_rows.Count} 件   確定 {confirmed.Count} 件 / {confirmed.Sum(r => r.Amount):N0} 円";

        try
        {
            var open = Session.Invoice.Search(new BillingFilter
            {
                From = new DateTime(DateTime.Today.Year - 1, 1, 1),
                To = DateTime.Today.AddYears(1),
                OpenOnly = true,
            });
            var overdue = open.Where(i => i.IsOverdue).ToList();
            _outstanding.Text = $"未回収の売掛金 {open.Count} 件 / {open.Sum(i => i.OutstandingAmount):N0} 円"
                + (overdue.Count > 0 ? $"   (期日超過 {overdue.Count} 件 / {overdue.Sum(i => i.OutstandingAmount):N0} 円)" : "");
            _outstanding.ForeColor = overdue.Count > 0 ? Ui.Danger : Ui.TextSub;
        }
        catch (Exception)
        {
            _outstanding.Text = "";
        }
    }

    private Receipt? Selected()
    {
        if (_grid.CurrentRow?.Tag is not int id)
        {
            Ui.Warn(this, "対象の入金を選択してください。");
            return null;
        }
        return _rows.FirstOrDefault(r => r.ReceiptId == id);
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void NewReceipt()
    {
        Run(() =>
        {
            var receipt = new Receipt
            {
                ReceiptDate = DateTime.Today,
                DepositAccountCode = Session.Master.GetConfig(Codes.CfgAccBank, "1120"),
                Status = Codes.RcpDraft,
            };

            using var f = new ReceiptEditForm(Session, receipt);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void Edit()
    {
        if (Selected() is not { } r) return;

        if (!r.IsEditable)
        {
            Ui.Warn(this, $"ステータスが「{r.StatusName}」の入金は編集できません。"
                + (r.Status == Codes.RcpConfirmed ? "\n内容を直すには、先に「確定取消」を実行してください。" : ""));
            return;
        }

        Run(() =>
        {
            var full = Session.Receipt.Get(r.ReceiptId);
            if (full is null) return;

            using var f = new ReceiptEditForm(Session, full);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void Confirm()
    {
        if (Selected() is not { } r) return;

        if (r.Status != Codes.RcpDraft)
        {
            Ui.Warn(this, $"ステータスが「{r.StatusName}」の入金は確定できません。");
            return;
        }

        if (!Ui.Confirm(this,
            $"{r.ReceiptNo} {r.PartnerName} {r.Amount:N0} 円\n\n"
            + $"消込額 {r.AppliedTotal:N0} 円で確定します。仕訳を起票し、売掛金を消し込みます。よろしいですか?"))
        {
            return;
        }

        if (TryRun(() => Session.Receipt.Confirm(Session.CurrentUser, r.ReceiptId, postJournal: true)))
        {
            Ui.Info(this, "確定しました。仕訳を起票し、請求書の入金状況を更新しました。");
            ReloadData();
        }
    }

    private void CancelConfirm()
    {
        if (Selected() is not { } r) return;

        using var dlg = new CommentForm("確定の取消",
            $"{r.ReceiptNo} {r.PartnerName}\n\n確定を取り消して消込を戻します。\n"
            + "仕訳が転記済みの場合は赤伝を作成します。理由を入力してください。", required: true);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.Receipt.CancelConfirm(Session.CurrentUser, r.ReceiptId, dlg.Comment)))
        {
            Ui.Info(this, "確定を取り消しました。");
            ReloadData();
        }
    }

    private void Delete()
    {
        if (Selected() is not { } r) return;
        if (!Ui.Confirm(this, $"{r.ReceiptNo} {r.PartnerName}\n\nこの入金を削除しますか? 元に戻せません。")) return;

        if (TryRun(() => Session.Receipt.Delete(Session.CurrentUser, r.ReceiptId)))
            ReloadData();
    }

    private void ExportCsv()
    {
        if (_grid.Rows.Count == 0) { Ui.Warn(this, "出力する明細がありません。"); return; }

        using var dlg = new SaveFileDialog
        {
            Title = "CSV出力",
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"入金一覧_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。\n{dlg.FileName}");
    }
}
