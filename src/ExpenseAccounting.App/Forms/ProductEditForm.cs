using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 商品の登録・編集。
/// 「基本情報」「仕入先」「構成品」の 3 タブ。
/// セット品・加工品を選ぶと構成品タブが有効になり、原価は構成品から積み上げる。
/// </summary>
public sealed class ProductEditForm : Form
{
    private readonly Session _session;
    private readonly Product _product;
    private readonly bool _isNew;

    private readonly TextBox _code = Ui.Text(140);
    private readonly TextBox _name = Ui.Text(320);
    private readonly TextBox _kana = Ui.Text(240);
    private readonly ComboBox _type = Ui.Combo(140);
    private readonly TextBox _category = Ui.Text(180);
    private readonly TextBox _spec = Ui.Text(320);
    private readonly TextBox _unit = Ui.Text(80);
    private readonly TextBox _price = Ui.Text(120);
    private readonly TextBox _cost = Ui.Text(120);
    private readonly TextBox _processing = Ui.Text(120);
    private readonly ComboBox _salesTax = Ui.Combo(200);
    private readonly ComboBox _purchaseTax = Ui.Combo(200);
    private readonly ComboBox _salesAccount = Ui.Combo(240);
    private readonly ComboBox _purchaseAccount = Ui.Combo(240);
    private readonly TextBox _order = Ui.Text(80);
    private readonly TextBox _remarks = Ui.Text(520);
    private readonly CheckBox _active = new() { Text = "有効", AutoSize = true, Font = Ui.FontBase, Checked = true };

