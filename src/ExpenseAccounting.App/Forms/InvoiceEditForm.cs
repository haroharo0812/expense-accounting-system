using ExpenseAccounting.Core.Models;
using ExpenseAccounting.App.Controls;

namespace ExpenseAccounting.App.Forms;

/// <summary>請求書の入力。明細は数量 × 税込単価で計算する。</summary>
public sealed class InvoiceEditForm : Form
{
    private readonly Session _session;
    private readonly Invoice _invoice;

    private readonly ComboBox _partner = Ui.Combo(240);
    private readonly ComboBox _dept = Ui.Combo(180);
    private readonly TextBox _title = Ui.Text(420);
    private readonly DateTimePicker _date = Ui.DatePicker();
    private readonly DateTimePicker _dueDate = Ui.DatePicker();
    private readonly CheckBox _hasPeriod = new() { Text = "請求対象期間", AutoSize = true, Font = Ui.FontBase };
    private readonly DateTimePicker _periodFrom = Ui.DatePicker();
    private readonly DateTimePicker _periodTo = Ui.DatePicker();
    private readonly TextBox _remarks = Ui.Text(560);

    private readonly DataGridView _lines = new();
    private readonly Label _totals = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };
    private readonly Label _note = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly EvidencePanel _evidence;

    private List<TaxClass> _taxes = new();
    private List<Account> _accounts = new();
    private bool _loading;

    public InvoiceEditForm(Session session, Invoice invoice)
    {
        _session = session;
        _invoice = invoice;
        _evidence = new EvidencePanel(session, EvidenceSource.Invoice);

        Text = invoice.InvoiceId == 0 ? "請求書の作成" : $"請求書の編集 - {invoice.InvoiceNo}";
        Font = Ui.FontBase;
        BackColor = Ui.Surface;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MinimizeBox = false;
        ClientSize = new Size(1120, 870);   // 証憑の一覧が見えるよう証憑欄を高くした分 (+130) だけ広げる
        MinimumSize = new Size(980, 790);

        // Dock=Fill の領域を最初に登録する
        BuildLines();
        BuildBottom();
        BuildHeader();

        LoadData();
    }

    /*================================================================
     * 画面の組み立て
     *==============================================================*/

    private void BuildHeader()
    {
        var card = Ui.Card("請求の内容");
        card.Dock = DockStyle.Top;
        card.Height = 236;

        void Put(Control c, int x, int y) { c.Location = new Point(x, y); card.Controls.Add(c); }

        var y1 = 44;
        Put(Ui.Caption("得意先 *"), 16, y1 + 4);
        Put(_partner, 100, y1);
        Put(Ui.Caption("計上部門 *"), 360, y1 + 4);
        Put(_dept, 440, y1);
        Put(Ui.Caption("請求日 *"), 640, y1 + 4);
        Put(_date, 706, y1);

        var y2 = y1 + 38;
        Put(Ui.Caption("件名 *"), 16, y2 + 4);
        Put(_title, 100, y2);
        Put(Ui.Caption("入金期日 *"), 544, y2 + 4);
        Put(_dueDate, 620, y2);

        var y3 = y2 + 38;
        Put(_hasPeriod, 16, y3 + 4);
        Put(_periodFrom, 118, y3);
        Put(Ui.Value("〜"), 258, y3 + 4);
        Put(_periodTo, 280, y3);

        var y4 = y3 + 38;
        Put(Ui.Caption("備考"), 16, y4 + 4);
        Put(_remarks, 100, y4);

        _note.Location = new Point(100, y4 + 34);
        card.Controls.Add(_note);

        _hasPeriod.CheckedChanged += (_, _) =>
        {
            _periodFrom.Enabled = _hasPeriod.Checked;
            _periodTo.Enabled = _hasPeriod.Checked;
        };
        _partner.SelectedIndexChanged += (_, _) => { ApplyDueDate(); UpdateNote(); };
        _date.ValueChanged += (_, _) => { ApplyDueDate(); Recalculate(); };

        Controls.Add(card);
    }

    private void BuildLines()
    {
        var card = Ui.Card("明細 (単価・金額は税込。売上科目は発行時の貸方科目)");
        card.Dock = DockStyle.Fill;

        _lines.Dock = DockStyle.Fill;
        _lines.Font = Ui.FontBase;
        _lines.BackgroundColor = Color.White;
        _lines.BorderStyle = BorderStyle.None;
        _lines.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        _lines.AllowUserToAddRows = false;
        _lines.AllowUserToDeleteRows = false;
        _lines.AllowUserToResizeRows = false;
        _lines.RowHeadersVisible = false;
        _lines.SelectionMode = DataGridViewSelectionMode.CellSelect;
        _lines.MultiSelect = false;
        _lines.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        _lines.ColumnHeadersHeight = 32;
        _lines.EnableHeadersVisualStyles = false;
        _lines.ColumnHeadersDefaultCellStyle.BackColor = Ui.PrimaryLight;
        _lines.ColumnHeadersDefaultCellStyle.ForeColor = Ui.PrimaryDark;
        _lines.ColumnHeadersDefaultCellStyle.Font = Ui.FontBold;
        _lines.GridColor = Ui.Border;
        _lines.RowTemplate.Height = 26;
        _lines.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;

        var item = new DataGridViewTextBoxColumn { Name = "Item", HeaderText = "品名 *", Width = 200 };
        var spec = new DataGridViewTextBoxColumn { Name = "Spec", HeaderText = "仕様・摘要", Width = 160 };
        var qty = new DataGridViewTextBoxColumn { Name = "Qty", HeaderText = "数量", Width = 72 };
        qty.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        var unit = new DataGridViewTextBoxColumn { Name = "Unit", HeaderText = "単位", Width = 52 };
        var price = new DataGridViewTextBoxColumn { Name = "Price", HeaderText = "単価 (税込)", Width = 104 };
        price.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        var amount = new DataGridViewTextBoxColumn { Name = "Amount", HeaderText = "金額 (税込)", Width = 104, ReadOnly = true };
        amount.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        amount.DefaultCellStyle.Format = "#,##0";
        amount.DefaultCellStyle.BackColor = Ui.GridAlt;
        var account = new DataGridViewComboBoxColumn
        {
            Name = "Account", HeaderText = "売上科目 *", Width = 170,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        var tax = new DataGridViewComboBoxColumn
        {
            Name = "Tax", HeaderText = "税区分", Width = 126,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        var note = new DataGridViewTextBoxColumn { Name = "Note", HeaderText = "備考", Width = 130 };

        _lines.Columns.AddRange(item, spec, qty, unit, price, amount, account, tax, note);
        _lines.CellEndEdit += (_, _) => Recalculate();
        _lines.DataError += (_, e) => e.ThrowException = false;

        card.Controls.Add(_lines);

        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = 42, WrapContents = false,
            BackColor = Color.White, Padding = new Padding(0, 6, 0, 0),
        };
        var add = Ui.NormalButton("行追加 (F2)", 110);
        add.Click += (_, _) => AddLine();
        var del = Ui.NormalButton("行削除", 90);
        del.Click += (_, _) => DeleteLine();
        var applyAcc = Ui.NormalButton("科目を全行に反映", 150);
        applyAcc.Click += (_, _) => ApplyAccountToAll();
        bar.Controls.AddRange(new Control[] { add, del, applyAcc });

        _totals.Margin = new Padding(24, 10, 0, 0);
        bar.Controls.Add(_totals);
        card.Controls.Add(bar);

        Controls.Add(card);

        KeyPreview = true;
        KeyDown += (_, e) =>
        {
            if (e.KeyCode == Keys.F2 && !_lines.IsCurrentCellInEditMode) { AddLine(); e.Handled = true; }
        };
    }

    private void BuildBottom()
    {
        var evidenceCard = Ui.Card("証憑 (請求書控え・検収書など)");
        evidenceCard.Dock = DockStyle.Bottom;
        // C# 版の不具合を修正: 132 では証憑パネルのボタン列 (84) と集計行で埋まり、添付ファイルの一覧が見えなかった
        evidenceCard.Height = 262;
        _evidence.Dock = DockStyle.Fill;
        evidenceCard.Controls.Add(_evidence);
        Controls.Add(evidenceCard);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var save = Ui.PrimaryButton("保存", 120);
        save.Click += (_, _) => Save();

        var close = Ui.NormalButton("閉じる", 100);
        close.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { save, close });
        bottom.Controls.Add(flow);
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
            foreach (var d in _session.Master.ListDepartments()) _dept.Items.Add(d);

            _taxes = _session.Master.ListTaxClasses();
            _accounts = _session.Master.ListAccounts().Where(a => !a.IsControl).ToList();

            var taxCol = (DataGridViewComboBoxColumn)_lines.Columns["Tax"]!;
            taxCol.DataSource = _taxes;
            taxCol.DisplayMember = nameof(TaxClass.TaxName);
            taxCol.ValueMember = nameof(TaxClass.TaxCode);

            var accCol = (DataGridViewComboBoxColumn)_lines.Columns["Account"]!;
            accCol.DataSource = _accounts;
            accCol.DisplayMember = nameof(Account.AccountName);
            accCol.ValueMember = nameof(Account.AccountCode);

            var inv = _invoice;
            if (!string.IsNullOrEmpty(inv.PartnerCode))
                _partner.SelectedItem = _partner.Items.Cast<object>()
                    .OfType<Partner>().FirstOrDefault(p => p.PartnerCode == inv.PartnerCode);

            var deptCode = string.IsNullOrEmpty(inv.DeptCode) ? _session.CurrentUser.DeptCode : inv.DeptCode;
            _dept.SelectedItem = _dept.Items.Cast<object>()
                .OfType<Department>().FirstOrDefault(d => d.DeptCode == deptCode);
            if (_dept.SelectedItem is null && _dept.Items.Count > 0) _dept.SelectedIndex = 0;

            _title.Text = inv.Title;
            _date.Value = inv.InvoiceDate == default ? DateTime.Today : inv.InvoiceDate;
            _dueDate.Value = inv.DueDate == default ? DateTime.Today.AddMonths(1) : inv.DueDate;
            _hasPeriod.Checked = inv.PeriodFrom is not null;
            _periodFrom.Value = inv.PeriodFrom ?? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            _periodTo.Value = inv.PeriodTo ?? DateTime.Today;
            _periodFrom.Enabled = _hasPeriod.Checked;
            _periodTo.Enabled = _hasPeriod.Checked;
            _remarks.Text = inv.Remarks ?? "";

            foreach (var l in inv.Lines) AddLine(l);
            if (_lines.Rows.Count == 0) AddLine();
        }
        finally
        {
            _loading = false;
        }

        if (_invoice.InvoiceId == 0) ApplyDueDate();
        UpdateNote();
        Recalculate();

        if (_invoice.InvoiceId != 0) _evidence.Bind(_invoice.InvoiceId);
    }

    /// <summary>得意先の支払条件から入金期日を補完する。</summary>
    private void ApplyDueDate()
    {
        if (_loading) return;
        if (_partner.SelectedItem is not Partner p) return;

        _dueDate.Value = _session.Invoice.CalculateDueDate(p.PartnerCode, _date.Value.Date);
    }

    private void AddLine(InvoiceLine? line = null)
    {
        var defaultTax = _taxes.FirstOrDefault(t => t.TaxCode == "T10S")?.TaxCode
            ?? _taxes.FirstOrDefault()?.TaxCode ?? "";
        var defaultAccount = line?.AccountCode
            ?? (_lines.Rows.Count > 0 ? _lines.Rows[^1].Cells["Account"].Value?.ToString() : null)
            ?? _session.Master.GetConfig(Codes.CfgAccSales, "4120");

        var i = _lines.Rows.Add(
            line?.ItemName ?? "",
            line?.Spec ?? "",
            line is null ? "1" : FormatQuantity(line.Quantity),
            line?.UnitName ?? "",
            line is null ? "0" : line.UnitPrice.ToString("#,##0"),
            line?.Amount ?? 0m,
            defaultAccount,
            line?.TaxCode ?? defaultTax,
            line?.Remarks ?? "");

        /* 元の明細を行に持たせておく。画面に出していない商品コードと仕入単価 (原価) を、
           保存のときに引き継ぐため。持たせないと、見積から作った請求書を直しただけで原価が消え、
           粗利管理から外れてしまう。 */
        _lines.Rows[i].Tag = line;
    }

    private void DeleteLine()
    {
        if (_lines.CurrentRow is null) return;
        if (_lines.Rows.Count <= 1)
        {
            _lines.CurrentRow.Cells["Item"].Value = "";
            _lines.CurrentRow.Cells["Price"].Value = "0";
            Recalculate();
            return;
        }

        _lines.Rows.Remove(_lines.CurrentRow);
        Recalculate();
    }

    private void ApplyAccountToAll()
    {
        if (_lines.CurrentRow?.Cells["Account"].Value is not string code || string.IsNullOrEmpty(code))
        {
            Ui.Warn(this, "反映元にする行の売上科目を選択してください。");
            return;
        }

        foreach (DataGridViewRow row in _lines.Rows) row.Cells["Account"].Value = code;
        Recalculate();
    }

    /*================================================================
     * 計算・表示
     *==============================================================*/

    private void UpdateNote()
    {
        if (_partner.SelectedItem is not Partner p) { _note.Text = ""; return; }

        _note.Text = p.HasPaymentTerms
            ? $"{p.PartnerName} の支払条件 : {p.PaymentTermsText} → 請求日から入金期日を自動計算します。"
            : $"{p.PartnerName} は支払条件が未設定のため、入金期日は翌月末を初期値にしています。";
    }

    private void Recalculate()
    {
        if (_loading) return;

        var inv = Collect();
        try
        {
            _session.Invoice.Recalculate(inv);
        }
        catch (Core.Services.BusinessException)
        {
            return;
        }

        for (var i = 0; i < _lines.Rows.Count && i < inv.Lines.Count; i++)
            _lines.Rows[i].Cells["Amount"].Value = inv.Lines[i].Amount;

        _totals.Text = $"請求金額 (税込) {inv.Amount:N0} 円   (税抜 {inv.NetAmount:N0} 円 / 消費税 {inv.TaxAmount:N0} 円)"
            + (inv.HasCost ? $"   原価 (税抜) {inv.CostNetAmount:N0} 円 / 粗利 {inv.GrossProfit:N0} 円" : "");
    }

    private Invoice Collect()
    {
        var deptCode = (_dept.SelectedItem as Department)?.DeptCode ?? _session.CurrentUser.DeptCode;

        var inv = new Invoice
        {
            InvoiceId = _invoice.InvoiceId,
            InvoiceNo = _invoice.InvoiceNo,
            Status = _invoice.Status,
            CreatedByUserId = _invoice.CreatedByUserId,
            RowVer = _invoice.RowVer,
            PartnerCode = (_partner.SelectedItem as Partner)?.PartnerCode ?? "",
            PartnerName = (_partner.SelectedItem as Partner)?.PartnerName,
            DeptCode = deptCode,
            Title = _title.Text.Trim(),
            InvoiceDate = _date.Value.Date,
            DueDate = _dueDate.Value.Date,
            PeriodFrom = _hasPeriod.Checked ? _periodFrom.Value.Date : null,
            PeriodTo = _hasPeriod.Checked ? _periodTo.Value.Date : null,
            Remarks = Blank(_remarks.Text),

            /* 販売見積から作った請求書は、その見積とのつながりを保つ (粗利管理の突き合わせに使う) */
            SalesQuotationId = _invoice.SalesQuotationId,
        };

        foreach (DataGridViewRow row in _lines.Rows)
        {
            var name = row.Cells["Item"].Value?.ToString()?.Trim() ?? "";
            var price = ParseDecimal(row.Cells["Price"].Value);
            var qty = ParseDecimal(row.Cells["Qty"].Value);

            if (string.IsNullOrEmpty(name) && price == 0m) continue;

            var source = row.Tag as InvoiceLine;

            inv.Lines.Add(new InvoiceLine
            {
                InvoiceLineId = source?.InvoiceLineId ?? 0,

                /* 画面に出していない原価の情報は元の明細から引き継ぐ。
                   原価の金額は数量 × 仕入単価で計算し直す (数量を直しても原価が合う) */
                ProductCode = source?.ProductCode,
                CostUnitPrice = source?.CostUnitPrice ?? 0m,

                ItemName = name,
                Spec = Blank(row.Cells["Spec"].Value?.ToString()),
                Quantity = qty <= 0 ? 1m : qty,
                UnitName = Blank(row.Cells["Unit"].Value?.ToString()),
                UnitPrice = price,
                AccountCode = row.Cells["Account"].Value?.ToString() ?? "",
                DeptCode = deptCode,
                TaxCode = row.Cells["Tax"].Value?.ToString() ?? "",
                Remarks = Blank(row.Cells["Note"].Value?.ToString()),
            });
        }

        return inv;
    }

    /*================================================================
     * 保存
     *==============================================================*/

    private void Save()
    {
        var inv = Collect();

        try
        {
            _session.Invoice.Recalculate(inv);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        var issues = _session.Invoice.Validate(inv);
        var errors = issues.Where(i => i.IsError).ToList();
        if (errors.Count > 0)
        {
            Ui.Warn(this, string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}")), "入力を確認してください");
            return;
        }

        var warnings = issues.Where(i => !i.IsError).ToList();
        if (warnings.Count > 0 &&
            !Ui.Confirm(this, string.Join("\n", warnings.Select(w => $"[{w.Target}] {w.Message}")) + "\n\nこの内容で保存しますか?"))
        {
            return;
        }

        try
        {
            Ui.Busy(this, () =>
            {
                var id = _session.Invoice.Save(_session.CurrentUser, inv);
                _invoice.InvoiceId = id;
                _invoice.InvoiceNo = inv.InvoiceNo;
                _evidence.CommitPending(id);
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

    /*================================================================
     * ヘルパー
     *==============================================================*/

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static decimal ParseDecimal(object? value)
    {
        var s = value?.ToString()?.Replace(",", "").Trim();
        return decimal.TryParse(s, out var d) ? d : 0m;
    }

    private static string FormatQuantity(decimal q) =>
        q == Math.Floor(q) ? q.ToString("0") : q.ToString("0.##");
}
