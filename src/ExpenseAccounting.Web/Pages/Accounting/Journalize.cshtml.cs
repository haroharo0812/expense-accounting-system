using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Accounting;

/// <summary>
/// 承認済みで仕訳未起票の経費申請を一覧し、まとめて起票する画面 (WinForms 版 JournalizeView)。
///
/// 1 件ずつの起票は「仕訳プレビュー」(/Accounting/JournalPreview) で計上日を確かめてから行う。
/// 「起票と同時に転記する」にチェックがある場合、プレビューで起票したあとこの画面に戻った時点で
/// その仕訳を転記する (WinForms 版はダイアログを閉じた直後に Journal.Post を呼んでいた)。
/// </summary>
[Feature(Codes.Features.AccJournalize)]
public sealed class JournalizeModel : KikanPageModel
{
    /// <summary>計上日。</summary>
    [BindProperty(SupportsGet = true)] public DateTime? JournalDate { get; set; }

    /// <summary>起票と同時に転記する (既定はしない)。</summary>
    [BindProperty(SupportsGet = true)] public bool PostImmediately { get; set; }

    /// <summary>仕訳プレビューから戻ってきたときの申請 (転記を続けるため)。</summary>
    [BindProperty(SupportsGet = true)] public int? PostRequest { get; set; }

    public GridModel Grid { get; } = new();
    public List<ExpenseRequest> Rows { get; private set; } = new();

    public string PeriodText { get; private set; } = "";
    public bool PeriodBad { get; private set; }

    /// <summary>プレビューで起票された、転記を待つ仕訳 (「起票と同時に転記する」のとき)。</summary>
    public Journal? PendingPost { get; private set; }

    public void OnGet()
    {
        Load();

        /* プレビューで起票して戻ってきた。転記の指定があれば、起票された未転記の仕訳を転記する */
        if (PostImmediately && PostRequest is > 0)
        {
            var req = TryGet(() => S.Expense.Get(PostRequest.Value));
            if (req?.JournalId is int jid && S.Journal.Get(jid) is { Status: Codes.JnlDraft } j)
                PendingPost = j;
        }
    }

    private void Load()
    {
        JournalDate ??= DateTime.Today;

        Rows = S.Expense.Search(new ExpenseFilter { ApprovedOnly = true });

        Grid.Col("RequestNo", "申請番号", 130).Col("CompletedAt", "承認完了", 110).Col("Applicant", "申請者", 100)
            .Col("Dept", "部門", 100).Col("Title", "件名", 260).Col("Method", "支払方法", 90)
            .Money("TotalAmount", "税込金額").Money("TotalNet", "費用計上額").Money("TotalTax", "控除対象税", 100);

        foreach (var r in Rows)
        {
            var row = Grid.Add(r.RequestId,
                r.RequestNo,
                r.CompletedAt?.ToString("yyyy/MM/dd") ?? "",
                r.ApplicantName ?? "", r.DeptName ?? "", r.Title, r.PaymentMethodName,
                r.TotalAmount, r.TotalNet, r.TotalTax);
            row.Label = $"{r.RequestNo} {r.Title}";
            row.Href = PreviewUrl(r.RequestId);
        }

        UpdatePeriodInfo();
    }

    private void UpdatePeriodInfo()
    {
        var period = S.Master.FindPeriodByDate(JournalDate!.Value.Date);
        if (period is null)
        {
            PeriodText = "この日付を含む会計期間が登録されていません。";
            PeriodBad = true;
        }
        else
        {
            PeriodText = $"{period.DisplayName} : {(period.IsClosed ? "締め済み — 起票できません" : "オープン")}";
            PeriodBad = period.IsClosed;
        }
    }

    public string Summary => Rows.Count == 0
        ? "起票待ちの申請はありません。"
        : $"{Rows.Count} 件   合計 {Rows.Sum(r => r.TotalAmount):N0} 円";

    /// <summary>戻り先 (転記の指定と、プレビューした申請を付ける)。</summary>
    private string BackUrl(int requestId)
    {
        var q = $"/Accounting/Journalize?journalDate={JournalDate:yyyy-MM-dd}";
        if (PostImmediately) q += $"&postImmediately=true&postRequest={requestId}";
        return q;
    }

    /// <summary>仕訳プレビュー (ダブルクリック・[仕訳プレビュー])。</summary>
    public string PreviewUrl(int requestId) =>
        $"/Accounting/JournalPreview?requestId={requestId}&journalDate={JournalDate:yyyy-MM-dd}&returnUrl={Uri.EscapeDataString(BackUrl(requestId))}";

    /// <summary>[仕訳プレビュー] のリンクの型 ({id} を選んだ行に置き換える)。</summary>
    public string PreviewTemplate
    {
        get
        {
            var back = $"/Accounting/Journalize?journalDate={JournalDate:yyyy-MM-dd}" +
                       (PostImmediately ? "&postImmediately=true&postRequest={id}" : "");
            return $"/Accounting/JournalPreview?requestId={{id}}&journalDate={JournalDate:yyyy-MM-dd}&returnUrl=" +
                   Uri.EscapeDataString(back).Replace("%7Bid%7D", "{id}");
        }
    }

    /// <summary>プレビューで起票した仕訳を転記する (「起票と同時に転記する」)。</summary>
    public IActionResult OnPostPostPreviewed(int journalId)
    {
        if (TryRun(() => S.Journal.Post(Me, journalId)))
            FlashInfo = "起票して転記しました。";
        return Redirect($"/Accounting/Journalize?journalDate={JournalDate:yyyy-MM-dd}" + (PostImmediately ? "&postImmediately=true" : ""));
    }

    /// <summary>選択分を起票。</summary>
    public IActionResult OnPostSelected(List<int>? ids) => Journalize(ids ?? new(), selectedOnly: true);

    /// <summary>すべて起票。</summary>
    public IActionResult OnPostAll() => Journalize(new(), selectedOnly: false);

    private IActionResult Journalize(List<int> ids, bool selectedOnly)
    {
        JournalDate ??= DateTime.Today;
        var rows = S.Expense.Search(new ExpenseFilter { ApprovedOnly = true });

        if (selectedOnly)
        {
            if (ids.Count == 0)
            {
                FlashWarn = "起票する申請を選択してください。(Ctrl キーで複数選択できます)";
                return Back();
            }
        }
        else
        {
            ids = rows.Select(r => r.RequestId).ToList();
            if (ids.Count == 0)
            {
                FlashWarn = "起票待ちの申請がありません。";
                return Back();
            }
        }

        var posted = 0;
        (List<int> JournalIds, List<string> Errors) result = (new(), new());

        var ok = TryRun(() =>
        {
            result = S.ExpenseJournal.JournalizeMany(Me, ids, JournalDate.Value.Date);

            if (PostImmediately && result.JournalIds.Count > 0)
            {
                var (done, errs) = S.Journal.PostMany(Me, result.JournalIds);
                posted = done.Count;
                result.Errors.AddRange(errs);
            }
        });
        if (!ok) return Back();

        var message = $"{result.JournalIds.Count} 件の仕訳を起票しました。";
        if (PostImmediately) message += $"\nうち {posted} 件を転記しました。";

        if (result.Errors.Count > 0)
            FlashWarn = message + "\n\n次の申請は処理できませんでした。\n" + string.Join("\n", result.Errors);
        else
            FlashInfo = message;

        return Back();
    }

    private IActionResult Back() =>
        Redirect($"/Accounting/Journalize?journalDate={JournalDate:yyyy-MM-dd}" + (PostImmediately ? "&postImmediately=true" : ""));
}
