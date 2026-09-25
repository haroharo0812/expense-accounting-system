using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 店舗在庫を動かす。出荷・店舗間の移動・返品・棚卸調整を 1 つの画面で扱う。
///
/// 動かす種類によって要る項目が違うので、選んだ種類に合わせて出し入れする。
/// 項目を全部出したまま「使わない欄は空で」にすると、必ず誤入力が出る。
/// </summary>
public sealed class StoreMoveForm : Form
{
    private readonly Session _session;
    private string _moveType;

    private readonly ComboBox _type = Ui.Combo(160);
    private readonly ComboBox _from = Ui.Combo(240);
    private readonly ComboBox _to = Ui.Combo(240);
    private readonly ComboBox _product = Ui.Combo(360);
    private readonly TextBox _qty = Ui.Text(120);
    private readonly DateTimePicker _date = Ui.DatePicker();
    private readonly TextBox _reason = Ui.Text(420);

    private readonly Label _fromLabel = Ui.Caption("移動元");
    private readonly Label _toLabel = Ui.Caption("移動先");
    private readonly Label _qtyLabel = Ui.Caption("数量");
    private readonly Label _stockNote = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };

    private List<Store> _stores = new();
    private List<Product> _products = new();

    private static readonly (string Value, string Label)[] Types =
    {
        (Codes.SMoveShip,     "本部から出荷"),
        (Codes.SMoveTransfer, "店舗間の移動"),
        (Codes.SMoveReturn,   "本部へ返品"),
        (Codes.SMoveAdjust,   "棚卸調整"),
    };

    public StoreMoveForm(Session session, string moveType, string? storeCode)
    {
        _session = session;
        _moveType = moveType;

        Text = "店舗在庫を動かす";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(760, 420);
        MinimumSize = new Size(720, 400);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        Controls.Add(BuildBody());
        Controls.Add(BuildBottom());
        Controls.Add(Ui.PageHeader("店舗在庫を動かす",
            "出荷すると本部 (倉庫) の在庫が減り、その単価のまま店舗の在庫になります。"));

        LoadMasters(storeCode);
        ApplyType();
    }

    private Panel BuildBody()
    {
        var body = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(16) };

        foreach (var (_, label) in Types) _type.Items.Add(label);
        _type.SelectedIndex = Math.Max(0, Array.FindIndex(Types, t => t.Value == _moveType));
        _type.SelectedIndexChanged += (_, _) =>
        {
            _moveType = Types[_type.SelectedIndex].Value;
            ApplyType();
        };

        var y = 14;
        Add(body, Ui.Caption("動かす種類"), 16, y + 4);
        Add(body, _type, 130, y);
        Add(body, Ui.Caption("日付"), 340, y + 4);
        Add(body, _date, 400, y);
        y += 36;

        Add(body, _fromLabel, 16, y + 4);
        Add(body, _from, 130, y);
        y += 36;

        Add(body, _toLabel, 16, y + 4);
        Add(body, _to, 130, y);
        y += 36;

        Add(body, Ui.Caption("商品"), 16, y + 4);
        _product.SelectedIndexChanged += (_, _) => ShowStock();
        Add(body, _product, 130, y);
        y += 36;

        Add(body, _qtyLabel, 16, y + 4);
        _qty.TextAlign = HorizontalAlignment.Right;
        _qty.Text = "1";
        Add(body, _qty, 130, y);
        Add(body, _stockNote, 270, y + 5);
        y += 36;

        Add(body, Ui.Caption("内容・理由"), 16, y + 4);
        Add(body, _reason, 130, y);

        return body;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 60, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var run = Ui.PrimaryButton("実行", 100);
        run.Click += (_, _) => Execute();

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
     * 表示の切り替え
     *==============================================================*/

    private void LoadMasters(string? storeCode)
    {
        _stores = _session.Spa.ListStores();
        _products = _session.Product.ListProducts();

        foreach (var combo in new[] { _from, _to })
        {
            combo.Items.Clear();
            foreach (var s in _stores) combo.Items.Add($"{s.StoreCode} {s.StoreName}");
        }

        var index = _stores.FindIndex(s => s.StoreCode == storeCode);
        if (_stores.Count > 0)
        {
            _from.SelectedIndex = index >= 0 ? index : 0;
            _to.SelectedIndex = index >= 0 ? index : 0;
        }

        _product.Items.Clear();
        foreach (var p in _products) _product.Items.Add($"{p.ProductCode} {p.ProductName}");
        if (_products.Count > 0) _product.SelectedIndex = 0;
    }

    /// <summary>種類に合わせて、要る欄だけ出す。</summary>
    private void ApplyType()
    {
        switch (_moveType)
        {
            case Codes.SMoveShip:
                _fromLabel.Text = "移動元";
                _from.Visible = false;
                _fromLabel.Visible = false;
                _toLabel.Text = "出荷先の店舗";
                _to.Visible = true;
                _toLabel.Visible = true;
                _qtyLabel.Text = "出荷数";
                break;

            case Codes.SMoveTransfer:
                _fromLabel.Text = "移動元の店舗";
                _toLabel.Text = "移動先の店舗";
                _from.Visible = _to.Visible = true;
                _fromLabel.Visible = _toLabel.Visible = true;
                _qtyLabel.Text = "移動数";
                break;

            case Codes.SMoveReturn:
                _fromLabel.Text = "返品する店舗";
                _from.Visible = _fromLabel.Visible = true;
                _to.Visible = _toLabel.Visible = false;
                _qtyLabel.Text = "返品数";
                break;

            default:   // 棚卸調整
                _fromLabel.Text = "店舗";
                _from.Visible = _fromLabel.Visible = true;
                _to.Visible = _toLabel.Visible = false;
                // 棚卸は「増減」ではなく「数えた結果」を入れる。
                // 差をとるのはシステムの仕事で、人にさせると符号を間違える
                _qtyLabel.Text = "数えた数";
                break;
        }

        ShowStock();
    }

    private string? StoreCodeOf(ComboBox combo) =>
        combo.SelectedIndex >= 0 && combo.SelectedIndex < _stores.Count
            ? _stores[combo.SelectedIndex].StoreCode : null;

    private string? ProductCode() =>
        _product.SelectedIndex >= 0 && _product.SelectedIndex < _products.Count
            ? _products[_product.SelectedIndex].ProductCode : null;

    private void ShowStock()
    {
        var product = ProductCode();
        if (product is null) { _stockNote.Text = ""; return; }

        if (_moveType == Codes.SMoveShip)
        {
            var warehouse = _session.Inventory.GetStock(product, Codes.StockFinished);
            _stockNote.Text = warehouse is null
                ? "本部の在庫 : 0"
                : $"本部の在庫 : {warehouse.Quantity:N0} (単価 {warehouse.UnitCost:N2})";
            return;
        }

        var store = StoreCodeOf(_from);
        if (store is null) { _stockNote.Text = ""; return; }

        var stock = _session.Spa.ListStoreStock(store, product).FirstOrDefault();
        _stockNote.Text = stock is null
            ? "この店の在庫 : 0"
            : $"この店の在庫 : {stock.Quantity:N0} (単価 {stock.UnitCost:N2})";
    }

    /*================================================================
     * 実行
     *==============================================================*/

    private void Execute()
    {
        var product = ProductCode();
        if (product is null) { Ui.Warn(this, "商品を選んでください。"); return; }

        if (!decimal.TryParse(_qty.Text, out var qty))
        {
            Ui.Warn(this, "数量は数字で入力してください。");
            return;
        }

        var actor = _session.CurrentUser;
        var date = _date.Value.Date;
        var reason = _reason.Text.Trim();

        try
        {
            Ui.Busy(this, () =>
            {
                switch (_moveType)
                {
                    case Codes.SMoveShip:
                        _session.Spa.ShipToStore(actor, Require(_to, "出荷先の店舗"), product, qty, date,
                            description: reason.Length == 0 ? null : reason);
                        break;

                    case Codes.SMoveTransfer:
                        _session.Spa.TransferBetweenStores(actor,
                            Require(_from, "移動元の店舗"), Require(_to, "移動先の店舗"),
                            product, qty, date, reason.Length == 0 ? null : reason);
                        break;

                    case Codes.SMoveReturn:
                        _session.Spa.ReturnToWarehouse(actor, Require(_from, "返品する店舗"), product, qty, date,
                            description: reason.Length == 0 ? null : reason);
                        break;

                    default:
                        _session.Spa.AdjustStoreStock(actor, Require(_from, "店舗"), product, qty, date,
                            reason.Length == 0 ? "棚卸" : reason);
                        break;
                }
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

    private string Require(ComboBox combo, string label) =>
        StoreCodeOf(combo) ?? throw new BusinessException($"{label} を選んでください。");
}