    private readonly DataGridView _suppliers = Ui.Grid();
    private readonly DataGridView _components = Ui.Grid();
    private readonly Label _marginInfo = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };
    private readonly Label _costInfo = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Font = Ui.FontBase };
    private readonly TabPage _componentPage;

    private List<Partner> _partners = new();
    private List<Product> _allProducts = new();

    public ProductEditForm(Session session, Product product, bool isNew)
    {
        _session = session;
        _product = product;
        _isNew = isNew;

        Text = isNew ? "商品の登録" : $"商品の編集 - {product.ProductCode} {product.ProductName}";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(1080, 720);
        MinimumSize = new Size(900, 620);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        _componentPage = BuildComponentPage();

        // Dock=Fill は先に追加する (後から足したものが先にドッキングされるため)
        _tabs.TabPages.Add(BuildBasicPage());
        _tabs.TabPages.Add(BuildSupplierPage());
        _tabs.TabPages.Add(_componentPage);
        Controls.Add(_tabs);
        Controls.Add(BuildBottom());
        Controls.Add(Ui.PageHeader(isNew ? "商品の登録" : "商品の編集",
            "セット品・加工品は「構成品」タブで中身を登録すると、原価を積み上げて計算できます。"));

        LoadMasters();
        LoadProduct();
    }

    /*================================================================
     * 画面の組み立て
     *==============================================================*/

    private TabPage BuildBasicPage()
    {
        var page = new TabPage("基本情報") { BackColor = Ui.Surface, Padding = new Padding(12) };
        var card = Ui.Card();
        card.Dock = DockStyle.Fill;

        var y = 14;
        Add(card, Ui.Caption("商品コード"), 20, y + 4);
        _code.Enabled = _isNew;
        Add(card, _code, 130, y);
        Add(card, Ui.Caption("種別"), 300, y + 4);
        _type.FormattingEnabled = true;
        _type.Items.AddRange(new object[] { Codes.ProductSingle, Codes.ProductSet, Codes.ProductProcessed });
        _type.Format += (s, e) => e.Value = Codes.ProductTypeName((string)e.ListItem!);
        _type.SelectedIndexChanged += (_, _) => UpdateTypeState();
        Add(card, _type, 360, y);
        Add(card, _active, 530, y + 4);
        y += 34;

        Add(card, Ui.Caption("商品名"), 20, y + 4);
        Add(card, _name, 130, y);
        y += 34;

        Add(card, Ui.Caption("カナ"), 20, y + 4);
        Add(card, _kana, 130, y);
        Add(card, Ui.Caption("分類"), 400, y + 4);
        Add(card, _category, 450, y);
        y += 34;

        Add(card, Ui.Caption("規格・型番"), 20, y + 4);
        Add(card, _spec, 130, y);
        Add(card, Ui.Caption("単位"), 470, y + 4);
        Add(card, _unit, 520, y);
        y += 34;

        Add(card, Rule(), 20, y); y += 14;

        Add(card, Ui.Caption("標準売価 (税込)"), 20, y + 4);
        _price.TextAlign = HorizontalAlignment.Right;
        _price.TextChanged += (_, _) => UpdateMargin();
        Add(card, _price, 130, y);

        Add(card, Ui.Caption("標準原価 (税込)"), 280, y + 4);
        _cost.TextAlign = HorizontalAlignment.Right;
        _cost.TextChanged += (_, _) => UpdateMargin();
        Add(card, _cost, 390, y);

        Add(card, Ui.Caption("加工費 (税込)"), 540, y + 4);
        _processing.TextAlign = HorizontalAlignment.Right;
        _processing.TextChanged += (_, _) => UpdateMargin();
        Add(card, _processing, 640, y);
        y += 30;

        _marginInfo.Location = new Point(130, y);
        card.Controls.Add(_marginInfo);
        y += 24;
        _costInfo.Location = new Point(130, y);
        card.Controls.Add(_costInfo);
        y += 26;

        Add(card, Rule(), 20, y); y += 14;

        Add(card, Ui.Caption("売上の税区分"), 20, y + 4);
        Add(card, _salesTax, 130, y);
        Add(card, Ui.Caption("仕入の税区分"), 360, y + 4);
        Add(card, _purchaseTax, 470, y);
        y += 34;

        Add(card, Ui.Caption("売上科目"), 20, y + 4);
        Add(card, _salesAccount, 130, y);
        Add(card, Ui.Caption("仕入科目"), 400, y + 4);
        Add(card, _purchaseAccount, 470, y);
        y += 34;

        Add(card, Ui.Caption("表示順"), 20, y + 4);
        _order.TextAlign = HorizontalAlignment.Right;
        Add(card, _order, 130, y);
        y += 34;

        Add(card, Ui.Caption("備考"), 20, y + 4);
        Add(card, _remarks, 130, y);

        page.Controls.Add(card);
        return page;
    }

    private TabPage BuildSupplierPage()
    {
        var page = new TabPage("仕入先") { BackColor = Ui.Surface, Padding = new Padding(12) };

        var card = Ui.Card("この商品を仕入れられる取引先 (複数登録できます)");
        card.Dock = DockStyle.Fill;

        var partnerCol = new DataGridViewComboBoxColumn
        {
            Name = "Partner", HeaderText = "仕入先", Width = 200,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };

        _suppliers.Columns.AddRange(
            partnerCol,
            Ui.Col("ItemNo", "先方品番", 130),
            Ui.MoneyCol("Price", "仕入単価 (税込)", 124),
            Ui.Col("MinQty", "最低数量", 80, rightAlign: true),
            Ui.Col("Lead", "納期(日)", 76, rightAlign: true),
            Ui.Col("Priority", "優先順位", 88, rightAlign: true),
            new DataGridViewCheckBoxColumn { Name = "Primary", HeaderText = "既定", Width = 54 },
            new DataGridViewCheckBoxColumn { Name = "Active", HeaderText = "有効", Width = 54 },
            Ui.Col("Remarks", "備考", 240));

        foreach (DataGridViewColumn c in _suppliers.Columns) c.ReadOnly = false;
        _suppliers.AllowUserToAddRows = true;
        _suppliers.AllowUserToDeleteRows = true;
        _suppliers.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
        _suppliers.DataError += (_, e) => e.ThrowException = false;
        _suppliers.CellValueChanged += (_, e) =>
        {
            if (e.RowIndex < 0) return;
            // 既定の仕入先は 1 件だけ
            if (_suppliers.Columns[e.ColumnIndex].Name == "Primary" &&
                _suppliers.Rows[e.RowIndex].Cells["Primary"].Value is true)
            {
                foreach (DataGridViewRow r in _suppliers.Rows)
                    if (r.Index != e.RowIndex && !r.IsNewRow) r.Cells["Primary"].Value = false;
            }
            UpdateMargin();
        };
        _suppliers.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_suppliers.IsCurrentCellDirty) _suppliers.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };

        card.Controls.Add(_suppliers);

        var note = new Panel { Dock = DockStyle.Bottom, Height = 44, BackColor = Ui.Surface };
        note.Controls.Add(new Label
        {
            Text = "優先順位は小さいほど先に使います。「既定」の仕入先は販売見積で自動的に選ばれます。",
            Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true, Location = new Point(4, 14),
        });

        page.Controls.Add(card);
        page.Controls.Add(note);
        return page;
    }

    private TabPage BuildComponentPage()
    {
        var page = new TabPage("構成品") { BackColor = Ui.Surface, Padding = new Padding(12) };

        var card = Ui.Card("セット品・加工品の中身 (子商品と数量)");
        card.Dock = DockStyle.Fill;

        var childCol = new DataGridViewComboBoxColumn
        {
            Name = "Child", HeaderText = "構成品", Width = 280,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };

        _components.Columns.AddRange(
            childCol,
            Ui.Col("Qty", "数量", 90, rightAlign: true),
            Ui.Col("Unit", "単位", 60),
            Ui.MoneyCol("UnitCost", "単位原価 (税込)", 124),
            Ui.MoneyCol("Amount", "金額", 120),
            Ui.Col("Remarks", "備考", 260));

        _components.Columns["Unit"]!.ReadOnly = true;
        _components.Columns["UnitCost"]!.ReadOnly = true;
        _components.Columns["Amount"]!.ReadOnly = true;
        _components.AllowUserToAddRows = true;
        _components.AllowUserToDeleteRows = true;
        _components.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
        _components.DataError += (_, e) => e.ThrowException = false;
        _components.CellValueChanged += (_, e) => { if (e.RowIndex >= 0) RecalculateComponents(); };
        _components.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_components.IsCurrentCellDirty) _components.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };

        card.Controls.Add(_components);

        var note = new Panel { Dock = DockStyle.Bottom, Height = 44, BackColor = Ui.Surface };
        note.Controls.Add(new Label
        {
            Text = "構成品の原価を積み上げ、加工費を足したものがこの商品の原価になります (基本情報タブに反映)。",
            Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true, Location = new Point(4, 14),
        });

        page.Controls.Add(card);
        page.Controls.Add(note);
        return page;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Ui.Surface, Padding = new Padding(12, 10, 12, 0) };

        var save = Ui.PrimaryButton("保存", 110);
        save.Click += (_, _) => Save();

        var applyCost = Ui.NormalButton("構成から原価を反映", 160);
        applyCost.Click += (_, _) => ApplyComponentCost();

        var close = Ui.NormalButton("閉じる", 90);
        close.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { applyCost, save, close });
        bottom.Controls.Add(flow);
        return bottom;
    }

    /// <summary>
    /// 区切り線。C# 版の不具合を修正: Ui.Separator() (Dock = Top) を位置指定で置いていたため、
    /// 線がカードの上端に寄ってしまい、意図した位置 (金額欄の上下) に出なかった。
    /// </summary>
    private static Panel Rule() => new() { Size = new Size(760, 1), BackColor = Ui.Border };

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    /*================================================================
     * マスタの読み込み
     *==============================================================*/

    private void LoadMasters()
    {
        _partners = _session.Master.ListPartners();
        _allProducts = _session.Product.ListProducts(activeOnly: false);

        var partnerCol = (DataGridViewComboBoxColumn)_suppliers.Columns["Partner"]!;
        partnerCol.Items.Clear();
        foreach (var p in _partners) partnerCol.Items.Add(p.PartnerCode + " " + p.PartnerName);

        var childCol = (DataGridViewComboBoxColumn)_components.Columns["Child"]!;
        childCol.Items.Clear();
        foreach (var p in _allProducts.Where(p => p.ProductCode != _product.ProductCode))
            childCol.Items.Add(p.ProductCode + " " + p.ProductName);

        foreach (var t in _session.Master.ListTaxClasses())
        {
            _salesTax.Items.Add(t);
            _purchaseTax.Items.Add(t);
        }

        foreach (var a in _session.Master.ListAccounts().Where(a => a.IsActive))
        {
            _salesAccount.Items.Add(a);
            _purchaseAccount.Items.Add(a);
        }
    }

    private void LoadProduct()
    {
        _code.Text = _product.ProductCode;
        _name.Text = _product.ProductName;
        _kana.Text = _product.ProductKana ?? "";
        _type.SelectedItem = _product.ProductType;
        if (_type.SelectedIndex < 0) _type.SelectedIndex = 0;
        _category.Text = _product.CategoryName ?? "";
        _spec.Text = _product.Spec ?? "";
        _unit.Text = _product.UnitName ?? "";
        _price.Text = ((long)_product.StandardPrice).ToString("N0");
        _cost.Text = ((long)_product.StandardCost).ToString("N0");
        _processing.Text = ((long)_product.ProcessingCost).ToString("N0");
        _order.Text = _product.DisplayOrder.ToString();
        _remarks.Text = _product.Remarks ?? "";
        _active.Checked = _product.IsActive;

        SelectByCode(_salesTax, t => ((TaxClass)t).TaxCode, _product.TaxCode);
        SelectByCode(_purchaseTax, t => ((TaxClass)t).TaxCode, _product.PurchaseTaxCode);
        SelectByCode(_salesAccount, a => ((Account)a).AccountCode, _product.SalesAccountCode);
        SelectByCode(_purchaseAccount, a => ((Account)a).AccountCode, _product.PurchaseAccountCode);

        _suppliers.Rows.Clear();
        foreach (var s in _product.Suppliers)
        {
            var partner = _partners.FirstOrDefault(p => p.PartnerCode == s.PartnerCode);
            _suppliers.Rows.Add(
                partner is null ? "" : partner.PartnerCode + " " + partner.PartnerName,
                s.SupplierItemNo ?? "", s.PurchasePrice, s.MinOrderQty, s.LeadTimeDays,
                s.Priority, s.IsPrimary, s.IsActive, s.Remarks ?? "");
        }

        _components.Rows.Clear();
        foreach (var c in _product.Components)
        {
            var child = _allProducts.FirstOrDefault(p => p.ProductCode == c.ChildProductCode);
            _components.Rows.Add(
                child is null ? "" : child.ProductCode + " " + child.ProductName,
                c.Quantity, child?.UnitName ?? "", 0m, 0m, c.Remarks ?? "");
        }

        UpdateTypeState();
        RecalculateComponents();
    }

    private static void SelectByCode(ComboBox combo, Func<object, string> codeOf, string code)
    {
        foreach (var item in combo.Items)
        {
            if (string.Equals(codeOf(item), code, StringComparison.OrdinalIgnoreCase))
            {
                combo.SelectedItem = item;
                return;
            }
        }
        if (combo.Items.Count > 0) combo.SelectedIndex = 0;
    }

    /*================================================================
     * 計算と表示
     *==============================================================*/

    private string SelectedType => _type.SelectedItem as string ?? Codes.ProductSingle;

    private bool IsComposite => SelectedType is Codes.ProductSet or Codes.ProductProcessed;

    private void UpdateTypeState()
    {
        _componentPage.Text = IsComposite ? "構成品" : "構成品 (単品では使いません)";
        _components.Enabled = IsComposite;
        _processing.Enabled = IsComposite;
        _cost.ReadOnly = IsComposite && _components.Rows.Cast<DataGridViewRow>().Any(r => !r.IsNewRow);
        UpdateMargin();
    }

    private void RecalculateComponents()
    {
        var byCode = _allProducts.ToDictionary(p => p.ProductCode, StringComparer.OrdinalIgnoreCase);
        decimal total = 0m;

        foreach (DataGridViewRow r in _components.Rows)
        {
            if (r.IsNewRow) continue;

            var code = CodeOf(r.Cells["Child"].Value as string);
            if (code is null || !byCode.TryGetValue(code, out var child)) continue;

            var qty = ParseDecimal(r.Cells["Qty"].Value?.ToString());
            if (qty <= 0) qty = 1m;

            // 子がセット品なら、その子の積み上げ済み原価を使う
            var unitCost = child.IsComposite
                ? SafeCost(child.ProductCode, child.StandardCost)
                : child.StandardCost;

            r.Cells["Unit"].Value = child.UnitName ?? "";
            r.Cells["UnitCost"].Value = unitCost;
            r.Cells["Amount"].Value = qty * unitCost;
            total += qty * unitCost;
        }

        UpdateMargin(total);
    }

    private decimal SafeCost(string code, decimal fallback)
    {
        try { return _session.Product.CalculateCost(code).TotalCost; }
        catch (Exception) { return fallback; }
    }

    private void UpdateMargin() => UpdateMargin(null);

    private void UpdateMargin(decimal? componentCost)
    {
        var price = ParseDecimal(_price.Text);
        var processing = ParseDecimal(_processing.Text);

        var components = componentCost ?? _components.Rows.Cast<DataGridViewRow>()
            .Where(r => !r.IsNewRow && r.Cells["Amount"].Value is decimal)
            .Sum(r => (decimal)r.Cells["Amount"].Value!);

        var cost = IsComposite ? components + processing : ParseDecimal(_cost.Text);
        var margin = price - cost;
        var rate = price == 0m ? 0m : Math.Round(margin * 100m / price, 1, MidpointRounding.AwayFromZero);

        _marginInfo.Text = $"粗利 {margin:N0} 円 (粗利率 {rate:0.#}%)   ※ 税込どうしの目安";
        _marginInfo.ForeColor = margin < 0 ? Ui.Danger : Ui.PrimaryDark;

        _costInfo.Text = IsComposite
            ? $"原価 {cost:N0} 円 = 構成品 {components:N0} 円 + 加工費 {processing:N0} 円"
            : "";
    }

    private void ApplyComponentCost()
    {
        if (!IsComposite)
        {
            Ui.Warn(this, "単品には構成品がありません。標準原価を直接入力してください。");
            return;
        }

        RecalculateComponents();

        var components = _components.Rows.Cast<DataGridViewRow>()
            .Where(r => !r.IsNewRow && r.Cells["Amount"].Value is decimal)
            .Sum(r => (decimal)r.Cells["Amount"].Value!);

        _cost.ReadOnly = false;
        _cost.Text = ((long)(components + ParseDecimal(_processing.Text))).ToString("N0");
        UpdateMargin();
        Ui.Info(this, "構成品の積み上げ結果を標準原価に反映しました。");
    }

    private static string? CodeOf(string? display) =>
        string.IsNullOrWhiteSpace(display) ? null : display.Split(' ')[0];

    private static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;

    private static int ParseInt(string? s) =>
        int.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0;

    /*================================================================
     * 保存
     *==============================================================*/

    private void Save()
    {
        try
        {
            _product.ProductCode = _code.Text.Trim();
            _product.ProductName = _name.Text.Trim();
            _product.ProductKana = Blank(_kana.Text);
            _product.ProductType = SelectedType;
            _product.CategoryName = Blank(_category.Text);
            _product.Spec = Blank(_spec.Text);
            _product.UnitName = Blank(_unit.Text);
            _product.StandardPrice = ParseDecimal(_price.Text);
            _product.StandardCost = ParseDecimal(_cost.Text);
            _product.ProcessingCost = IsComposite ? ParseDecimal(_processing.Text) : 0m;
            _product.TaxCode = (_salesTax.SelectedItem as TaxClass)?.TaxCode ?? "";
            _product.PurchaseTaxCode = (_purchaseTax.SelectedItem as TaxClass)?.TaxCode ?? "";
            _product.SalesAccountCode = (_salesAccount.SelectedItem as Account)?.AccountCode ?? "";
            _product.PurchaseAccountCode = (_purchaseAccount.SelectedItem as Account)?.AccountCode ?? "";
            _product.DisplayOrder = ParseInt(_order.Text) is var o && o > 0 ? o : 100;
            _product.Remarks = Blank(_remarks.Text);
            _product.IsActive = _active.Checked;

            _product.Suppliers = CollectSuppliers();
            _product.Components = CollectComponents();

            var issues = _session.Product.Validate(_product, _isNew);
            var warnings = issues.Where(i => !i.IsError).ToList();
            if (issues.Any(i => i.IsError))
            {
                Ui.Warn(this, string.Join(Environment.NewLine,
                    issues.Where(i => i.IsError).Select(i => $"[{i.Target}] {i.Message}")));
                return;
            }

            if (warnings.Count > 0 && !Ui.Confirm(this,
                string.Join(Environment.NewLine, warnings.Select(i => $"[{i.Target}] {i.Message}"))
                + Environment.NewLine + Environment.NewLine + "このまま保存しますか?"))
            {
                return;
            }

            Ui.Busy(this, () => _session.Product.Save(_session.CurrentUser, _product, _isNew));

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private List<ProductSupplier> CollectSuppliers()
    {
        var list = new List<ProductSupplier>();

        foreach (DataGridViewRow r in _suppliers.Rows)
        {
            if (r.IsNewRow) continue;

            var code = CodeOf(r.Cells["Partner"].Value as string);
            if (code is null) continue;

            list.Add(new ProductSupplier
            {
                ProductCode = _product.ProductCode,
                PartnerCode = code,
                SupplierItemNo = Blank(r.Cells["ItemNo"].Value?.ToString()),
                PurchasePrice = ParseDecimal(r.Cells["Price"].Value?.ToString()),
                MinOrderQty = ParseDecimal(r.Cells["MinQty"].Value?.ToString()) is var q && q > 0 ? q : 1m,
                LeadTimeDays = ParseInt(r.Cells["Lead"].Value?.ToString()),
                Priority = ParseInt(r.Cells["Priority"].Value?.ToString()) is var p && p > 0 ? p : 100,
                IsPrimary = r.Cells["Primary"].Value is true,
                IsActive = r.Cells["Active"].Value is not false,
                Remarks = Blank(r.Cells["Remarks"].Value?.ToString()),
            });
        }

        // 既定が未指定なら、優先順位が最も高いものを既定にする
        if (list.Count > 0 && !list.Any(s => s.IsPrimary))
            list.OrderBy(s => s.Priority).First().IsPrimary = true;

        return list;
    }

    private List<ProductComponent> CollectComponents()
    {
        var list = new List<ProductComponent>();
        if (!IsComposite) return list;

        var no = 1;
        foreach (DataGridViewRow r in _components.Rows)
        {
            if (r.IsNewRow) continue;

            var code = CodeOf(r.Cells["Child"].Value as string);
            if (code is null) continue;

            list.Add(new ProductComponent
            {
                ParentProductCode = _product.ProductCode,
                LineNo = no++,
                ChildProductCode = code,
                Quantity = ParseDecimal(r.Cells["Qty"].Value?.ToString()) is var q && q > 0 ? q : 1m,
                Remarks = Blank(r.Cells["Remarks"].Value?.ToString()),
            });
        }

        return list;
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
