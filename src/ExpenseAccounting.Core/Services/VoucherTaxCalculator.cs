using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>伝票単位で消費税を計算し直した結果。</summary>
public sealed record VoucherTaxResult(
    decimal BeforeTax,
    decimal AfterTax,
    IReadOnlyList<VoucherTaxGroup> Groups)
{
    /// <summary>明細単位の合計と、伝票単位で計算し直した額との差。</summary>
    public decimal Adjustment => AfterTax - BeforeTax;

    public bool HasAdjustment => Adjustment != 0m;
}

/// <summary>税区分ごとの計算内訳。</summary>
public sealed record VoucherTaxGroup(
    string TaxCode,
    string TaxName,
    decimal TaxRate,
    decimal NetAmount,
    decimal LineTax,
    decimal VoucherTax,
    int LineCount)
{
    public decimal Difference => VoucherTax - LineTax;
}

/// <summary>
/// 伝票単位の消費税計算。
///
/// 本システムは明細ごとに端数処理するのが既定だが、取引先の請求書が
/// 「税抜の合計に税率を掛けて 1 回だけ端数処理する」形になっていることがある。
/// その場合に帳簿の税額を請求書と一致させるための計算。
///
///   明細単位 : 各明細で floor(税抜 × 税率) を求め、その合計を消費税額とする
///   伝票単位 : 税区分ごとに floor(税抜の合計 × 税率) を求め、その合計を消費税額とする
///
/// 差額は、その税区分で金額が最も大きい明細に寄せる。1 円のずれを機械的に配分すると
/// 元帳の内訳が読みにくくなるため、寄せ先を 1 行に決めている。
/// </summary>
public static class VoucherTaxCalculator
{
    /// <summary>
    /// 伝票単位で計算し直す。<paramref name="apply"/> が true なら明細の税額を書き換える。
    /// </summary>
    public static VoucherTaxResult Calculate(Journal journal, IReadOnlyDictionary<string, TaxClass> taxes, bool apply)
    {
        var groups = new List<VoucherTaxGroup>();
        var before = journal.Lines.Sum(l => l.TaxAmount);

        // 税区分が付いていて税率のある明細だけが対象
        var targets = journal.Lines
            .Where(l => !string.IsNullOrWhiteSpace(l.TaxCode)
                        && taxes.TryGetValue(l.TaxCode!, out var t) && t.TaxRate > 0m)
            .GroupBy(l => l.TaxCode!, StringComparer.OrdinalIgnoreCase);

        foreach (var group in targets)
        {
            var tax = taxes[group.Key];
            var lines = group.ToList();

            var net = lines.Sum(l => l.Amount);
            var lineTax = lines.Sum(l => l.TaxAmount);
            var voucherTax = Math.Floor(net * tax.TaxRate);

            groups.Add(new VoucherTaxGroup(
                tax.TaxCode, tax.TaxName, tax.TaxRate, net, lineTax, voucherTax, lines.Count));

            if (!apply) continue;

            var diff = voucherTax - lineTax;
            if (diff == 0m) continue;

            // 差額は、その税区分で最も金額の大きい明細に寄せる
            var target = lines.OrderByDescending(l => l.Amount).ThenBy(l => l.LineNo).First();
            target.TaxAmount += diff;
        }

        var after = apply
            ? journal.Lines.Sum(l => l.TaxAmount)
            : before + groups.Sum(g => g.Difference);

        if (apply)
        {
            journal.TaxCalcMode = TaxCodes.CalcVoucher;
            journal.TaxAdjustment = after - before;
        }

        return new VoucherTaxResult(before, after, groups);
    }

    /// <summary>
    /// 明細単位に戻す。各明細の税額を 税抜 × 税率 で計算し直す。
    /// </summary>
    public static VoucherTaxResult Reset(Journal journal, IReadOnlyDictionary<string, TaxClass> taxes)
    {
        var before = journal.Lines.Sum(l => l.TaxAmount);
        var groups = new List<VoucherTaxGroup>();

        foreach (var group in journal.Lines
            .Where(l => !string.IsNullOrWhiteSpace(l.TaxCode)
                        && taxes.TryGetValue(l.TaxCode!, out var t) && t.TaxRate > 0m)
            .GroupBy(l => l.TaxCode!, StringComparer.OrdinalIgnoreCase))
        {
            var tax = taxes[group.Key];
            var lines = group.ToList();

            foreach (var line in lines) line.TaxAmount = Math.Floor(line.Amount * tax.TaxRate);

            var net = lines.Sum(l => l.Amount);
            var lineTax = lines.Sum(l => l.TaxAmount);

            groups.Add(new VoucherTaxGroup(
                tax.TaxCode, tax.TaxName, tax.TaxRate, net, lineTax, Math.Floor(net * tax.TaxRate), lines.Count));
        }

        var after = journal.Lines.Sum(l => l.TaxAmount);

        journal.TaxCalcMode = TaxCodes.CalcLine;
        journal.TaxAdjustment = 0m;

        return new VoucherTaxResult(before, after, groups);
    }
}
