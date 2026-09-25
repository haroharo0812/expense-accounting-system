using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

/// <summary>
/// 製造小売 (SPA) の計算の検証。
///
/// 消化率と正味所要量は、間違えても画面が壊れないぶん
/// 「それらしい数字」のまま誤った判断に使われる。
/// 意味のある値になっているかをここで押さえる。
/// </summary>
public sealed class SpaCalculationTests
{
    /*--- 消化率 ---*/

    [Fact]
    public void 消化率は_売れた数を店に入れた数で割る()
    {
        var stock = new StoreStock { ReceivedQty = 200m, SoldQty = 130m };

        Assert.Equal(65.0m, stock.SellThroughRate);
        Assert.Equal(70m, stock.RemainQty);
    }

    [Fact]
    public void 一度も入れていない商品の消化率は_ゼロ割りにせずゼロ()
    {
        // 0 ÷ 0 を計算させると落ちる。判断の材料が無いだけなので 0 を返す
        var stock = new StoreStock { ReceivedQty = 0m, SoldQty = 0m };

        Assert.Equal(0m, stock.SellThroughRate);
    }

    [Fact]
    public void 粗利は_売価の合計から原価の合計を引く()
    {
        var stock = new StoreStock { SalesAmount = 480_000m, CostAmount = 300_000m };

        Assert.Equal(180_000m, stock.GrossProfit);
        Assert.Equal(37.5m, stock.GrossMarginRate);
    }

    [Fact]
    public void 売上がゼロなら粗利率もゼロ()
    {
        var stock = new StoreStock { SalesAmount = 0m, CostAmount = 0m };

        Assert.Equal(0m, stock.GrossMarginRate);
    }

    [Fact]
    public void 売上以外の動きの粗利は数えない()
    {
        // 本部から出荷しただけでは、まだ儲かっていない
        var ship = new StoreMove { MoveType = Codes.SMoveShip, Amount = 100_000m, SaleAmount = null };
        var sale = new StoreMove { MoveType = Codes.SMoveSale, Amount = 100_000m, SaleAmount = 160_000m };

        Assert.Equal(0m, ship.GrossProfit);
        Assert.Equal(60_000m, sale.GrossProfit);
    }

    /*--- ロットへの切り上げ ---*/

    [Theory]
    [InlineData(1, 10, 10)]     // 1 個欲しくても、10 個単位でしか作れない
    [InlineData(10, 10, 10)]
    [InlineData(11, 10, 20)]
    [InlineData(25, 12, 36)]
    public void ロットの単位へ切り上げる(int quantity, int lotSize, int expected)
    {
        Assert.Equal(expected, SpaService.RoundUpToLot(quantity, lotSize));
    }

    [Fact]
    public void ロットの単位が無いときは_そのままの数で作る()
    {
        Assert.Equal(7m, SpaService.RoundUpToLot(7m, 0m));
        Assert.Equal(7m, SpaService.RoundUpToLot(7m, -1m));
    }

    /*--- 正味所要量の考え方 ---*/

    [Fact]
    public void 在庫でまかなえる行は_作らない行として扱う()
    {
        var line = new SalesPlanNetLine
        {
            PlanQty = 100m, WarehouseQty = 80m, StoreQty = 40m, SafetyStock = 0m,
            RawNetQty = -20m, NetQty = 0m,
        };

        Assert.True(line.IsCovered);
        Assert.Equal("在庫でまかなえる", line.Reason);
    }

    [Fact]
    public void 作る行の理由には_計画と在庫と安全在庫が出る()
    {
        var line = new SalesPlanNetLine
        {
            PlanQty = 300m, WarehouseQty = 50m, StoreQty = 30m, SafetyStock = 20m,
            RawNetQty = 240m, NetQty = 240m,
        };

        Assert.False(line.IsCovered);
        Assert.Contains("計画 300", line.Reason);
        Assert.Contains("在庫 80", line.Reason);
        Assert.Contains("安全在庫 20", line.Reason);
    }

    [Fact]
    public void 展開の結果は_作る行と飛ばす行を数える()
    {
        var result = new SalesPlanReleaseResult
        {
            Lines = new List<SalesPlanNetLine>
            {
                new() { NetQty = 100m },
                new() { NetQty = 0m },
                new() { NetQty = 50m },
            },
        };

        Assert.Equal(2, result.CreatedLineCount);
        Assert.Equal(1, result.SkippedLineCount);
        Assert.Equal(150m, result.TotalQty);
    }

    /*--- 販売計画の明細 ---*/

    [Fact]
    public void 対象月の完成希望日は_その月の末日になる()
    {
        Assert.Equal(new DateTime(2026, 2, 28), new SalesPlanLine { TargetMonth = "2026-02" }.DueDate);
        Assert.Equal(new DateTime(2028, 2, 29), new SalesPlanLine { TargetMonth = "2028-02" }.DueDate);
        Assert.Equal(new DateTime(2026, 12, 31), new SalesPlanLine { TargetMonth = "2026-12" }.DueDate);
    }

