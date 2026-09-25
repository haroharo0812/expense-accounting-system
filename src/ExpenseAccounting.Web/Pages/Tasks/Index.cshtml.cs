using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Tasks;

/// <summary>
/// 作業依頼 (WinForms 版 TaskListView)。担当者を割り当てて進捗を追う。
/// 「自分の担当」「自分が依頼したもの」を切り替えて見られる。
/// </summary>
[Feature(Codes.Features.Task)]
public sealed class IndexModel : KikanPageModel
{
    /// <summary>0=自分の担当 / 1=自分が依頼 / 2=自部門 / 3=すべて</summary>
    [BindProperty(SupportsGet = true)] public int Scope { get; set; }
    [BindProperty(SupportsGet = true)] public string? Status { get; set; }
    [BindProperty(SupportsGet = true)] public string? Priority { get; set; }
    [BindProperty(SupportsGet = true)] public string? Keyword { get; set; }

    /// <summary>未完了のみ (初めて開いたときは ON。WinForms 版の既定と同じ)。</summary>
    [BindProperty(SupportsGet = true)] public bool? OpenOnly { get; set; }

    [BindProperty(SupportsGet = true)] public bool OverdueOnly { get; set; }

    public GridModel Grid { get; } = new();
    public List<WorkTask> Rows { get; private set; } = new();
    public string Workload { get; private set; } = "";

    public static readonly string[] Scopes = { "自分の担当", "自分が依頼", "自部門", "すべて" };

    public static readonly (string? Code, string Name)[] Statuses =
    {
        (null, "すべて"), (Codes.WorkNew, "新規"), (Codes.WorkAssigned, "担当割当"), (Codes.WorkInProgress, "対応中"),
        (Codes.WorkReview, "確認待ち"), (Codes.WorkDone, "完了"), (Codes.WorkClosed, "終了"), (Codes.WorkCanceled, "取消"),
    };

    public static readonly (string? Code, string Name)[] Priorities =
    {
        (null, "すべて"), (Codes.PrioUrgent, "緊急"), (Codes.PrioHigh, "高"), (Codes.PrioNormal, "通常"), (Codes.PrioLow, "低"),
    };

    public bool OpenOnlyValue => OpenOnly ?? true;

    private string SelectedScopeName => Scope switch
    {
        0 => "自分が担当",
        1 => "自分が依頼",
        2 => "自部門",
        _ => "すべて",
    };

    public void OnGet() => Load();

    private void Load()
    {
        var me = Me;
        var filter = new TaskFilter
        {
            Status = string.IsNullOrEmpty(Status) ? null : Status,
            Priority = string.IsNullOrEmpty(Priority) ? null : Priority,
            Keyword = Keyword?.Trim() ?? "",
            OpenOnly = OpenOnlyValue,
            OverdueOnly = OverdueOnly,
        };

        switch (Scope)
        {
            case 0: filter.AssigneeUserId = me.UserId; break;
            case 1: filter.RequesterUserId = me.UserId; break;
            case 2: filter.DeptCode = me.DeptCode; break;
        }

        Rows = S.Tasks.Search(filter);

        Grid.Col("TaskNo", "番号", 130).Col("Priority", "優先度", 66).Col("Title", "件名", 300)
            .Col("Assignee", "担当者", 110).Col("Requester", "依頼者", 110).Col("Due", "期限", 96)
            .Col("Progress", "進捗", 70, rightAlign: true).Col("Hours", "実績/見積", 110, rightAlign: true)
            .Col("Related", "関連", 180).Col("Status", "状態", 84);

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var t in Rows)
        {
            var full = S.Tasks.Get(t.TaskId);
            var related = full?.RelatedName ?? "";

            var row = Grid.Add(t.TaskId, t.TaskNo, t.PriorityName, t.Title, t.AssigneeName ?? "(未割当)", t.RequesterName ?? "",
                t.DueText, $"{t.ProgressRate}%", $"{t.ActualHours:0.#} / {t.EstimatedHours:0.#}", related, t.StatusName);
            row.Label = $"{t.TaskNo} {t.Title}";
            row.Href = $"/Tasks/Edit?id={t.TaskId}&returnUrl={back}";

            row.Css("Priority", t.Priority switch
            {
                Codes.PrioUrgent => "text-danger",
                Codes.PrioHigh => "text-warning",
                Codes.PrioLow => "text-sub",
                _ => "",
            });
            row.Css("Status", t.Status switch
            {
                Codes.WorkDone or Codes.WorkClosed => "text-accent",
                Codes.WorkInProgress or Codes.WorkReview => "text-warning",
                Codes.WorkCanceled => "text-sub",
                _ => "",
            });
            if (t.IsOverdue) row.Css("Due", "text-danger");
            if (t.AssigneeUserId is null) row.Css("Assignee", "text-warning");
            if (t.IsOverEstimate) row.Css("Hours", "text-warning");
        }

        var workload = S.Tasks.WorkloadSummary();
        Workload = workload.Count == 0
            ? "未完了の作業はありません。"
            : "担当者ごとの未完了 : " + string.Join(" / ", workload.Take(6)
                .Select(w => $"{w.UserName} {w.Open}件" + (w.Overdue > 0 ? $"(超過{w.Overdue})" : "")));
    }

    public int OverdueCount => Rows.Count(r => r.IsOverdue);

    public string Summary
    {
        get
        {
            var open = Rows.Count(r => r.IsOpen);
            var overdue = OverdueCount;
            return Rows.Count == 0
                ? SelectedScopeName + " の作業依頼はありません"
                : $"{Rows.Count} 件   未完了 {open} 件" + (overdue > 0 ? $" / 期限超過 {overdue} 件" : "");
        }
    }

    public IActionResult OnGetCsv()
    {
        Load();
        if (Grid.Rows.Count == 0)
        {
            FlashWarn = "出力する明細がありません。";
            return ReturnToSelf();
        }
        return Csv(Grid, "作業依頼");
    }

    public IActionResult OnPostCancel(int id)
    {
        TryRun(() => S.Tasks.Cancel(Me, id, "画面から取消"));
        return ReturnToSelf();
    }

    public IActionResult OnPostDelete(int id)
    {
        TryRun(() => S.Tasks.Delete(Me, id));
        return ReturnToSelf();
    }
}
