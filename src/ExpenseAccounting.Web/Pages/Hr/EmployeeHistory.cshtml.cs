using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Hr;

/// <summary>
/// 人事異動を手で登録する (WinForms 版 EmployeeHistoryForm)。
/// 所属・役職・基本給の変更は社員の保存時に自動で残るが、
/// 発令日をさかのぼって記録したいときや、休職・復職を記録したいときにこの画面を使う。
/// </summary>
[Feature(Codes.Features.HrEmployee)]
public sealed class EmployeeHistoryModel : KikanPageModel
{
    /// <summary>対象の社員 ID。</summary>
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public DateTime EventDate { get; set; } = DateTime.Today;
    [BindProperty] public string EventType { get; set; } = Codes.HrTransfer;
    [BindProperty] public string? DeptCode { get; set; }
    [BindProperty] public string? PositionCode { get; set; }
    [BindProperty] public bool HasBasic { get; set; }
    [BindProperty] public decimal BasicSalary { get; set; }
    [BindProperty] public string? Description { get; set; }

    public Employee E { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public List<Position> Positions { get; private set; } = new();

    public static readonly string[] EventTypes =
    {
        Codes.HrTransfer, Codes.HrPromote, Codes.HrDemote, Codes.HrLeave, Codes.HrReturn, Codes.HrRetire, Codes.HrSalary,
    };

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Hr/Employees" : ReturnUrl;

    public IActionResult OnGet()
    {
        if (!Load()) return Redirect(Back);
        BasicSalary = E.BasicSalary;
        return Page();
    }

    public IActionResult OnPost()
    {
        if (!Load()) return Redirect(Back);

        try
        {
            var h = new EmployeeHistory
            {
                EmployeeId = E.EmployeeId,
                EventDate = EventDate.Date,
                EventType = EventTypes.Contains(EventType) ? EventType : Codes.HrTransfer,
                DeptCode = Departments.FirstOrDefault(d => d.DeptCode == DeptCode)?.DeptCode,
                PositionCode = Positions.FirstOrDefault(p => p.PositionCode == PositionCode)?.PositionCode,
                BasicSalary = HasBasic ? Math.Round(Math.Clamp(BasicSalary, 0m, 999_999_999m), 0) : null,
                Description = Description?.Trim() ?? "",
            };

            S.Employees.AddHistory(Me, h);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        /* 一覧に戻ったら同じ社員を選んで、登録した履歴が見えるようにする */
        return Redirect(WithSel(Back, E.EmployeeId));
    }

    private bool Load()
    {
        var e = S.Employees.Get(Id);
        if (e is null)
        {
            FlashWarn = "対象の社員を選んでください。";
            return false;
        }
        E = e;
        Departments = S.Master.ListDepartments().Where(d => d.DeptCode != Codes.DeptCommon).ToList();
        Positions = S.Employees.ListPositions();
        return true;
    }

    private static string WithSel(string url, int employeeId)
    {
        var clean = System.Text.RegularExpressions.Regex.Replace(url, @"([?&])sel=[^&]*(&|$)", "$1",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase).TrimEnd('&', '?');
        return clean + (clean.Contains('?') ? "&" : "?") + $"sel={employeeId}";
    }
}
