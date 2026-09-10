using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

public class VoucherTaxCalculatorTests
{
    private static Dictionary<string, TaxClass> Taxes => new(StringComparer.OrdinalIgnoreCase)
    {
        ["T10"] = new TaxClass { TaxCode = "T10", TaxName = "課税仕入10%", TaxRate = 0.10m, NationalRate = 0.078m },
        ["T08"] = new TaxClass { TaxCode = "T08", TaxName = "課税仕入8%", TaxRate = 0.08m, NationalRate = 0.0624m },
        ["T00"] = new TaxClass { TaxCode = "T00", TaxName = "対象外", TaxRate = 0m },
    };

    private static Journal WithLines(params (decimal Amount, string? TaxCode)[] lines)
    {
        var j = new Journal { JournalDate = new DateTime(2026, 9, 20) };
        var no = 1;
        foreach (var (amount, taxCode) in lines)
        {
            var rate = taxCode is not null && Taxes.TryGetValue(taxCode, out var t) ? t.TaxRate : 0m;
            j.Lines.Add(new JournalLine
            {
                LineNo = no++,
                DrCr = Codes.Debit,
                AccountCode = "6250",
                Amount = amount,
                TaxCode = taxCode,
                TaxAmount = Math.Floor(amount * rate),
            });
        }
        return j;
    }

    [Fact]
    public void 端数が出ない場合は伝票単位でも差が出ない()
    {
        var j = WithLines((1_000m, "T10"), (2_000m, "T10"));
        var result = VoucherTaxCalculator.Calculate(j, Taxes, apply: false);

        Assert.Equal(300m, result.BeforeTax);
        Assert.Equal(300m, result.AfterTax);
        Assert.False(result.HasAdjustment);
    }

    [Fact]
    public void 明細ごとの切捨てで生じた差を伝票単位で埋める()
    {
        // 1,005 × 10% = 100.5 → 明細単位では 100 が 3 つで 300
        // 伝票単位では 3,015 × 10% = 301.5 → 301
        var j = WithLines((1_005m, "T10"), (1_005m, "T10"), (1_005m, "T10"));
        var result = VoucherTaxCalculator.Calculate(j, Taxes, apply: false);

        Assert.Equal(300m, result.BeforeTax);
        Assert.Equal(301m, result.AfterTax);
        Assert.Equal(1m, result.Adjustment);
    }

    [Fact]
    public void 適用すると差額は金額が最大の明細に寄せる()
    {
        var j = WithLines((500m, "T10"), (1_005m, "T10"), (1_005m, "T10"));
        VoucherTaxCalculator.Calculate(j, Taxes, apply: true);

        // 合計 2,510 × 10% = 251。明細単位は 50 + 100 + 100 = 250 なので +1
        Assert.Equal(251m, j.Lines.Sum(l => l.TaxAmount));
        Assert.Equal(1m, j.TaxAdjustment);
        Assert.Equal(TaxCodes.CalcVoucher, j.TaxCalcMode);

        // 最大金額の明細 (1,005 の最初の行) に寄せる
        var biggest = j.Lines.Where(l => l.Amount == 1_005m).OrderBy(l => l.LineNo).First();
        Assert.Equal(101m, biggest.TaxAmount);
    }

    [Fact]
    public void 税区分ごとに別々に計算する()
    {
        var j = WithLines((1_005m, "T10"), (1_005m, "T10"), (1_005m, "T08"), (1_005m, "T08"));
        var result = VoucherTaxCalculator.Calculate(j, Taxes, apply: true);

        Assert.Equal(2, result.Groups.Count);

        var ten = result.Groups.Single(g => g.TaxCode == "T10");
        Assert.Equal(2_010m, ten.NetAmount);
        Assert.Equal(201m, ten.VoucherTax);   // floor(2,010 × 10%)

        var eight = result.Groups.Single(g => g.TaxCode == "T08");
        Assert.Equal(2_010m, eight.NetAmount);
        Assert.Equal(160m, eight.VoucherTax); // floor(2,010 × 8%) = 160.8 → 160
    }