    [Fact]
    public void 店舗を指定しない明細は_全店として扱う()
    {
        var all = new SalesPlanLine { StoreCode = null };
        var one = new SalesPlanLine { StoreCode = "S001", StoreName = "本店" };

        Assert.True(all.IsAllStores);
        Assert.Equal("全店", all.StoreLabel);
        Assert.False(one.IsAllStores);
        Assert.Equal("本店", one.StoreLabel);
    }

    /*--- 原価の引き継ぎ ---*/

    [Fact]
    public void 引き継ぎ方法で_引き継ぎ後の原価が変わる()
    {
        var c = new ProductCostCandidate
        {
            StandardCost = 1_000m, LatestUnitCost = 1_250m, AverageUnitCost = 1_120m,
        };

        Assert.Equal(1_250m, c.NewCostFor(Codes.CostMethodLatest));
        Assert.Equal(1_120m, c.NewCostFor(Codes.CostMethodAverage));
        Assert.Equal(250m, c.DiffFor(Codes.CostMethodLatest));
        Assert.Equal(120m, c.DiffFor(Codes.CostMethodAverage));
    }

    [Fact]
    public void 引き継ぎの記録は_変化率を出す()
    {
        var applied = new ProductCostApply { BeforeCost = 1_000m, AfterCost = 1_250m };

        Assert.Equal(250m, applied.Diff);
        Assert.Equal(25.0m, applied.DiffRate);
    }

    [Fact]
    public void 元の原価がゼロなら_変化率はゼロ()
    {
        // 新しく作った商品は標準原価が 0 のことがある。ゼロ割りにしない
        var applied = new ProductCostApply { BeforeCost = 0m, AfterCost = 980m };

        Assert.Equal(0m, applied.DiffRate);
    }

    /*--- 消化率のまとめ ---*/

    [Fact]
    public void 消化率が基準を下回る商品を_売れ残りとして拾う()
    {
        var result = new SellThroughResult
        {
            WarnPercent = 60m,
            ByProduct = new List<SellThroughRow>
            {
                new() { Label = "よく売れた", ReceivedQty = 100m, SoldQty = 90m },
                new() { Label = "売れ残り",   ReceivedQty = 100m, SoldQty = 30m },
                new() { Label = "ぎりぎり",   ReceivedQty = 100m, SoldQty = 60m },
                new() { Label = "未投入",     ReceivedQty = 0m,   SoldQty = 0m },
            },
        };

        var slow = result.SlowProducts;

        // 基準ちょうど (60%) は下回っていないので拾わない。
        // 1 つも入れていない商品は判断できないので拾わない
        Assert.Single(slow);
        Assert.Equal("売れ残り", slow[0].Label);
    }

    [Fact]
    public void 消化率は_期間の外で入れたものも分母に数える()
    {
        /* 先月入れて今月売れた商品を、投入数だけ期間で切って数えると
           「投入 0 / 販売 229 / 消化率 4,580%」という数字が出る。
           実際に画面へ出て見つかった。分母は期末までの累計で数える。 */
        var row = new SellThroughRow { ReceivedQty = 300m, SoldQty = 229m };

        Assert.Equal(76.3m, row.SellThroughRate);
        Assert.Equal(71m, row.RemainQty);
        Assert.True(row.RemainQty >= 0, "残りが負になるのは、分母と分子の期間が食い違っているとき");
    }

    [Fact]
    public void 全体の消化率は_店舗の合計から出す()
    {
        var result = new SellThroughResult
        {
            ByStore = new List<SellThroughRow>
            {
                new() { ReceivedQty = 100m, SoldQty = 80m, SalesAmount = 800_000m, CostAmount = 500_000m },
                new() { ReceivedQty = 100m, SoldQty = 40m, SalesAmount = 400_000m, CostAmount = 250_000m },
            },
        };

        Assert.Equal(200m, result.TotalReceived);
        Assert.Equal(120m, result.TotalSold);
        Assert.Equal(60.0m, result.TotalSellThrough);
        Assert.Equal(1_200_000m, result.TotalSales);
        Assert.Equal(450_000m, result.TotalProfit);
        Assert.Equal(37.5m, result.TotalMarginRate);
    }

    /*--- 店舗 ---*/

    [Fact]
    public void 閉店日より後の日付は_閉店済みと判定する()
    {
        var store = new Store { CloseDate = new DateTime(2026, 9, 30) };

        Assert.False(store.IsClosedOn(new DateTime(2026, 9, 30)));
        Assert.True(store.IsClosedOn(new DateTime(2026, 10, 1)));
        Assert.False(new Store { CloseDate = null }.IsClosedOn(DateTime.Today));
    }
}

