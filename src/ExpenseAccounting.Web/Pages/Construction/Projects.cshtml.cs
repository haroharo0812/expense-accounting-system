using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Construction;

/// <summary>
/// 工事マスタ (WinForms 版 ProjectListView)。工事の登録と、実行予算・JV・完成工事振替の入口。
///
/// WinForms 版は「状態を変更」「完成工事振替」で、選んだ工事の状態や原価を見て確認文を出していた。
/// Web 版は選んだ工事を URL (Confirm / Target) で受け取り、同じ確認文を画面の上に出してから実行する。
/// </summary>
[Feature(Codes.Features.ConstProject)]
public sealed class ProjectsModel : KikanPageModel
{
    /// <summary>0=すべて 1=計画 2=受注 3=施工中 4=完成 5=精算済 6=中止 (WinForms 版の状態コンボと同じ並び)。</summary>
    [BindProperty(SupportsGet = true)] public int Status { get; set; }
    [BindProperty(SupportsGet = true)] public string? PartnerCode { get; set; }
    [BindProperty(SupportsGet = true)] public string? Keyword { get; set; }

    /// <summary>確認を出している操作 (status = 状態を変更 / complete = 完成工事振替)。</summary>
    [BindProperty(SupportsGet = true)] public string? Confirm { get; set; }
    [BindProperty(SupportsGet = true)] public int? Target { get; set; }

    public static readonly string[] StatusItems = { "すべて", "計画", "受注", "施工中", "完成", "精算済", "中止" };

    public GridModel Grid { get; } = new();
    public List<Project> Rows { get; private set; } = new();
    public List<Partner> Partners { get; private set; } = new();

    /// <summary>確認の対象。</summary>
    public Project? ConfirmRow { get; private set; }
    public string? ConfirmText { get; private set; }
    public string? ConfirmHandler { get; private set; }
    public string? ConfirmButton { get; private set; }
    public string? NextStatus { get; private set; }

    private string? SelectedStatus => Status switch
    {
        1 => Codes.PjPlanned,
        2 => Codes.PjOrdered,
        3 => Codes.PjActive,
        4 => Codes.PjDone,
        5 => Codes.PjClosed,
        6 => Codes.PjCanceled,
        _ => null,
    };

    public IActionResult OnGet()
    {
        Load();
        if (!string.IsNullOrEmpty(Confirm) && Target is { } id)
            return PrepareConfirm(id);
        return Page();
    }

