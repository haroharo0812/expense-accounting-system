using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Manufacturing;

/// <summary>
/// 製造ロット (WinForms 版 LotListView)。ロットを発行し、材料の払出・工程の進行・完成入庫まで進める。
/// </summary>
[Feature(Codes.Features.MfgLot)]
public sealed class LotsModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public string? Status { get; set; }
    [BindProperty(SupportsGet = true)] public string? ProductCode { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }

    public GridModel Grid { get; } = new();
    public List<Lot> Rows { get; private set; } = new();
    public List<Product> Products { get; private set; } = new();

    public static readonly (string? Code, string Name)[] Statuses =
    {
        (null, "すべて"), (Codes.LotPlanned, "計画"), (Codes.LotReleased, "製造指示済"), (Codes.LotWip, "仕掛"),
        (Codes.LotSemi, "半製品"), (Codes.LotFinished, "製品"), (Codes.LotCanceled, "中止"),
    };

    public void OnGet() => Load();

    private void Load()
    {
        From ??= new DateTime(DateTime.Today.Year, 1, 1);
        To ??= DateTime.Today.AddMonths(3);
        Products = S.Product.ListProducts();

        Rows = S.Manufacturing.SearchLots(new ManufacturingFilter
        {
            From = From.Value.Date,
            To = To.Value.Date,
            Status = string.IsNullOrEmpty(Status) ? null : Status,
            ProductCode = string.IsNullOrEmpty(ProductCode) ? null : ProductCode,
        });

        Grid.Col("LotNo", "ロット番号", 140).Col("Product", "製品", 240).Date("PlanDate", "製造予定日", 100)
            .Num("Planned", "計画数", 80).Num("Completed", "完成数", 80).Col("Process", "工程", 80, rightAlign: true)
            .Money("Material", "材料費", 110).Money("Labor", "労務費", 110).Money("Overhead", "製造経費", 110)
            .Money("Total", "原価合計", 118).Money("Unit", "完成単価", 110).Col("Status", "状態", 84);

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var lot in Rows)
        {
            // 工程の進み具合は明細から出す (WinForms 版と同じくロットごとに読み直す)
            var full = S.Manufacturing.GetLot(lot.LotId);
            var progress = full?.ProcessProgress ?? "-";

            var row = Grid.Add(lot.LotId, lot.LotNo, $"{lot.ProductCode} {lot.ProductName}", lot.PlanDate,
                lot.PlannedQty, lot.CompletedQty, progress,
                lot.MaterialCost, lot.LaborCost, lot.OverheadCost, lot.TotalCost, lot.UnitCost,
                lot.StatusName);
            row.Label = lot.LotNo;
            row.Href = $"/Manufacturing/LotEdit?id={lot.LotId}&returnUrl={back}";
            row.Css("Status", lot.Status switch
            {
                Codes.LotFinished => "text-accent",
                Codes.LotWip or Codes.LotSemi => "text-warning",
                Codes.LotCanceled => "text-sub",
                _ => "",
            });
        }
    }

    public string Summary
    {
        get
        {
            var running = Rows.Where(r => r.IsRunning).ToList();
            var finished = Rows.Where(r => r.IsFinished).ToList();
            return $"{Rows.Count} 件   仕掛 {running.Count} 件 / {running.Sum(r => r.TotalCost):N0} 円   "
                + $"完成 {finished.Count} 件 / {finished.Sum(r => r.TotalCost):N0} 円";
        }
    }

    public IActionResult OnGetCsv()
    {
        Load();
        if (Grid.Rows.Count == 0)
        {
            FlashWarn = "出力する明細がありません。";
            return ReturnToSelf();
        }
        return Csv(Grid, "製造ロット");
    }

    /*================================================================
     * 操作
     *==============================================================*/

    public IActionResult OnPostRelease(int id)
    {
        TryRun(() => S.Manufacturing.ReleaseLot(Me, id));
        return ReturnToSelf();
    }

    public IActionResult OnPostCancel(int id)
    {
        TryRun(() => S.Manufacturing.CancelLot(Me, id, "画面から中止"));
        return ReturnToSelf();
    }

    public IActionResult OnPostDelete(int id)
    {
        TryRun(() => S.Manufacturing.DeleteLot(Me, id));
        return ReturnToSelf();
    }
}
