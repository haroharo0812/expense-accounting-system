using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 店頭売上の登録。
///
/// 売価は商品マスタの標準売価を初期値にするが、必ず直せるようにしてある。
/// 値引きして売ることのほうが多く、標準売価のまま記録すると
/// 粗利が実際より大きく出る。
/// </summary>
public sealed class StoreSaleForm : Form
{
    private readonly Session _session;

    private readonly ComboBox _store = Ui.Combo(260);
    private readonly ComboBox _product = Ui.Combo(360);
    private readonly TextBox _qty = Ui.Text(120);
    private readonly TextBox _price = Ui.Text(140);
    private readonly DateTimePicker _date = Ui.DatePicker();
    private readonly TextBox _remarks = Ui.Text(420);

    private readonly Label _stockNote = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly Label _profit = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };

    private List<Store> _stores = new();
    private List<Product> _products = new();
    private StoreStock? _stock;

    public StoreSaleForm(Session session)
    {
        _session = session;

        Text = "店頭売上の登録";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(760, 400);
        MinimumSize = new Size(720, 380);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        Controls.Add(BuildBody());
        Controls.Add(BuildBottom());
        Controls.Add(Ui.PageHeader("店頭売上の登録",
            "売価は実際に売れた値を入れてください。値引きしたぶんは粗利と消化率にそのまま出ます。"));

        LoadMasters();
        Recalculate();
    }

    private Panel BuildBody()
    {
        var body = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(16) };

        var y = 14;
        Add(body, Ui.Caption("店舗"), 16, y + 4);
        _store.SelectedIndexChanged += (_, _) => LoadStock();
        Add(body, _store, 120, y);
        Add(body, Ui.Caption("日付"), 420, y + 4);
        Add(body, _date, 480, y);
        y += 36;

        Add(body, Ui.Caption("商品"), 16, y + 4);
        _product.SelectedIndexChanged += (_, _) => LoadStock();
        Add(body, _product, 120, y);
        y += 36;

        Add(body, Ui.Caption("販売数"), 16, y + 4);
        _qty.TextAlign = HorizontalAlignment.Right;
        _qty.Text = "1";
        _qty.TextChanged += (_, _) => Recalculate();
        Add(body, _qty, 120, y);
        Add(body, _stockNote, 260, y + 5);
        y += 36;

        Add(body, Ui.Caption("売価 (1 点)"), 16, y + 4);
        _price.TextAlign = HorizontalAlignment.Right;
        _price.TextChanged += (_, _) => Recalculate();
        Add(body, _price, 120, y);
        Add(body, _profit, 280, y + 5);
        y += 36;

        Add(body, Ui.Caption("備考"), 16, y + 4);
        Add(body, _remarks, 120, y);

        return body;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 60, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var run = Ui.PrimaryButton("登録", 100);
        run.Click += (_, _) => Save();

        var cancel = Ui.NormalButton("閉じる", 90);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { run, cancel });
        bottom.Controls.Add(flow);

        return bottom;
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    /*================================================================
     * 表示
     *==============================================================*/

    private void LoadMasters()
    {
        _stores = _session.Spa.ListStores();
        _products = _session.Product.ListProducts();

        foreach (var s in _stores) _store.Items.Add($"{s.StoreCode} {s.StoreName}");
        if (_stores.Count > 0) _store.SelectedIndex = 0;

        foreach (var p in _products) _product.Items.Add($"{p.ProductCode} {p.ProductName}");
        if (_products.Count > 0) _product.SelectedIndex = 0;
    }

    private string? StoreCode() =>
        _store.SelectedIndex >= 0 && _store.SelectedIndex < _stores.Count
            ? _stores[_store.SelectedIndex].StoreCode : null;

    private Product? SelectedProduct() =>
        _product.SelectedIndex >= 0 && _product.SelectedIndex < _products.Count
            ? _products[_product.SelectedIndex] : null;

    private void LoadStock()
    {
        var store = StoreCode();
        var product = SelectedProduct();
        if (store is null || product is null) { _stockNote.Text = ""; return; }

        _stock = _session.Spa.ListStoreStock(store, product.ProductCode).FirstOrDefault();

        _stockNote.Text = _stock is null
            ? "この店の在庫 : 0"
            : $"この店の在庫 : {_stock.Quantity:N0} (原価 {_stock.UnitCost:N2})";

        // 売価は標準売価を初期値にする。あくまで初期値で、直せる
        if (_price.Text.Trim().Length == 0 || _price.Tag as string != product.ProductCode)
        {
            _price.Text = product.StandardPrice.ToString("0");
            _price.Tag = product.ProductCode;
        }

        Recalculate();
    }

    private void Recalculate()
    {
        if (!decimal.TryParse(_qty.Text, out var qty) || !decimal.TryParse(_price.Text, out var price))
        {
            _profit.Text = "";
            return;
        }

        var cost = (_stock?.UnitCost ?? 0) * qty;
        var sales = price * qty;

        _profit.Text = $"売上 {Ui.Yen(sales)} − 原価 {Ui.Yen(cost)} = 粗利 {Ui.Yen(sales - cost)}";
        _profit.ForeColor = sales - cost < 0 ? Ui.Danger : Ui.PrimaryDark;
    }

    private void Save()
    {
        var store = StoreCode();
        var product = SelectedProduct();

        if (store is null) { Ui.Warn(this, "店舗を選んでください。"); return; }
        if (product is null) { Ui.Warn(this, "商品を選んでください。"); return; }

        if (!decimal.TryParse(_qty.Text, out var qty) || !decimal.TryParse(_price.Text, out var price))
        {
            Ui.Warn(this, "販売数と売価は数字で入力してください。");
            return;
        }

        try
        {
            Ui.Busy(this, () => _session.Spa.RegisterSale(
                _session.CurrentUser, store, product.ProductCode, qty, price, _date.Value.Date,
                _remarks.Text.Trim().Length == 0 ? null : _remarks.Text.Trim()));
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        DialogResult = DialogResult.OK;
        Close();
    }
}
