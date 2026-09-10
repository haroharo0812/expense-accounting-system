using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

public class TaxCalculatorTests
{
    private static TaxClass Tax10 => new() { TaxCode = "T10", TaxName = "課税仕入10%", TaxType = 1, TaxRate = 0.10m, IsDeductible = true };
    private static TaxClass Tax8 => new() { TaxCode = "T08", TaxName = "課税仕入8%", TaxType = 1, TaxRate = 0.08m, IsDeductible = true };
    private static TaxClass TaxFree => new() { TaxCode = "T00", TaxName = "対象外", TaxType = 0, TaxRate = 0m, IsDeductible = false };
    private static TaxClass TaxNonDeductible => new() { TaxCode = "T10S", TaxName = "課税売上10%", TaxType = 2, TaxRate = 0.10m, IsDeductible = false };

    [Theory]
    [InlineData(1100, 100, 1000)]
    [InlineData(1000, 90, 910)]      // 1000 * 10/110 = 90.909… → 切捨て 90
    [InlineData(1580, 143, 1437)]    // 1580 * 10/110 = 143.63… → 143
    [InlineData(1, 0, 1)]
    [InlineData(11, 1, 10)]
    public void 税込金額から10パーセントの消費税を切捨てで求める(decimal amount, decimal expectedTax, decimal expectedNet)
    {
        var r = TaxCalculator.Calculate(amount, Tax10, hasInvoiceReg: true, transitionRate: 0.8m);

        Assert.Equal(expectedTax, r.TaxAmount);
        Assert.Equal(expectedNet, r.NetAmount);
        Assert.Equal(amount, r.NetAmount + r.TaxAmount);
    }

    [Fact]
    public void 軽減税率8パーセントを計算できる()
    {
        var r = TaxCalculator.Calculate(1080m, Tax8, hasInvoiceReg: true, transitionRate: 0.8m);

        Assert.Equal(80m, r.TaxAmount);
        Assert.Equal(1000m, r.NetAmount);
        Assert.Equal(80m, r.DeductibleTax);
        Assert.Equal(0m, r.NonDeductibleTax);
    }

    [Fact]
    public void 対象外の税区分では税額が発生しない()
    {
        var r = TaxCalculator.Calculate(5000m, TaxFree, hasInvoiceReg: false, transitionRate: 0.8m);

        Assert.Equal(0m, r.TaxAmount);
        Assert.Equal(5000m, r.NetAmount);
        Assert.Equal(5000m, r.ExpenseCharge);
    }

    [Fact]
    public void 適格請求書があれば全額が控除対象になる()
    {
        var r = TaxCalculator.Calculate(11000m, Tax10, hasInvoiceReg: true, transitionRate: 0.8m);

        Assert.Equal(1000m, r.TaxAmount);
        Assert.Equal(1000m, r.DeductibleTax);
        Assert.Equal(0m, r.NonDeductibleTax);
        Assert.Equal(10000m, r.ExpenseCharge);
    }

    [Fact]
    public void 適格請求書がない場合は経過措置の割合だけ控除し残りを費用に算入する()
    {
        // 8800円 → 税額800円 / 80%控除 → 控除640円・控除対象外160円
        var r = TaxCalculator.Calculate(8800m, Tax10, hasInvoiceReg: false, transitionRate: 0.8m);

        Assert.Equal(800m, r.TaxAmount);
        Assert.Equal(640m, r.DeductibleTax);
        Assert.Equal(160m, r.NonDeductibleTax);
        Assert.Equal(8160m, r.ExpenseCharge);   // 税抜8000 + 控除対象外160
        Assert.Equal(r.Amount, r.ExpenseCharge + r.DeductibleTax);
    }

    [Fact]
    public void 経過措置50パーセントの期間では半分だけ控除する()
    {
        var r = TaxCalculator.Calculate(11000m, Tax10, hasInvoiceReg: false, transitionRate: 0.5m);

        Assert.Equal(500m, r.DeductibleTax);
        Assert.Equal(500m, r.NonDeductibleTax);
        Assert.Equal(10500m, r.ExpenseCharge);
    }

