namespace ExpenseAccounting.Web.Pages.Reports;

/// <summary>
/// 明細検索・ドリルダウンの行から、元の伝票の画面へ移る URL。
/// 伝票の種類ごとに、全画面で決めた「URL の約束」に合わせる。
/// </summary>
public static class SlipLinks
{
    /// <summary>元伝票の画面の URL。開く画面が無い種類は null。</summary>
    public static string? For(DetailRow r, string returnUrl)
    {
        var back = Uri.EscapeDataString(returnUrl);
        return r.SourceType switch
        {
            Codes.SrcJournal => $"/Accounting/Voucher?id={r.SourceId}&returnUrl={back}",
            Codes.SrcExpense => $"/Expense/Detail?id={r.SourceId}&returnUrl={back}",
            Codes.SrcInvoice => $"/Sales/InvoiceEdit?id={r.SourceId}&returnUrl={back}",
            Codes.SrcOrder => $"/Procurement/OrderEdit?id={r.SourceId}&returnUrl={back}",
            Codes.SrcReceipt => $"/Sales/ReceiptEdit?id={r.SourceId}&returnUrl={back}",
            /* 支払・手形は 1 件を開く画面の URL が決まっていないので、一覧の画面へ */
            Codes.SrcPayment => FeatureRoutes.PathOf(Codes.Features.AccPayable),
            Codes.SrcNote => FeatureRoutes.PathOf(Codes.Features.FinNote),
            _ => null,
        };
    }

    /// <summary>行のキー (種類・伝票・明細で一意にする)。</summary>
    public static string KeyOf(DetailRow r) => $"{r.SourceType}:{r.SourceId}:{r.LineId}";
}