    [Fact]
    public void 税区分のない明細は計算の対象にしない()
    {
        var j = WithLines((1_005m, "T10"), (50_000m, null), (10_000m, "T00"));
        var result = VoucherTaxCalculator.Calculate(j, Taxes, apply: true);

        Assert.Single(result.Groups);
        Assert.Equal(100m, j.Lines[0].TaxAmount);   // floor(1,005 × 10%) のまま
        Assert.Equal(0m, j.Lines[1].TaxAmount);
        Assert.Equal(0m, j.Lines[2].TaxAmount);
    }

    [Fact]
    public void 明細単位に戻すと各明細で計算し直す()
    {
        var j = WithLines((1_005m, "T10"), (1_005m, "T10"), (1_005m, "T10"));
        VoucherTaxCalculator.Calculate(j, Taxes, apply: true);
        Assert.Equal(301m, j.Lines.Sum(l => l.TaxAmount));

        VoucherTaxCalculator.Reset(j, Taxes);

        Assert.Equal(300m, j.Lines.Sum(l => l.TaxAmount));
        Assert.All(j.Lines, l => Assert.Equal(100m, l.TaxAmount));
        Assert.Equal(TaxCodes.CalcLine, j.TaxCalcMode);
        Assert.Equal(0m, j.TaxAdjustment);
    }

    [Fact]
    public void 計算だけの場合は明細を書き換えない()
    {
        var j = WithLines((1_005m, "T10"), (1_005m, "T10"), (1_005m, "T10"));
        VoucherTaxCalculator.Calculate(j, Taxes, apply: false);

        Assert.All(j.Lines, l => Assert.Equal(100m, l.TaxAmount));
        Assert.Equal(TaxCodes.CalcLine, j.TaxCalcMode);
        Assert.Equal(0m, j.TaxAdjustment);
    }
}

public class TaxRoundingTests
{
    [Fact]
    public void 千円未満を切り捨てる()
    {
        Assert.Equal(139_820_000m, TaxReturnService.FloorTo(139_820_999m, 1000m));
        Assert.Equal(0m, TaxReturnService.FloorTo(999m, 1000m));
        Assert.Equal(1_000m, TaxReturnService.FloorTo(1_000m, 1000m));
    }

    [Fact]
    public void 百円未満を切り捨てる()
    {
        Assert.Equal(3_866_800m, TaxReturnService.FloorTo(3_866_899m, 100m));
        Assert.Equal(0m, TaxReturnService.FloorTo(99m, 100m));
    }

    [Fact]
    public void 負の値は0に丸める()
    {
        Assert.Equal(0m, TaxReturnService.FloorTo(-1_500m, 1000m));
        Assert.Equal(0m, TaxReturnService.FloorTo(0m, 1000m));
    }
}

public class ConsumptionTaxModelTests
{
    private static ConsumptionTaxRow Row(string code, byte type, decimal rate, decimal national,
        decimal net, decimal tax) => new()
    {
        TaxCode = code, TaxName = code, TaxType = type, TaxRate = rate,
        NationalRate = national, NetAmount = net, TaxAmount = tax, LineCount = 1,
    };

    private static ConsumptionTaxTrialBalance Sample() => new()
    {
        Rows =
        {
            Row("T10S", TaxCodes.TypeSales, 0.10m, 0.078m, 10_000_000m, 1_000_000m),
            Row("TFRS", TaxCodes.TypeExempt, 0m, 0m, 500_000m, 0m),
            Row("TEXP", TaxCodes.TypeExport, 0m, 0m, 2_000_000m, 0m),
            Row("T10", TaxCodes.TypePurchase, 0.10m, 0.078m, 6_000_000m, 600_000m),
        },
    };

    [Fact]
    public void 種別ごとに集計を切り分ける()
    {
        var tb = Sample();

        Assert.Equal(10_000_000m, tb.TaxableSalesNet);
        Assert.Equal(1_000_000m, tb.TaxableSalesTax);
        Assert.Equal(6_000_000m, tb.TaxablePurchaseNet);
        Assert.Equal(500_000m, tb.ExemptSales);
        Assert.Equal(2_000_000m, tb.ExportSales);
    }

