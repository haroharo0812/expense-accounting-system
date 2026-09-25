using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Sales;

/// <summary>
/// 販売見積 (WinForms 版 SalesQuotationListView)。
/// 得意先向けの見積を作り、粗利を確認したうえで受注・失注を記録する。
/// 受注した見積からは、仕入先ごとの発注と請求書を作れる。
/// </summary>
[Feature(Codes.Features.SalesQuote)]
public sealed class QuotationsModel : KikanPageModel
{
    /// <summary>0=すべて / 1=作成中 / 2=提出済 / 3=受注 / 4=失注 / 5=期限切れ / 6=取消</summary>
    [BindProperty(SupportsGet = true)] public int Status { get; set; }
    [BindProperty(SupportsGet = true)] public string? PartnerCode { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }
    [BindProperty(SupportsGet = true)] public string? Keyword { get; set; }

    public static readonly string[] Statuses = { "すべて", "作成中", "提出済", "受注", "失注", "期限切れ", "取消" };

    public GridModel Grid { get; } = new();
    public List<Partner> Partners { get; private set; } = new();
    public List<SalesQuotation> Rows { get; private set; } = new();
    public string Summary { get; private set; } = "";

    private string? SelectedStatus => Status switch
    {
        1 => Codes.SqDraft,
        2 => Codes.SqSubmitted,
        3 => Codes.SqAccepted,
        4 => Codes.SqLost,
        5 => Codes.SqExpired,
        6 => Codes.SqCanceled,
        _ => null,
    };

    public void OnGet() => Load();

    private void Load()
    {
        From ??= new DateTime(DateTime.Today.Year, 1, 1);
        To ??= DateTime.Today.AddMonths(3);
        Partners = S.Master.ListPartners();

        Rows = S.SalesQuote.Search(new SalesFilter
        {
            From = From.Value.Date,
            To = To.Value.Date,
            Status = SelectedStatus,
            PartnerCode = string.IsNullOrEmpty(PartnerCode) ? null : PartnerCode,
            Keyword = (Keyword ?? "").Trim(),
        });

        Grid.Col("QuoteNo", "見積番号", 128).Col("Partner", "得意先", 170).Col("Title", "件名", 210)
            .Date("QuoteDate", "見積日", 88).Date("Expiry", "有効期限", 88)
            .Money("Amount", "売価 (税込)", 118).Money("Cost", "原価 (税込)", 118).Money("Profit", "粗利 (税抜)", 112)
            .Col("Rate", "粗利率", 66, rightAlign: true).Col("Dept", "部門", 92).Col("Status", "状態", 72);

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var q in Rows)
        {
            var row = Grid.Add(q.SalesQuotationId,
                q.QuoteNo, q.PartnerName ?? "", q.Title, q.QuoteDate, q.ExpiryDate,
                q.Amount, q.CostAmount, q.GrossProfit, $"{q.MarginRate:0.#}%",
                q.DeptName ?? "", q.StatusName);
            row.Label = q.QuoteNo;
            row.Href = $"/Sales/QuotationEdit?id={q.SalesQuotationId}&returnUrl={back}";

            row.Css("Status", q.Status switch
            {
                Codes.SqAccepted => "text-accent",
                Codes.SqSubmitted => "text-warning",
                Codes.SqLost or Codes.SqCanceled or Codes.SqExpired => "text-sub",
                _ => "",
            });
            if (q.GrossProfit < 0) row.Css("Profit", "text-danger");
            if (q.IsExpired) row.Css("Expiry", "text-danger");
        }

        var accepted = Rows.Where(r => r.Status == Codes.SqAccepted).ToList();
        Summary = $"{Rows.Count} 件   受注 {accepted.Count} 件 / 売価 {accepted.Sum(r => r.Amount):N0} 円"
            + $" / 粗利 {accepted.Sum(r => r.GrossProfit):N0} 円";
    }

    public IActionResult OnGetCsv()
    {
        Load();
        if (Grid.Rows.Count == 0)
        {
            FlashWarn = "出力する明細がありません。";
            return ReturnToSelf();
        }
        return Csv(Grid, "販売見積");
    }

    /// <summary>取消 (WinForms 版と同じく、理由は「画面から取消」で記録する)。</summary>
    public IActionResult OnPostCancel(int id)
    {
        TryRun(() => S.SalesQuote.Cancel(Me, id, "画面から取消"));
        return ReturnToSelf();
    }

    public IActionResult OnPostDelete(int id)
    {
        TryRun(() => S.SalesQuote.Delete(Me, id));
        return ReturnToSelf();
    }
}
