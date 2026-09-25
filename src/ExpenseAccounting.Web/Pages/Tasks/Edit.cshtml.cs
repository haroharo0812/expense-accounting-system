using System.Globalization;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Tasks;

/// <summary>
/// 作業依頼の登録・編集と、対応履歴の閲覧 (WinForms 版 TaskEditForm)。
/// 上半分で内容を編集し、下半分で経過 (状態・進捗・担当の変更とコメント) を追う。
/// </summary>
[Feature(Codes.Features.Task)]
public sealed class EditModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public string? Title { get; set; }
    [BindProperty] public string? Description { get; set; }
    [BindProperty] public string Priority { get; set; } = Codes.PrioNormal;
    [BindProperty] public string WorkStatus { get; set; } = Codes.WorkNew;
    [BindProperty] public string? Progress { get; set; }
    [BindProperty] public int? RequesterUserId { get; set; }
    [BindProperty] public int? AssigneeUserId { get; set; }
    [BindProperty] public string? DeptCode { get; set; }
    [BindProperty] public DateTime StartDate { get; set; } = DateTime.Today;
    [BindProperty] public DateTime DueDate { get; set; } = DateTime.Today.AddDays(7);
    [BindProperty] public string? Estimated { get; set; }

    /// <summary>関連の種別 (空 / PROJECT / REQUEST / ORDER / INVOICE / LOT)。</summary>
    [BindProperty] public string? RelatedType { get; set; }

    /// <summary>関連の種別ごとに選んだ伝票 (種別コード → ID)。画面では選んだ種別の欄だけ見せる。</summary>
    [BindProperty] public Dictionary<string, int?> RelatedIds { get; set; } = new();

    [BindProperty] public string? RowVersion { get; set; }
    [BindProperty] public bool WarningsConfirmed { get; set; }

    /* 対応履歴への追加 */
    [BindProperty] public string? NewComment { get; set; }
    [BindProperty] public string? SpentHours { get; set; } = "0";

    public WorkTask T { get; private set; } = new();
    public List<User> Users { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public GridModel History { get; } = new("history") { Selectable = false, EmptyText = "履歴はありません。" };
    public List<ValidationIssue>? PendingWarnings { get; private set; }

    /// <summary>関連の種別 (WinForms 版のコンボと同じ並び)。</summary>
    public static readonly (string Code, string Name)[] RelatedTypes =
    {
        ("", "(なし)"), ("PROJECT", "工事"), ("REQUEST", "申請"), ("ORDER", "発注"), ("INVOICE", "請求"), ("LOT", "ロット"),
    };

    /// <summary>関連伝票の候補 (種別コード → 候補)。</summary>
    public Dictionary<string, List<(int Id, string Name)>> RelatedItems { get; } = new();

    public static readonly string[] PriorityChoices = { Codes.PrioUrgent, Codes.PrioHigh, Codes.PrioNormal, Codes.PrioLow };

    public static readonly string[] StatusChoices =
    {
        Codes.WorkNew, Codes.WorkAssigned, Codes.WorkInProgress, Codes.WorkReview, Codes.WorkDone, Codes.WorkClosed,
    };

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Tasks" : ReturnUrl;

    public string StatusCss => T.Status switch
    {
        Codes.WorkDone or Codes.WorkClosed => "text-accent",
        Codes.WorkInProgress or Codes.WorkReview => "text-warning",
        Codes.WorkCanceled => "text-sub",
        _ => "",
    };

    public IActionResult OnGet()
    {
        if (!Load(out var result)) return result!;
        FromModel();
        return Page();
    }

    /*================================================================
     * 保存
     *==============================================================*/

    public IActionResult OnPostSave()
    {
        if (!Load(out var result)) return result!;
        var t = T;

        var requester = Users.FirstOrDefault(u => u.UserId == RequesterUserId);
        if (requester is null)
        {
            ViewData["Error"] = "依頼者を選択してください。";
            return Redisplay();
        }

        t.Title = Title?.Trim() ?? "";
        t.Description = string.IsNullOrWhiteSpace(Description) ? null : Description.Trim();
        t.Priority = PriorityChoices.Contains(Priority) ? Priority : Codes.PrioNormal;
        t.Status = StatusChoices.Contains(WorkStatus) ? WorkStatus : Codes.WorkNew;
        t.ProgressRate = int.TryParse(Progress?.Trim(), out var p) ? p : 0;
        t.RequesterUserId = requester.UserId;
        t.AssigneeUserId = Users.FirstOrDefault(u => u.UserId == AssigneeUserId)?.UserId;
        t.DeptCode = Departments.FirstOrDefault(d => d.DeptCode == DeptCode)?.DeptCode;
        t.StartDate = StartDate.Date;
        t.DueDate = DueDate.Date;
        t.EstimatedHours = decimal.TryParse(Estimated?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var est) ? est : 0m;

        var type = RelatedTypes.Any(r => r.Code == RelatedType && r.Code != "") ? RelatedType : null;
        t.RelatedType = type;
        t.RelatedId = null;
        if (type is not null && RelatedIds.TryGetValue(type, out var rid) && rid is { } id
            && RelatedItems.TryGetValue(type, out var items) && items.Any(i => i.Id == id))
        {
            t.RelatedId = id;
        }

        if (t.Status is Codes.WorkDone or Codes.WorkClosed)
        {
            t.ProgressRate = 100;
            t.DoneDate ??= DateTime.Today;
        }

        List<ValidationIssue> issues;
        try
        {
            issues = S.Tasks.Validate(t);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Redisplay();
        }

        if (issues.Any(i => i.IsError))
        {
            ViewData["Error"] = string.Join("\n", issues.Where(i => i.IsError).Select(i => $"[{i.Target}] {i.Message}"));
            return Redisplay();
        }

        var warnings = issues.Where(i => !i.IsError).ToList();
        if (warnings.Count > 0 && !WarningsConfirmed)
        {
            PendingWarnings = warnings;
            return Redisplay();
        }

        try
        {
            S.Tasks.Save(Me, t);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Redisplay();
        }

        var saved = S.Tasks.Get(t.TaskId);
        FlashInfo = $"保存しました。番号 : {saved?.TaskNo ?? t.TaskNo}";
        return Redirect($"/Tasks/Edit?id={t.TaskId}&returnUrl={Uri.EscapeDataString(Back)}");
    }

    /// <summary>対応履歴にコメント (と作業時間) を足す。</summary>
    public IActionResult OnPostAddComment()
    {
        if (Id == 0)
        {
            FlashWarn = "先に保存してください。";
            return ReturnToSelf();
        }

        var hours = decimal.TryParse(SpentHours?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var h) ? h : 0m;
        TryRun(() => S.Tasks.AddComment(Me, Id, NewComment?.Trim() ?? "", hours));
        return Redirect($"/Tasks/Edit?id={Id}&returnUrl={Uri.EscapeDataString(Back)}");
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    private bool Load(out IActionResult? result)
    {
        result = null;
        Users = S.Master.ListUsers();
        Departments = S.Master.ListDepartments();

        if (Id > 0)
        {
            var t = S.Tasks.Get(Id);
            if (t is null)
            {
                FlashWarn = "作業依頼が見つかりません。";
                result = Redirect(Back);
                return false;
            }
            if (Request.Method == "POST" && !string.IsNullOrEmpty(RowVersion))
            {
                try { t.RowVer = Convert.FromBase64String(RowVersion); } catch (FormatException) { }
            }
            T = t;
        }
        else
        {
            T = TaskService.CreateNew(Me);
        }

        LoadRelatedItems();
        return true;
    }

    /// <summary>関連伝票の候補 (WinForms 版 LoadRelatedItems と同じ検索)。</summary>
    private void LoadRelatedItems()
    {
        RelatedItems["PROJECT"] = S.Projects.Search(new ProjectFilter { ActiveOnly = true })
            .Select(p => (p.ProjectId, $"{p.ProjectCode} {p.ProjectName}")).ToList();
        RelatedItems["REQUEST"] = S.General.Search(new GeneralRequestFilter())
            .Select(r => (r.RequestId, $"{r.RequestNo} {r.Title}")).ToList();
        RelatedItems["ORDER"] = S.Order.Search(new ProcurementFilter())
            .Select(o => (o.PurchaseOrderId, $"{o.OrderNo} {o.Title}")).ToList();
        RelatedItems["INVOICE"] = S.Invoice.Search(new BillingFilter())
            .Select(i => (i.InvoiceId, $"{i.InvoiceNo} {i.Title}")).ToList();
        RelatedItems["LOT"] = S.Manufacturing.SearchLots(new ManufacturingFilter())
            .Select(l => (l.LotId, $"{l.LotNo} {l.ProductName}")).ToList();
    }

    /// <summary>モデル → 画面の入力欄 (WinForms 版 LoadTask)。</summary>
    private void FromModel()
    {
        var t = T;
        Id = t.TaskId;
        Title = t.Title;
        Description = t.Description ?? "";
        Priority = PriorityChoices.Contains(t.Priority) ? t.Priority : Codes.PrioNormal;
        WorkStatus = StatusChoices.Contains(t.Status) ? t.Status : Codes.WorkNew;
        Progress = t.ProgressRate.ToString();
        Estimated = t.EstimatedHours.ToString("0.##");
        StartDate = t.StartDate ?? DateTime.Today;
        DueDate = t.DueDate ?? DateTime.Today.AddDays(7);
        AssigneeUserId = Users.Any(u => u.UserId == t.AssigneeUserId) ? t.AssigneeUserId : null;
        RequesterUserId = Users.Any(u => u.UserId == t.RequesterUserId) ? t.RequesterUserId : Users.FirstOrDefault()?.UserId;
        DeptCode = Departments.Any(d => d.DeptCode == t.DeptCode) ? t.DeptCode : null;
        RowVersion = t.RowVer is null ? null : Convert.ToBase64String(t.RowVer);

        RelatedType = t.RelatedType?.ToUpperInvariant() switch
        {
            "PROJECT" or "REQUEST" or "ORDER" or "INVOICE" or "LOT" => t.RelatedType.ToUpperInvariant(),
            _ => "",
        };
        RelatedIds = new Dictionary<string, int?>();
        if (RelatedType != "" && RelatedItems.TryGetValue(RelatedType!, out var items) && items.Any(i => i.Id == t.RelatedId))
            RelatedIds[RelatedType!] = t.RelatedId;

        LoadHistory();
        ModelState.Clear();
    }

    /// <summary>入力エラーなどで同じ画面を出し直す (入力した値はそのまま)。</summary>
    private IActionResult Redisplay()
    {
        LoadHistory();
        return Page();
    }

    private void LoadHistory()
    {
        History.Columns.Clear();
        History.Rows.Clear();
        History.Col("At", "日時", 130).Col("User", "記録者", 110).Col("Change", "変更内容", 300)
            .Col("Hours", "作業時間", 84, rightAlign: true).Col("Comment", "コメント", 420);
        if (T.TaskId == 0) return;

        foreach (var c in S.Tasks.ListComments(T.TaskId))
        {
            var row = History.Add(null, c.CreatedAt.ToString("MM/dd HH:mm"), c.CreatedByName ?? "",
                c.ChangeText, c.SpentHours > 0m ? $"{c.SpentHours:0.##}h" : "", c.Comment ?? "");
            if (c.HasChange) row.Css("Change", "text-primary");
        }
    }
}