/// <summary>
/// 業態の組み合わせで機能を出し分ける仕組みの検証。
///
/// 製造小売の画面は、作る側と売る側の両方を使っている会社にだけ出す。
/// 片方だけの会社に出すと、押しても何も起きないメニューが並ぶ。
/// </summary>
public sealed class BusinessTypeCombinationTests
{
    private static Feature F(string? businessType) =>
        new() { FeatureKey = "x", FeatureName = "x", CategoryName = "x",
                DefaultRoles = "ADMIN", BusinessType = businessType };

    [Fact]
    public void 業態の指定が無い機能は_いつでも出す()
    {
        Assert.True(F(null).IsEnabledFor(new[] { Codes.BizRetail }));
        Assert.True(F("").IsEnabledFor(Array.Empty<string>()));
    }

    [Fact]
    public void 業態を1つ指定した機能は_その業態を使っていれば出す()
    {
        var f = F(Codes.BizManufacturing);

        Assert.True(f.IsEnabledFor(new[] { Codes.BizManufacturing, Codes.BizRetail }));
        Assert.False(f.IsEnabledFor(new[] { Codes.BizRetail }));
    }

    [Fact]
    public void プラスで連ねた機能は_すべての業態を使っているときだけ出す()
    {
        var spa = F($"{Codes.BizManufacturing}+{Codes.BizRetail}");

        Assert.True(spa.IsEnabledFor(new[] { Codes.BizManufacturing, Codes.BizRetail }));
        Assert.False(spa.IsEnabledFor(new[] { Codes.BizManufacturing }));
        Assert.False(spa.IsEnabledFor(new[] { Codes.BizRetail }));
        Assert.False(spa.IsEnabledFor(new[] { Codes.BizConstruction }));
    }

    [Fact]
    public void 連ねた業態の名前は_両方を並べて出す()
    {
        Assert.Equal("製造 + 物販", F($"{Codes.BizManufacturing}+{Codes.BizRetail}").BusinessTypeName);
        Assert.Equal("共通", F(null).BusinessTypeName);
    }

    [Fact]
    public void 大文字小文字は区別しない()
    {
        var spa = F($"{Codes.BizManufacturing}+{Codes.BizRetail}");

        Assert.True(spa.IsEnabledFor(new[] { "manufacturing", "retail" }));
    }
}

/// <summary>実データベースに対する検証。接続できない環境ではスキップする。</summary>
public sealed class SpaDatabaseTests
{
    private static readonly Lazy<Database?> Db = new(() =>
    {
        var db = new Database(AppSettings.Load().ConnectionString);
        return db.TestConnection() is null ? db : null;
    });

    private static bool Available => Db.Value is not null;

    private static SpaService Service() => new(Db.Value!, new AuditService(Db.Value!));

    [SkippableFact]
    public void 製造小売の表が_すべて作られている()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        var tables = Db.Value!.Query("SELECT name FROM sys.tables;", r => r.GetString(0))
                              .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var t in new[] { "m_store", "t_store_stock", "t_store_move",
                                  "t_sales_plan", "t_sales_plan_line", "t_product_cost" })
        {
            Assert.True(tables.Contains(t), $"{t} がありません。db/10_spa_schema.sql を流してください。");
        }
    }

    [SkippableFact]
    public void 製造小売の機能は_両方の業態を求めている()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        var rows = Db.Value!.Query(@"
SELECT FeatureKey, BusinessType FROM dbo.m_feature WHERE FeatureKey LIKE N'spa.%';",
            r => (Key: r.GetString(0), Type: r.IsDBNull(1) ? null : r.GetString(1)));

        Assert.Equal(3, rows.Count);
        foreach (var (key, type) in rows)
        {
            Assert.True(type == $"{Codes.BizManufacturing}+{Codes.BizRetail}",
                        $"{key} の業態が {type} になっています。");
        }
    }

    [SkippableFact]
    public void 業態の列は_連ねた指定が入る長さがある()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        /* MANUFACTURING+RETAIL で 20 文字。
           もとの nvarchar(20) のままだと、ぎりぎり入るだけで
           業態を 3 つ連ねた機能を足した瞬間に切り捨てられる */
        var length = Convert.ToInt32(Db.Value!.Scalar(@"
SELECT c.max_length / 2 FROM sys.columns c
WHERE c.object_id = OBJECT_ID('dbo.m_feature') AND c.name = N'BusinessType';"));

        Assert.True(length >= 40, $"m_feature.BusinessType が nvarchar({length}) です。");
    }

    [SkippableFact]
    public void 設定の既定値が_読める()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        var s = Service();

        Assert.InRange(s.WarnPercent, 0m, 100m);
        Assert.True(s.CostMethod is Codes.CostMethodLatest or Codes.CostMethodAverage);
    }

    [SkippableFact]
    public void 店舗の一覧が_例外なく読める()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        // 1 件も無くても落ちないこと (入れる前に画面を開くのが普通の順番)
        var stores = Service().ListStores(activeOnly: false);
        Assert.NotNull(stores);

        var stock = Service().ListStoreStock();
        Assert.NotNull(stock);
    }
}
