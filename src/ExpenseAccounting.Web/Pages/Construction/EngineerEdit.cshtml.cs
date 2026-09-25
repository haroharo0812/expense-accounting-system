using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Construction;

/// <summary>
/// 技術職員の登録・編集 (WinForms 版 EngineerEditForm)。経営事項審査の画面から開く。
/// 審査基準日に在籍が 6 か月を超えている人だけが評価の対象になる。1 人につき評価できる業種は 2 つまで。
/// </summary>
[Feature(Codes.Features.ConstKeishin)]
public sealed class EngineerEditModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public string? EngineerName { get; set; }
    [BindProperty] public string? EngineerKana { get; set; }
    [BindProperty] public string? EmployeeCode { get; set; }
    [BindProperty] public DateTime BirthDate { get; set; } = DateTime.Today;
    [BindProperty] public bool HasBirth { get; set; } = true;
    [BindProperty] public DateTime HireDate { get; set; } = DateTime.Today;
    [BindProperty] public bool HasHire { get; set; } = true;
    [BindProperty] public string? GradeCode { get; set; }
    [BindProperty] public string? QualificationName { get; set; }
    [BindProperty] public string? ConstTypeCode1 { get; set; }
    [BindProperty] public string? ConstTypeCode2 { get; set; }
    [BindProperty] public decimal CpdUnits { get; set; }
    [BindProperty] public bool IsRetired { get; set; }
    [BindProperty] public string? Remarks { get; set; }

    public static readonly string[] Grades =
        { Codes.GradeL1, Codes.GradeL2, Codes.GradeL3, Codes.GradeL4, Codes.GradeL5, Codes.GradeL6 };

    public List<ConstructionType> Types { get; private set; } = new();
    public string HeadName { get; private set; } = "";

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Construction/Keishin?tab=roster" : ReturnUrl;

    public IActionResult OnGet()
    {
        Types = S.Keishin.ListConstructionTypes();

        var e = Id > 0 ? S.Keishin.GetEngineer(Id) : new Engineer();
        if (e is null)
        {
            FlashWarn = "技術者を選んでください。";
            return Redirect(Back);
        }

        HeadName = e.EngineerName;
        EngineerName = e.EngineerName;
        EngineerKana = e.EngineerKana ?? "";
        EmployeeCode = e.EmployeeCode ?? "";
        HasBirth = e.BirthDate is not null;
        BirthDate = e.BirthDate ?? DateTime.Today;
        HasHire = e.HireDate is not null;
        HireDate = e.HireDate ?? DateTime.Today;
        GradeCode = Grades.Contains(e.GradeCode) ? e.GradeCode : Grades[0];
        QualificationName = e.QualificationName ?? "";
        CpdUnits = Math.Clamp(e.CpdUnits, 0, 999);
        IsRetired = e.IsRetired;
        Remarks = e.Remarks ?? "";
        ConstTypeCode1 = Types.Any(t => t.ConstTypeCode == e.ConstTypeCode1) ? e.ConstTypeCode1 : null;
        ConstTypeCode2 = Types.Any(t => t.ConstTypeCode == e.ConstTypeCode2) ? e.ConstTypeCode2 : null;
        return Page();
    }

    public IActionResult OnPostSave()
    {
        Types = S.Keishin.ListConstructionTypes();

        var e = Id > 0 ? S.Keishin.GetEngineer(Id) : new Engineer();
        if (e is null)
        {
            FlashWarn = "技術者を選んでください。";
            return Redirect(Back);
        }
        HeadName = e.EngineerName;

        try
        {
            e.EngineerName = EngineerName?.Trim() ?? "";
            e.EngineerKana = string.IsNullOrWhiteSpace(EngineerKana) ? null : EngineerKana.Trim();
            e.EmployeeCode = string.IsNullOrWhiteSpace(EmployeeCode) ? null : EmployeeCode.Trim();
            e.BirthDate = HasBirth ? BirthDate.Date : null;
            e.HireDate = HasHire ? HireDate.Date : null;
            e.GradeCode = Grades.Contains(GradeCode) ? GradeCode! : Grades[0];
            e.QualificationName = string.IsNullOrWhiteSpace(QualificationName) ? null : QualificationName.Trim();
            e.ConstTypeCode1 = Types.FirstOrDefault(t => t.ConstTypeCode == ConstTypeCode1)?.ConstTypeCode;
            e.ConstTypeCode2 = Types.FirstOrDefault(t => t.ConstTypeCode == ConstTypeCode2)?.ConstTypeCode;
            e.CpdUnits = Math.Clamp(CpdUnits, 0, 999);
            e.IsRetired = IsRetired;
            e.Remarks = string.IsNullOrWhiteSpace(Remarks) ? null : Remarks.Trim();

            S.Keishin.SaveEngineer(Me, e);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        FlashInfo = "保存しました。";
        return Redirect(Back);
    }

    public IActionResult OnPostDelete()
    {
        if (TryRun(() => S.Keishin.DeleteEngineer(Me, Id)))
            return Redirect(Back);
        return ReturnToSelf();
    }
}
