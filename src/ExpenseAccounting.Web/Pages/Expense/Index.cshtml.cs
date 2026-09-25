using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Expense;

/// <summary>経費申請一覧 (WinForms 版 ExpenseListView)。</summary>
[Feature(Codes.Features.ExpenseList)]
public sealed class IndexModel : KikanPageModel
{
    /// <summary>0=自分の申請 / 1=部門の申請 / 2=すべて</summary>
    [BindProperty(SupportsGet = true)] public int Scope { get; set; }
    [BindProperty(SupportsGet = true)] public string? Status { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }
    [BindProperty(SupportsGet = true)] public string? Keyword { get; set; }

    public GridModel Grid { get; } = new();
    public List<ExpenseRequest> Rows { get; private set; } = new();

    public static readonly (string? Code, string Name)[] Statuses =
    {
        (null, "すべて"), (Codes.ReqDraft, "下書き"), (Codes.ReqPending, "承認待ち"),
        (Codes.ReqReturned, "差戻し"), (Codes.ReqRejected, "却下"), (Codes.ReqCanceled, "取下げ"),
        (Codes.ReqApproved, "承認済"), (Codes.ReqJournalized, "仕訳起票済"), (Codes.ReqPaid, "支払済"),
    };

    public static readonly string[] Scopes = { "自分の申請", "部門の申請", "すべて" };

    public void OnGet() => Load();

    private void Load()
    {
        From ??= new DateTime(DateTime.Today.Year, 1, 1);
        To ??= DateTime.Today;

        var user = Me;
        var filter = new ExpenseFilter
        {
            From = From.Value.Date,
            To = To.Value.Date,
            Status = string.IsNullOrEmpty(Status) ? null : Status,
            Keyword = Keyword?.Trim() ?? "",
        };
        switch (Scope)
        {
            case 0: filter.ApplicantUserId = user.UserId; break;
            case 1: filter.DeptCode = user.DeptCode; break;
        }

        Rows = S.Expense.Search(filter);

        Grid.Col("RequestNo", "申請番号", 130).Date("RequestDate", "申請日").Col("Applicant", "申請者", 90)
            .Col("Dept", "部門", 90).Col("Title", "件名", 240).Col("Method", "支払方法", 90)
            .Money("TotalAmount", "税込金額").Col("Status", "状態", 90).Col("Step", "現在の承認", 130)
            .Col("JournalNo", "仕訳番号", 130);

        foreach (var r in Rows)
        {
            var step = r.Status == Codes.ReqPending ? $"第{r.CurrentStepNo}段階" : "";
            var row = Grid.Add(r.RequestId, r.RequestNo, r.RequestDate, r.ApplicantName ?? "", r.DeptName ?? "",
                r.Title, r.PaymentMethodName, r.TotalAmount, r.StatusName, step, r.JournalNo ?? "");
            row.Label = $"{r.RequestNo} {r.Title}";
            row.Href = $"/Expense/Detail?id={r.RequestId}&returnUrl={Uri.EscapeDataString(CurrentUrl)}";
            row.Css("Status", r.Status switch
            {
                Codes.ReqReturned => "text-warning",
                Codes.ReqRejected => "text-danger",
                Codes.ReqPaid => "text-accent",
                _ => "",
            });
        }
    }

    public string Summary => $"{Rows.Count} 件   合計 {Rows.Sum(r => r.TotalAmount):N0} 円";

    public string Subtitle =>
        $"{From:yyyy/MM/dd} 〜 {To:yyyy/MM/dd}　{Scopes[Math.Clamp(Scope, 0, 2)]}　{Statuses.FirstOrDefault(s => s.Code == (string.IsNullOrEmpty(Status) ? null : Status)).Name}";

    protected override ReportSource? GetReport(string? which)
    {
        Load();
        return new ReportSource(Grid, ReportCatalog.ExpenseList, "経費申請一覧", Subtitle);
    }

    public IActionResult OnGetCsv()
    {
        Load();
        if (Grid.Rows.Count == 0)
        {
            FlashError = "出力する明細がありません。";
            return ReturnToSelf();
        }
        return Csv(Grid, "経費申請一覧");
    }

    /// <summary>取下げ (理由必須)。</summary>
    public IActionResult OnPostCancel(int id, string? comment)
    {
        if (TryRun(() => S.Expense.Cancel(Me, id, comment ?? "")))
            FlashInfo = "申請を取下げました。";
        return ReturnToSelf();
    }

    /// <summary>下書きの削除。</summary>
    public IActionResult OnPostDelete(int id)
    {
        if (TryRun(() => S.Expense.Delete(Me, id)))
            FlashInfo = "下書きを削除しました。";
        return ReturnToSelf();
    }
}
