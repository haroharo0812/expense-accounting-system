using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Sales;

/// <summary>
/// 請求書の発行確認 (WinForms 版 IssueInvoiceForm)。
/// 起票される売上・売掛金の仕訳を確認してから発行する。
/// WinForms 版では請求業務の [発行] ボタンから開くダイアログ。Web 版は /Sales/InvoiceIssue?id=&amp;returnUrl= の別ページ。
/// </summary>
[Feature(Codes.Features.ArInvoice)]
public sealed class InvoiceIssueModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }
    [BindProperty] public bool PostJournal { get; set; } = true;

    public Invoice Invoice { get; private set; } = new();
    public GridModel Preview { get; } = new("preview") { Selectable = false };
    public string Balance { get; private set; } = "";
    public bool Balanced { get; private set; }

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Sales/Invoices" : ReturnUrl;

    /// <summary>請求書を読み込み、発行できる状態か確かめる (WinForms 版 InvoiceListView.Issue の判定)。</summary>
    private IActionResult? LoadInvoice()
    {
        var inv = TryGet(() => S.Invoice.Get(Id));
        if (inv is null)
        {
            FlashWarn ??= "対象の請求書を選択してください。";
            return Redirect(Back);
        }
        if (inv.Status != Codes.InvDraft)
        {
            FlashWarn = $"ステータスが「{inv.StatusName}」の請求書は発行できません。";
            return Redirect(Back);
        }
        Invoice = inv;
        return null;
    }

    public IActionResult OnGet()
    {
        if (LoadInvoice() is { } r) return r;
        PostJournal = true;
        RefreshPreview();
        return Page();
    }

    private void RefreshPreview()
    {
        Preview.Col("DrCr", "貸借", 60).Col("Account", "勘定科目", 180).Col("Dept", "部門", 110)
            .Col("Partner", "取引先", 130).Money("Amount", "金額", 120).Col("Description", "摘要", 250);

        try
        {
            var journal = S.Invoice.PreviewSalesJournal(Invoice.InvoiceId);
            var accounts = S.Master.ListAccounts(activeOnly: false, includeSummary: true)
                .ToDictionary(a => a.AccountCode, StringComparer.OrdinalIgnoreCase);

            foreach (var l in journal.Lines)
            {
                var name = accounts.TryGetValue(l.AccountCode, out var a) ? a.AccountName : l.AccountCode;
                Preview.Add(null,
                    l.DrCr == Codes.Debit ? "借方" : "貸方",
                    $"{l.AccountCode} {name}",
                    l.DeptCode,
                    l.PartnerCode ?? "",
                    l.Amount,
                    l.Description ?? "");
            }

            var dr = journal.Lines.Where(l => l.DrCr == Codes.Debit).Sum(l => l.Amount);
            var cr = journal.Lines.Where(l => l.DrCr == Codes.Credit).Sum(l => l.Amount);
            Balance = $"借方合計 {dr:N0} 円   貸方合計 {cr:N0} 円" + (dr == cr ? "   貸借一致" : "   ※ 貸借不一致");
            Balanced = dr == cr;
        }
        catch (Exception ex)
        {
            Balance = ex.Message;
            Balanced = false;
        }
    }

    /// <summary>[発行する]</summary>
    public IActionResult OnPost()
    {
        if (LoadInvoice() is { } r) return r;

        try
        {
            S.Invoice.Issue(Me, Invoice.InvoiceId, PostJournal);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            RefreshPreview();
            return Page();
        }

        FlashInfo = "発行しました。売上と売掛金を計上しました。\n入金は「入金業務」から登録します。";
        return Redirect(Back);
    }
}
