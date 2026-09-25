using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Accounting;

/// <summary>経費精算から起票される仕訳のプレビュー。計上日を指定して確定する (WinForms 版 JournalPreviewForm)。</summary>
[Feature(Codes.Features.AccJournalize, Codes.Features.ExpenseList, Codes.Features.Approval)]
public sealed class JournalPreviewModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int RequestId { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? JournalDate { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    public GridModel Grid { get; } = new() { Selectable = false };
    public string Summary { get; private set; } = "";
    public bool Balanced { get; private set; }
    public string PeriodText { get; private set; } = "";
    public bool PeriodBad { get; private set; }
    public ExpenseRequest? Expense { get; private set; }

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Accounting/Journalize" : ReturnUrl;

    public void OnGet()
    {
        Expense = TryGet(() => S.Expense.Get(RequestId));
        JournalDate ??= (Expense?.CompletedAt ?? Expense?.RequestDate ?? DateTime.Today).Date;
        Load();
    }

    private void Load()
    {
        Grid.Col("DrCr", "貸借", 50).Col("Account", "勘定科目", 180).Col("Dept", "部門", 110).Col("Partner", "取引先", 140)
            .Money("Debit", "借方金額").Money("Credit", "貸方金額").Col("Description", "摘要", 240);

        try
        {
            var j = S.ExpenseJournal.PreviewJournal(RequestId, JournalDate!.Value.Date);
            foreach (var l in j.Lines)
                Grid.Add(null, l.DrCrName, $"{l.AccountCode} {l.AccountName}", l.DeptCode, l.PartnerName ?? "",
                    l.IsDebit ? l.Amount : 0m, l.IsDebit ? 0m : l.Amount, l.Description ?? "");

            Summary = $"借方合計 {j.TotalDebit:N0} 円      貸方合計 {j.TotalCredit:N0} 円" +
                      (j.IsBalanced ? "      貸借一致" : "      ※ 貸借不一致");
            Balanced = j.IsBalanced;
        }
        catch (Exception ex)
        {
            Summary = ex.Message;
            Balanced = false;
        }

        var period = S.Master.FindPeriodByDate(JournalDate!.Value.Date);
        if (period is null)
        {
            PeriodText = "この日付を含む会計期間が登録されていません。";
            PeriodBad = true;
        }
        else
        {
            PeriodText = $"{period.DisplayName} : {(period.IsClosed ? "締め済み — この日付では起票できません" : "オープン")}";
            PeriodBad = period.IsClosed;
        }
    }

    public IActionResult OnPost()
    {
        if (TryRun(() => S.ExpenseJournal.Journalize(Me, RequestId, JournalDate?.Date)))
        {
            FlashInfo = "仕訳を起票しました。仕訳一覧から内容を確認して転記してください。";
            return Redirect(Back);
        }
        return Redirect($"/Accounting/JournalPreview?requestId={RequestId}&journalDate={JournalDate:yyyy-MM-dd}&returnUrl={Uri.EscapeDataString(Back)}");
    }
}
