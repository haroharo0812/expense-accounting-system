using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Hr;

/// <summary>
/// 給与明細書 (WinForms 版 PaySlipForm)。支給と控除を左右に並べ、差引支給額で締める。
/// 印刷は WinForms 版の印刷プレビューと同じ 1 枚の形をブラウザの印刷で出す。
/// </summary>
[Feature(Codes.Features.HrPayroll)]
public sealed class PaySlipModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int PayrollId { get; set; }
    [BindProperty(SupportsGet = true)] public int DetailId { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    public global::ExpenseAccounting.Core.Models.Payroll? P { get; private set; }
    public PayrollDetail? D { get; private set; }

    public GridModel Earnings { get; } = new("earnings") { Selectable = false };
    public GridModel Deductions { get; } = new("deductions") { Selectable = false };

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? $"/Hr/Payroll?sel={PayrollId}" : ReturnUrl;

    public string Company => S.Config.GetValueOrDefault(Codes.CfgCompanyName, "");

    public IActionResult OnGet()
    {
        D = TryGet(() => S.Payroll.GetDetail(DetailId));
        if (D is not null && PayrollId <= 0) PayrollId = D.PayrollId;
        P = D is null ? null : TryGet(() => S.Payroll.Get(PayrollId, withDetails: false));
        if (D is null || P is null)
        {
            FlashWarn ??= "給与明細を見る社員を選んでください。";
            return Redirect(Back);
        }

        Earnings.Col("Item", "項目", 200).Money("Amount", "金額", 140);
        foreach (var l in D.Earnings) Earnings.Add(null, l.PayItemName ?? l.PayItemCode, l.Amount);
        Earnings.Add(null, "支給合計", D.TotalEarning).RowClass = "bold";

        Deductions.Col("Item", "項目", 200).Money("Amount", "金額", 140);
        foreach (var l in D.Deductions) Deductions.Add(null, l.PayItemName ?? l.PayItemCode, l.Amount);
        Deductions.Add(null, "控除合計", D.TotalDeduction).RowClass = "bold";

        return Page();
    }
}
