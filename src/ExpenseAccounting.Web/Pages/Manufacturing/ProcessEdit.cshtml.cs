using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Manufacturing;

/// <summary>工程マスタの入力 (WinForms 版 ProcessEditForm)。</summary>
[Feature(Codes.Features.MfgProcess)]
public sealed class ProcessEditModel : KikanPageModel
{
    /// <summary>編集する工程のコード (無ければ新規)。</summary>
    [BindProperty(SupportsGet = true)] public string? Code { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    [BindProperty] public bool IsNew { get; set; }

    [BindProperty] public string? ProcessName { get; set; }
    [BindProperty] public string? DeptCode { get; set; }
    [BindProperty] public string? Rate { get; set; }
    [BindProperty] public string? Overhead { get; set; }
    [BindProperty] public string OutputState { get; set; } = Codes.StockWip;
    [BindProperty] public string? Description { get; set; }
    [BindProperty] public string? DisplayOrder { get; set; }
    [BindProperty] public bool Active { get; set; } = true;

    public List<Department> Departments { get; private set; } = new();

    public static readonly string[] OutputStates = { Codes.StockWip, Codes.StockSemi, Codes.StockFinished };

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Manufacturing/Processes" : ReturnUrl;

    public string PageTitle => IsNew ? "工程の登録" : $"工程の編集 - {ProcessName}";

    public IActionResult OnGet()
    {
        Departments = S.Master.ListDepartments();

        Process p;
        if (string.IsNullOrEmpty(Code))
        {
            p = new Process();
            IsNew = true;
        }
        else
        {
            var found = S.Manufacturing.GetProcess(Code);
            if (found is null)
            {
                FlashWarn = "対象の工程を選択してください。";
                return Redirect(Back);
            }
            p = found;
            IsNew = false;
        }

        Code = p.ProcessCode;
        ProcessName = p.ProcessName;
        DeptCode = p.DeptCode;
        Rate = ((long)p.HourlyRate).ToString("N0");
        Overhead = ((long)p.OverheadRate).ToString("N0");
        OutputState = OutputStates.Contains(p.OutputState) ? p.OutputState : OutputStates[0];
        Description = p.Description;
        DisplayOrder = p.DisplayOrder.ToString();
        Active = p.IsActive;
        return Page();
    }

    public IActionResult OnPost()
    {
        Departments = S.Master.ListDepartments();

        var p = IsNew ? new Process() : S.Manufacturing.GetProcess(Code ?? "") ?? new Process();
        p.ProcessCode = Code?.Trim() ?? "";
        p.ProcessName = ProcessName?.Trim() ?? "";
        p.DeptCode = Departments.FirstOrDefault(d => d.DeptCode == DeptCode)?.DeptCode;
        p.HourlyRate = ParseDecimal(Rate);
        p.OverheadRate = ParseDecimal(Overhead);
        p.OutputState = OutputStates.Contains(OutputState) ? OutputState : Codes.StockWip;
        p.Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();
        p.DisplayOrder = int.TryParse(DisplayOrder, out var o) && o > 0 ? o : 100;
        p.IsActive = Active;

        try
        {
            S.Manufacturing.SaveProcess(Me, p, IsNew);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        return Redirect(Back);
    }

    public static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;
}
