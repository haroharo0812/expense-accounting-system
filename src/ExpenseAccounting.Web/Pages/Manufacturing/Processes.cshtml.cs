using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Manufacturing;

/// <summary>
/// 工程マスタ (WinForms 版 ProcessListView)。工程ごとの賃率・製造経費率と、製品ごとの標準工順を登録する。
/// 工程の登録・編集 (ProcessEditForm) は /Manufacturing/ProcessEdit。
/// </summary>
[Feature(Codes.Features.MfgProcess)]
public sealed class ProcessesModel : KikanPageModel
{
    public sealed class RouteInput
    {
        public string? ProcessCode { get; set; }
        public string? Hours { get; set; }
        public string? Remarks { get; set; }
    }

    /// <summary>標準工順を表示・編集する製品。</summary>
    [BindProperty(SupportsGet = true)] public string? Product { get; set; }

    [BindProperty] public List<RouteInput> Route { get; set; } = new();

    public GridModel Grid { get; } = new();
    public List<Process> Rows { get; private set; } = new();
    public List<Product> Products { get; private set; } = new();

    /// <summary>工順で選べる工程 (有効なものだけ)。</summary>
    public List<Process> ActiveProcesses { get; private set; } = new();

    public List<ProductProcess> RouteRows { get; private set; } = new();

    public string Summary => $"{Rows.Count} 工程   平均加工費 "
        + $"{(Rows.Count == 0 ? 0 : Rows.Average(p => p.TotalRate)):N0} 円/時";

    public void OnGet() => Load();

    private void Load()
    {
        Rows = S.Manufacturing.ListProcesses(activeOnly: false);
        ActiveProcesses = Rows.Where(p => p.IsActive).ToList();
        Products = S.Product.ListProducts();

        Grid.Col("Code", "工程コード", 110).Col("Name", "工程名", 200).Col("Dept", "担当部門", 130)
            .Money("Rate", "賃率 (円/時)", 120).Money("Overhead", "製造経費率 (円/時)", 140).Money("Total", "合計 (円/時)", 120)
            .Col("Output", "完了時の状態", 110).Col("Description", "説明", 280).Col("Active", "状態", 64);

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var p in Rows)
        {
            var row = Grid.Add(p.ProcessCode, p.ProcessCode, p.ProcessName, p.DeptName ?? "", p.HourlyRate, p.OverheadRate,
                p.TotalRate, p.OutputStateName, p.Description ?? "", p.IsActive ? "有効" : "無効");
            row.Label = $"{p.ProcessCode} {p.ProcessName}";
            row.Href = $"/Manufacturing/ProcessEdit?code={Uri.EscapeDataString(p.ProcessCode)}&returnUrl={back}";
            if (!p.IsActive) row.RowClass = "muted";
        }

        // 製品を選んでいなければ先頭の製品 (WinForms 版と同じ)
        if (string.IsNullOrEmpty(Product) || Products.All(p => p.ProductCode != Product))
            Product = Products.FirstOrDefault()?.ProductCode;

        RouteRows = string.IsNullOrEmpty(Product) ? new() : S.Manufacturing.ListProductProcesses(Product);
    }

    public IActionResult OnPostDelete(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            FlashWarn = "対象の工程を選択してください。";
            return ReturnToSelf();
        }
        TryRun(() => S.Manufacturing.DeleteProcess(Me, id));
        return ReturnToSelf();
    }

    /// <summary>標準工順を保存する (WinForms 版 SaveRoute)。工程が空の行は読み飛ばす。</summary>
    public IActionResult OnPostSaveRoute()
    {
        var products = S.Product.ListProducts();
        var product = products.FirstOrDefault(p => p.ProductCode == Product);
        if (product is null)
        {
            FlashWarn = "製品を選んでください。";
            return ReturnToSelf();
        }

        var list = new List<ProductProcess>();
        foreach (var r in Route)
        {
            if (string.IsNullOrWhiteSpace(r.ProcessCode)) continue;

            list.Add(new ProductProcess
            {
                ProductCode = product.ProductCode,
                ProcessCode = r.ProcessCode.Trim(),
                StandardHours = ParseDecimal(r.Hours),
                Remarks = string.IsNullOrWhiteSpace(r.Remarks) ? null : r.Remarks.Trim(),
            });
        }

        if (TryRun(() => S.Manufacturing.SaveProductProcesses(Me, product.ProductCode, list)))
            FlashInfo = $"{product.ProductName} の標準工順を保存しました ({list.Count} 工程)。";
        return ReturnToSelf(new { Product = product.ProductCode });
    }

    public static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;
}
