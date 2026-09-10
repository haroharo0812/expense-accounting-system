using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 入金の登録と消込。得意先の未入金の請求書を並べ、入金額を充当する。
/// 起票される仕訳をその場で確認できる。
/// </summary>
public sealed class ReceiptEditForm : Form
{
    private readonly Session _session;
    private readonly Receipt _receipt;

    private readonly ComboBox _partner = Ui.Combo(240);
    private readonly DateTimePicker _date = Ui.DatePicker();
    private readonly ComboBox _account = Ui.Combo(200);
    private readonly NumericUpDown _amount = Ui.Money(140);
    private readonly NumericUpDown _fee = Ui.Money(110);
    private readonly TextBox _remarks = Ui.Text(520);

    private readonly DataGridView _details = new();
    private readonly DataGridView _preview = Ui.Grid();
    private readonly Label _totals = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };
    private readonly Label _balance = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly CheckBox _post = new()
    {
        Text = "確定と同時に仕訳を転記する", AutoSize = true, Font = Ui.FontBase, Checked = true,
    };

    private List<Invoice> _openInvoices = new();
    private bool _loading;

    public ReceiptEditForm(Session session, Receipt receipt)
    {
        _session = session;
        _receipt = receipt;

        Text = receipt.ReceiptId == 0 ? "入金の登録" : $"入金の編集 - {receipt.ReceiptNo}";
        Font = Ui.FontBase;
        BackColor = Ui.Surface;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MinimizeBox = false;
        ClientSize = new Size(1120, 760);
        MinimumSize = new Size(1000, 680);

        // Dock=Fill の領域を最初に登録する
        BuildDetails();
        BuildBottom();
        BuildHeader();

        LoadData();
    }

    /*================================================================
     * 画面の組み立て
     *==============================================================*/

    private void BuildHeader()
    {
        var card = Ui.Card("入金の内容");
        card.Dock = DockStyle.Top;
        card.Height = 168;

        void Put(Control c, int x, int y) { c.Location = new Point(x, y); card.Controls.Add(c); }

        var y1 = 44;
        Put(Ui.Caption("得意先 *"), 16, y1 + 4);
        Put(_partner, 100, y1);
        Put(Ui.Caption("入金日 *"), 360, y1 + 4);
        Put(_date, 426, y1);
        Put(Ui.Caption("入金口座 *"), 576, y1 + 4);
        Put(_account, 654, y1);

        var y2 = y1 + 38;
        Put(Ui.Caption("入金額 *"), 16, y2 + 4);
        Put(_amount, 100, y2);
        Put(Ui.Caption("振込手数料"), 256, y2 + 4);
        Put(_fee, 332, y2);
        Put(Ui.Caption("(先方が差し引いた当社負担分)"), 450, y2 + 4);

        var y3 = y2 + 38;
        Put(Ui.Caption("備考"), 16, y3 + 4);
        Put(_remarks, 100, y3);

        _partner.SelectedIndexChanged += (_, _) => ReloadCandidates();
        _amount.ValueChanged += (_, _) => AutoAllocate();
        _fee.ValueChanged += (_, _) => AutoAllocate();
        _date.ValueChanged += (_, _) => RefreshPreview();

        Controls.Add(card);
    }

    private void BuildDetails()
    {
        var card = Ui.Card("消込 (この得意先の未入金の請求書)");
        card.Dock = DockStyle.Fill;

        _details.Dock = DockStyle.Fill;
        _details.Font = Ui.FontBase;
        _details.BackgroundColor = Color.White;
        _details.BorderStyle = BorderStyle.None;
        _details.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        _details.AllowUserToAddRows = false;
        _details.AllowUserToDeleteRows = false;
        _details.AllowUserToResizeRows = false;
        _details.RowHeadersVisible = false;
        _details.SelectionMode = DataGridViewSelectionMode.CellSelect;
        _details.MultiSelect = false;
        _details.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        _details.ColumnHeadersHeight = 32;
        _details.EnableHeadersVisualStyles = false;
        _details.ColumnHeadersDefaultCellStyle.BackColor = Ui.PrimaryLight;
        _details.ColumnHeadersDefaultCellStyle.ForeColor = Ui.PrimaryDark;
        _details.ColumnHeadersDefaultCellStyle.Font = Ui.FontBold;
        _details.GridColor = Ui.Border;
        _details.RowTemplate.Height = 26;
        _details.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;

        var no = ReadOnlyCol("No", "請求番号", 118);
        var title = ReadOnlyCol("Title", "件名", 210);
        var date = ReadOnlyCol("Date", "請求日", 88);
        var due = ReadOnlyCol("Due", "入金期日", 88);
        var amount = ReadOnlyMoney("Amount", "請求額", 108);
        var received = ReadOnlyMoney("Received", "入金済", 100);
        var outstanding = ReadOnlyMoney("Outstanding", "残額", 108);

        var applied = new DataGridViewTextBoxColumn { Name = "Applied", HeaderText = "充当額", Width = 118 };
        applied.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        applied.DefaultCellStyle.Font = Ui.FontNumber;
        applied.DefaultCellStyle.Format = "#,##0";

        var after = ReadOnlyMoney("After", "充当後残額", 110);

        _details.Columns.AddRange(no, title, date, due, amount, received, outstanding, applied, after);
        _details.CellEndEdit += (_, _) => { NormalizeApplied(); UpdateTotals(); };
        _details.DataError += (_, e) => e.ThrowException = false;

        card.Controls.Add(_details);

        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = 42, WrapContents = false,
            BackColor = Color.White, Padding = new Padding(0, 6, 0, 0),
        };
        var auto = Ui.NormalButton("期日の古い順に自動充当", 180);
        auto.Click += (_, _) => AutoAllocate(force: true);
        var clear = Ui.NormalButton("充当をクリア", 120);
        clear.Click += (_, _) => ClearApplied();
        bar.Controls.AddRange(new Control[] { auto, clear });

        _totals.Margin = new Padding(24, 10, 0, 0);
        bar.Controls.Add(_totals);
        card.Controls.Add(bar);

        Controls.Add(card);
    }

    private static DataGridViewTextBoxColumn ReadOnlyCol(string name, string header, int width)
    {
        var c = new DataGridViewTextBoxColumn { Name = name, HeaderText = header, Width = width, ReadOnly = true };
        c.DefaultCellStyle.BackColor = Ui.GridAlt;
        return c;
    }

    private static DataGridViewTextBoxColumn ReadOnlyMoney(string name, string header, int width)
    {
        var c = ReadOnlyCol(name, header, width);
        c.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        c.DefaultCellStyle.Font = Ui.FontNumber;
        c.DefaultCellStyle.Format = "#,##0";
        return c;
    }

    private void BuildBottom()
    {
        var previewCard = Ui.Card("起票される仕訳");
        previewCard.Dock = DockStyle.Bottom;
        previewCard.Height = 196;

        _preview.Columns.AddRange(
            Ui.Col("DrCr", "貸借", 60),
            Ui.Col("Account", "勘定科目", 180),
            Ui.Col("Dept", "部門", 90),
            Ui.Col("Partner", "取引先", 110),
            Ui.MoneyCol("Amount", "金額", 120),
            Ui.Col("Description", "摘要", 300));
        previewCard.Controls.Add(_preview);

        var balanceBar = new Panel { Dock = DockStyle.Bottom, Height = 26, BackColor = Color.White };
        _balance.Location = new Point(2, 5);
        balanceBar.Controls.Add(_balance);
        previewCard.Controls.Add(balanceBar);

        Controls.Add(previewCard);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var save = Ui.NormalButton("下書き保存", 120);
        save.Click += (_, _) => Save(confirm: false);

        var confirm = Ui.PrimaryButton("保存して確定", 140);
        confirm.Click += (_, _) => Save(confirm: true);

        var close = Ui.NormalButton("閉じる", 100);
        close.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var flowRight = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flowRight.Controls.AddRange(new Control[] { save, confirm, close });

        var flowLeft = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface, Padding = new Padding(0, 6, 0, 0) };
        flowLeft.Controls.Add(_post);

        bottom.Controls.Add(flowRight);
        bottom.Controls.Add(flowLeft);
        Controls.Add(bottom);
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    private void LoadData()
    {
        _loading = true;
        try
        {
            foreach (var p in _session.Master.ListPartners()) _partner.Items.Add(p);

            // 入金口座の候補 : 現金・預金 (流動資産の資金科目)
            foreach (var a in _session.Master.ListAccounts()
                .Where(a => a.AccountType == Codes.TypeAsset && a.AccountCode.StartsWith("11") && !a.IsControl))
            {
                _account.Items.Add(a);
            }

            var r = _receipt;
            if (!string.IsNullOrEmpty(r.PartnerCode))
                _partner.SelectedItem = _partner.Items.Cast<object>()
                    .OfType<Partner>().FirstOrDefault(p => p.PartnerCode == r.PartnerCode);

            var accCode = string.IsNullOrEmpty(r.DepositAccountCode)
                ? _session.Master.GetConfig(Codes.CfgAccBank, "1120")
                : r.DepositAccountCode;
            _account.SelectedItem = _account.Items.Cast<object>()
                .OfType<Account>().FirstOrDefault(a => a.AccountCode == accCode);
            if (_account.SelectedItem is null && _account.Items.Count > 0) _account.SelectedIndex = 0;

            _date.Value = r.ReceiptDate == default ? DateTime.Today : r.ReceiptDate;
            _amount.Value = Clamp(r.Amount);
            _fee.Value = Clamp(r.FeeAmount);
            _remarks.Text = r.Remarks ?? "";
        }
        finally
        {
            _loading = false;
        }

        ReloadCandidates();
    }

    private static decimal Clamp(decimal v) => v < 0m ? 0m : (v > 999_999_999m ? 999_999_999m : v);

    /// <summary>得意先の未入金の請求書を読み込み、既存の充当額を復元する。</summary>
    private void ReloadCandidates()
    {
        if (_loading) return;
        if (_partner.SelectedItem is not Partner p)
        {
            _details.Rows.Clear();
            UpdateTotals();
            return;
        }

        var existing = _receipt.Details.ToDictionary(d => d.InvoiceId, d => d.AppliedAmount);

        try
        {
            _openInvoices = _session.Invoice.ListOpenByPartner(p.PartnerCode);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        _details.Rows.Clear();
        foreach (var inv in _openInvoices)
        {
            // 未確定の入金はまだ消し込まれていないため、請求書の残額はそのまま使える
            var mine = existing.TryGetValue(inv.InvoiceId, out var m) ? Math.Min(m, inv.OutstandingAmount) : 0m;
            var alreadyReceived = inv.ReceivedAmount;
            var outstanding = inv.OutstandingAmount;

            var i = _details.Rows.Add(
                inv.InvoiceNo, inv.Title, inv.InvoiceDate.ToString("yyyy/MM/dd"),
                inv.DueDate.ToString("yyyy/MM/dd"),
                inv.Amount, alreadyReceived, outstanding, mine, outstanding - mine);
            _details.Rows[i].Tag = inv.InvoiceId;

            if (inv.IsOverdue) _details.Rows[i].Cells["Due"].Style.ForeColor = Ui.Danger;
        }

        if (_receipt.ReceiptId == 0) AutoAllocate(force: true);
        else UpdateTotals();
    }

    /*================================================================
     * 充当
     *==============================================================*/

    /// <summary>入金額を、期日の古い請求書から順に自動で充当する。</summary>
    private void AutoAllocate(bool force = false)
    {
        if (_loading) return;
        if (!force && _details.Rows.Cast<DataGridViewRow>().Any(r => ParseDecimal(r.Cells["Applied"].Value) > 0m))
        {
            // 手で調整済みの場合は上書きせず、合計だけ更新する
            UpdateTotals();
            return;
        }

        var remaining = _amount.Value + _fee.Value;

        foreach (DataGridViewRow row in _details.Rows)
        {
            var outstanding = ParseDecimal(row.Cells["Outstanding"].Value);
            var applied = Math.Min(remaining, outstanding);
            if (applied < 0m) applied = 0m;
            remaining -= applied;

            row.Cells["Applied"].Value = applied;
            row.Cells["After"].Value = outstanding - applied;
        }

        UpdateTotals();
    }

    private void ClearApplied()
    {
        foreach (DataGridViewRow row in _details.Rows)
        {
            row.Cells["Applied"].Value = 0m;
            row.Cells["After"].Value = ParseDecimal(row.Cells["Outstanding"].Value);
        }
        UpdateTotals();
    }

    /// <summary>手入力された充当額を、0 以上・残額以下に丸める。</summary>
    private void NormalizeApplied()
    {
        foreach (DataGridViewRow row in _details.Rows)
        {
            var outstanding = ParseDecimal(row.Cells["Outstanding"].Value);
            var applied = ParseDecimal(row.Cells["Applied"].Value);

            if (applied < 0m) applied = 0m;
            if (applied > outstanding) applied = outstanding;

            row.Cells["Applied"].Value = applied;
            row.Cells["After"].Value = outstanding - applied;
        }
    }

    private void UpdateTotals()
    {
        var receipt = Collect();

        var text = $"入金額 {receipt.Amount:N0} 円";
        if (receipt.FeeAmount > 0m) text += $" + 手数料 {receipt.FeeAmount:N0} 円";
        text += $" = 消込可能 {receipt.AvailableAmount:N0} 円   充当合計 {receipt.AppliedTotal:N0} 円";

        if (receipt.AppliedTotal > receipt.AvailableAmount)
        {
            text += $"   ※ 超過 {receipt.AppliedTotal - receipt.AvailableAmount:N0} 円";
            _totals.ForeColor = Ui.Danger;
        }
        else if (receipt.SuspenseAmount > 0m)
        {
            text += $"   ※ 過入金 {receipt.SuspenseAmount:N0} 円は仮受金へ";
            _totals.ForeColor = Ui.Warning;
        }
        else
        {
            _totals.ForeColor = Ui.PrimaryDark;
        }

        _totals.Text = text;
        RefreshPreview();
    }

    private void RefreshPreview()
    {
        if (_loading) return;

        _preview.Rows.Clear();
        var receipt = Collect();

        if (receipt.Amount <= 0m || string.IsNullOrEmpty(receipt.DepositAccountCode))
        {
            _balance.Text = "";
            return;
        }

        try
        {
            var journal = _session.Receipt.PreviewReceiptJournal(receipt);
            var accounts = _session.Master.ListAccounts(activeOnly: false, includeSummary: true)
                .ToDictionary(a => a.AccountCode, StringComparer.OrdinalIgnoreCase);

            foreach (var l in journal.Lines)
            {
                var name = accounts.TryGetValue(l.AccountCode, out var a) ? a.AccountName : l.AccountCode;
                _preview.Rows.Add(
                    l.DrCr == Codes.Debit ? "借方" : "貸方",
                    $"{l.AccountCode} {name}",
                    l.DeptCode, l.PartnerCode ?? "", l.Amount, l.Description ?? "");
            }

            var dr = journal.Lines.Where(l => l.DrCr == Codes.Debit).Sum(l => l.Amount);
            var cr = journal.Lines.Where(l => l.DrCr == Codes.Credit).Sum(l => l.Amount);
            _balance.Text = $"借方合計 {dr:N0} 円   貸方合計 {cr:N0} 円" + (dr == cr ? "   貸借一致" : "   ※ 貸借不一致");
            _balance.ForeColor = dr == cr ? Ui.TextSub : Ui.Danger;
        }
        catch (Exception ex)
        {
            _balance.Text = ex.Message;
            _balance.ForeColor = Ui.Danger;
        }
    }

    private Receipt Collect()
    {
        var receipt = new Receipt
        {
            ReceiptId = _receipt.ReceiptId,
            ReceiptNo = _receipt.ReceiptNo,
            Status = _receipt.Status,
            CreatedByUserId = _receipt.CreatedByUserId,
            RowVer = _receipt.RowVer,
            PartnerCode = (_partner.SelectedItem as Partner)?.PartnerCode ?? "",
            PartnerName = (_partner.SelectedItem as Partner)?.PartnerName,
            ReceiptDate = _date.Value.Date,
            DepositAccountCode = (_account.SelectedItem as Account)?.AccountCode ?? "",
            Amount = _amount.Value,
            FeeAmount = _fee.Value,
            Remarks = string.IsNullOrWhiteSpace(_remarks.Text) ? null : _remarks.Text.Trim(),
        };

        foreach (DataGridViewRow row in _details.Rows)
        {
            if (row.Tag is not int invoiceId) continue;

            var applied = ParseDecimal(row.Cells["Applied"].Value);
            if (applied <= 0m) continue;

            receipt.Details.Add(new ReceiptDetail
            {
                InvoiceId = invoiceId,
                InvoiceNo = row.Cells["No"].Value?.ToString(),
                InvoiceAmount = ParseDecimal(row.Cells["Amount"].Value),
                AlreadyReceived = ParseDecimal(row.Cells["Received"].Value),
                AppliedAmount = applied,
            });
        }

        return receipt;
    }

    /*================================================================
     * 保存
     *==============================================================*/

    private void Save(bool confirm)
    {
        NormalizeApplied();
        var receipt = Collect();

        var issues = _session.Receipt.Validate(receipt);
        var errors = issues.Where(i => i.IsError).ToList();
        if (errors.Count > 0)
        {
            Ui.Warn(this, string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}")), "入力を確認してください");
            return;
        }

        var warnings = issues.Where(i => !i.IsError).ToList();
        if (warnings.Count > 0 &&
            !Ui.Confirm(this, string.Join("\n", warnings.Select(w => $"[{w.Target}] {w.Message}"))
                + (confirm ? "\n\nこの内容で確定しますか?" : "\n\nこの内容で保存しますか?")))
        {
            return;
        }

        try
        {
            Ui.Busy(this, () =>
            {
                var id = _session.Receipt.Save(_session.CurrentUser, receipt);
                _receipt.ReceiptId = id;
                _receipt.ReceiptNo = receipt.ReceiptNo;

                if (confirm) _session.Receipt.Confirm(_session.CurrentUser, id, _post.Checked);
            });
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        DialogResult = DialogResult.OK;
        Close();
    }

    private static decimal ParseDecimal(object? value)
    {
        if (value is decimal d) return d;
        var s = value?.ToString()?.Replace(",", "").Trim();
        return decimal.TryParse(s, out var parsed) ? parsed : 0m;
    }
}
