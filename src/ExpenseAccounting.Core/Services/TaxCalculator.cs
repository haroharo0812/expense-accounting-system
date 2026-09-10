using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

public enum TaxRounding
{
    /// <summary>切捨て (既定)。</summary>
    Floor,
    /// <summary>四捨五入。</summary>
    Round,
    /// <summary>切上げ。</summary>
    Ceiling,
}

/// <summary>1明細分の消費税計算結果。</summary>
public readonly record struct TaxResult(
    decimal Amount,
    decimal TaxAmount,
    decimal NetAmount,
    decimal DeductibleTax,
    decimal NonDeductibleTax)
{
    /// <summary>費用として計上する額 (税抜額 + 控除対象外消費税)。</summary>
    public decimal ExpenseCharge => NetAmount + NonDeductibleTax;
}

/// <summary>
/// 税抜経理方式・税込入力を前提とした消費税計算。
///
/// ・税額     = 税込額 × 税率 ÷ (1 + 税率)  を明細単位で端数処理
/// ・適格請求書発行事業者以外からの課税仕入れは、経過措置の控除割合を適用し、
///   控除できない部分は費用に算入する。
/// </summary>
public static class TaxCalculator
{
    public static TaxRounding ParseRounding(string? value) => value?.Trim().ToUpperInvariant() switch
    {
        "ROUND"   => TaxRounding.Round,
        "CEILING" => TaxRounding.Ceiling,
        _         => TaxRounding.Floor,
    };

    public static decimal RoundYen(decimal value, TaxRounding mode) => mode switch
    {
        TaxRounding.Round   => Math.Round(value, 0, MidpointRounding.AwayFromZero),
        TaxRounding.Ceiling => Math.Ceiling(value),
        _                   => Math.Floor(value),
    };

    /// <summary>
    /// 明細1件の税額を計算する。
    /// </summary>
    /// <param name="amount">税込金額</param>
    /// <param name="tax">税区分</param>
    /// <param name="hasInvoiceReg">適格請求書 (インボイス) があるか</param>
    /// <param name="transitionRate">
    /// 適格請求書がない場合の控除割合 (0.8 / 0.5 / 0)。
    /// hasInvoiceReg が true の場合は使用しない。
    /// </param>
    /// <param name="mode">端数処理</param>
    public static TaxResult Calculate(
        decimal amount,
        TaxClass tax,
        bool hasInvoiceReg,
        decimal transitionRate,
        TaxRounding mode = TaxRounding.Floor)
    {
        if (tax.TaxRate <= 0m)
        {
            // 対象外・非課税・免税 : 税額なし
            return new TaxResult(amount, 0m, amount, 0m, 0m);
        }

        var taxAmount = RoundYen(amount * tax.TaxRate / (1m + tax.TaxRate), mode);
        if (taxAmount > amount) taxAmount = amount;
        var netAmount = amount - taxAmount;

        if (!tax.IsDeductible)
        {
            // 仕入税額控除の対象外 (課税売上の税区分を経費に使った場合など)
            return new TaxResult(amount, taxAmount, netAmount, 0m, taxAmount);
        }

        if (hasInvoiceReg)
        {
            return new TaxResult(amount, taxAmount, netAmount, taxAmount, 0m);
        }

        var rate = Math.Clamp(transitionRate, 0m, 1m);
        var deductible = RoundYen(taxAmount * rate, mode);
        return new TaxResult(amount, taxAmount, netAmount, deductible, taxAmount - deductible);
    }

    /// <summary>指定日に適用される経過措置の控除割合を求める。該当がなければ 0。</summary>
    public static decimal FindTransitionRate(IEnumerable<InvoiceTransition> transitions, DateTime date)
    {
        var d = date.Date;
        foreach (var t in transitions)
        {
            if (d >= t.StartDate.Date && d <= t.EndDate.Date) return t.DeductionRate;
        }
        return 0m;
    }

    /// <summary>明細に税計算結果を反映する。</summary>
    public static void Apply(ExpenseLine line, TaxClass tax, bool hasInvoiceReg, decimal transitionRate, TaxRounding mode)
    {
        var r = Calculate(line.Amount, tax, hasInvoiceReg, transitionRate, mode);
        line.TaxCode = tax.TaxCode;
        line.TaxAmount = r.TaxAmount;
        line.NetAmount = r.NetAmount;
        line.DeductibleTax = r.DeductibleTax;
        line.NonDeductibleTax = r.NonDeductibleTax;
        line.HasInvoiceReg = hasInvoiceReg;
    }
}
