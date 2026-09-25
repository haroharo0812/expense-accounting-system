using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Sales;

/// <summary>
/// 商品マスタ (WinForms 版 ProductListView)。
/// 単品・セット品・加工品を登録し、商品ごとに複数の仕入先を持たせる。
/// セット品と加工品の原価は構成品の積み上げで求める。
///
/// WinForms 版の「原価の内訳」はメッセージボックスで出したが、Web 版は同じ文言を
/// 一覧の下の枠に出す (?cost=商品コード で開く)。
/// </summary>
[Feature(Codes.Features.SalesProduct)]
public sealed class ProductsModel : KikanPageModel
{
    /// <summary>0=すべて / 1=単品 / 2=セット品 / 3=加工品</summary>
    [BindProperty(SupportsGet = true)] public int Type { get; set; }
    [BindProperty(SupportsGet = true)] public string? Keyword { get; set; }
    [BindProperty(SupportsGet = true)] public bool IncludeInactive { get; set; }

    /// <summary>原価の内訳を出す商品 (WinForms 版の [原価の内訳] ボタン)。</summary>
    [BindProperty(SupportsGet = true)] public string? Cost { get; set; }

    public static readonly string[] Types = { "すべて", "単品", "セット品", "加工品" };

    public GridModel Grid { get; } = new();
    public List<Product> Rows { get; private set; } = new();
    public string Summary { get; private set; } = "";

    /// <summary>原価の内訳 (表示する文言)。</summary>
    public string? CostText { get; private set; }

    private string? SelectedType => Type switch
    {
        1 => Codes.ProductSingle,
        2 => Codes.ProductSet,
        3 => Codes.ProductProcessed,
        _ => null,
    };

    public void OnGet()
    {
        Load();
        if (!string.IsNullOrEmpty(Cost)) ShowCost(Cost);
    }

    private void Load()
    {
        var all = S.Product.SearchProducts((Keyword ?? "").Trim(), activeOnly: !IncludeInactive);
        Rows = SelectedType is { } t ? all.Where(p => p.ProductType == t).ToList() : all;

        var suppliers = Rows.ToDictionary(
            p => p.ProductCode,
            p => S.Product.ListSuppliers(p.ProductCode),
            StringComparer.OrdinalIgnoreCase);

        Grid.Col("Code", "商品コード", 110).Col("Name", "商品名", 220).Col("Type", "種別", 80)
            .Col("Category", "分類", 100).Col("Spec", "規格・型番", 160).Col("Unit", "単位", 54)
            .Money("Price", "標準売価 (税込)", 122).Money("Cost", "標準原価 (税込)", 122).Money("Margin", "粗利", 100)
            .Col("MarginRate", "粗利率", 70, rightAlign: true).Col("Suppliers", "仕入先", 180).Col("Active", "状態", 60);

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var p in Rows)
        {
            var sup = suppliers[p.ProductCode];
            var supplierText = sup.Count switch
            {
                0 => "(未登録)",
                1 => sup[0].PartnerName ?? sup[0].PartnerCode,
                _ => $"{sup[0].PartnerName ?? sup[0].PartnerCode} 他 {sup.Count - 1} 社",
            };

            var row = Grid.Add(p.ProductCode,
                p.ProductCode, p.ProductName, p.TypeName, p.CategoryName ?? "", p.Spec ?? "",
                p.UnitName ?? "", p.StandardPrice, p.StandardCost, p.StandardMargin,
                $"{p.StandardMarginRate:0.#}%", supplierText, p.IsActive ? "有効" : "無効");
            row.Label = $"{p.ProductCode} {p.ProductName}";
            row.Href = $"/Sales/ProductEdit?code={Uri.EscapeDataString(p.ProductCode)}&returnUrl={back}";

            if (!p.IsActive) row.RowClass = "muted";
            if (p.StandardPrice > 0 && p.StandardMargin < 0) row.Css("Margin", "text-danger");
            if (sup.Count == 0 && p.ProductType == Codes.ProductSingle) row.Css("Suppliers", "text-warning");
        }

        var composite = Rows.Count(p => p.IsComposite);
        Summary = $"{Rows.Count} 件   (単品 {Rows.Count - composite} / セット品・加工品 {composite})";
    }

    /// <summary>原価の内訳 (WinForms 版 ShowCost と同じ文言)。</summary>
    private void ShowCost(string code)
    {
        var row = Rows.FirstOrDefault(p => string.Equals(p.ProductCode, code, StringComparison.OrdinalIgnoreCase))
                  ?? S.Product.Get(code, withDetails: false);
        if (row is null)
        {
            ViewData["Error"] = "対象の商品を選択してください。";
            return;
        }
        Grid.SelectedKey = row.ProductCode;

        try
        {
            var cost = S.Product.CalculateCost(row.ProductCode);

            var lines = new List<string>
            {
                $"{cost.ProductCode} {cost.ProductName} ({cost.TypeName})",
                "",
            };

            if (cost.ProductType == Codes.ProductSingle)
            {
                lines.Add($"標準原価 : {cost.OwnCost:N0} 円");
            }
            else
            {
                foreach (var c in cost.Components)
                    lines.Add($"　{c.ChildProductName} × {c.Quantity:0.###} × {c.UnitCost:N0} 円 = {c.Amount:N0} 円");

                if (cost.Components.Count == 0)
                    lines.Add("　(構成品が未登録のため、標準原価の入力値を使います)");

                lines.Add($"　構成品の合計 : {cost.ComponentCost:N0} 円");
                lines.Add($"　加工費       : {cost.ProcessingCost:N0} 円");
            }

            lines.Add("");
            lines.Add($"原価合計 : {cost.TotalCost:N0} 円");
            lines.Add($"標準売価 : {row.StandardPrice:N0} 円");
            lines.Add($"粗利     : {row.StandardPrice - cost.TotalCost:N0} 円");

            CostText = string.Join("\n", lines);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
        }
    }

    /// <summary>「原価の内訳」を開く URL (いまの検索条件のまま cost だけ差し替える)。{id} は選んだ行。</summary>
    public string CostNavUrl
    {
        get
        {
            var query = Request.Query
                .Where(q => !string.Equals(q.Key, "handler", StringComparison.OrdinalIgnoreCase)
                            && !string.Equals(q.Key, "cost", StringComparison.OrdinalIgnoreCase))
                .Select(q => new KeyValuePair<string, string?>(q.Key, q.Value.ToString()))
                .ToList();
            var qs = QueryString.Create(query).ToUriComponent();
            return Request.Path + (qs.Length == 0 ? "?" : qs + "&") + "cost={id}";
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
        return Csv(Grid, "商品マスタ");
    }

    /// <summary>セット品・加工品の標準原価を構成品の積み上げ結果で更新する。</summary>
    public IActionResult OnPostRefreshCosts()
    {
        var n = TryGet(() => (int?)S.Product.RefreshCompositeCosts(Me));
        if (n is not null)
            FlashInfo = n == 0 ? "更新の必要な商品はありませんでした。" : $"{n} 件の原価を更新しました。";
        return ReturnToSelf();
    }

    public IActionResult OnPostDelete(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            FlashWarn = "対象の商品を選択してください。";
            return ReturnToSelf();
        }
        TryRun(() => S.Product.Delete(Me, id));
        return ReturnToSelf(new { cost = "" });
    }
}
