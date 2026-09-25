using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Hr;

/// <summary>
/// 勤怠の入力 (WinForms 版 PayrollInputForm)。
/// 勤務日数・時間外時間・その他控除を入れる。保存すると、この年月の給与を計算し直す。
/// </summary>
[Feature(Codes.Features.HrPayroll)]
public sealed class PayrollInputModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int PayrollId { get; set; }
    [BindProperty(SupportsGet = true)] public int DetailId { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public decimal WorkDays { get; set; }
    [BindProperty] public decimal OvertimeHours { get; set; }
    [BindProperty] public decimal OtherDeduction { get; set; }
    [BindProperty] public string? Remarks { get; set; }

    public global::ExpenseAccounting.Core.Models.Payroll? P { get; private set; }
    public PayrollDetail? D { get; private set; }

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? $"/Hr/Payroll?sel={PayrollId}" : ReturnUrl;

    public IActionResult OnGet()
    {
        if (!LoadTarget(out var redirect)) return redirect!;

        WorkDays = D!.WorkDays;
        OvertimeHours = D.OvertimeHours;
        OtherDeduction = D.Deductions.FirstOrDefault(l => l.PayItemCode == "OTHERDED")?.Amount ?? 0m;
        Remarks = D.Remarks ?? "";
        return Page();
    }

    private bool LoadTarget(out IActionResult? redirect)
    {
        redirect = null;
        P = TryGet(() => S.Payroll.Get(PayrollId));
        D = P?.Details.FirstOrDefault(d => d.PayrollDetailId == DetailId);
        if (P is null || D is null)
        {
            FlashWarn ??= "勤怠を入力する社員を選んでください。";
            redirect = Redirect(Back);
            return false;
        }
        if (P.IsFixed)
        {
            FlashWarn = "確定済みの給与は変更できません。";
            redirect = Redirect(Back);
            return false;
        }
        return true;
    }

    /// <summary>[保存して再計算]</summary>
    public IActionResult OnPost()
    {
        if (!LoadTarget(out var redirect)) return redirect!;

        /* 画面の上限 (WinForms 版 NumericUpDown : 勤務日数 0〜31 / 時間外 0〜300、小数 1 桁) */
        if (WorkDays < 0 || WorkDays > 31)
        {
            ViewData["Error"] = "勤務日数は 0〜31 日で入力してください。";
            return Page();
        }
        if (OvertimeHours < 0 || OvertimeHours > 300)
        {
            ViewData["Error"] = "時間外は 0〜300 時間で入力してください。";
            return Page();
        }

        try
        {
            S.Payroll.SaveInput(Me, P!.PayrollId, D!.EmployeeId,
                Math.Round(WorkDays, 1), Math.Round(OvertimeHours, 1), OtherDeduction, Remarks?.Trim() ?? "");
            S.Payroll.Calculate(Me, P.PayrollId);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        return Redirect(Back);
    }
}
