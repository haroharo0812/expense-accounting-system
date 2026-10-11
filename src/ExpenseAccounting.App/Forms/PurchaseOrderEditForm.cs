using ExpenseAccounting.Core.Models;
using ExpenseAccounting.App.Controls;

namespace ExpenseAccounting.App.Forms;

/// <summary>発注の入力。明細ごとに検収時の計上科目を指定する。</summary>
public sealed class PurchaseOrderEditForm : Form
{
    private readonly Session _session;
    private readonly PurchaseOrder _order;

    private readonly ComboBox _partner = Ui.Combo(240);
    private readonly ComboBox _dept = Ui.Combo(180);
    private readonly TextBox _title = Ui.Text(420);
    private readonly DateTimePicker _date = Ui.DatePicker();
    private readonly CheckBox _hasDelivery = new() { Text = "納期", AutoSize = true, Font = Ui.FontBase };
    private readonly DateTimePicker _deliveryDate = Ui.DatePicker();
    private readonly TextBox _deliveryPlace = Ui.Text(240);
    private readonly TextBox _paymentTerms = Ui.Text(220);
    private readonly ComboBox _request = Ui.Combo(360);
    private readonly Label _quotationLabel = new() { Font = Ui.FontBase, ForeColor = Ui.Accent, AutoSize = true };
    private readonly TextBox _remarks = Ui.Text(560);

