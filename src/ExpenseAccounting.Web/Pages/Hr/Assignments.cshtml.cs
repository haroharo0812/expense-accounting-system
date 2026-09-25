using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Hr;

/// <summary>
/// 人員手配 (WinForms 版 AssignmentView)。工事・製造ロット・作業依頼に社員を割り当て、
/// 同じ人が同じ日に重ねて手配されていないかを確かめる。
///
/// 上の一覧が手配、下の一覧が社員ごとの状況で、
/// 稼働率の合計が上限を超える日がある行には色を付ける。
/// </summary>
[Feature(Codes.Features.HrAssignment)]
public sealed class AssignmentsModel : KikanPageModel
{
    /// <summary>0=すべて / 1=工事 / 2=製造ロット / 3=作業依頼</summary>
    [BindProperty(SupportsGet = true)] public int TargetType { get; set; }
    [BindProperty(SupportsGet = true)] public string? Dept { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }
    [BindProperty(SupportsGet = true)] public bool OverOnly { get; set; }

    public GridModel Grid { get; } = new();
    public GridModel Workload { get; } = new("workload") { Selectable = false, EmptyText = "該当する社員がいません。" };
    public List<Assignment> Rows { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public int MaxRate { get; private set; } = 100;

    public static readonly string[] TypeNames = { "すべて", "工事", "製造ロット", "作業依頼" };

    public void OnGet() => Load();

    private string? DeptFilter => Departments.Any(d => d.DeptCode == Dept) ? Dept : null;

    private void Load()
    {
        From ??= new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        To ??= From.Value.AddMonths(6).AddDays(-1);

        Departments = S.Master.ListDepartments().Where(d => d.DeptCode != Codes.DeptCommon).ToList();
        MaxRate = S.Assignments.MaxRate();

        var filter = new AssignmentFilter
        {
            TargetType = TargetType switch
            {
                1 => Codes.AsgProject,
                2 => Codes.AsgLot,
                3 => Codes.AsgTask,
                _ => null,
            },
            DeptCode = DeptFilter,
            From = From.Value.Date,
            To = To.Value.Date,
        };

        Rows = S.Assignments.Search(filter);
        if (OverOnly) Rows = Rows.Where(a => a.IsOverBooked(MaxRate)).ToList();

        Grid.Col("Type", "対象", 90).Col("Target", "手配先", 260).Col("No", "社員番号", 90).Col("Name", "氏名", 110)
            .Col("Dept", "所属", 100).Col("Role", "役割", 110).Col("Period", "期間", 190)
            .Col("Days", "日数", 60, rightAlign: true).Col("Rate", "稼働率", 70, rightAlign: true)
            .Col("Overlap", "同日合計", 80, rightAlign: true).Col("Hours", "予定工数", 84, rightAlign: true)
            .Col("Status", "状態", 70).Col("Remarks", "備考", 200);

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var a in Rows)
        {
            var row = Grid.Add(a.AssignmentId, a.TargetTypeName, a.TargetName ?? "(対象なし)", a.EmployeeNo ?? "",
                a.EmployeeName ?? "", a.DeptName ?? "", a.RoleName ?? "", a.PeriodText, a.Days, $"{a.AllocationRate}%",
                $"{a.OverlapRate}%", $"{a.PlannedHours:0.#}", a.StatusName, a.Remarks ?? "");
            row.Label = $"{a.EmployeeName} の手配 ({a.PeriodText})";
            row.Href = $"/Hr/AssignmentEdit?id={a.AssignmentId}&returnUrl={back}";

            if (a.IsOverBooked(MaxRate)) row.RowClass = "overbooked text-warning";
            else if (!a.IsActive) row.RowClass = "text-sub";
        }

        LoadWorkload();
    }

    private void LoadWorkload()
    {
        Workload.Col("No", "社員番号", 90).Col("Name", "氏名", 130).Col("Dept", "所属", 120)
            .Col("Count", "手配件数", 84, rightAlign: true).Col("Hours", "予定工数", 100, rightAlign: true)
            .Col("Over", "超過日数", 90, rightAlign: true).Col("Note", "備考", 260);

        foreach (var w in S.Assignments.Workload(From!.Value.Date, To!.Value.Date, DeptFilter, MaxRate))
        {
            var note = w.IsFree ? "この期間の手配なし"
                     : w.OverBookedDays > 0 ? $"稼働率が上限を超える日が {w.OverBookedDays} 日あります"
                     : "";

            var row = Workload.Add(null, w.EmployeeNo, w.EmployeeName, w.DeptName, w.Count, $"{w.PlannedHours:N1}", w.OverBookedDays, note);
            if (w.OverBookedDays > 0) row.RowClass = "text-warning";
            else if (w.IsFree) row.RowClass = "text-sub";
        }
    }

    public string Summary
    {
        get
        {
            var over = Rows.Count(a => a.IsOverBooked(MaxRate));
            return $"{Rows.Count} 件 / 予定工数 {Rows.Sum(a => a.PlannedHours):N1} 時間"
                + (over > 0 ? $" / 稼働率が上限 {MaxRate}% を超える手配 {over} 件" : "");
        }
    }

    public IActionResult OnGetCsv()
    {
        Load();
        if (Rows.Count == 0)
        {
            FlashWarn = "出力する手配がありません。";
            return ReturnToSelf();
        }
        return Csv(Grid, $"人員手配_{From:yyyyMMdd}-{To:yyyyMMdd}");
    }

    public IActionResult OnPostConfirm(int id)
    {
        TryRun(() => S.Assignments.Confirm(Me, id));
        return ReturnToSelf();
    }

    public IActionResult OnPostComplete(int id)
    {
        TryRun(() => S.Assignments.Complete(Me, id));
        return ReturnToSelf();
    }

    public IActionResult OnPostCancel(int id)
    {
        TryRun(() => S.Assignments.Cancel(Me, id));
        return ReturnToSelf();
    }

    public IActionResult OnPostDelete(int id)
    {
        TryRun(() => S.Assignments.Delete(Me, id));
        return ReturnToSelf();
    }
}
