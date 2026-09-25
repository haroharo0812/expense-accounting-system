using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Hr;

/// <summary>
/// 源泉徴収票 1 枚の表示と印刷 (WinForms 版 WithholdingSlipForm)。
/// 印刷は WinForms 版の印刷プレビューと同じ形をブラウザの印刷で出す。
/// </summary>
[Feature(Codes.Features.HrWithholding)]
public sealed class WithholdingSlipModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int Year { get; set; }
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    public WithholdingSlip? Slip { get; private set; }
    public GridModel Grid { get; } = new() { Selectable = false };

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? $"/Hr/Withholding?year={Year}" : ReturnUrl;

    public string Company => S.Config.GetValueOrDefault(Codes.CfgCompanyName, "");

    public IActionResult OnGet()
    {
        if (Year <= 0) Year = DateTime.Today.Year;

        /* 1 件だけを引くサービスが無いので、WinForms 版と同じく年の一覧から選ぶ */
        Slip = TryGet(() => S.Payroll.ListSlips(Year))?.FirstOrDefault(s => s.SlipId == Id);
        if (Slip is null)
        {
            FlashWarn ??= "表示する源泉徴収票を選んでください。";
            return Redirect(Back);
        }

        var s = Slip;
        Grid.Col("Item", "項目", 260).Money("Amount", "金額", 160).Col("Note", "説明", 300);
        Grid.Add(null, "支払金額", s.PaymentAmount, "課税対象の支給の年間合計");
        Grid.Add(null, "給与所得控除額", s.EmploymentDeduction, "支払金額から自動で求めた額");
        Grid.Add(null, "給与所得控除後の金額", s.IncomeAfterDeduction, "支払金額 − 給与所得控除額");
        Grid.Add(null, "社会保険料等の金額", s.SocialInsurance, "健康保険・厚生年金・雇用保険の本人負担分");
        Grid.Add(null, "所得控除の額の合計額", s.DeductionTotal, "社会保険料 + 基礎控除 + 扶養控除");
        Grid.Add(null, "課税される所得金額", s.TaxableIncome, "給与所得控除後 − 所得控除の合計");
        Grid.Add(null, "源泉徴収税額", s.WithholdingTax, "毎月徴収した源泉所得税の合計").RowClass = "bold";

        return Page();
    }
}