    private readonly DataGridView _lines = new();
    private readonly Label _totals = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };
    private readonly Label _note = new() { Font = Ui.FontSub, ForeColor = Ui.Warning, AutoSize = true };
    private readonly EvidencePanel _evidence;

    private List<TaxClass> _taxes = new();
    private List<Account> _accounts = new();
    private bool _loading;

    public PurchaseOrderEditForm(Session session, PurchaseOrder order)
    {
        _session = session;
        _order = order;
        _evidence = new EvidencePanel(session, EvidenceSource.PurchaseOrder);

        Text = order.PurchaseOrderId == 0 ? "発注の作成" : $"発注の編集 - {order.OrderNo}";
        Font = Ui.FontBase;
        BackColor = Ui.Surface;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MinimizeBox = false;
        ClientSize = new Size(1140, 870);   // 証憑の一覧が見えるよう証憑欄を高くした分 (+130) だけ広げる
        MinimumSize = new Size(1000, 790);

        // Dock=Fill の領域を最初に登録する (WinForms は後から追加した控除ほど先にドッキングする)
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
        var card = Ui.Card("発注の内容");
        card.Dock = DockStyle.Top;
        card.Height = 236;

        void Put(Control c, int x, int y) { c.Location = new Point(x, y); card.Controls.Add(c); }

        var y1 = 44;
        Put(Ui.Caption("発注先 *"), 16, y1 + 4);
        Put(_partner, 100, y1);
        Put(Ui.Caption("負担部門 *"), 360, y1 + 4);
        Put(_dept, 440, y1);
        Put(Ui.Caption("発注日 *"), 640, y1 + 4);
        Put(_date, 706, y1);

        var y2 = y1 + 38;
        Put(Ui.Caption("件名 *"), 16, y2 + 4);
        Put(_title, 100, y2);
        Put(_hasDelivery, 544, y2 + 4);
        Put(_deliveryDate, 604, y2);
        Put(Ui.Caption("納入場所"), 752, y2 + 4);
        Put(_deliveryPlace, 820, y2);

        var y3 = y2 + 38;
        Put(Ui.Caption("根拠の申請"), 16, y3 + 4);
        Put(_request, 100, y3);
        Put(Ui.Caption("支払条件"), 480, y3 + 4);
        Put(_paymentTerms, 552, y3);
        Put(_quotationLabel, 790, y3 + 4);

        var y4 = y3 + 38;
        Put(Ui.Caption("備考"), 16, y4 + 4);
        Put(_remarks, 100, y4);

        _note.Location = new Point(100, y4 + 34);
        card.Controls.Add(_note);

        _hasDelivery.CheckedChanged += (_, _) => _deliveryDate.Enabled = _hasDelivery.Checked;
        _partner.SelectedIndexChanged += (_, _) => { UpdateNote(); Recalculate(); };
        _date.ValueChanged += (_, _) => Recalculate();

        Controls.Add(card);
    }

    private void BuildLines()
    {
        var card = Ui.Card("明細 (単価・金額は税込。計上科目は検収時の借方科目)");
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

        var item = new DataGridViewTextBoxColumn { Name = "Item", HeaderText = "品名 *", Width = 190 };
        var spec = new DataGridViewTextBoxColumn { Name = "Spec", HeaderText = "仕様・型番", Width = 150 };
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
            Name = "Account", HeaderText = "計上科目 *", Width = 180,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        var tax = new DataGridViewComboBoxColumn
        {
            Name = "Tax", HeaderText = "税区分", Width = 126,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        var note = new DataGridViewTextBoxColumn { Name = "Note", HeaderText = "摘要", Width = 130 };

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
        var evidenceCard = Ui.Card("証憑 (注文書・仕様書など)");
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

            // 承認済みを先頭に並べる。未承認でも紐づけ自体は許し、発注確定の時点で承認済みかを判定する
            _request.Items.Add("(紐づけない)");
            var requests = _session.General.Search(new GeneralRequestFilter
            {
                From = DateTime.Today.AddYears(-1),
                To = DateTime.Today.AddYears(1),
            });
            foreach (var r in requests
                .OrderByDescending(r => r.Status == Codes.ReqApproved)
                .ThenByDescending(r => r.RequestDate))
            {
                _request.Items.Add(r);
            }
            _request.SelectedIndex = 0;

            var o = _order;
            if (!string.IsNullOrEmpty(o.PartnerCode))
                _partner.SelectedItem = _partner.Items.Cast<object>()
                    .OfType<Partner>().FirstOrDefault(p => p.PartnerCode == o.PartnerCode);

            var deptCode = string.IsNullOrEmpty(o.DeptCode) ? _session.CurrentUser.DeptCode : o.DeptCode;
            _dept.SelectedItem = _dept.Items.Cast<object>()
                .OfType<Department>().FirstOrDefault(d => d.DeptCode == deptCode);
            if (_dept.SelectedItem is null && _dept.Items.Count > 0) _dept.SelectedIndex = 0;

            _title.Text = o.Title;
            _date.Value = o.OrderDate == default ? DateTime.Today : o.OrderDate;
            _hasDelivery.Checked = o.DeliveryDate is not null;
            _deliveryDate.Value = o.DeliveryDate ?? DateTime.Today.AddDays(14);
            _deliveryDate.Enabled = _hasDelivery.Checked;
            _deliveryPlace.Text = o.DeliveryPlace ?? "";
            _paymentTerms.Text = o.PaymentTerms ?? "";
            _remarks.Text = o.Remarks ?? "";

            _quotationLabel.Text = o.QuotationNo is null ? "" : $"見積 {o.QuotationNo} より";

            if (o.RequestId is { } reqId)
            {
                var match = _request.Items.Cast<object>().OfType<GeneralRequest>()
                    .FirstOrDefault(r => r.RequestId == reqId);
                if (match is not null) _request.SelectedItem = match;
            }

            foreach (var l in o.Lines) AddLine(l);
            if (_lines.Rows.Count == 0) AddLine();
        }
        finally
        {
            _loading = false;
        }

        UpdateNote();
        Recalculate();

        if (_order.PurchaseOrderId != 0) _evidence.Bind(_order.PurchaseOrderId);
    }

    private void AddLine(PurchaseOrderLine? line = null)
    {
        var defaultTax = _taxes.FirstOrDefault(t => t.TaxCode == "T10")?.TaxCode
            ?? _taxes.FirstOrDefault()?.TaxCode ?? "";
        var defaultAccount = line?.AccountCode
            ?? (_lines.Rows.Count > 0 ? _lines.Rows[^1].Cells["Account"].Value?.ToString() : null)
            ?? _accounts.FirstOrDefault(a => a.AccountType == Codes.TypeExpense)?.AccountCode
            ?? _accounts.FirstOrDefault()?.AccountCode ?? "";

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

        _lines.Rows[i].Tag = line?.OrderLineId ?? 0;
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

    /// <summary>選択中の行の計上科目を、他のすべての行にも設定する。</summary>
    private void ApplyAccountToAll()
    {
        if (_lines.CurrentRow?.Cells["Account"].Value is not string code || string.IsNullOrEmpty(code))
        {
            Ui.Warn(this, "反映元にする行の計上科目を選択してください。");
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
        var partner = _partner.SelectedItem as Partner;
        if (partner is null) { _note.Text = ""; return; }

        var terms = partner.HasPaymentTerms
            ? $"支払条件 {partner.PaymentTermsText} → 検収日基準の支払期日は自動で計算されます。"
            : "支払条件が未設定のため、支払期日は翌月末になります。";

        _note.Text = partner.HasInvoiceReg
            ? terms
            : $"※ {partner.PartnerName} は適格請求書発行事業者ではありません。控除できない消費税は費用に算入されます。   {terms}";
        _note.ForeColor = partner.HasInvoiceReg ? Ui.TextSub : Ui.Warning;
    }

    private void Recalculate()
    {
        if (_loading) return;

        var o = Collect();
        try
        {
            _session.Order.Recalculate(o);
        }
        catch (Core.Services.BusinessException)
        {
            return;
        }

        for (var i = 0; i < _lines.Rows.Count && i < o.Lines.Count; i++)
            _lines.Rows[i].Cells["Amount"].Value = o.Lines[i].Amount;

        var text = $"税込合計 {o.Amount:N0} 円   (税抜 {o.NetAmount:N0} 円 / 消費税 {o.TaxAmount:N0} 円)";
        if (o.NonDeductibleTax > 0)
            text += $"   ※ 控除対象外 {o.NonDeductibleTax:N0} 円は費用算入";
        _totals.Text = text;
    }

    private PurchaseOrder Collect()
    {
        var deptCode = (_dept.SelectedItem as Department)?.DeptCode ?? _session.CurrentUser.DeptCode;

        var o = new PurchaseOrder
        {
            PurchaseOrderId = _order.PurchaseOrderId,
            OrderNo = _order.OrderNo,
            Status = _order.Status,
            CreatedByUserId = _order.CreatedByUserId,
            RowVer = _order.RowVer,
            QuotationId = _order.QuotationId,
            QuotationNo = _order.QuotationNo,
            PartnerCode = (_partner.SelectedItem as Partner)?.PartnerCode ?? "",
            PartnerName = (_partner.SelectedItem as Partner)?.PartnerName,
            DeptCode = deptCode,
            Title = _title.Text.Trim(),
            OrderDate = _date.Value.Date,
            DeliveryDate = _hasDelivery.Checked ? _deliveryDate.Value.Date : null,
            DeliveryPlace = Blank(_deliveryPlace.Text),
            PaymentTerms = Blank(_paymentTerms.Text),
            Remarks = Blank(_remarks.Text),
            RequestId = (_request.SelectedItem as GeneralRequest)?.RequestId,
        };

        foreach (DataGridViewRow row in _lines.Rows)
        {
            var name = row.Cells["Item"].Value?.ToString()?.Trim() ?? "";
            var price = ParseDecimal(row.Cells["Price"].Value);
            var qty = ParseDecimal(row.Cells["Qty"].Value);

            if (string.IsNullOrEmpty(name) && price == 0m) continue;

            o.Lines.Add(new PurchaseOrderLine
            {
                OrderLineId = row.Tag is int id ? id : 0,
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

        return o;
    }

    /*================================================================
     * 保存
     *==============================================================*/

    private void Save()
    {
        var o = Collect();

        try
        {
            _session.Order.Recalculate(o);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        var issues = _session.Order.Validate(o);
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

        if (o.RequestId is null && o.Amount >= _session.Order.RequestRequiredAmount)
        {
            Ui.Warn(this,
                $"{_session.Order.RequestRequiredAmount:N0} 円以上の発注は、承認済みの申請に紐づけないと発注確定できません。\n"
                + "下書きとしては保存できます。");
        }

        try
        {
            Ui.Busy(this, () =>
            {
                var id = _session.Order.Save(_session.CurrentUser, o);
                _order.PurchaseOrderId = id;
                _order.OrderNo = o.OrderNo;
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
