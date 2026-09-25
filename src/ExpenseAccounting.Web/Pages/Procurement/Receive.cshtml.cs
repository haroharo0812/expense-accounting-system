using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Procurement;

/// <summary>
/// 検収の確認画面 (WinForms 版 ReceiveOrderForm。発注一覧の「検収」から開く)。
/// 検収日を計上日として起票される仕訳をその場で確認し、転記まで行うかを選んでから実行する。
/// 検収日を変えると仕訳と支払期日を出し直す (GET の ?date=)。
/// </summary>
[Feature(Codes.Features.ProcOrder)]
public sealed class ReceiveModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    /// <summary>検収日 (この日付で費用を計上する)。</summary>
    [BindProperty(SupportsGet = true)] public DateTime? Date { get; set; }

    [BindProperty] public string? Note { get; set; }
    [BindProperty] public bool Post { get; set; } = true;

    public PurchaseOrder O { get; private set; } = new();
    public GridModel Preview { get; } = new("preview") { Selectable = false };
    public string DueDateText { get; private set; } = "";
    public string BalanceText { get; private set; } = "";
    public bool Balanced { get; private set; }

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Procurement/Orders" : ReturnUrl;

    public IActionResult OnGet()
    {
        var o = S.Order.Get(Id);
        if (o is null)
        {
            FlashWarn = "対象の発注を選択してください。";
            return Redirect(Back);
        }
        if (!o.CanReceive)
        {
            FlashWarn = $"ステータスが「{o.StatusName}」の発注は検収できません。発注確定してから検収してください。";
            return Redirect(Back);
        }
        O = o;

        Date ??= DateTime.Today < o.OrderDate ? o.OrderDate : DateTime.Today;
        RefreshPreview();
        return Page();
    }

    /// <summary>起票される仕訳と支払期日 (WinForms 版 RefreshPreview)。</summary>
    private void RefreshPreview()
    {
        var date = Date!.Value.Date;

        var partner = S.Master.GetPartner(O.PartnerCode);
        var due = partner?.CalculateDueDate(date)
            ?? new DateTime(date.Year, date.Month, 1).AddMonths(2).AddDays(-1);
        DueDateText = $"支払期日 {due:yyyy/MM/dd}"
            + (partner is { HasPaymentTerms: true } ? $"   ({partner.PaymentTermsText})" : "   (支払条件が未設定のため翌月末)");

        Preview.Col("DrCr", "貸借", 60).Col("Account", "勘定科目", 180).Col("Dept", "部門", 110)
            .Col("Partner", "取引先", 130).Money("Amount", "金額", 120).Col("Description", "摘要", 250);

        try
        {
            var journal = S.Order.PreviewReceiptJournal(O.PurchaseOrderId, date);
            var accounts = S.Master.ListAccounts(activeOnly: false, includeSummary: true)
                .ToDictionary(a => a.AccountCode, StringComparer.OrdinalIgnoreCase);

            foreach (var l in journal.Lines)
            {
                var name = accounts.TryGetValue(l.AccountCode, out var a) ? a.AccountName : l.AccountCode;
                Preview.Add(null, l.DrCr == Codes.Debit ? "借方" : "貸方", $"{l.AccountCode} {name}",
                    l.DeptCode, l.PartnerCode ?? "", l.Amount, l.Description ?? "");
            }

            var dr = journal.Lines.Where(l => l.DrCr == Codes.Debit).Sum(l => l.Amount);
            var cr = journal.Lines.Where(l => l.DrCr == Codes.Credit).Sum(l => l.Amount);
            BalanceText = $"借方合計 {dr:N0} 円   貸方合計 {cr:N0} 円" + (dr == cr ? "   貸借一致" : "   ※ 貸借不一致");
            Balanced = dr == cr;
        }
        catch (Exception ex)
        {
            BalanceText = ex.Message;
            Balanced = false;
        }
    }

    /// <summary>検収する。</summary>
    public IActionResult OnPost()
    {
        var date = (Date ?? DateTime.Today).Date;
        var ok = TryRun(() => S.Order.Receive(Me, Id, date,
            string.IsNullOrWhiteSpace(Note) ? null : Note.Trim(), Post));

        if (!ok)
            return Redirect($"/Procurement/Receive?id={Id}&date={date:yyyy-MM-dd}&returnUrl={Uri.EscapeDataString(Back)}");

        FlashInfo = "検収しました。費用の仕訳と債務を作成しました。\n支払は「債務・支払管理」から行います。";
        return Redirect(Back);
    }
}
