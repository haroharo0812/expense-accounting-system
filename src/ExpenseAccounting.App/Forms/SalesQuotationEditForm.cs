using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 販売見積の作成・編集。
///
/// 1 行に「いくらで売るか」と「どこからいくらで仕入れるか」を並べ、明細ごとの粗利を出す。
/// 商品を選ぶと売価・原価・仕入先が商品マスタから入る (その場で上書きもできる)。
/// </summary>
public sealed class SalesQuotationEditForm : Form
{
    private readonly Session _session;
    private readonly SalesQuotation _quote;
    private readonly bool _readOnly;

    private readonly Label _quoteNo = Ui.Value("(保存時に採番)");
    private readonly Label _status = new() { Font = Ui.FontBold, AutoSize = true };
    private readonly ComboBox _partner = Ui.Combo(240);
    private readonly ComboBox _dept = Ui.Combo(180);
    private readonly TextBox _title = Ui.Text(420);
    private readonly DateTimePicker _date = Ui.DatePicker();
    private readonly DateTimePicker _expiry = Ui.DatePicker();
    private readonly DateTimePicker _delivery = Ui.DatePicker();
    private readonly TextBox _place = Ui.Text(240);
    private readonly TextBox _terms = Ui.Text(240);
    private readonly TextBox _remarks = Ui.Text(560);

