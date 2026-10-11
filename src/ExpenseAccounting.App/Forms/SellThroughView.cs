using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 店舗売上・消化率。
///
/// 店頭で売れたぶんを登録し、店舗別・商品別の売上と粗利、
/// そして<b>消化率</b> (店に入れた数のうち、いくつ売れたか) を見る。
///
/// 消化率が低い商品は、作りすぎているか、置く店を間違えている。
/// どちらも次の販売計画・生産計画で直せる。
/// 売上と粗利だけ見ていると、在庫として残っているぶんが見えない。
///
/// 製造ロットの原価を商品原価へ引き継ぐ操作もここに置いてある。
/// 原価が古いままだと、この画面の粗利そのものが間違った数字になるため。
/// </summary>
public sealed class SellThroughView : ViewBase
{
    private readonly DataGridView _byStore = Ui.Grid();
    private readonly DataGridView _byProduct = Ui.Grid();
    private readonly ChartPanel _chart = new() { Dock = DockStyle.Fill, Kind = ChartKind.HorizontalBar };

    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly ComboBox _store = Ui.Combo(200);

    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly Label _slow = new()
    {
        Font = Ui.FontSub, ForeColor = Ui.Warning, AutoSize = false,
        Dock = DockStyle.Top, Height = 34, Padding = new Padding(2, 6, 2, 0),
    };

    private readonly Panel _top;

    private List<Store> _stores = new();
    private SellThroughResult _result = new();

