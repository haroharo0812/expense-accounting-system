using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 給与計算に使う料率。システム設定から読み込む。
/// 料率が改定されたときに設定を書き換えるだけで済むよう、コードに数値を埋め込まない。
/// </summary>
public sealed class PayrollRates
{
    /// <summary>健康保険料率(%)。労使折半のため本人負担はこの半分。</summary>
    public decimal HealthRate { get; set; } = 9.98m;

    /// <summary>介護保険料率(%)。対象年齢以上に加算する。労使折半。</summary>
    public decimal CareRate { get; set; } = 1.59m;

    /// <summary>介護保険料の加算が始まる年齢。</summary>
    public int CareAge { get; set; } = 40;

    /// <summary>厚生年金保険料率(%)。労使折半。</summary>
    public decimal PensionRate { get; set; } = 18.30m;

    /// <summary>雇用保険料率(%)。本人負担分 (折半ではない)。</summary>
    public decimal EmploymentRate { get; set; } = 0.55m;

    /// <summary>時間外手当の割増率(%)。</summary>
    public decimal OvertimeRate { get; set; } = 125m;

    /// <summary>時間単価を求めるときの月間所定労働時間。</summary>
    public decimal MonthlyHours { get; set; } = 160m;

    /// <summary>基礎控除 (年額)。</summary>
    public decimal BasicDeduction { get; set; } = 480000m;

    /// <summary>扶養親族等 1 人あたりの控除 (年額)。</summary>
    public decimal DependentDeduction { get; set; } = 380000m;
}

/// <summary>
/// 給与計算の計算部分。データベースに触れないため、値を入れるだけで結果を確かめられる。
///
/// 所得税は源泉徴収税額表 (月額表) を持たず、
/// 「年間の税額を求めて 12 で割る」方法で概算する。
/// 年末調整で精算されることを前提とした近似であり、税額表とは 1 円単位で一致しない。
/// この割り切りは設計書の制約事項にも記載している。
/// </summary>
public static class PayrollCalculator
{
    /*================================================================
     * 社会保険
     *==============================================================*/

    /// <summary>報酬月額に当たる健康保険の等級を返す。表の外なら上下限の等級を返す。</summary>
    public static InsuranceGrade? FindGrade(IReadOnlyList<InsuranceGrade> grades, decimal monthly)
    {
        if (grades.Count == 0) return null;

        var hit = grades.FirstOrDefault(g => g.Matches(monthly));
        if (hit is not null) return hit;

        var ordered = grades.OrderBy(g => g.StandardAmount).ToList();
        return monthly < ordered[0].LowerAmount ? ordered[0] : ordered[^1];
    }

    /// <summary>標準報酬月額。等級表が無いときは報酬月額をそのまま使う。</summary>
    public static decimal StandardAmount(IReadOnlyList<InsuranceGrade> grades, decimal monthly) =>
        FindGrade(grades, monthly)?.StandardAmount ?? monthly;

    /// <summary>
    /// 厚生年金の標準報酬月額。健康保険より等級の幅が狭く、
    /// 下限・上限の外側は下限額・上限額に丸められる。
    /// </summary>
    public static decimal PensionStandardAmount(IReadOnlyList<InsuranceGrade> grades, decimal monthly)
    {
        var withPension = grades.Where(g => g.HasPension).OrderBy(g => g.StandardAmount).ToList();
        if (withPension.Count == 0) return StandardAmount(grades, monthly);

        var hit = withPension.FirstOrDefault(g => g.Matches(monthly));
        if (hit is not null) return hit.StandardAmount;

        return monthly < withPension[0].LowerAmount
            ? withPension[0].StandardAmount
            : withPension[^1].StandardAmount;
    }

    /// <summary>健康保険料 (本人負担)。介護保険の対象年齢なら介護保険料を上乗せする。</summary>
    public static decimal HealthInsurance(decimal standardAmount, PayrollRates rates, int? age)
    {
        var rate = rates.HealthRate;
        if (age is { } a && a >= rates.CareAge) rate += rates.CareRate;

        return Floor(standardAmount * rate / 100m / 2m);
    }

    /// <summary>厚生年金保険料 (本人負担)。</summary>
    public static decimal PensionInsurance(decimal pensionStandardAmount, PayrollRates rates) =>
        Floor(pensionStandardAmount * rates.PensionRate / 100m / 2m);