    private readonly DataGridView _lines = Ui.Grid();
    private readonly Label _totals = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };
    private readonly Label _margin = new() { Font = Ui.FontBold, AutoSize = true };
    private readonly Label _linked = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };

    private List<Partner> _partners = new();
    private List<Product> _products = new();
    private List<TaxClass> _taxes = new();
    private bool _loading;

    public SalesQuotationEditForm(Session session, SalesQuotation quote, bool readOnly)
    {
        _session = session;
        _quote = quote;
        _readOnly = readOnly || !quote.IsEditable;

        Text = quote.SalesQuotationId == 0 ? "販売見積 - 新規" : $"販売見積 - {quote.QuoteNo}";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(1520, 800);
        MinimumSize = new Size(1100, 640);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        // Dock=Fill を最初に追加する (後から足したものが先にドッキングされるため)
        Controls.Add(BuildLines());
        Controls.Add(BuildBottom());
        Controls.Add(BuildHeader());
        Controls.Add(Ui.PageHeader("販売見積",
            "明細ごとに売価と仕入原価を並べて入力すると、粗利がその場で計算されます。受注すると発注・請求へ展開できます。"));

        LoadMasters();
        LoadQuote();
    }

    /*================================================================
     * 画面の組み立て
     *==============================================================*/

    private Panel BuildHeader()
    {
        var top = new Panel { Dock = DockStyle.Top, Height = 156, BackColor = Color.White, Padding = new Padding(14, 10, 14, 10) };
        top.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var y = 10;
        Add(top, Ui.Caption("見積番号"), 16, y + 4);
        Add(top, _quoteNo, 96, y + 4);
        Add(top, Ui.Caption("状態"), 260, y + 4);
        Add(top, _status, 306, y + 4);
        Add(top, Ui.Caption("見積日"), 420, y + 4);
        Add(top, _date, 480, y);
        Add(top, Ui.Caption("有効期限"), 630, y + 4);
        Add(top, _expiry, 700, y);
        Add(top, Ui.Caption("納品予定日"), 850, y + 4);
        Add(top, _delivery, 930, y);
        y += 32;

        Add(top, Ui.Caption("得意先"), 16, y + 4);
        Add(top, _partner, 96, y);
        Add(top, Ui.Caption("部門"), 360, y + 4);
        Add(top, _dept, 420, y);
        Add(top, Ui.Caption("支払条件"), 630, y + 4);
        Add(top, _terms, 700, y);
        y += 32;

        Add(top, Ui.Caption("件名"), 16, y + 4);
        Add(top, _title, 96, y);
        Add(top, Ui.Caption("納品場所"), 540, y + 4);
        Add(top, _place, 610, y);
        y += 32;

        Add(top, Ui.Caption("備考"), 16, y + 4);
        Add(top, _remarks, 96, y);
        _linked.Location = new Point(680, y + 4);
        top.Controls.Add(_linked);

        return top;
    }

    private Panel BuildLines()
    {
        var card = Ui.Card("明細 (売価と仕入原価)");
        card.Dock = DockStyle.Fill;

        var productCol = new DataGridViewComboBoxColumn
        {
            Name = "Product", HeaderText = "商品", Width = 168,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        var taxCol = new DataGridViewComboBoxColumn
        {
            Name = "Tax", HeaderText = "税区分", Width = 108,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        var supplierCol = new DataGridViewComboBoxColumn
        {
            Name = "Supplier", HeaderText = "仕入先", Width = 146,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };

        // 粗利まで横スクロールなしで見えるよう、幅は控えめにそろえる
        _lines.Columns.AddRange(
            productCol,
            Ui.Col("Item", "品名", 150),
            Ui.Col("Spec", "規格", 96),
            Ui.Col("Qty", "数量", 64, rightAlign: true),
            Ui.Col("Unit", "単位", 58),
            Ui.MoneyCol("Price", "売単価", 100),
            Ui.MoneyCol("Amount", "売価金額", 104),
            taxCol,
            supplierCol,
            Ui.MoneyCol("CostPrice", "仕入単価", 100),
            Ui.MoneyCol("CostAmount", "原価金額", 104),
            Ui.MoneyCol("Profit", "粗利", 104),
            Ui.Col("Rate", "粗利率", 72, rightAlign: true),
            Ui.Col("Remarks", "備考", 100));

        foreach (var ro in new[] { "Amount", "CostAmount", "Profit", "Rate" })
            _lines.Columns[ro]!.ReadOnly = true;

        _lines.AllowUserToAddRows = !_readOnly;
        _lines.AllowUserToDeleteRows = !_readOnly;
        _lines.ReadOnly = _readOnly;
        _lines.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
        _lines.DataError += (_, e) => e.ThrowException = false;
        _lines.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_lines.IsCurrentCellDirty) _lines.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _lines.CellValueChanged += (_, e) =>
        {
            if (_loading || e.RowIndex < 0) return;

            if (_lines.Columns[e.ColumnIndex].Name == "Product") ApplyProduct(e.RowIndex);
            RecalculateRow(e.RowIndex);
            UpdateTotals();
        };

        card.Controls.Add(_lines);
        return card;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 92, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var save = Ui.PrimaryButton("保存", 100);
        save.Click += (_, _) => Save();

        var submit = Ui.NormalButton("提出済にする", 120);
        submit.Click += (_, _) => ChangeStatus(() => _session.SalesQuote.Submit(_session.CurrentUser, _quote.SalesQuotationId), "提出済にしました。");

        var accept = Ui.NormalButton("受注する", 100);
        accept.Click += (_, _) => Accept();

        var lose = Ui.NormalButton("失注にする", 110);
        lose.Click += (_, _) => Lose();

        var reset = Ui.NormalButton("判断を取消", 110);
        reset.Click += (_, _) => ChangeStatus(() => _session.SalesQuote.ResetDecision(_session.CurrentUser, _quote.SalesQuotationId), "提出済に戻しました。");

        var order = Ui.NormalButton("発注を作成", 110);
        order.Click += (_, _) => CreateOrders();

        var invoice = Ui.NormalButton("請求書を作成", 120);
        invoice.Click += (_, _) => CreateInvoice();

        var close = Ui.NormalButton("閉じる", 90);
        close.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        if (_readOnly)
            flow.Controls.AddRange(new Control[] { accept, lose, reset, order, invoice, close });
        else
            flow.Controls.AddRange(new Control[] { save, submit, accept, lose, reset, order, invoice, close });
        bottom.Controls.Add(flow);

        _totals.Location = new Point(0, 8);
        _margin.Location = new Point(0, 34);
        var right = new Panel { Dock = DockStyle.Right, Width = 560, BackColor = Ui.Surface };
        right.Controls.Add(_totals);
        right.Controls.Add(_margin);
        bottom.Controls.Add(right);

        // 最小幅 (1100) ではボタンと合計表示が並びきらないため、そのときは合計表示を下の行へ回す
        G5aLayout.StackBottom(bottom, flow, right, 92, 52, 8);

        return bottom;
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    private void LoadMasters()
    {
        _partners = _session.Master.ListPartners();
        _products = _session.Product.ListProducts();
        _taxes = _session.Master.ListTaxClasses();

        foreach (var p in _partners) _partner.Items.Add(p);
        foreach (var d in _session.Master.ListDepartments()) _dept.Items.Add(d);

        var productCol = (DataGridViewComboBoxColumn)_lines.Columns["Product"]!;
        productCol.Items.Add("");
        foreach (var p in _products) productCol.Items.Add(p.ProductCode + " " + p.ProductName);

        var taxCol = (DataGridViewComboBoxColumn)_lines.Columns["Tax"]!;
        foreach (var t in _taxes) taxCol.Items.Add(t.TaxCode + " " + t.TaxName);

        var supplierCol = (DataGridViewComboBoxColumn)_lines.Columns["Supplier"]!;
        supplierCol.Items.Add("");
        foreach (var p in _partners) supplierCol.Items.Add(p.PartnerCode + " " + p.PartnerName);
    }

    private void LoadQuote()
    {
        _loading = true;

        _quoteNo.Text = string.IsNullOrEmpty(_quote.QuoteNo) ? "(保存時に採番)" : _quote.QuoteNo;
        _status.Text = _quote.StatusName;
        _status.ForeColor = _quote.Status switch
        {
            Codes.SqAccepted => Ui.Accent,
            Codes.SqLost or Codes.SqCanceled => Ui.TextSub,
            Codes.SqSubmitted => Ui.Warning,
            _ => Ui.TextMain,
        };

        _partner.SelectedItem = _partners.FirstOrDefault(p => p.PartnerCode == _quote.PartnerCode);
        foreach (var item in _dept.Items)
            if (item is Department d && d.DeptCode == _quote.DeptCode) _dept.SelectedItem = item;

        _title.Text = _quote.Title;
        _date.Value = _quote.QuoteDate;
        _expiry.Value = _quote.ExpiryDate ?? _quote.QuoteDate.AddDays(30);
        _delivery.Value = _quote.DeliveryDate ?? _quote.QuoteDate.AddDays(14);
        _place.Text = _quote.DeliveryPlace ?? "";
        _terms.Text = _quote.PaymentTerms ?? "";
        _remarks.Text = _quote.Remarks ?? "";

        foreach (var c in new Control[] { _partner, _dept, _title, _date, _expiry, _delivery, _place, _terms, _remarks })
            c.Enabled = !_readOnly;

        _lines.Rows.Clear();
        foreach (var l in _quote.Lines) AddRow(l);

        if (_quote.SalesQuotationId != 0)
        {
            var (orders, invoices) = _session.SalesQuote.ListLinked(_quote.SalesQuotationId);
            var parts = new List<string>();
            if (orders.Count > 0) parts.Add("発注 " + string.Join(", ", orders.Select(o => o.No)));
            if (invoices.Count > 0) parts.Add("請求 " + string.Join(", ", invoices.Select(i => i.No)));
            _linked.Text = parts.Count == 0 ? "" : "展開済み : " + string.Join("   ", parts);
        }

        _loading = false;
        RecalculateAll();
    }

    private void AddRow(SalesQuotationLine l)
    {
        var product = _products.FirstOrDefault(p => p.ProductCode == l.ProductCode);
        var tax = _taxes.FirstOrDefault(t => t.TaxCode == l.TaxCode);
        var supplier = _partners.FirstOrDefault(p => p.PartnerCode == l.SupplierPartnerCode);

        _lines.Rows.Add(
            product is null ? "" : product.ProductCode + " " + product.ProductName,
            l.ItemName, l.Spec ?? "", l.Quantity, l.UnitName ?? "",
            l.UnitPrice, l.Amount,
            tax is null ? "" : tax.TaxCode + " " + tax.TaxName,
            supplier is null ? "" : supplier.PartnerCode + " " + supplier.PartnerName,
            l.CostUnitPrice, l.CostAmount, l.GrossProfit, $"{l.MarginRate:0.#}%", l.Remarks ?? "");
    }

    /*================================================================
     * 明細の計算
     *==============================================================*/

    /// <summary>商品を選んだときに、売価・原価・仕入先・税区分を商品マスタから入れる。</summary>
    private void ApplyProduct(int rowIndex)
    {
        var row = _lines.Rows[rowIndex];
        var code = CodeOf(row.Cells["Product"].Value as string);
        if (code is null) return;

        var dept = (_dept.SelectedItem as Department)?.DeptCode ?? _session.CurrentUser.DeptCode;

        try
        {
            var qty = ParseDecimal(row.Cells["Qty"].Value?.ToString());
            var line = _session.SalesQuote.BuildLine(code, qty <= 0 ? 1m : qty, dept);

            _loading = true;
            row.Cells["Item"].Value = line.ItemName;
            row.Cells["Spec"].Value = line.Spec ?? "";
            row.Cells["Qty"].Value = line.Quantity;
            row.Cells["Unit"].Value = line.UnitName ?? "";
            row.Cells["Price"].Value = line.UnitPrice;
            row.Cells["CostPrice"].Value = line.CostUnitPrice;

            var tax = _taxes.FirstOrDefault(t => t.TaxCode == line.TaxCode);
            if (tax is not null) row.Cells["Tax"].Value = tax.TaxCode + " " + tax.TaxName;

            var supplier = _partners.FirstOrDefault(p => p.PartnerCode == line.SupplierPartnerCode);
            row.Cells["Supplier"].Value = supplier is null ? "" : supplier.PartnerCode + " " + supplier.PartnerName;
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
        finally
        {
            _loading = false;
        }
    }

    private void RecalculateRow(int rowIndex)
    {
        var row = _lines.Rows[rowIndex];
        if (row.IsNewRow) return;

        var qty = ParseDecimal(row.Cells["Qty"].Value?.ToString());
        var price = ParseDecimal(row.Cells["Price"].Value?.ToString());
        var cost = ParseDecimal(row.Cells["CostPrice"].Value?.ToString());

        var amount = Math.Round(qty * price, 0, MidpointRounding.AwayFromZero);
        var costAmount = Math.Round(qty * cost, 0, MidpointRounding.AwayFromZero);

        // 画面では税込どうしの差で概算を出す。正確な粗利は保存時に税抜で計算し直す
        var profit = amount - costAmount;
        var rate = amount == 0m ? 0m : Math.Round(profit * 100m / amount, 1, MidpointRounding.AwayFromZero);

        row.Cells["Amount"].Value = amount;
        row.Cells["CostAmount"].Value = costAmount;
        row.Cells["Profit"].Value = profit;
        row.Cells["Rate"].Value = $"{rate:0.#}%";
        row.Cells["Profit"].Style.ForeColor = profit < 0 ? Ui.Danger : Ui.TextMain;
    }

    private void RecalculateAll()
    {
        for (var i = 0; i < _lines.Rows.Count; i++) RecalculateRow(i);
        UpdateTotals();
    }

    private void UpdateTotals()
    {
        decimal amount = 0m, cost = 0m;

        foreach (DataGridViewRow r in _lines.Rows)
        {
            if (r.IsNewRow) continue;
            amount += r.Cells["Amount"].Value as decimal? ?? 0m;
            cost += r.Cells["CostAmount"].Value as decimal? ?? 0m;
        }

        var profit = amount - cost;
        var rate = amount == 0m ? 0m : Math.Round(profit * 100m / amount, 1, MidpointRounding.AwayFromZero);

        _totals.Text = $"売価合計 {amount:N0} 円 (税込)   原価合計 {cost:N0} 円 (税込)";
        _margin.Text = $"粗利 (税込ベースの概算) {profit:N0} 円   粗利率 {rate:0.#}%"
            + (_quote.SalesQuotationId == 0 ? "" : $"   ※ 保存済みの税抜粗利 {_quote.GrossProfit:N0} 円");
        _margin.ForeColor = profit < 0 ? Ui.Danger : Ui.PrimaryDark;
    }

    private static string? CodeOf(string? display) =>
        string.IsNullOrWhiteSpace(display) ? null : display.Split(' ')[0];

    private static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;

    /*================================================================
     * 保存と状態変更
     *==============================================================*/

    private bool CollectInto(SalesQuotation q)
    {
        if (_partner.SelectedItem is not Partner partner)
        {
            Ui.Warn(this, "得意先を選択してください。");
            return false;
        }

        q.PartnerCode = partner.PartnerCode;
        q.PartnerName = partner.PartnerName;
        q.DeptCode = (_dept.SelectedItem as Department)?.DeptCode ?? _session.CurrentUser.DeptCode;
        q.Title = _title.Text.Trim();
        q.QuoteDate = _date.Value.Date;
        q.ExpiryDate = _expiry.Value.Date;
        q.DeliveryDate = _delivery.Value.Date;
        q.DeliveryPlace = Blank(_place.Text);
        q.PaymentTerms = Blank(_terms.Text);
        q.Remarks = Blank(_remarks.Text);

        q.Lines.Clear();
        var no = 1;

        foreach (DataGridViewRow r in _lines.Rows)
        {
            if (r.IsNewRow) continue;

            var item = r.Cells["Item"].Value?.ToString()?.Trim();
            if (string.IsNullOrWhiteSpace(item)) continue;

            var taxCode = CodeOf(r.Cells["Tax"].Value as string);
            if (taxCode is null)
            {
                Ui.Warn(this, $"明細 {no} の税区分を選択してください。");
                return false;
            }

            q.Lines.Add(new SalesQuotationLine
            {
                LineNo = no++,
                ProductCode = CodeOf(r.Cells["Product"].Value as string),
                ItemName = item,
                Spec = Blank(r.Cells["Spec"].Value?.ToString()),
                Quantity = ParseDecimal(r.Cells["Qty"].Value?.ToString()) is var qty && qty > 0 ? qty : 1m,
                UnitName = Blank(r.Cells["Unit"].Value?.ToString()),
                UnitPrice = ParseDecimal(r.Cells["Price"].Value?.ToString()),
                TaxCode = taxCode,
                SupplierPartnerCode = CodeOf(r.Cells["Supplier"].Value as string),
                CostUnitPrice = ParseDecimal(r.Cells["CostPrice"].Value?.ToString()),
                AccountCode = ResolveAccount(CodeOf(r.Cells["Product"].Value as string)),
                DeptCode = q.DeptCode,
                Remarks = Blank(r.Cells["Remarks"].Value?.ToString()),
            });
        }

        return true;
    }

    private string ResolveAccount(string? productCode)
    {
        if (productCode is not null &&
            _products.FirstOrDefault(p => p.ProductCode == productCode) is { } p)
        {
            return p.SalesAccountCode;
        }
        return _session.Master.GetConfig(Codes.CfgAccSales, "4120");
    }

    private void Save()
    {
        try
        {
            if (!CollectInto(_quote)) return;

            var issues = _session.SalesQuote.Validate(_quote);
            if (issues.Any(i => i.IsError))
            {
                Ui.Warn(this, string.Join(Environment.NewLine,
                    issues.Where(i => i.IsError).Select(i => $"[{i.Target}] {i.Message}")));
                return;
            }

            var warnings = issues.Where(i => !i.IsError).ToList();
            if (warnings.Count > 0 && !Ui.Confirm(this,
                string.Join(Environment.NewLine, warnings.Select(i => $"[{i.Target}] {i.Message}"))
                + Environment.NewLine + Environment.NewLine + "このまま保存しますか?"))
            {
                return;
            }

            Ui.Busy(this, () => _session.SalesQuote.Save(_session.CurrentUser, _quote));

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void ChangeStatus(Action action, string message)
    {
        if (_quote.SalesQuotationId == 0)
        {
            Ui.Warn(this, "先に見積を保存してください。");
            return;
        }

        try
        {
            Ui.Busy(this, action);
            Ui.Info(this, message);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void Accept()
    {
        if (_quote.SalesQuotationId == 0) { Ui.Warn(this, "先に見積を保存してください。"); return; }

        var note = Prompt("受注のメモ (有効期限切れの場合は理由が必要です)", "");
        if (note is null) return;

        ChangeStatus(() => _session.SalesQuote.Accept(_session.CurrentUser, _quote.SalesQuotationId, note),
            "受注にしました。発注・請求へ展開できます。");
    }

    private void Lose()
    {
        if (_quote.SalesQuotationId == 0) { Ui.Warn(this, "先に見積を保存してください。"); return; }

        var reason = Prompt("失注の理由を入力してください", "");
        if (string.IsNullOrWhiteSpace(reason)) return;

        ChangeStatus(() => _session.SalesQuote.Lose(_session.CurrentUser, _quote.SalesQuotationId, reason),
            "失注にしました。");
    }

    /*================================================================
     * 発注・請求への展開
     *==============================================================*/

    private void CreateOrders()
    {
        if (_quote.SalesQuotationId == 0) { Ui.Warn(this, "先に見積を保存してください。"); return; }

        try
        {
            var orders = Ui.BusyResult(this, () => _session.SalesQuote.BuildOrders(_quote.SalesQuotationId));

            var summary = string.Join(Environment.NewLine, orders.Select(o =>
                $"　{o.PartnerName} : 明細 {o.Lines.Count} 件 / {o.Lines.Sum(l => l.Quantity * l.UnitPrice):N0} 円"));

            if (!Ui.Confirm(this,
                $"仕入先ごとに {orders.Count} 件の発注 (未発注) を作成します。" + Environment.NewLine + Environment.NewLine
                + summary + Environment.NewLine + Environment.NewLine
                + "作成後、発注管理の画面で内容を確認して確定してください。よろしいですか?"))
            {
                return;
            }

            var created = new List<string>();
            Ui.Busy(this, () =>
            {
                foreach (var o in orders)
                {
                    _session.Order.Save(_session.CurrentUser, o);
                    created.Add(o.OrderNo);
                }
            });

            Ui.Info(this, "発注を作成しました。" + Environment.NewLine + string.Join(Environment.NewLine, created));
            LoadQuote();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void CreateInvoice()
    {
        if (_quote.SalesQuotationId == 0) { Ui.Warn(this, "先に見積を保存してください。"); return; }

        try
        {
            var inv = Ui.BusyResult(this, () => _session.SalesQuote.BuildInvoice(_quote.SalesQuotationId));

            if (!Ui.Confirm(this,
                $"この見積から請求書 (未発行) を作成します。" + Environment.NewLine
                + $"　得意先 : {inv.PartnerName}" + Environment.NewLine
                + $"　明細   : {inv.Lines.Count} 件" + Environment.NewLine
                + $"　入金期日 : {inv.DueDate:yyyy/MM/dd}" + Environment.NewLine + Environment.NewLine
                + "よろしいですか?"))
            {
                return;
            }

            var id = 0;
            Ui.Busy(this, () => id = _session.Invoice.Save(_session.CurrentUser, inv));

            var saved = _session.Invoice.Get(id);
            Ui.Info(this, $"請求書 {saved?.InvoiceNo} を作成しました。"
                + Environment.NewLine + "請求業務の画面で内容を確認して発行してください。");
            LoadQuote();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    /*================================================================
     * 補助
     *==============================================================*/

    private string? Prompt(string message, string initial)
    {
        using var dlg = new Form
        {
            Text = "入力",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            Size = new Size(520, 190),
            BackColor = Ui.Surface,
            Font = Ui.FontBase,
        };

        var label = new Label { Text = message, AutoSize = true, Location = new Point(16, 16), Font = Ui.FontBase };
        var text = Ui.Text(460);
        text.Location = new Point(16, 46);
        text.Text = initial;

        var ok = Ui.PrimaryButton("OK", 100);
        ok.Location = new Point(270, 96);
        ok.DialogResult = DialogResult.OK;

        var cancel = Ui.NormalButton("キャンセル", 100);
        cancel.Location = new Point(380, 96);
        cancel.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[] { label, text, ok, cancel });
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;

        return dlg.ShowDialog(this) == DialogResult.OK ? text.Text.Trim() : null;
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
