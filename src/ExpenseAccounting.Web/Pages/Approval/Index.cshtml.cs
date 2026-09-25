using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Approval;

/// <summary>
/// 自分が承認すべき申請 (経費精算・稟議など) の一覧 (WinForms 版 ApprovalInboxView)。
/// 「経費精算」「稟議・その他の申請」の 2 つのタブに分けて出す。
/// </summary>
[Feature(Codes.Features.Approval)]
public sealed class IndexModel : KikanPageModel
{
    /// <summary>表示中のタブ (expense / general)。</summary>
    [BindProperty(SupportsGet = true)] public string? Tab { get; set; }

    public bool IsExpenseTab => !string.Equals(Tab, "general", StringComparison.OrdinalIgnoreCase);

    public List<ApprovalInboxItem> ExpenseItems { get; private set; } = new();
    public List<ApprovalInboxItem> GeneralItems { get; private set; } = new();

    public GridModel Grid { get; } = new() { SelectName = "id" };

    public List<ApprovalInboxItem> CurrentItems => IsExpenseTab ? ExpenseItems : GeneralItems;

    public string ExpenseTabText => ExpenseItems.Count == 0 ? "経費精算" : $"経費精算 ({ExpenseItems.Count})";
    public string GeneralTabText => GeneralItems.Count == 0 ? "稟議・その他の申請" : $"稟議・その他の申請 ({GeneralItems.Count})";

    /// <summary>選んだ申請を開く先 ({id} は選んだ行のキー)。</summary>
    public string DetailUrlTemplate => (IsExpenseTab ? "/Expense/Detail" : "/General/Detail") +
                                      "?id={id}&returnUrl=" + Uri.EscapeDataString(CurrentUrl);

    public void OnGet() => Load();

    private void Load()
    {
        var user = Me;
        ExpenseItems = S.Expense.GetApprovalInbox(user);
        GeneralItems = S.General.GetApprovalInbox(user);

        Grid.Col("RequestNo", "申請番号", 130).Date("RequestDate", "申請日").Col("Applicant", "申請者", 100)
            .Col("Dept", "部門", 100).Col("Title", "件名", 300).Money("TotalAmount", "金額", 120)
            .Col("StepName", "承認ステップ", 130).Col("SubmittedAt", "申請日時", 130)
            .Num("Elapsed", "経過日数", 80, "#,##0' 日'");

        var detail = IsExpenseTab ? "/Expense/Detail" : "/General/Detail";
        foreach (var a in CurrentItems)
        {
            var row = Grid.Add(a.RequestId, a.RequestNo, a.RequestDate, a.ApplicantName, a.DeptName,
                a.Title, a.TotalAmount, a.StepName,
                a.SubmittedAt?.ToString("yyyy/MM/dd HH:mm") ?? "", a.ElapsedDays);
            row.Label = $"・{a.RequestNo} {a.Title} {a.TotalAmount:N0}円";
            row.Href = $"{detail}?id={a.RequestId}&returnUrl={Uri.EscapeDataString(CurrentUrl)}";
            if (a.ElapsedDays >= 5) row.Css("Elapsed", "text-danger");
        }
    }

    public string Summary
    {
        get
        {
            var items = CurrentItems;
            var total = ExpenseItems.Count + GeneralItems.Count;
            return total == 0
                ? "承認待ちの申請はありません。"
                : $"表示中 {items.Count} 件 (合計 {items.Sum(a => a.TotalAmount):N0} 円)   全体 {total} 件";
        }
    }

    /// <summary>まとめて承認 (選んだ申請を 1 件ずつ承認し、承認できなかったものを一覧で返す)。</summary>
    public IActionResult OnPostBulk(List<int> ids, string? comment)
    {
        if (ids.Count == 0)
        {
            FlashWarn = "承認する申請を選択してください。(左端のチェックで複数選択できます)";
            return ReturnToSelf(new { tab = IsExpenseTab ? "expense" : "general" });
        }

        var isExpense = IsExpenseTab;
        var user = Me;
        var items = isExpense ? S.Expense.GetApprovalInbox(user) : S.General.GetApprovalInbox(user);

        var ok = 0;
        var errors = new List<string>();
        foreach (var id in ids)
        {
            try
            {
                if (isExpense) S.Expense.Approve(user, id, comment);
                else S.General.Approve(user, id, comment);
                ok++;
            }
            catch (Exception ex)
            {
                var item = items.FirstOrDefault(i => i.RequestId == id);
                errors.Add($"{item?.RequestNo ?? id.ToString()} : {ex.Message}");
            }
        }

        if (errors.Count == 0)
            FlashInfo = $"{ok} 件を承認しました。";
        else
            FlashWarn = $"{ok} 件を承認しました。\n\n次の申請は承認できませんでした。\n" + string.Join("\n", errors);
        return ReturnToSelf(new { tab = IsExpenseTab ? "expense" : "general" });
    }
}
