using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Tests;

public class ProductModelTests
{
    private static Product Single(decimal price, decimal cost) => new()
    {
        ProductCode = "A1", ProductName = "単品", ProductType = Codes.ProductSingle,
        StandardPrice = price, StandardCost = cost,
    };

    [Fact]
    public void 標準の粗利と粗利率を求める()
    {
        var p = Single(88_000m, 62_000m);

        Assert.Equal(26_000m, p.StandardMargin);
        Assert.Equal(29.5m, p.StandardMarginRate);   // 26,000 / 88,000 = 29.54..%
    }

    [Fact]
    public void 売価が0なら粗利率は0にする()
    {
        Assert.Equal(0m, Single(0m, 1_000m).StandardMarginRate);
    }

    [Fact]
    public void セット品と加工品は構成を持つ種別として扱う()
    {
        Assert.False(new Product { ProductType = Codes.ProductSingle }.IsComposite);
        Assert.True(new Product { ProductType = Codes.ProductSet }.IsComposite);
        Assert.True(new Product { ProductType = Codes.ProductProcessed }.IsComposite);
    }

    [Fact]
    public void 既定の仕入先は明示指定を優先し次に優先順位で決まる()
    {
        var p = Single(100m, 50m);
        p.Suppliers.AddRange(new[]
        {
            new ProductSupplier { PartnerCode = "P1", Priority = 1, PurchasePrice = 60m },
            new ProductSupplier { PartnerCode = "P2", Priority = 5, PurchasePrice = 50m, IsPrimary = true },
        });

        Assert.Equal("P2", p.PrimarySupplier!.PartnerCode);
    }

    [Fact]
    public void 既定が未指定なら優先順位の高いものを使う()
    {
        var p = Single(100m, 50m);
        p.Suppliers.AddRange(new[]
        {
            new ProductSupplier { PartnerCode = "P1", Priority = 9, PurchasePrice = 40m },
            new ProductSupplier { PartnerCode = "P2", Priority = 2, PurchasePrice = 50m },
        });

        Assert.Equal("P2", p.PrimarySupplier!.PartnerCode);
    }

    [Fact]
    public void 無効な仕入先は既定の候補にしない()
    {
        var p = Single(100m, 50m);
        p.Suppliers.Add(new ProductSupplier { PartnerCode = "P1", Priority = 1, IsPrimary = true, IsActive = false });

        Assert.Null(p.PrimarySupplier);
    }

    [Fact]
    public void 種別の表示名を返す()
    {
        Assert.Equal("単品", Codes.ProductTypeName(Codes.ProductSingle));
        Assert.Equal("セット品", Codes.ProductTypeName(Codes.ProductSet));
        Assert.Equal("加工品", Codes.ProductTypeName(Codes.ProductProcessed));
    }
}

public class ProductCostBreakdownTests
{
    [Fact]
    public void 単品の原価は登録した標準原価をそのまま使う()
    {
        var b = new ProductCostBreakdown
        {
            ProductType = Codes.ProductSingle,
            OwnCost = 62_000m,
            ComponentCost = 99_999m,   // 単品では使わない
            ProcessingCost = 5_000m,
        };

        Assert.Equal(62_000m, b.TotalCost);
    }

    [Fact]
    public void セット品の原価は構成品の合計に加工費を足す()
    {
        var b = new ProductCostBreakdown
        {
            ProductType = Codes.ProductSet,
            OwnCost = 1m,              // セット品では使わない
            ComponentCost = 74_650m,
            ProcessingCost = 6_600m,
        };

        Assert.Equal(81_250m, b.TotalCost);
    }

    [Fact]
    public void 構成品の金額は数量かける単位原価()
    {
        var c = new ProductComponent { Quantity = 2.5m, UnitCost = 7_700m };
        Assert.Equal(19_250m, c.Amount);
    }
}

public class SalesQuotationModelTests
{
    private static SalesQuotationLine Line(decimal net, decimal costNet) => new()
    {
        ItemName = "商品", Quantity = 1m, NetAmount = net, CostNetAmount = costNet,
    };

    [Fact]
    public void 明細の粗利は税抜どうしの差になる()
    {
        var l = Line(100_000m, 70_000m);

        Assert.Equal(30_000m, l.GrossProfit);
        Assert.Equal(30m, l.MarginRate);
    }

    [Fact]
    public void 逆ざやの明細は粗利が負になる()
    {
        var l = Line(50_000m, 60_000m);

        Assert.Equal(-10_000m, l.GrossProfit);
        Assert.Equal(-20m, l.MarginRate);
    }