    public SellThroughView(Session session) : base(session)
    {
        var header = Ui.PageHeader("店舗売上・消化率",
            "店頭売上を登録し、店舗別・商品別の売上と粗利、消化率 (店に入れた数のうち売れた割合) を見ます。"
            + "売上・粗利は期間のぶん、投入数・販売数・消化率は期末までの累計です。");

        /*--- 操作 ---*/
        _from.ValueChanged += (_, _) => ReloadData();
        _to.ValueChanged += (_, _) => ReloadData();
        _store.SelectedIndexChanged += (_, _) => ReloadData();

        var sell = Ui.PrimaryButton("店頭売上を登録", 150);
        sell.Click += (_, _) => RegisterSale();

        var cost = Ui.NormalButton("製造原価を反映", 150);
        cost.Click += (_, _) => ApplyCost();

        var csv = Ui.NormalButton("CSV 出力", 100);
        csv.Click += (_, _) => Ui.ExportGridToCsv(_byProduct, "店舗売上_商品別.csv");

        var reload = Ui.NormalButton("最新にする", 110);
        reload.Click += (_, _) => ReloadData();

        // 集計はボタン列の続きに並べ、幅が足りなければ次の行へ折り返す (右端に固定すると狭い窓で重なる)
        var bar = G5bLayout.WrapBar(DockStyle.Top, Color.White, new Padding(0, 8, 0, 4));
        _summary.Margin = new Padding(12, 12, 4, 0);
        bar.Controls.AddRange(new Control[]
        {
            Cap("期間"), _from, Cap("〜"), _to, Cap("店舗"), _store, sell, cost, csv, reload, _summary,
        });

        /*--- 店舗別 ---*/
        _byStore.Columns.AddRange(
            Ui.Col("Store", "店舗", 180),
            Ui.Col("Area", "エリア", 110),
            Ui.Col("Recv", "投入数 (累計)", 110, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Sold", "販売数 (累計)", 110, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Remain", "残り", 90, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Rate", "消化率", 80, rightAlign: true),
            Ui.MoneyCol("Sales", "売上", 130),
            Ui.MoneyCol("Cost", "原価", 130),
            Ui.MoneyCol("Profit", "粗利", 130),
            Ui.Col("Margin", "粗利率", 80, rightAlign: true),
            Ui.MoneyCol("Stock", "在庫金額", 130));

        var storeCard = Ui.Card("店舗別");
        storeCard.Dock = DockStyle.Fill;
        storeCard.Controls.Add(_byStore);

        _chart.Title = "消化率 (商品)";
        _chart.ValueSuffix = "%";
        _chart.ShowLegend = false;
        _chart.ShowValues = true;

        var chartCard = Ui.Card("消化率の低い商品");
        chartCard.Dock = DockStyle.Right;
        chartCard.Width = 420;
        chartCard.Controls.Add(_chart);

        var top = new Panel { Dock = DockStyle.Top, Height = 250, BackColor = Ui.Surface };
        _top = top;
        top.Controls.Add(storeCard);
        top.Controls.Add(chartCard);

        /*--- 商品別 ---*/
        _byProduct.Columns.AddRange(
            Ui.Col("Product", "商品", 250),
            Ui.Col("Category", "分類", 140),
            Ui.Col("Recv", "投入数 (累計)", 110, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Sold", "販売数 (累計)", 110, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Remain", "残り", 90, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Rate", "消化率", 80, rightAlign: true),
            Ui.MoneyCol("Sales", "売上", 130),
            Ui.MoneyCol("Cost", "原価", 130),
            Ui.MoneyCol("Profit", "粗利", 130),
            Ui.Col("Margin", "粗利率", 80, rightAlign: true),
            Ui.MoneyCol("Stock", "在庫金額", 130),
            Ui.Col("Judge", "見かた", 220));

        var productCard = Ui.Card("商品別");
        productCard.Dock = DockStyle.Fill;
        productCard.Controls.Add(_byProduct);

        Controls.Add(productCard);
        Controls.Add(top);
        Controls.Add(_slow);
        Controls.Add(bar);
        Controls.Add(header);

        // 既定は今月
        var first = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        _from.Value = first;
        _to.Value = first.AddMonths(1).AddDays(-1);
    }


    /// <summary>窓が狭い・低いときだけ、カードの幅・高さを配分し直す (広いときは今までと同じ)。</summary>
    protected override void OnLayout(LayoutEventArgs e)
    {
        if (_top is not null) G5bLayout.FitHeights(this, 150, new Control[] { _top }, new[] { 250 });
        base.OnLayout(e);
    }

    private static Label Cap(string text) => new()
    {
        Text = text, Font = Ui.FontBase, ForeColor = Ui.TextSub,
        AutoSize = true, Margin = new Padding(8, 9, 4, 0),
    };

    /*================================================================
     * 読み込み
     *==============================================================*/

    public override void ReloadData()
    {
        if (_store.Items.Count == 0)
        {
            Run(() => _stores = Session.Spa.ListStores());
            _store.Items.Add("すべて");
            foreach (var s in _stores) _store.Items.Add($"{s.StoreCode} {s.StoreName}");
            _store.SelectedIndex = 0;
        }

        var storeCode = _store.SelectedIndex > 0 && _store.SelectedIndex - 1 < _stores.Count
            ? _stores[_store.SelectedIndex - 1].StoreCode : null;

        Run(() => _result = Session.Spa.SellThrough(_from.Value.Date, _to.Value.Date, storeCode));

        FillStores();
        FillProducts();

        _summary.Text = $"売上 {Ui.Yen(_result.TotalSales)} ／ 粗利 {Ui.Yen(_result.TotalProfit)}"
            + $" ({_result.TotalMarginRate:0.0}%) ／ 消化率 {_result.TotalSellThrough:0.0}%";

        var slow = _result.SlowProducts;
        _slow.Text = slow.Count == 0
            ? ""
            : $"消化率が {_result.WarnPercent:0}% を下回る商品が {slow.Count} 件あります : "
              + string.Join(" / ", slow.Take(5).Select(r => $"{r.Label} {r.SellThroughRate:0.0}%"));
        _slow.Visible = slow.Count > 0;
    }

    private void FillStores()
    {
        _byStore.Rows.Clear();

        foreach (var r in _result.ByStore.OrderByDescending(x => x.SalesAmount))
        {
            var index = Ui.AddRow(_byStore,
                r.Label, r.SubLabel ?? "", r.ReceivedQty, r.SoldQty, r.RemainQty,
                r.ReceivedQty == 0 ? "-" : $"{r.SellThroughRate:0.0}%",
                r.SalesAmount, r.CostAmount, r.GrossProfit,
                r.SalesAmount == 0 ? "-" : $"{r.GrossMarginRate:0.0}%", r.StockAmount);

            if (r.IsWarning(_result.WarnPercent))
                _byStore.Rows[index].Cells["Rate"].Style.ForeColor = Ui.Warning;
        }
    }

    private void FillProducts()
    {
        _byProduct.Rows.Clear();

        foreach (var r in _result.ByProduct.OrderByDescending(x => x.SalesAmount))
        {
            var index = Ui.AddRow(_byProduct,
                r.Label, r.SubLabel ?? "", r.ReceivedQty, r.SoldQty, r.RemainQty,
                r.ReceivedQty == 0 ? "-" : $"{r.SellThroughRate:0.0}%",
                r.SalesAmount, r.CostAmount, r.GrossProfit,
                r.SalesAmount == 0 ? "-" : $"{r.GrossMarginRate:0.0}%", r.StockAmount,
                Judge(r));

            if (r.IsWarning(_result.WarnPercent))
                _byProduct.Rows[index].Cells["Rate"].Style.ForeColor = Ui.Warning;
        }

        /*--- グラフは消化率の低い順に 10 件 ---*/
        var low = _result.ByProduct
            .Where(r => r.ReceivedQty > 0)
            .OrderBy(r => r.SellThroughRate)
            .Take(10)
            .ToList();

        _chart.SetData(
            low.Select(r => r.Label),
            new ChartSeries("消化率", ChartPanel.PaletteAt(1), low.Select(r => r.SellThroughRate)));
    }

    /// <summary>数字の読みかたを一言で添える。並んだ数字だけでは何をすべきか伝わらない。</summary>
    private string Judge(SellThroughRow r)
    {
        if (r.ReceivedQty == 0) return "まだ店に入れていません";
        if (r.SellThroughRate >= 90m) return "ほぼ売り切り。次は増やせます";
        if (r.IsWarning(_result.WarnPercent))
            return $"売れ残り {r.RemainQty:N0} 点。次の計画で減らす候補";
        if (r.GrossMarginRate < 10m && r.SalesAmount > 0) return "粗利が薄いので売価か原価を見直し";
        return "";
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void RegisterSale()
    {
        if (_stores.Count == 0)
        {
            Ui.Warn(this, "先に「店舗・店舗在庫」で店舗を登録してください。");
            return;
        }

        using var form = new StoreSaleForm(Session);
        if (form.ShowDialog(this) == DialogResult.OK) ReloadData();
    }

    private void ApplyCost()
    {
        using var form = new ProductCostForm(Session);
        if (form.ShowDialog(this) == DialogResult.OK) ReloadData();
    }
}
