using ExpenseAccounting.Core.Models;
using ExpenseAccounting.App.Controls;

namespace ExpenseAccounting.App.Forms;

/// <summary>見積の入力。明細は数量 × 税込単価で計算する。</summary>
public sealed class QuotationEditForm : Form
{
    private readonly Session _session;
    private readonly Quotation _quotation;

    private readonly ComboBox _partner = Ui.Combo(260);
    private readonly TextBox _partnerQuoteNo = Ui.Text(160);
    private readonly TextBox _title = Ui.Text(420);
    private readonly DateTimePicker _date = Ui.DatePicker();
    private readonly CheckBox _hasValid = new() { Text = "有効期限", AutoSize = true, Font = Ui.FontBase };
    private readonly DateTimePicker _validUntil = Ui.DatePicker();
    private readonly NumericUpDown _deliveryDays = new()
    {
        Width = 90, Font = Ui.FontBase, Maximum = 3650, Minimum = 0, TextAlign = HorizontalAlignment.Right,
    };
    private readonly TextBox _paymentTerms = Ui.Text(220);
    private readonly ComboBox _request = Ui.Combo(360);
    private readonly TextBox _remarks = Ui.Text(560);

    private readonly DataGridView _lines = new();
    private readonly Label _totals = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };
    private readonly Label _invoiceNote = new() { Font = Ui.FontSub, ForeColor = Ui.Warning, AutoSize = true };
    private readonly EvidencePanel _evidence;

    private List<TaxClass> _taxes = new();
    private bool _loading;

    public QuotationEditForm(Session session, Quotation quotation)
    {
        _session = session;
        _quotation = quotation;
        _evidence = new EvidencePanel(session, EvidenceSource.Quotation);

        Text = quotation.QuotationId == 0 ? "見積の登録" : $"見積の編集 - {quotation.QuotationNo}";
        Font = Ui.FontBase;
        BackColor = Ui.Surface;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MinimizeBox = false;
        ClientSize = new Size(1080, 850);   // 証憑の一覧が見えるよう証憑欄を高くした分 (+130) だけ広げる
        MinimumSize = new Size(940, 770);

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
        var card = Ui.Card("見積の内容");
        card.Dock = DockStyle.Top;
        card.Height = 232;

        void Put(Control c, int x, int y) { c.Location = new Point(x, y); card.Controls.Add(c); }

        var y1 = 44;
        Put(Ui.Caption("取引先 *"), 16, y1 + 4);
        Put(_partner, 100, y1);
        Put(Ui.Caption("先方の見積番号"), 380, y1 + 4);
        Put(_partnerQuoteNo, 484, y1);
        Put(Ui.Caption("見積日 *"), 664, y1 + 4);
        Put(_date, 730, y1);

        var y2 = y1 + 38;
        Put(Ui.Caption("件名 *"), 16, y2 + 4);
        Put(_title, 100, y2);
        Put(_hasValid, 544, y2 + 4);
        Put(_validUntil, 626, y2);
        Put(Ui.Caption("納期"), 774, y2 + 4);
        Put(_deliveryDays, 816, y2);
        Put(Ui.Caption("日"), 912, y2 + 4);

        var y3 = y2 + 38;
        Put(Ui.Caption("紐づく申請"), 16, y3 + 4);
        Put(_request, 100, y3);
        Put(Ui.Caption("支払条件"), 480, y3 + 4);
        Put(_paymentTerms, 552, y3);

        var y4 = y3 + 38;
        Put(Ui.Caption("備考"), 16, y4 + 4);
        Put(_remarks, 100, y4);

        _invoiceNote.Location = new Point(100, y4 + 34);
        card.Controls.Add(_invoiceNote);

        _hasValid.CheckedChanged += (_, _) => _validUntil.Enabled = _hasValid.Checked;
        _partner.SelectedIndexChanged += (_, _) => { UpdateInvoiceNote(); Recalculate(); };
        _date.ValueChanged += (_, _) => Recalculate();

        Controls.Add(card);
    }

    private void BuildLines()
    {
        var card = Ui.Card("明細 (単価・金額は税込)");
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

        var item = new DataGridViewTextBoxColumn { Name = "Item", HeaderText = "品名 *", Width = 220 };
        var spec = new DataGridViewTextBoxColumn { Name = "Spec", HeaderText = "仕様・型番", Width = 190 };
        var qty = new DataGridViewTextBoxColumn { Name = "Qty", HeaderText = "数量", Width = 80 };
        qty.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        var unit = new DataGridViewTextBoxColumn { Name = "Unit", HeaderText = "単位", Width = 56 };
        var price = new DataGridViewTextBoxColumn { Name = "Price", HeaderText = "単価 (税込)", Width = 110 };
        price.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        var amount = new DataGridViewTextBoxColumn { Name = "Amount", HeaderText = "金額 (税込)", Width = 110, ReadOnly = true };
        amount.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        amount.DefaultCellStyle.Format = "#,##0";
        amount.DefaultCellStyle.BackColor = Ui.GridAlt;
        var tax = new DataGridViewComboBoxColumn
        {
            Name = "Tax", HeaderText = "税区分", Width = 130,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        var note = new DataGridViewTextBoxColumn { Name = "Note", HeaderText = "摘要", Width = 160 };

        _lines.Columns.AddRange(item, spec, qty, unit, price, amount, tax, note);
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
        bar.Controls.AddRange(new Control[] { add, del });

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
        var evidenceCard = Ui.Card("証憑 (見積書)");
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
            _taxes = _session.Master.ListTaxClasses();

            var taxCol = (DataGridViewComboBoxColumn)_lines.Columns["Tax"]!;
            taxCol.DataSource = _taxes;
            taxCol.DisplayMember = nameof(TaxClass.TaxName);
            taxCol.ValueMember = nameof(TaxClass.TaxCode);

            _request.Items.Add("(紐づけない)");
            foreach (var r in _session.General.Search(new GeneralRequestFilter
            {
                From = DateTime.Today.AddYears(-1),
                To = DateTime.Today.AddYears(1),
            }))
            {
                _request.Items.Add(r);
            }
            _request.SelectedIndex = 0;

            var q = _quotation;
            if (!string.IsNullOrEmpty(q.PartnerCode))
                _partner.SelectedItem = _partner.Items.Cast<object>()
                    .OfType<Partner>().FirstOrDefault(p => p.PartnerCode == q.PartnerCode);

            _partnerQuoteNo.Text = q.PartnerQuoteNo ?? "";
            _title.Text = q.Title;
            _date.Value = q.QuotationDate == default ? DateTime.Today : q.QuotationDate;
            _hasValid.Checked = q.ValidUntil is not null;
            _validUntil.Value = q.ValidUntil ?? DateTime.Today.AddDays(30);
            _validUntil.Enabled = _hasValid.Checked;
            _deliveryDays.Value = q.DeliveryDays ?? 0;
            _paymentTerms.Text = q.PaymentTerms ?? "";
            _remarks.Text = q.Remarks ?? "";

            if (q.RequestId is { } reqId)
            {
                var match = _request.Items.Cast<object>().OfType<GeneralRequest>()
                    .FirstOrDefault(r => r.RequestId == reqId);
                if (match is not null) _request.SelectedItem = match;
            }

            foreach (var l in q.Lines) AddLine(l);
            if (_lines.Rows.Count == 0) AddLine();
        }
        finally
        {
            _loading = false;
        }

        UpdateInvoiceNote();
        Recalculate();

        if (_quotation.QuotationId != 0) _evidence.Bind(_quotation.QuotationId);
    }

    private void AddLine(QuotationLine? line = null)
    {
        var defaultTax = _taxes.FirstOrDefault(t => t.TaxCode == "T10")?.TaxCode
            ?? _taxes.FirstOrDefault()?.TaxCode ?? "";

        var i = _lines.Rows.Add(
            line?.ItemName ?? "",
            line?.Spec ?? "",
            line is null ? "1" : FormatQuantity(line.Quantity),
            line?.UnitName ?? "",
            line is null ? "0" : line.UnitPrice.ToString("#,##0"),
            line?.Amount ?? 0m,
            line?.TaxCode ?? defaultTax,
            line?.Remarks ?? "");

        _lines.Rows[i].Tag = line?.QuotationLineId ?? 0;
    }

    private void DeleteLine()
    {
        if (_lines.CurrentRow is null) return;
        if (_lines.Rows.Count <= 1) { ClearRow(_lines.CurrentRow); Recalculate(); return; }

        _lines.Rows.Remove(_lines.CurrentRow);
        Recalculate();
    }

    private static void ClearRow(DataGridViewRow row)
    {
        row.Cells["Item"].Value = "";
        row.Cells["Spec"].Value = "";
        row.Cells["Qty"].Value = "1";
        row.Cells["Unit"].Value = "";
        row.Cells["Price"].Value = "0";
        row.Cells["Note"].Value = "";
    }

    /*================================================================
     * 計算・表示
     *==============================================================*/

    private void UpdateInvoiceNote()
    {
        var partner = _partner.SelectedItem as Partner;
        _invoiceNote.Text = partner is null || partner.HasInvoiceReg
            ? ""
            : $"※ {partner.PartnerName} は適格請求書発行事業者として登録されていません。仕入税額控除は経過措置の割合が適用されます。";
    }

    private void Recalculate()
    {
        if (_loading) return;

        var q = Collect();
        try
        {
            _session.Quotation.Recalculate(q);
        }
        catch (Core.Services.BusinessException)
        {
            return;
        }

        for (var i = 0; i < _lines.Rows.Count && i < q.Lines.Count; i++)
            _lines.Rows[i].Cells["Amount"].Value = q.Lines[i].Amount;

        _totals.Text = $"税込合計 {q.Amount:N0} 円   (税抜 {q.NetAmount:N0} 円 / 消費税 {q.TaxAmount:N0} 円)";
    }

    /// <summary>画面の入力内容をモデルに写す。</summary>
    private Quotation Collect()
    {
        var q = new Quotation
        {
            QuotationId = _quotation.QuotationId,
            QuotationNo = _quotation.QuotationNo,
            Status = _quotation.Status,
            CreatedByUserId = _quotation.CreatedByUserId,
            RowVer = _quotation.RowVer,
            PartnerCode = (_partner.SelectedItem as Partner)?.PartnerCode ?? "",
            PartnerName = (_partner.SelectedItem as Partner)?.PartnerName,
            PartnerQuoteNo = Blank(_partnerQuoteNo.Text),
            Title = _title.Text.Trim(),
            QuotationDate = _date.Value.Date,
            ValidUntil = _hasValid.Checked ? _validUntil.Value.Date : null,
            DeliveryDays = _deliveryDays.Value > 0 ? (int)_deliveryDays.Value : null,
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

            q.Lines.Add(new QuotationLine
            {
                QuotationLineId = row.Tag is int id ? id : 0,
                ItemName = name,
                Spec = Blank(row.Cells["Spec"].Value?.ToString()),
                Quantity = qty <= 0 ? 1m : qty,
                UnitName = Blank(row.Cells["Unit"].Value?.ToString()),
                UnitPrice = price,
                TaxCode = row.Cells["Tax"].Value?.ToString() ?? "",
                Remarks = Blank(row.Cells["Note"].Value?.ToString()),
            });
        }

        return q;
    }

    /*================================================================
     * 保存
     *==============================================================*/

    private void Save()
    {
        var q = Collect();

        try
        {
            _session.Quotation.Recalculate(q);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        var issues = _session.Quotation.Validate(q);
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
                var id = _session.Quotation.Save(_session.CurrentUser, q);
                _quotation.QuotationId = id;
                _quotation.QuotationNo = q.QuotationNo;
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
