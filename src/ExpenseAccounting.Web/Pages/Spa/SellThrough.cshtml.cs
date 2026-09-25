using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Spa;

/// <summary>
/// 店舗売上・消化率 (WinForms 版 SellThroughView + StoreSaleForm + ProductCostForm)。
///
/// 店頭で売れたぶんを登録し、店舗別・商品別の売上と粗利、
/// そして消化率 (店に入れた数のうち、いくつ売れたか) を見る。
///
/// 消化率が低い商品は、作りすぎているか、置く店を間違えている。
/// どちらも次の販売計画・生産計画で直せる。
/// 売上と粗利だけ見ていると、在庫として残っているぶんが見えない。
///
/// 製造ロットの原価を商品原価へ引き継ぐ操作もここに置いてある。
/// 原価が古いままだと、この画面の粗利そのものが間違った数字になるため。
/// </summary>
[Feature(Codes.Features.SpaSellThrough)]
public sealed class SellThroughModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }
    [BindProperty(SupportsGet = true)] public string? Store { get; set; }

    /// <summary>店頭売上の入力枠を出すか。</summary>
    [BindProperty(SupportsGet = true, Name = "sell")] public bool ShowSell { get; set; }

    /// <summary>製造原価の反映を出すか。</summary>
    [BindProperty(SupportsGet = true, Name = "cost")] public bool ShowCost { get; set; }

    /// <summary>引き継ぎ方 (LATEST / AVERAGE)。</summary>
    [BindProperty(SupportsGet = true)] public string? Method { get; set; }

    public GridModel ByStore { get; } = new("bystore") { Selectable = false };
    public GridModel ByProduct { get; } = new("byproduct") { Selectable = false };
    public GridModel Candidates { get; } = new("candidates") { SelectName = "productCode" };
    public GridModel History { get; } = new("history") { Selectable = false };

    public ChartSvg Chart { get; } = new()
    {
        Kind = ChartKind.HorizontalBar, Title = "消化率 (商品)", ValueSuffix = "%",
        ShowLegend = false, ShowValues = true, Width = 420, Height = 250,
    };

    public SellThroughResult Result { get; private set; } = new();
    public List<Store> Stores { get; private set; } = new();
    public List<Product> Products { get; private set; } = new();
    public List<ProductCostCandidate> CostCandidates { get; private set; } = new();

    public string Summary { get; private set; } = "";
    public string SlowNote { get; private set; } = "";
    public string CostNote { get; private set; } = "";

    public string MethodValue =>
        Method is Codes.CostMethodAverage ? Codes.CostMethodAverage : Codes.CostMethodLatest;

    public static readonly (string Value, string Label)[] Methods =
    {
        (Codes.CostMethodLatest,  "直近ロット"),
        (Codes.CostMethodAverage, "加重平均"),
    };

    public void OnGet()
    {
        Load();

        if (ShowSell) Products = S.Product.ListProducts();
        if (ShowCost) LoadCost();
    }

    private (DateTime From, DateTime To) Period()
    {
        var first = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        return ((From ?? first).Date, (To ?? first.AddMonths(1).AddDays(-1)).Date);
    }

    private void Load()
    {
        Stores = TryGet(() => S.Spa.ListStores()) ?? new List<Store>();

        var (from, to) = Period();
        From = from;
        To = to;

        Result = TryGet(() => S.Spa.SellThrough(from, to, string.IsNullOrEmpty(Store) ? null : Store))
                 ?? new SellThroughResult();

        FillStores();
        FillProducts();

        Summary = $"売上 {GridModel.Yen(Result.TotalSales)} 円 ／ 粗利 {GridModel.Yen(Result.TotalProfit)} 円"
            + $" ({Result.TotalMarginRate:0.0}%) ／ 消化率 {Result.TotalSellThrough:0.0}%";

        var slow = Result.SlowProducts;
        SlowNote = slow.Count == 0
            ? ""
            : $"消化率が {Result.WarnPercent:0}% を下回る商品が {slow.Count} 件あります : "
              + string.Join(" / ", slow.Take(5).Select(r => $"{r.Label} {r.SellThroughRate:0.0}%"));
    }

    private void FillStores()
    {
        ByStore.Col("Store", "店舗", 180).Col("Area", "エリア", 110)
               .Num("Recv", "投入数 (累計)", 110, "#,##0.###").Num("Sold", "販売数 (累計)", 110, "#,##0.###")
               .Num("Remain", "残り", 90, "#,##0.###").Col("Rate", "消化率", 80, rightAlign: true)
               .Money("Sales", "売上", 130).Money("Cost", "原価", 130).Money("Profit", "粗利", 130)
               .Col("Margin", "粗利率", 80, rightAlign: true).Money("Stock", "在庫金額", 130);

        foreach (var r in Result.ByStore.OrderByDescending(x => x.SalesAmount))
        {
            var row = ByStore.Add(null, r.Label, r.SubLabel ?? "", r.ReceivedQty, r.SoldQty, r.RemainQty,
                r.ReceivedQty == 0 ? "—" : $"{r.SellThroughRate:0.0}%",
                r.SalesAmount, r.CostAmount, r.GrossProfit,
                r.SalesAmount == 0 ? "—" : $"{r.GrossMarginRate:0.0}%", r.StockAmount);

            if (r.IsWarning(Result.WarnPercent)) row.Css("Rate", "text-warning");
        }
    }

    private void FillProducts()
    {
        ByProduct.Col("Product", "商品", 250).Col("Category", "分類", 140)
                 .Num("Recv", "投入数 (累計)", 110, "#,##0.###").Num("Sold", "販売数 (累計)", 110, "#,##0.###")
                 .Num("Remain", "残り", 90, "#,##0.###").Col("Rate", "消化率", 80, rightAlign: true)
                 .Money("Sales", "売上", 130).Money("Cost", "原価", 130).Money("Profit", "粗利", 130)
                 .Col("Margin", "粗利率", 80, rightAlign: true).Money("Stock", "在庫金額", 130)
                 .Col("Judge", "見かた", 220);

        foreach (var r in Result.ByProduct.OrderByDescending(x => x.SalesAmount))
        {
            var row = ByProduct.Add(null, r.Label, r.SubLabel ?? "", r.ReceivedQty, r.SoldQty, r.RemainQty,
                r.ReceivedQty == 0 ? "—" : $"{r.SellThroughRate:0.0}%",
                r.SalesAmount, r.CostAmount, r.GrossProfit,
                r.SalesAmount == 0 ? "—" : $"{r.GrossMarginRate:0.0}%", r.StockAmount,
                Judge(r));

            if (r.IsWarning(Result.WarnPercent)) row.Css("Rate", "text-warning");
        }

        /*--- グラフは消化率の低い順に 10 件 ---*/
        var low = Result.ByProduct.Where(r => r.ReceivedQty > 0)
            .OrderBy(r => r.SellThroughRate).Take(10).ToList();

        Chart.SetData(low.Select(r => r.Label),
            new ChartSeries("消化率", ChartSvg.PaletteAt(1), low.Select(r => r.SellThroughRate)));
    }

    /// <summary>数字の読みかたを一言で添える。並んだ数字だけでは何をすべきか伝わらない。</summary>
    private string Judge(SellThroughRow r)
    {
        if (r.ReceivedQty == 0) return "まだ店に入れていません";
        if (r.SellThroughRate >= 90m) return "ほぼ売り切り。次は増やせます";
        if (r.IsWarning(Result.WarnPercent)) return $"売れ残り {r.RemainQty:N0} 点。次の計画で減らす候補";
        if (r.GrossMarginRate < 10m && r.SalesAmount > 0) return "粗利が薄いので売価か原価を見直し";
        return "";
    }

    /*================================================================
     * 製造原価の反映
     *==============================================================*/

    private void LoadCost()
    {
        var method = MethodValue;
        CostCandidates = TryGet(() => S.Spa.ListCostCandidates(method)) ?? new List<ProductCostCandidate>();

        Candidates.Col("Code", "商品コード", 110).Col("Name", "商品名", 240)
                  .Num("Lots", "完成ロット", 90, "#,##0").Num("Qty", "完成数", 100, "#,##0.###")
                  .Num("Before", "いまの原価", 110, "#,##0.00").Num("After", "引き継ぎ後", 110, "#,##0.00")
                  .Num("Diff", "差", 110, "#,##0.00").Col("Rate", "変化率", 80, rightAlign: true)
                  .Col("Lot", "直近ロット", 130).Date("Finish", "完成日", 100);

        foreach (var c in CostCandidates)
        {
            var after = c.NewCostFor(method);
            var diff = c.DiffFor(method);
            var rate = c.StandardCost == 0 ? 0 : Math.Round(diff * 100m / c.StandardCost, 1);

            var row = Candidates.Add(c.ProductCode,
                c.ProductCode, c.ProductName, c.LotCount, c.CompletedQty,
                c.StandardCost, after, diff,
                c.StandardCost == 0 ? "—" : $"{rate:0.0}%",
                c.LatestLotNo ?? "", c.LatestFinishDate);
            row.Label = c.ProductName;

            // 原価が上がる (粗利が減る) 行は目立たせる
            if (diff > 0) row.Css("Diff", "text-danger");
        }

        CostNote = CostCandidates.Count == 0
            ? "引き継ぐものはありません。完成したロットが無いか、既に同じ原価になっています。"
            : $"{CostCandidates.Count} 件の商品で、いまの標準原価と完成ロットの単価が違います。";

        History.Date("At", "反映日時", 140).Col("Name", "商品", 240)
               .Num("Before", "前の原価", 110, "#,##0.00").Num("After", "後の原価", 110, "#,##0.00")
               .Col("Rate", "変化率", 80, rightAlign: true).Col("Method", "引き継ぎ方", 110)
               .Col("Lot", "もとのロット", 130).Col("User", "実施者", 110);

        foreach (var h in TryGet(() => S.Spa.ListCostHistory()) ?? new List<ProductCostApply>())
        {
            History.Add(null, h.AppliedAt, h.ProductName ?? h.ProductCode,
                h.BeforeCost, h.AfterCost,
                h.BeforeCost == 0 ? "—" : $"{h.DiffRate:0.0}%",
                h.MethodName, h.LotNo ?? "", h.AppliedByName ?? "");
        }
    }

    /*================================================================
     * 操作
     *==============================================================*/

    public IActionResult OnGetCsv()
    {
        Load();
        if (ByProduct.Rows.Count == 0)
        {
            FlashWarn = "出力する売上がありません。";
            return ReturnToSelf();
        }
        return Csv(ByProduct, "店舗売上_商品別");
    }

    /// <summary>店頭売上の登録 (WinForms 版 StoreSaleForm)。</summary>
    public IActionResult OnPostSell(string? storeCode, string? productCode, string? qty,
        string? salePrice, DateTime? date, string? remarks)
    {
        if (string.IsNullOrEmpty(storeCode)) return Back("店舗を選んでください。", sell: true);
        if (string.IsNullOrEmpty(productCode)) return Back("商品を選んでください。", sell: true);

        decimal profit = 0;
        var ok = TryRun(() => profit = S.Spa.RegisterSale(Me, storeCode, productCode,
            ParseDecimal(qty), ParseDecimal(salePrice), (date ?? DateTime.Today).Date,
            string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim()));

        if (ok) FlashInfo = $"店頭売上を登録しました。粗利 {profit:N0} 円";
        return ok ? ReturnToSelf(new { sell = "" }) : ReturnToSelf(new { sell = "true" });
    }

    /// <summary>製造ロットの原価を商品原価へ引き継ぐ。</summary>
    public IActionResult OnPostApplyCost(string? productCode, string? method)
    {
        if (string.IsNullOrEmpty(productCode)) return Back("商品を選んでください。", cost: true);

        var m = method is Codes.CostMethodAverage ? Codes.CostMethodAverage : Codes.CostMethodLatest;

        ProductCostApply? applied = null;
        var ok = TryRun(() => applied = S.Spa.ApplyCost(Me, productCode, m));

        if (ok)
            FlashInfo = $"{applied!.ProductName} の標準原価を {applied.BeforeCost:N2} → {applied.AfterCost:N2} に変えました。";

        return ReturnToSelf(new { cost = "true", Method = m });
    }

    /// <summary>候補をまとめて反映する。1 件で止めず、失敗したものだけ知らせる。</summary>
    public IActionResult OnPostApplyAllCost(string? method)
    {
        var m = method is Codes.CostMethodAverage ? Codes.CostMethodAverage : Codes.CostMethodLatest;
        Method = m;
        LoadCost();

        if (CostCandidates.Count == 0) return Back("引き継ぐものがありません。", cost: true);

        var failed = new List<string>();
        var done = 0;

        foreach (var c in CostCandidates.ToList())
        {
            try
            {
                S.Spa.ApplyCost(Me, c.ProductCode, m);
                done++;
            }
            catch (BusinessException ex)
            {
                failed.Add($"{c.ProductName} : {ex.Message}");
            }
        }

        FlashInfo = $"{done} 件の標準原価を反映しました。";
        if (failed.Count > 0) FlashWarn = "反映できなかったもの\n" + string.Join("\n", failed);

        return ReturnToSelf(new { cost = "true", Method = m });
    }

    private IActionResult Back(string message, bool sell = false, bool cost = false)
    {
        FlashWarn = message;
        return ReturnToSelf(new { sell = sell ? "true" : "", cost = cost ? "true" : "" });
    }

    public static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;
}
