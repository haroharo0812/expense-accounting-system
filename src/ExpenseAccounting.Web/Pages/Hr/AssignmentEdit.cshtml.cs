using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Hr;

/// <summary>
/// 人員手配の登録・編集 (WinForms 版 AssignmentEditForm)。社員と期間を決めると、その期間に他の手配が
/// どれだけ入っているかをその場で表示する。重なっていても保存はできる (応援や掛け持ちは実務で起こるため)。
/// </summary>
[Feature(Codes.Features.HrAssignment)]
public sealed class AssignmentEditModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    /// <summary>新規のときの開始日 (一覧の期間の開始日。WinForms 版と同じく終了日はその 6 日後)。</summary>
    [BindProperty(SupportsGet = true)] public DateTime? Start { get; set; }

    [BindProperty] public string TargetType { get; set; } = Codes.AsgProject;

    /// <summary>種別ごとに選んだ手配先 (種別コード → ID)。画面では選んだ種別の欄だけ見せる。</summary>
    [BindProperty] public Dictionary<string, int?> TargetIds { get; set; } = new();

    [BindProperty] public int? EmployeeId { get; set; }
    [BindProperty] public string? RoleName { get; set; }
    [BindProperty] public DateTime StartDate { get; set; } = DateTime.Today;
    [BindProperty] public DateTime EndDate { get; set; } = DateTime.Today;
    [BindProperty] public int AllocationRate { get; set; } = 100;
    [BindProperty] public decimal PlannedHours { get; set; }
    [BindProperty] public string AsgStatus { get; set; } = Codes.AsgPlanned;
    [BindProperty] public string? Remarks { get; set; }
    [BindProperty] public string? RowVersion { get; set; }
    [BindProperty] public bool WarningsConfirmed { get; set; }

    public Assignment A { get; private set; } = new();
    public List<Employee> Employees { get; private set; } = new();

    /// <summary>手配先の候補 (種別コード → 候補)。</summary>
    public Dictionary<string, List<(int Id, string Name)>> Targets { get; } = new();

    public List<ValidationIssue>? PendingWarnings { get; private set; }

    public static readonly string[] Types = { Codes.AsgProject, Codes.AsgLot, Codes.AsgTask };
    public static readonly string[] Statuses = { Codes.AsgPlanned, Codes.AsgConfirmed, Codes.AsgDone, Codes.AsgCanceled };

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Hr/Assignments" : ReturnUrl;

    public IActionResult OnGet()
    {
        if (!Load(out var result)) return result!;
        FromModel();
        return Page();
    }

    public IActionResult OnPostSave()
    {
        if (!Load(out var result)) return result!;
        var a = A;

        a.TargetType = Types.Contains(TargetType) ? TargetType : Codes.AsgProject;
        a.TargetId = TargetIds.TryGetValue(a.TargetType, out var tid) && tid is { } t ? t : 0;
        a.EmployeeId = Employees.FirstOrDefault(e => e.EmployeeId == EmployeeId)?.EmployeeId ?? 0;
        a.RoleName = RoleName?.Trim() ?? "";
        a.StartDate = StartDate.Date;
        a.EndDate = EndDate.Date;
        a.AllocationRate = Math.Clamp(AllocationRate, 1, 100);
        a.PlannedHours = Math.Round(Math.Clamp(PlannedHours, 0m, 100000m), 1, MidpointRounding.AwayFromZero);
        a.Status = Statuses.Contains(AsgStatus) ? AsgStatus : Codes.AsgPlanned;
        a.Remarks = Remarks?.Trim() ?? "";

        try
        {
            var warnings = S.Assignments.ValidateForSave(a).Where(i => !i.IsError).ToList();
            if (warnings.Count > 0 && !WarningsConfirmed)
            {
                PendingWarnings = warnings;
                return Page();
            }

            S.Assignments.Save(Me, a);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        return Redirect(Back);
    }

    /// <summary>選んだ社員のその期間の手配状況 (画面から入力のたびに呼ぶ。WinForms 版 UpdateOverlap)。</summary>
    public IActionResult OnGetOverlap(int? employeeId, DateTime? from, DateTime? to, int rate, int? excludeId)
    {
        if (employeeId is not { } empId || from is null || to is null)
            return new JsonResult(new { text = "", warn = false });

        var emp = S.Employees.Get(empId);
        var other = S.Assignments.MaxOverlapRate(empId, from.Value.Date, to.Value.Date, excludeId is > 0 ? excludeId : null);
        var (text, warn) = OverlapText(emp?.FullName ?? "", other, S.Assignments.MaxRate(), Math.Clamp(rate, 1, 100));
        return new JsonResult(new { text, warn });
    }

    private static (string Text, bool Warn) OverlapText(string name, int other, int max, int rate)
    {
        var total = other + rate;
        if (other == 0) return ($"この期間、{name} に他の手配はありません。", false);
        if (total > max) return ($"この期間は他の手配が最大 {other}% あり、合わせて {total}% になります (上限 {max}%)。", true);
        return ($"この期間は他の手配が最大 {other}% あり、合わせて {total}% です (上限 {max}%)。", false);
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    private bool Load(out IActionResult? result)
    {
        result = null;

        Employees = S.Employees.Search(new EmployeeFilter { Status = Codes.EmpActive });
        foreach (var type in Types)
            Targets[type] = S.Assignments.ListTargets(type);

        if (Id > 0)
        {
            var a = S.Assignments.Get(Id);
            if (a is null)
            {
                FlashWarn = "編集する手配を選んでください。";
                result = Redirect(Back);
                return false;
            }
            if (Request.Method == "POST" && !string.IsNullOrEmpty(RowVersion))
            {
                try { a.RowVer = Convert.FromBase64String(RowVersion); } catch (FormatException) { }
            }
            A = a;

            /* 手配先が完成・終了して候補から外れている場合も、名前だけは残して示す */
            if (Targets.TryGetValue(a.TargetType, out var list) && a.TargetId > 0 && a.TargetName is not null
                && list.All(t => t.Id != a.TargetId))
            {
                list.Insert(0, (a.TargetId, a.TargetName));
            }
        }
        else
        {
            var start = (Start ?? DateTime.Today).Date;
            A = new Assignment { StartDate = start, EndDate = start.AddDays(6) };
        }
        return true;
    }

    /// <summary>モデル → 画面の入力欄 (WinForms 版 LoadAssignment)。</summary>
    private void FromModel()
    {
        var a = A;
        Id = a.AssignmentId;
        TargetType = Types.Contains(a.TargetType) ? a.TargetType : Types[0];
        TargetIds = new Dictionary<string, int?>();
        foreach (var (type, list) in Targets)
        {
            /* いまの種別は登録済みの手配先を選ぶ (無ければ未選択)。
               ほかの種別は、選び直したときに先頭の候補が選ばれるようにしておく (WinForms 版 LoadTargets と同じ) */
            if (type == TargetType)
                TargetIds[type] = list.Any(t => t.Id == a.TargetId) ? a.TargetId : null;
            else
                TargetIds[type] = list.Count > 0 ? list[0].Id : null;
        }

        EmployeeId = Employees.Any(e => e.EmployeeId == a.EmployeeId) ? a.EmployeeId : null;
        RoleName = a.RoleName ?? "";
        StartDate = a.StartDate;
        EndDate = a.EndDate;
        AllocationRate = Math.Clamp(a.AllocationRate, 1, 100);
        PlannedHours = a.PlannedHours;
        AsgStatus = Statuses.Contains(a.Status) ? a.Status : Codes.AsgPlanned;
        Remarks = a.Remarks ?? "";
        RowVersion = a.RowVer is null ? null : Convert.ToBase64String(a.RowVer);
        ModelState.Clear();
    }

    /// <summary>画面を開いたときの手配状況の表示。</summary>
    public (string Text, bool Warn) InitialOverlap
    {
        get
        {
            var emp = Employees.FirstOrDefault(e => e.EmployeeId == EmployeeId);
            if (emp is null) return ("", false);
            var other = S.Assignments.MaxOverlapRate(emp.EmployeeId, StartDate.Date, EndDate.Date, Id == 0 ? null : Id);
            return OverlapText(emp.FullName, other, S.Assignments.MaxRate(), Math.Clamp(AllocationRate, 1, 100));
        }
    }
}