    [Fact]
    public void 編集できるのは作成中と提出済だけ()
    {
        Assert.True(new SalesQuotation { Status = Codes.SqDraft }.IsEditable);
        Assert.True(new SalesQuotation { Status = Codes.SqSubmitted }.IsEditable);
        Assert.False(new SalesQuotation { Status = Codes.SqAccepted }.IsEditable);
        Assert.False(new SalesQuotation { Status = Codes.SqLost }.IsEditable);
        Assert.False(new SalesQuotation { Status = Codes.SqCanceled }.IsEditable);
    }

    [Fact]
    public void 期限切れの判定は結果が出ていない見積だけが対象()
    {
        var expired = new SalesQuotation
        {
            Status = Codes.SqSubmitted, ExpiryDate = DateTime.Today.AddDays(-1),
        };
        var accepted = new SalesQuotation
        {
            Status = Codes.SqAccepted, ExpiryDate = DateTime.Today.AddDays(-1),
        };

        Assert.True(expired.IsExpired);
        Assert.False(accepted.IsExpired);   // 受注済みなら期限切れとは呼ばない
    }

    [Fact]
    public void 発注は明細の仕入先ごとに分かれる()
    {
        var q = new SalesQuotation();
        q.Lines.Add(new SalesQuotationLine { SupplierPartnerCode = "P0010" });
        q.Lines.Add(new SalesQuotationLine { SupplierPartnerCode = "P0020" });
        q.Lines.Add(new SalesQuotationLine { SupplierPartnerCode = "P0010" });
        q.Lines.Add(new SalesQuotationLine { SupplierPartnerCode = null });

        Assert.Equal(new[] { "P0010", "P0020" }, q.SupplierCodes.ToArray());
    }

    [Fact]
    public void 見積全体の粗利率は税抜売上に対する割合()
    {
        var q = new SalesQuotation { NetAmount = 1_966_000m, GrossProfit = 612_272m };
        Assert.Equal(31.1m, q.MarginRate);
    }

    [Fact]
    public void 状態の表示名を返す()
    {
        Assert.Equal("作成中", Codes.SalesQuoteStatusName(Codes.SqDraft));
        Assert.Equal("提出済", Codes.SalesQuoteStatusName(Codes.SqSubmitted));
        Assert.Equal("受注", Codes.SalesQuoteStatusName(Codes.SqAccepted));
        Assert.Equal("失注", Codes.SalesQuoteStatusName(Codes.SqLost));
    }
}

public class SalesProfitRowTests
{
    private static SalesProfitRow Row(decimal planSales, decimal planCost,
        decimal actualSales, decimal actualCost, int invoices, int orders) => new()
    {
        PlanSalesNet = planSales,
        PlanCostNet = planCost,
        PlanGrossProfit = planSales - planCost,
        ActualSalesNet = actualSales,
        ActualCostNet = actualCost,
        ActualGrossProfit = actualSales - actualCost,
        InvoiceCount = invoices,
        OrderCount = orders,
    };

    [Fact]
    public void 予定より原価が安く済めば差異はプラスになる()
    {
        var r = Row(1_966_000m, 1_353_728m, 1_966_000m, 1_341_728m, 1, 2);

        Assert.Equal(612_272m, r.PlanGrossProfit);
        Assert.Equal(624_272m, r.ActualGrossProfit);
        Assert.Equal(12_000m, r.ProfitDifference);
        Assert.True(r.HasActual);
    }

    [Fact]
    public void 請求も発注もなければ実績なしとして扱う()
    {
        var r = Row(492_000m, 372_182m, 0m, 0m, 0, 0);

        Assert.False(r.HasActual);
        Assert.Equal(0m, r.ActualMarginRate);
    }

    [Fact]
    public void 粗利率は予定と実績のそれぞれで計算する()
    {
        var r = Row(1_000_000m, 700_000m, 1_000_000m, 650_000m, 1, 1);

        Assert.Equal(30m, r.PlanMarginRate);
        Assert.Equal(35m, r.ActualMarginRate);
    }
}

public class InvoiceCostTests
{
    [Fact]
    public void 請求書は原価を持つと粗利率を出せる()
    {
        var inv = new Invoice { NetAmount = 200_000m, CostAmount = 154_000m, CostNetAmount = 140_000m };
        inv.GrossProfit = inv.NetAmount - inv.CostNetAmount;

        Assert.True(inv.HasCost);
        Assert.Equal(60_000m, inv.GrossProfit);
        Assert.Equal(30m, inv.MarginRate);
    }

    [Fact]
    public void 原価のない請求書は物販扱いにしない()
    {
        var inv = new Invoice { NetAmount = 200_000m };

        Assert.False(inv.HasCost);
        Assert.Equal(0m, inv.MarginRate);
    }
}
