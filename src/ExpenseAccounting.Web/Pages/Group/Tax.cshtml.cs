using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Group;

/// <summary>
/// 連結税務 = グループ通算の試算 (WinForms 版 GroupTaxView)。
///
/// 黒字会社の所得と赤字会社の欠損を通算して、
/// 通算しない場合との税額の差を出す。
/// </summary>
[Feature(Codes.Features.ConsolTax)]
public sealed class TaxModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int? Year { get; set; }

    /// <summary>法人税率 (%)。0〜60、小数 1 桁。既定 23.2。</summary>
    [BindProperty(SupportsGet = true)] public decimal Rate { get; set; } = 23.2m;

    public List<int> Years { get; private set; } = new();
    public GridModel Grid { get; } = new() { Selectable = false };
    public GroupTaxResult? Result { get; private set; }
    public string SummaryText { get; private set; } = "";

    public const string Note =
        "この画面はグループ通算の効果を掴むための試算です。通算前の欠損金の切捨てや投資簿価修正などは反映していません。"
        + "申告に使う前に、税理士または顧問先の確認を受けてください。";

    public void OnGet() => Load();

    private void Load()
    {
        var current = S.CurrentFiscalYear;
        for (var y = current + 1; y >= current - 4; y--) Years.Add(y);
        var year = Year is { } v && Years.Contains(v) ? v : current;
        Year = year;
        Rate = Math.Round(Math.Clamp(Rate, 0m, 60m), 1);

        Grid.Col("Code", "会社", 80).Col("Name", "会社名", 220)
            .Money("Pretax", "税引前利益", 150).Money("Income", "所得金額", 150)
            .Money("Alloc", "通算した損金", 150).Money("Adjusted", "通算後の所得", 150)
            .Money("Tax", "法人税 (試算)", 150).Money("Carried", "繰越欠損金", 140).Col("Note", "メモ", 200);

        var rate = Rate;
        Result = TryGet(() => S.GroupBi.CalculateGroupTax(year, rate));
        if (Result is not { } r0) return;

        foreach (var r in r0.Rows)
        {
            var row = Grid.Add(null, r.CompanyCode, r.CompanyName, r.PretaxProfit, r.TaxableIncome,
                r.AllocatedLoss, r.AdjustedIncome, r.CorporateTax, r.CarriedLoss, r.Error ?? "");

            if (r.Error is not null) row.RowClass = "text-danger";
            else if (r.IsLoss) row.Css("Income", "text-danger");
        }

        var total = Grid.Add(null, "", "合計",
            r0.Rows.Sum(r => r.PretaxProfit), r0.Rows.Sum(r => r.TaxableIncome),
            r0.Rows.Sum(r => r.AllocatedLoss), r0.TotalAdjustedIncome,
            r0.TotalTax, r0.Rows.Sum(r => r.CarriedLoss), "");
        total.RowClass = "total";

        SummaryText =
            $"黒字会社の所得合計 {r0.TotalProfitIncome:N0} 円　／　赤字会社の欠損合計 {r0.TotalLossIncome:N0} 円" +
            Environment.NewLine +
            $"通算しない場合の税額 {r0.TaxWithoutGrouping:N0} 円　→　通算した場合 {r0.TotalTax:N0} 円" +
            Environment.NewLine +
            $"差額 (通算による軽減額) {r0.TaxSaving:N0} 円";
    }

    /// <summary>[CSV出力]</summary>
    public IActionResult OnGetCsv()
    {
        Load();
        if (Grid.Rows.Count == 0)
        {
            FlashWarn = "出力するデータがありません。";
            return ReturnToSelf();
        }
        return Csv(Grid, "連結税務試算");
    }
}