    [Fact]
    public void 経過措置が終了すると全額が控除対象外になる()
    {
        var r = TaxCalculator.Calculate(11000m, Tax10, hasInvoiceReg: false, transitionRate: 0m);

        Assert.Equal(0m, r.DeductibleTax);
        Assert.Equal(1000m, r.NonDeductibleTax);
        Assert.Equal(11000m, r.ExpenseCharge);
    }

    [Fact]
    public void 控除対象外の税区分では控除額が0になる()
    {
        var r = TaxCalculator.Calculate(11000m, TaxNonDeductible, hasInvoiceReg: true, transitionRate: 0.8m);

        Assert.Equal(1000m, r.TaxAmount);
        Assert.Equal(0m, r.DeductibleTax);
        Assert.Equal(1000m, r.NonDeductibleTax);
    }

    [Theory]
    [InlineData(TaxRounding.Floor, 143)]
    [InlineData(TaxRounding.Round, 144)]
    [InlineData(TaxRounding.Ceiling, 144)]
    public void 端数処理の方式を切り替えられる(TaxRounding mode, decimal expected)
    {
        // 1580 * 10 / 110 = 143.636…
        var r = TaxCalculator.Calculate(1580m, Tax10, hasInvoiceReg: true, transitionRate: 0.8m, mode: mode);
        Assert.Equal(expected, r.TaxAmount);
    }

    [Theory]
    [InlineData("FLOOR", TaxRounding.Floor)]
    [InlineData("ROUND", TaxRounding.Round)]
    [InlineData("ceiling", TaxRounding.Ceiling)]
    [InlineData("", TaxRounding.Floor)]
    [InlineData(null, TaxRounding.Floor)]
    public void 端数処理の設定値を解釈できる(string? value, TaxRounding expected)
    {
        Assert.Equal(expected, TaxCalculator.ParseRounding(value));
    }

    [Fact]
    public void 発生日から適用される経過措置の割合を判定する()
    {
        var transitions = new List<InvoiceTransition>
        {
            new() { StartDate = new DateTime(2023, 10, 1), EndDate = new DateTime(2026, 9, 30), DeductionRate = 0.8m },
            new() { StartDate = new DateTime(2026, 10, 1), EndDate = new DateTime(2029, 9, 30), DeductionRate = 0.5m },
            new() { StartDate = new DateTime(2029, 10, 1), EndDate = new DateTime(2999, 12, 31), DeductionRate = 0m },
        };

        Assert.Equal(0.8m, TaxCalculator.FindTransitionRate(transitions, new DateTime(2026, 9, 30)));
        Assert.Equal(0.5m, TaxCalculator.FindTransitionRate(transitions, new DateTime(2026, 10, 1)));
        Assert.Equal(0m, TaxCalculator.FindTransitionRate(transitions, new DateTime(2030, 4, 1)));
        Assert.Equal(0m, TaxCalculator.FindTransitionRate(transitions, new DateTime(2020, 1, 1)));
    }

    [Fact]
    public void 明細に計算結果を反映できる()
    {
        var line = new ExpenseLine { Amount = 8800m, ExpenseDate = new DateTime(2026, 8, 1) };

        TaxCalculator.Apply(line, Tax10, hasInvoiceReg: false, transitionRate: 0.8m, mode: TaxRounding.Floor);

        Assert.Equal("T10", line.TaxCode);
        Assert.Equal(800m, line.TaxAmount);
        Assert.Equal(8000m, line.NetAmount);
        Assert.Equal(640m, line.DeductibleTax);
        Assert.Equal(160m, line.NonDeductibleTax);
        Assert.Equal(8160m, line.ExpenseChargeAmount);
        Assert.False(line.HasInvoiceReg);
    }

    [Fact]
    public void 税額が金額を超えないようにする()
    {
        var extreme = new TaxClass { TaxCode = "X", TaxName = "極端", TaxType = 1, TaxRate = 0.999m, IsDeductible = true };
        var r = TaxCalculator.Calculate(10m, extreme, hasInvoiceReg: true, transitionRate: 1m);

        Assert.True(r.TaxAmount <= 10m);
        Assert.True(r.NetAmount >= 0m);
    }
}