    private void Load()
    {
        Partners = S.Master.ListPartners();

        Rows = S.Projects.Search(new ProjectFilter
        {
            Status = SelectedStatus,
            PartnerCode = string.IsNullOrEmpty(PartnerCode) ? null : PartnerCode,
            Keyword = Keyword?.Trim() ?? "",
        });

        Grid.Col("Code", "工事番号", 110).Col("Name", "工事名", 240).Col("Partner", "発注者", 160)
            .Money("Contract", "請負金額 (税込)", 128).Col("Method", "収益認識", 100).Col("Period", "工期", 176)
            .Col("Manager", "工事責任者", 110).Col("Jv", "JV", 90).Col("Status", "状態", 70);

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var p in Rows)
        {
            var period = p.StartDate is null && p.EndDate is null
                ? ""
                : $"{p.StartDate:yyyy/MM/dd} 〜 {p.EndDate:yyyy/MM/dd}";

            var jv = p.IsJv ? $"JV {p.JvShareRate:0.##}%" : "";

            var row = Grid.Add(p.ProjectId,
                p.ProjectCode, p.ProjectName, p.PartnerName ?? "", p.ContractAmount,
                p.RecognitionName, period, p.ManagerName ?? "", jv, p.StatusName);
            row.Label = $"{p.ProjectCode} {p.ProjectName}";
            row.Href = $"/Construction/ProjectEdit?id={p.ProjectId}&returnUrl={back}";

            row.Css("Status", p.Status switch
            {
                Codes.PjActive => "text-warning",
                Codes.PjDone or Codes.PjClosed => "text-accent",
                Codes.PjCanceled => "text-sub",
                _ => "",
            });
            if (p.IsJv) row.Css("Jv", "text-primary");
            if (!p.IsActive) row.RowClass = "muted";
        }
    }

    public string Summary
    {
        get
        {
            var active = Rows.Where(r => r.Status is Codes.PjOrdered or Codes.PjActive).ToList();
            return $"{Rows.Count} 件   施工中・受注 {active.Count} 件 / 請負 {active.Sum(r => r.ContractAmount):N0} 円";
        }
    }

    /// <summary>いまの検索条件の一覧 (確認を閉じる)。</summary>
    public string FilterUrl =>
        $"/Construction/Projects?Status={Status}&PartnerCode={Uri.EscapeDataString(PartnerCode ?? "")}&Keyword={Uri.EscapeDataString(Keyword ?? "")}";

    /// <summary>選んだ工事の確認を出す URL ({id} は画面で選んだ行に置き換わる)。</summary>
    public string ConfirmNav(string kind) => FilterUrl + $"&Confirm={kind}&Target={{id}}";

    /*================================================================
     * 確認 (WinForms 版の Ui.Confirm / Ui.Warn)
     *==============================================================*/

    private IActionResult PrepareConfirm(int id)
    {
        var row = Rows.FirstOrDefault(r => r.ProjectId == id) ?? S.Projects.Get(id, withJv: false);
        if (row is null)
        {
            FlashWarn = "工事が見つかりません。";
            return ReturnToSelf(new { Confirm = "", Target = "" });
        }

        ConfirmRow = row;

        switch (Confirm)
        {
            case "status":
            {
                var next = row.Status switch
                {
                    Codes.PjPlanned => Codes.PjOrdered,
                    Codes.PjOrdered => Codes.PjActive,
                    Codes.PjDone => Codes.PjClosed,
                    _ => null,
                };

                if (next is null)
                {
                    FlashWarn = row.Status == Codes.PjActive
                        ? "施工中の工事は「完成工事振替」で完成にします。"
                        : $"「{row.StatusName}」からは状態を進められません。";
                    return ReturnToSelf(new { Confirm = "", Target = "" });
                }

                NextStatus = next;
                ConfirmText = $"{row.ProjectCode} {row.ProjectName}\n"
                    + $"「{row.StatusName}」→「{Codes.ProjectStatusName(next)}」に変更します。よろしいですか?";
                ConfirmHandler = "ChangeStatus";
                ConfirmButton = "変更する";
                break;
            }

            case "complete":
            {
                if (row.Status == Codes.PjDone)
                {
                    ConfirmText = $"{row.ProjectCode} は完成済みです。完成工事振替を取り消しますか?";
                    ConfirmHandler = "CancelCompletion";
                    ConfirmButton = "取り消す";
                    break;
                }

                var cost = TryGet(() => S.Projects.GetCost(row.ProjectId));
                if (FlashError is not null) return ReturnToSelf(new { Confirm = "", Target = "" });

                ConfirmText = $"{row.ProjectCode} {row.ProjectName} を完成にします。\n\n"
                    + $"　実行予算 : {cost?.BudgetAmount:N0} 円\n"
                    + $"　実際原価 : {cost?.ActualCost:N0} 円\n\n"
                    + "未成工事支出金の残高を完成工事原価へ振り替え、仕訳を転記します。よろしいですか?";
                ConfirmHandler = "Complete";
                ConfirmButton = "完成工事振替を行う";
                break;
            }

            default:
                return ReturnToSelf(new { Confirm = "", Target = "" });
        }

        Grid.SelectedKey = row.ProjectId.ToString();
        return Page();
    }

    /*================================================================
     * 操作
     *==============================================================*/

    /// <summary>状態を 1 段進める (計画→受注→施工中、完成→精算済)。</summary>
    public IActionResult OnPostChangeStatus(int id, string next)
    {
        TryRun(() => S.Projects.ChangeStatus(Me, id, next, null));
        return ReturnToSelf(new { Confirm = "", Target = "" });
    }

    /// <summary>完成工事振替 (未成工事支出金 → 完成工事原価。仕訳を転記する)。</summary>
    public IActionResult OnPostComplete(int id)
    {
        if (TryRun(() => S.Projects.CompleteProject(Me, id, DateTime.Today, postJournal: true)))
            FlashInfo = "完成工事振替を行いました。";
        return ReturnToSelf(new { Confirm = "", Target = "" });
    }

    /// <summary>完成工事振替の取消。</summary>
    public IActionResult OnPostCancelCompletion(int id)
    {
        if (TryRun(() => S.Projects.CancelCompletion(Me, id, "画面から取消")))
            FlashInfo = "完成工事振替を取り消しました。";
        return ReturnToSelf(new { Confirm = "", Target = "" });
    }

    public IActionResult OnPostDelete(int id)
    {
        TryRun(() => S.Projects.Delete(Me, id));
        return ReturnToSelf(new { Confirm = "", Target = "" });
    }

    public IActionResult OnGetCsv()
    {
        Load();
        if (Grid.Rows.Count == 0)
        {
            FlashWarn = "出力する明細がありません。";
            return ReturnToSelf();
        }
        return Csv(Grid, "工事一覧");
    }
}
