using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Sales;

/// <summary>
/// 粗利管理 (WinForms 版 SalesProfitView)。
/// 販売見積の「予定粗利」と、そこから展開した請求 (売上) ・検収済みの発注 (原価) の
/// 「実績粗利」を並べて、見積どおりに儲かったかを確認する。
/// </summary>
[Feature(Codes.Features.SalesProfit)]
public sealed class ProfitModel : KikanPageModel
{
    /// <summary>0=すべて / 1=受注のみ (既定) / 2=作成中 / 3=提出済 / 4=失注</summary>
    [BindProperty(SupportsGet = true)] public int? Status { get; set; }
    [BindProperty(SupportsGet = true)] public string? PartnerCode { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }
    [BindProperty(SupportsGet = true)] public bool ActualOnly { get; set; }

    public static readonly string[] Statuses = { "すべて", "受注のみ", "作成中", "提出済", "失注" };

    public GridModel Grid { get; } = new() { Selectable = false };
    public List<Partner> Partners { get; private set; } = new();
    public List<SalesProfitRow> Rows { get; private set; } = new();
    public string Summary { get; private set; } = "";
    public string Note { get; private set; } = "";

    private string? SelectedStatus => Status switch
    {
        1 => Codes.SqAccepted,
        2 => Codes.SqDraft,
        3 => Codes.SqSubmitted,
        4 => Codes.SqLost,
        _ => null,
    };

    public void OnGet() => Load();

    private void Load()
    {
        Status ??= 1;
        From ??= new DateTime(DateTime.Today.Year, 1, 1);
        To ??= DateTime.Today.AddMonths(3);
        Partners = S.Master.ListPartners();

        var all = S.SalesQuote.ListProfit(new SalesFilter
        {
            From = From.Value.Date,
            To = To.Value.Date,
            Status = SelectedStatus,
            PartnerCode = string.IsNullOrEmpty(PartnerCode) ? null : PartnerCode,
        });

        Rows = ActualOnly ? all.Where(r => r.HasActual).ToList() : all;

        // 予定と実績を横に並べる
        Grid.Col("QuoteNo", "見積番号", 116).Col("Partner", "得意先", 130).Col("Title", "件名", 150)
            .Date("QuoteDate", "見積日", 82).Col("Status", "状態", 60)
            .Money("PlanSales", "予定売上", 104).Money("PlanCost", "予定原価", 104).Money("PlanProfit", "予定粗利", 104)
            .Col("PlanRate", "予定率", 68, rightAlign: true)
            .Money("ActualSales", "実績売上", 104).Money("ActualCost", "実績原価", 104).Money("ActualProfit", "実績粗利", 104)
            .Col("ActualRate", "実績率", 68, rightAlign: true)
            .Money("Diff", "差異", 100).Col("Docs", "伝票", 88);

        foreach (var r in Rows)
        {
            var docs = r.HasActual ? $"請求{r.InvoiceCount} / 発注{r.OrderCount}" : "(未展開)";

            var row = Grid.Add(r.SalesQuotationId,
                r.QuoteNo, r.PartnerName, r.Title, r.QuoteDate, r.StatusName,
                r.PlanSalesNet, r.PlanCostNet, r.PlanGrossProfit, $"{r.PlanMarginRate:0.#}%",
                r.ActualSalesNet, r.ActualCostNet, r.ActualGrossProfit, $"{r.ActualMarginRate:0.#}%",
                r.HasActual ? r.ProfitDifference : 0m, docs);

            if (!r.HasActual)
            {
                foreach (var c in new[] { "ActualSales", "ActualCost", "ActualProfit", "ActualRate", "Diff" })
                    row.Css(c, "text-sub");
            }
            else
            {
                row.Css("Diff", r.ProfitDifference switch
                {
                    < 0 => "text-danger",
                    > 0 => "text-accent",
                    _ => "",
                });
            }

            if (r.PlanGrossProfit < 0) row.Css("PlanProfit", "text-danger");
        }

        var withActual = Rows.Where(r => r.HasActual).ToList();
        var planProfit = Rows.Sum(r => r.PlanGrossProfit);
        var actualProfit = withActual.Sum(r => r.ActualGrossProfit);

        Summary = $"{Rows.Count} 件   予定粗利 {planProfit:N0} 円"
            + (withActual.Count == 0 ? "" : $"   実績粗利 {actualProfit:N0} 円 ({withActual.Count} 件)");

        Note = withActual.Count == 0
            ? "実績は、見積から作成した請求書と検収済みの発注から集計します。"
            : $"実績のある {withActual.Count} 件の予定粗利は {withActual.Sum(r => r.PlanGrossProfit):N0} 円 "
              + $"→ 差異 {actualProfit - withActual.Sum(r => r.PlanGrossProfit):N0} 円 "
              + "(実績原価は検収済みの発注だけを数えます。未検収の発注や、セット品・加工品の"
              + "加工費のように仕入を伴わない原価は含まれません)";
    }

    public IActionResult OnGetCsv()
    {
        Load();
        if (Grid.Rows.Count == 0)
        {
            FlashWarn = "出力する明細がありません。";
            return ReturnToSelf();
        }
        return Csv(Grid, "粗利管理");
    }
}