    /// <summary>雇用保険料 (本人負担)。標準報酬ではなく、その月の総支給額にかかる。</summary>
    public static decimal EmploymentInsurance(decimal totalEarning, PayrollRates rates) =>
        Floor(totalEarning * rates.EmploymentRate / 100m);

    /*================================================================
     * 時間外手当
     *==============================================================*/

    /// <summary>
    /// 時間外手当。割増賃金の基礎になる手当の合計を月間所定労働時間で割り、
    /// 割増率を掛けて時間数を掛ける。1 円未満は切り上げる (本人に不利にしない)。
    /// </summary>
    public static decimal Overtime(decimal overtimeBase, decimal hours, PayrollRates rates)
    {
        if (hours <= 0 || rates.MonthlyHours <= 0) return 0m;

        var hourly = overtimeBase / rates.MonthlyHours;
        return Math.Ceiling(hourly * rates.OvertimeRate / 100m * hours);
    }

    /*================================================================
     * 所得税
     *==============================================================*/

    /// <summary>給与所得控除額 (年額)。</summary>
    public static decimal EmploymentIncomeDeduction(decimal annualPayment) => annualPayment switch
    {
        <= 0 => 0m,
        <= 1_625_000m => Math.Min(550_000m, annualPayment),
        <= 1_800_000m => annualPayment * 0.40m - 100_000m,
        <= 3_600_000m => annualPayment * 0.30m + 80_000m,
        <= 6_600_000m => annualPayment * 0.20m + 440_000m,
        <= 8_500_000m => annualPayment * 0.10m + 1_100_000m,
        _ => 1_950_000m,
    };

    /// <summary>所得税の速算表 (復興特別所得税を含まない年額)。</summary>
    public static decimal AnnualIncomeTax(decimal taxableIncome) => taxableIncome switch
    {
        <= 0 => 0m,
        <= 1_950_000m => taxableIncome * 0.05m,
        <= 3_300_000m => taxableIncome * 0.10m - 97_500m,
        <= 6_950_000m => taxableIncome * 0.20m - 427_500m,
        <= 9_000_000m => taxableIncome * 0.23m - 636_000m,
        <= 18_000_000m => taxableIncome * 0.33m - 1_536_000m,
        <= 40_000_000m => taxableIncome * 0.40m - 2_796_000m,
        _ => taxableIncome * 0.45m - 4_796_000m,
    };

    /// <summary>復興特別所得税 (2.1%) を上乗せした税額。</summary>
    public static decimal WithReconstructionTax(decimal tax) => tax * 1.021m;

    /// <summary>課税される所得金額。1,000 円未満は切り捨てる。</summary>
    public static decimal TaxableIncome(decimal annualPayment, decimal socialInsurance,
        int dependents, PayrollRates rates)
    {
        var deduction = EmploymentIncomeDeduction(annualPayment)
                      + socialInsurance
                      + rates.BasicDeduction
                      + dependents * rates.DependentDeduction;

        var income = annualPayment - deduction;
        return income <= 0 ? 0m : Math.Floor(income / 1000m) * 1000m;
    }

    /// <summary>
    /// その月の源泉所得税。課税支給額と社会保険料を 12 倍して年間の税額を求め、
    /// 12 で割って 10 円未満を切り捨てる。
    /// </summary>
    public static decimal MonthlyIncomeTax(decimal taxableEarning, decimal socialInsurance,
        int dependents, PayrollRates rates)
    {
        var annual = TaxableIncome(taxableEarning * 12m, socialInsurance * 12m, dependents, rates);
        var tax = WithReconstructionTax(AnnualIncomeTax(annual));
        if (tax <= 0) return 0m;

        return Math.Floor(tax / 12m / 10m) * 10m;
    }

    /// <summary>年間の源泉徴収税額。源泉徴収票に載せる金額で、100 円未満を切り捨てる。</summary>
    public static decimal AnnualWithholdingTax(decimal annualPayment, decimal socialInsurance,
        int dependents, PayrollRates rates)
    {
        var taxable = TaxableIncome(annualPayment, socialInsurance, dependents, rates);
        var tax = WithReconstructionTax(AnnualIncomeTax(taxable));
        if (tax <= 0) return 0m;

        return Math.Floor(tax / 100m) * 100m;
    }

    /// <summary>1 円未満の切り捨て。社会保険料はこの丸めで統一する。</summary>
    private static decimal Floor(decimal value) => Math.Floor(value);
}
