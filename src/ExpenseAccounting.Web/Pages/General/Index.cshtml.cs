using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.General;

/// <summary>稟議・購買・出張などの汎用申請の一覧 (WinForms 版 GeneralRequestListView)。</summary>
[Feature(Codes.Features.GeneralList)]
public sealed class IndexModel : KikanPageModel
{
    /// <summary>0=自分の申請 / 1=部門の申請 / 2=すべて</summary>
    [BindProperty(SupportsGet = true)] public int Scope { get; set; }

    /// <summary>申請種別コード (空 = すべて)。</summary>
    [BindProperty(SupportsGet = true)] public string? Type { get; set; }

    [BindProperty(SupportsGet = true)] public string? Status { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }
    [BindProperty(SupportsGet = true)] public string? Keyword { get; set; }

    public GridModel Grid { get; } = new();
    public List<GeneralRequest> Rows { get; private set; } = new();
    public List<RequestType> Types { get; private set; } = new();

    public static readonly string[] Scopes = { "自分の申請", "部門の申請", "すべて" };

    /// <summary>状態の選択肢 (WinForms 版のコンボと同じ並び)。</summary>
    public static readonly (string? Code, string Name)[] Statuses =
    {
        (null, "すべて"), (Codes.ReqDraft, "下書き"), (Codes.ReqPending, "承認待ち"),
        (Codes.ReqReturned, "差戻し"), (Codes.ReqRejected, "却下"), (Codes.ReqCanceled, "取下げ"),
        (Codes.ReqApproved, "承認済"),
    };

    public void OnGet() => Load();

    private void Load()
    {
        From ??= new DateTime(DateTime.Today.Year, 1, 1);
        To ??= DateTime.Today;

        Types = S.General.ListTypes(activeOnly: false);

        var user = Me;
        var filter = new GeneralRequestFilter
        {
            From = From.Value.Date,
            To = To.Value.Date,
            Status = string.IsNullOrEmpty(Status) ? null : Status,
            RequestTypeCode = string.IsNullOrEmpty(Type) ? null : Type,
            Keyword = Keyword?.Trim() ?? "",
        };

        switch (Scope)
        {
            case 0: filter.ApplicantUserId = user.UserId; break;
            case 1: filter.DeptCode = user.DeptCode; break;
        }

        Rows = S.General.Search(filter);

        Grid.Col("RequestNo", "申請番号", 130).Col("Type", "種別", 130).Date("RequestDate", "申請日")
            .Col("Applicant", "申請者", 100).Col("Dept", "部門", 100).Col("Title", "件名", 300)
            .Money("Amount", "金額", 120).Col("Status", "状態", 90).Col("Step", "現在の承認", 120);

        foreach (var r in Rows)
        {
            var step = r.Status == Codes.ReqPending ? $"第{r.CurrentStepNo}段階" : "";
            var row = Grid.Add(r.RequestId, r.RequestNo, r.TypeName ?? "", r.RequestDate,
                r.ApplicantName ?? "", r.DeptName ?? "", r.Title, r.Amount, r.StatusName, step);
            row.Label = $"{r.RequestNo} {r.Title}";
            row.Href = $"/General/Detail?id={r.RequestId}&returnUrl={Uri.EscapeDataString(CurrentUrl)}";
            row.Css("Status", r.Status switch
            {
                Codes.ReqReturned => "text-warning",
                Codes.ReqRejected => "text-danger",
                Codes.ReqApproved => "text-accent",
                _ => "",
            });
        }
    }

    public string Summary => $"{Rows.Count} 件   合計 {Rows.Sum(r => r.Amount):N0} 円";

    public IActionResult OnGetCsv()
    {
        Load();
        if (Grid.Rows.Count == 0)
        {
            FlashWarn = "出力する明細がありません。";
            return ReturnToSelf();
        }
        return Csv(Grid, "申請一覧");
    }

    /// <summary>取下げ (理由必須)。</summary>
    public IActionResult OnPostCancel(int id, string? comment)
    {
        if (TryRun(() => S.General.Cancel(Me, id, comment ?? "")))
            FlashInfo = "申請を取下げました。";
        return ReturnToSelf();
    }

    /// <summary>下書きの削除。</summary>
    public IActionResult OnPostDelete(int id)
    {
        TryRun(() => S.General.Delete(Me, id));
        return ReturnToSelf();
    }
}