    [Fact]
    public void 帳簿の税額と理論値の差を出す()
    {
        var r = Row("T10", TaxCodes.TypePurchase, 0.10m, 0.078m, 1_000_000m, 999_999m);
        Assert.Equal(100_000m, r.TheoreticalTax);
        Assert.Equal(899_999m, r.Difference);
    }

    [Fact]
    public void 税込金額は税抜と消費税の合計になる()
    {
        var r = Row("T10", TaxCodes.TypePurchase, 0.10m, 0.078m, 1_000_000m, 100_000m);
        Assert.Equal(1_100_000m, r.GrossAmount);
    }

    [Fact]
    public void 国税相当額は国税率で計算する()
    {
        var r = Row("T10S", TaxCodes.TypeSales, 0.10m, 0.078m, 10_000_000m, 1_000_000m);
        Assert.Equal(780_000m, r.NationalTax);
    }
}

public class SimpleTaxationTests
{
    [Theory]
    [InlineData(1, 0.90)]
    [InlineData(2, 0.80)]
    [InlineData(3, 0.70)]
    [InlineData(4, 0.60)]
    [InlineData(5, 0.50)]
    [InlineData(6, 0.40)]
    public void 事業区分ごとのみなし仕入率を返す(int category, double expected)
    {
        Assert.Equal((decimal)expected, TaxCodes.DeemedPurchaseRate(category));
    }

    [Fact]
    public void 想定外の事業区分は第5種として扱う()
    {
        Assert.Equal(0.50m, TaxCodes.DeemedPurchaseRate(99));
    }

    [Fact]
    public void 事業区分の表示名を返す()
    {
        Assert.Contains("卸売業", TaxCodes.SimpleCategoryName(1));
        Assert.Contains("製造業", TaxCodes.SimpleCategoryName(3));
        Assert.Contains("不動産業", TaxCodes.SimpleCategoryName(6));
    }

    [Fact]
    public void 課税方式と申告書の表示名を返す()
    {
        Assert.Equal("原則課税", TaxCodes.MethodName(TaxCodes.MethodGeneral));
        Assert.Equal("簡易課税", TaxCodes.MethodName(TaxCodes.MethodSimple));
        Assert.Equal("消費税申告書", TaxCodes.ReturnTypeName(TaxCodes.ReturnConsumption));
        Assert.Equal("法人税申告書", TaxCodes.ReturnTypeName(TaxCodes.ReturnCorporate));
        Assert.Equal("確定", TaxCodes.ReturnStatusName(TaxCodes.ReturnFixed));
        Assert.Equal("伝票単位", TaxCodes.CalcModeName(TaxCodes.CalcVoucher));
        Assert.Equal("留保", TaxCodes.DispositionName(TaxCodes.DispositionReserve));
        Assert.Equal("社外流出", TaxCodes.DispositionName(TaxCodes.DispositionOutflow));
    }

    [Fact]
    public void 税区分の種別名を返す()
    {
        Assert.Equal("課税売上", TaxCodes.TaxTypeName(TaxCodes.TypeSales));
        Assert.Equal("課税仕入", TaxCodes.TaxTypeName(TaxCodes.TypePurchase));
        Assert.Equal("非課税", TaxCodes.TaxTypeName(TaxCodes.TypeExempt));
        Assert.Equal("免税", TaxCodes.TaxTypeName(TaxCodes.TypeExport));
        Assert.Equal("対象外", TaxCodes.TaxTypeName(TaxCodes.TypeOutOfScope));
    }
}

public class JournalTaxModeTests
{
    [Fact]
    public void 仕訳は既定で明細単位になる()
    {
        var j = new Journal();
        Assert.Equal(TaxCodes.CalcLine, j.TaxCalcMode);
        Assert.Equal("明細単位", j.TaxCalcModeName);
        Assert.Equal(0m, j.TaxAdjustment);
    }

    [Fact]
    public void 明細の消費税額を合計できる()
    {
        var j = new Journal();
        j.Lines.Add(new JournalLine { TaxAmount = 100m });
        j.Lines.Add(new JournalLine { TaxAmount = 201m });
        Assert.Equal(301m, j.TotalTax);
    }
}
