using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 店舗・店舗在庫。
///
/// 作ったものを自分の店で売る形 (製造小売) のうち、
/// <b>店をどこに持っていて、どの店に何がいくつあるか</b>を扱う。
///
/// 本部 (倉庫) の在庫は「在庫管理」の画面が持っている。
/// ここから出荷すると、本部の在庫が減って店舗の在庫が増える。
/// 片方だけ動くことが無いよう、出荷は 1 つの処理としてまとめてある。
/// </summary>
public sealed class StoreView : ViewBase
{
    private readonly DataGridView _stores = Ui.Grid();
    private readonly DataGridView _stock = Ui.Grid();
    private readonly DataGridView _moves = Ui.Grid();

    private readonly ComboBox _storeFilter = Ui.Combo(200);
    private readonly TextBox _productFilter = Ui.Text(180);
    private readonly CheckBox _hideZero = new()
    {
        Text = "在庫 0 は隠す", Font = Ui.FontBase, AutoSize = true, Margin = new Padding(8, 9, 4, 0),
    };

    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private readonly Panel _storeCard;
    private readonly Panel _moveCard;

    private List<Store> _storeList = new();
    private List<StoreStock> _stockList = new();

    public StoreView(Session session) : base(session)
    {
        var header = Ui.PageHeader("店舗・店舗在庫",
            "店舗を登録し、本部から店舗への出荷・店舗間の移動と、店舗ごとの在庫を見ます。"
            + "出荷すると本部の在庫が減り、その単価のまま店舗の在庫になります。");

        /*--- 操作 ---*/
        _storeFilter.SelectedIndexChanged += (_, _) => FillStock();
        _productFilter.TextChanged += (_, _) => FillStock();
        _hideZero.CheckedChanged += (_, _) => FillStock();

        var newStore = Ui.PrimaryButton("店舗を登録", 110);
        newStore.Click += (_, _) => EditStore(null);

        var editStore = Ui.NormalButton("店舗を修正", 110);
        editStore.Click += (_, _) => EditStore(SelectedStore());

        var ship = Ui.PrimaryButton("本部から出荷", 120);
        ship.Click += (_, _) => OpenMoveForm(Codes.SMoveShip);

        var transfer = Ui.NormalButton("店舗間の移動", 120);
        transfer.Click += (_, _) => OpenMoveForm(Codes.SMoveTransfer);

        var ret = Ui.NormalButton("本部へ返品", 110);
        ret.Click += (_, _) => OpenMoveForm(Codes.SMoveReturn);

        var adjust = Ui.NormalButton("棚卸調整", 100);
        adjust.Click += (_, _) => OpenMoveForm(Codes.SMoveAdjust);

        var reload = Ui.NormalButton("最新にする", 110);
        reload.Click += (_, _) => ReloadData();

        // 集計は右端の固定幅の欄に置いていたため、窓が狭いとボタン列がその下に入り込んでいた。
        // ボタン列の続きに並べ、幅が足りなければ次の行へ折り返す
        var bar = G5bLayout.WrapBar(DockStyle.Top, Color.White, new Padding(0, 8, 0, 4));
        _summary.Margin = new Padding(12, 12, 4, 0);
        bar.Controls.AddRange(new Control[]
        {
            Cap("店舗"), _storeFilter, Cap("商品"), _productFilter, _hideZero,
            newStore, editStore, ship, transfer, ret, adjust, reload, _summary,
        });

        /*--- 店舗 ---*/
        _stores.Columns.AddRange(
            Ui.Col("Code", "コード", 80),
            Ui.Col("Name", "店舗名", 180),
            Ui.Col("Type", "種類", 110),
            Ui.Col("Area", "エリア", 100),
            Ui.Col("Dept", "部門", 120),
            Ui.Col("Floor", "売場面積", 90, rightAlign: true, format: "#,##0.0"),
            Ui.Col("Open", "開店", 100),
            Ui.Col("Close", "閉店", 100),
            Ui.Col("Items", "品目", 70, rightAlign: true, format: "#,##0"),
            Ui.MoneyCol("Stock", "在庫金額", 120),
            Ui.Col("State", "状態", 80));
        _stores.CellClick += (_, e) =>
        {
            if (e.RowIndex < 0 || e.RowIndex >= _storeList.Count) return;
            _storeFilter.SelectedIndex = e.RowIndex + 1;   // 先頭は「すべて」
        };
        _stores.CellDoubleClick += (_, e) =>
        {
            if (e.RowIndex >= 0 && e.RowIndex < _storeList.Count) EditStore(_storeList[e.RowIndex]);
        };

        _storeCard = Ui.Card("店舗 (行を押すと、その店の在庫だけになります)");
        _storeCard.Dock = DockStyle.Top;
        _storeCard.Height = 230;
        _storeCard.Controls.Add(_stores);

        /*--- 店舗在庫 ---*/
        _stock.Columns.AddRange(
            Ui.Col("Store", "店舗", 150),
            Ui.Col("Code", "商品コード", 110),
            Ui.Col("Name", "商品名", 220),
            Ui.Col("Category", "分類", 120),
            Ui.Col("Qty", "在庫", 90, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Cost", "単価", 100, rightAlign: true, format: "#,##0.00"),
            Ui.MoneyCol("Amount", "在庫金額", 120),
            Ui.Col("Recv", "投入数", 90, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Sold", "販売数", 90, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Rate", "消化率", 80, rightAlign: true),
            Ui.MoneyCol("Sales", "売上", 120),
            Ui.MoneyCol("Profit", "粗利", 120),
            Ui.Col("Last", "最終販売", 100));

        var stockCard = Ui.Card("店舗ごとの在庫");
        stockCard.Dock = DockStyle.Fill;
        stockCard.Controls.Add(_stock);

        /*--- 動き ---*/
        _moves.Columns.AddRange(
            Ui.Col("Date", "日付", 100),
            Ui.Col("Type", "種類", 110),
            Ui.Col("From", "移動元", 140),
            Ui.Col("To", "移動先", 140),
            Ui.Col("Name", "商品", 220),
            Ui.Col("Qty", "数量", 90, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Cost", "単価", 100, rightAlign: true, format: "#,##0.00"),
            Ui.MoneyCol("Amount", "原価", 110),
            Ui.MoneyCol("Sale", "売上", 110),
            Ui.Col("Desc", "内容", 260),
            Ui.Col("User", "登録者", 110));

        _moveCard = Ui.Card("直近 3 か月の動き");
        _moveCard.Dock = DockStyle.Bottom;
        _moveCard.Height = 220;
        _moveCard.Controls.Add(_moves);

        Controls.Add(stockCard);
        Controls.Add(_moveCard);
        Controls.Add(_storeCard);
        Controls.Add(bar);
        Controls.Add(header);
    }


    /// <summary>窓が狭い・低いときだけ、カードの幅・高さを配分し直す (広いときは今までと同じ)。</summary>
    protected override void OnLayout(LayoutEventArgs e)
    {
        if (_storeCard is not null) G5bLayout.FitHeights(this, 150, new Control[] { _storeCard, _moveCard }, new[] { 230, 220 });
        base.OnLayout(e);
    }

    private static Label Cap(string text) => new()
    {
        Text = text, Font = Ui.FontBase, ForeColor = Ui.TextSub,
        AutoSize = true, Margin = new Padding(8, 9, 4, 0),
    };

    private Store? SelectedStore() =>
        _stores.CurrentRow is { Index: >= 0 } row && row.Index < _storeList.Count
            ? _storeList[row.Index] : null;

    /*================================================================
     * 読み込み
     *==============================================================*/

    public override void ReloadData()
    {
        Run(() =>
        {
            _storeList = Session.Spa.ListStores(activeOnly: false);
            _stockList = Session.Spa.ListStoreStock();
        });

        var current = _storeFilter.SelectedItem as string;
        _storeFilter.Items.Clear();
        _storeFilter.Items.Add("すべて");
        foreach (var s in _storeList) _storeFilter.Items.Add($"{s.StoreCode} {s.StoreName}");
        _storeFilter.SelectedItem = current is not null && _storeFilter.Items.Contains(current)
            ? current : "すべて";

        FillStores();
        FillStock();
        FillMoves();
    }

    private void FillStores()
    {
        _stores.Rows.Clear();

        foreach (var s in _storeList)
        {
            var mine = _stockList.Where(k => k.StoreCode == s.StoreCode).ToList();

            Ui.AddRow(_stores,
                s.StoreCode, s.StoreName, s.StoreTypeName, s.AreaName ?? "", s.DeptName ?? "",
                s.FloorSpace, s.OpenDate?.ToString("yyyy/MM/dd") ?? "",
                s.CloseDate?.ToString("yyyy/MM/dd") ?? "",
                mine.Count(k => k.Quantity != 0), mine.Sum(k => k.Amount),
                !s.IsActive ? "無効" : s.IsClosedOn(DateTime.Today) ? "閉店" : "営業中");
        }

        _summary.Text = $"店舗 {_storeList.Count(s => s.IsActive)} 店 ／ "
            + $"在庫 {Ui.Yen(_stockList.Sum(k => k.Amount))}";
    }

    private string? FilterStoreCode()
    {
        if (_storeFilter.SelectedIndex <= 0) return null;
        var index = _storeFilter.SelectedIndex - 1;
        return index < _storeList.Count ? _storeList[index].StoreCode : null;
    }

    private void FillStock()
    {
        _stock.Rows.Clear();

        var storeCode = FilterStoreCode();
        var text = _productFilter.Text.Trim();

        var rows = _stockList.Where(k =>
            (storeCode is null || k.StoreCode == storeCode)
            && (text.Length == 0
                || k.ProductCode.Contains(text, StringComparison.OrdinalIgnoreCase)
                || (k.ProductName ?? "").Contains(text, StringComparison.OrdinalIgnoreCase))
            && (!_hideZero.Checked || k.Quantity != 0));

        var warn = Session.Spa.WarnPercent;

        foreach (var k in rows)
        {
            var index = Ui.AddRow(_stock,
                k.StoreName ?? k.StoreCode, k.ProductCode, k.ProductName ?? "", k.CategoryName ?? "",
                k.Quantity, k.UnitCost, k.Amount, k.ReceivedQty, k.SoldQty,
                k.ReceivedQty == 0 ? "-" : $"{k.SellThroughRate:0.0}%",
                k.SalesAmount, k.GrossProfit,
                k.LastSoldAt?.ToString("yyyy/MM/dd") ?? "");

            // 売れ残っている行は色を変える。次の生産計画で減らす対象になる
            if (k.ReceivedQty > 0 && k.SellThroughRate < warn)
                _stock.Rows[index].Cells["Rate"].Style.ForeColor = Ui.Warning;
        }
    }

    private void FillMoves()
    {
        _moves.Rows.Clear();

        var to = DateTime.Today;
        var from = to.AddMonths(-3);

        List<StoreMove> moves = new();
        Run(() => moves = Session.Spa.ListMoves(from, to, FilterStoreCode(), max: 300));

        foreach (var m in moves)
        {
            Ui.AddRow(_moves,
                m.MoveDate.ToString("yyyy/MM/dd"), m.MoveTypeName,
                m.FromStoreName ?? (m.MoveType == Codes.SMoveShip ? "本部" : ""),
                m.ToStoreName ?? (m.MoveType is Codes.SMoveReturn ? "本部" : ""),
                m.ProductName ?? m.ProductCode, m.Quantity, m.UnitCost, m.Amount,
                m.SaleAmount ?? 0m, m.Description ?? "", m.CreatedByName ?? "");
        }
    }

    /*================================================================
     * 登録
     *==============================================================*/

    private void EditStore(Store? store)
    {
        using var form = new StoreEditForm(Session, store);
        if (form.ShowDialog(this) == DialogResult.OK) ReloadData();
    }

    /// <summary>
    /// 在庫を動かすダイアログを開く。
    /// Move という名前は Control.Move (イベント) と衝突するので避けてある。
    /// </summary>
    private void OpenMoveForm(string moveType)
    {
        if (_storeList.Count(s => s.IsActive) == 0)
        {
            Ui.Warn(this, "先に店舗を登録してください。");
            return;
        }

        using var form = new StoreMoveForm(Session, moveType, FilterStoreCode());
        if (form.ShowDialog(this) == DialogResult.OK) ReloadData();
    }
}
