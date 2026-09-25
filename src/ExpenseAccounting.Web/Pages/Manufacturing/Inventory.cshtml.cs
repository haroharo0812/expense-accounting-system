using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Manufacturing;

/// <summary>
/// 在庫管理 (WinForms 版 InventoryView + InventoryReceiveForm)。
/// 材料・仕掛品・半製品・製品の在庫と入出庫の履歴を見る。棚卸の調整もこの画面から行う。
///
/// WinForms 版は在庫の行を選ぶと下の「入出庫の履歴」がその在庫に切り替わる。Web 版は行を選ぶと
/// ?sel=商品コード|状態 で開き直す。入庫 (InventoryReceiveForm) と棚卸調整のダイアログは、
/// 同じ画面の中の入力枠 (?receive=true / ?adjust=true) にした。
/// </summary>
[Feature(Codes.Features.MfgInventory)]
public sealed class InventoryModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public string? State { get; set; }
    [BindProperty(SupportsGet = true)] public string? Keyword { get; set; }

    /// <summary>選んでいる在庫 (商品コード|状態)。</summary>
    [BindProperty(SupportsGet = true, Name = "sel")] public string? Sel { get; set; }

    [BindProperty(SupportsGet = true, Name = "receive")] public bool ShowReceive { get; set; }
    [BindProperty(SupportsGet = true, Name = "adjust")] public bool ShowAdjust { get; set; }

    public GridModel Grid { get; } = new() { MaxHeight = 420 };
    public GridModel Moves { get; } = new("moves") { Selectable = false };
    public List<InventoryItem> Rows { get; private set; } = new();
    public InventoryItem? Selected { get; private set; }
    public string Summary { get; private set; } = "";
    public List<Product> Products { get; private set; } = new();

    /// <summary>その場で出す注意 (WinForms 版の Ui.Warn)。</summary>
    public string? WarnNow { get; private set; }

    public static readonly (string? Code, string Name)[] States =
    {
        (null, "すべて"), (Codes.StockMaterial, "材料"), (Codes.StockWip, "仕掛品"),
        (Codes.StockSemi, "半製品"), (Codes.StockFinished, "製品"),
    };

    /// <summary>入庫で選べる状態 (WinForms 版 InventoryReceiveForm)。</summary>
    public static readonly string[] ReceiveStates = { Codes.StockMaterial, Codes.StockSemi, Codes.StockFinished };

    public static string KeyOf(InventoryItem s) => $"{s.ProductCode}|{s.StockState}";

    public void OnGet()
    {
        Load();

        if (ShowReceive) Products = S.Product.ListProducts();
        if (ShowAdjust && Selected is null)
        {
            WarnNow = "対象の在庫を選択してください。";
            ShowAdjust = false;
        }
    }

    private void Load()
    {
        Rows = S.Inventory.ListStock(new ManufacturingFilter
        {
            StockState = string.IsNullOrEmpty(State) ? null : State,
            Keyword = Keyword?.Trim() ?? "",
        });

        Grid.Col("Code", "商品コード", 120).Col("Name", "商品名", 280).Col("State", "状態", 90)
            .Num("Qty", "数量", 100).Col("Unit", "単位", 64).Money("UnitCost", "移動平均単価", 130)
            .Money("Amount", "評価額", 140).Date("Updated", "最終更新", 110);

        foreach (var s in Rows)
        {
            var row = Grid.Add(KeyOf(s), s.ProductCode, s.ProductName ?? "", s.StockStateName, s.Quantity, s.UnitName ?? "",
                s.UnitCost, s.Amount, s.UpdatedAt.Date);
            row.Label = $"{s.ProductName} ({s.StockStateName})";
            if (s.Quantity <= 0m) row.RowClass = "muted";
        }

        // WinForms 版は読み込み直後に先頭行が選ばれた状態になる
        Selected = Rows.FirstOrDefault(r => KeyOf(r) == Sel) ?? (string.IsNullOrEmpty(Sel) ? Rows.FirstOrDefault() : null);
        if (Selected is not null) Grid.SelectedKey = KeyOf(Selected);

        var summary = S.Inventory.Summary();
        Summary = summary.Count == 0
            ? "在庫はありません。"
            : string.Join("   ", summary.Select(s => $"{Codes.StockStateName(s.StockState)} {s.Amount:N0} 円"))
              + $"   合計 {summary.Sum(s => s.Amount):N0} 円";

        ReloadMoves();
    }

    private void ReloadMoves()
    {
        var item = Selected;
        var moves = S.Inventory.ListMoves(new ManufacturingFilter
        {
            ProductCode = item?.ProductCode,
            StockState = item?.StockState,
        });

        Moves.Col("Date", "日付", 96).Col("Type", "区分", 80).Col("State", "状態", 84).Num("Qty", "数量", 90)
             .Money("UnitCost", "単価", 110).Money("Amount", "金額", 120).Num("Balance", "残高", 90)
             .Col("Source", "参照", 110).Col("Description", "摘要", 260).Col("User", "登録者", 100);

        foreach (var m in moves.Take(200))
        {
            var source = m.SourceType is null ? "" : $"{m.SourceType} {m.SourceId}";
            var row = Moves.Add(null, m.MoveDate.ToString("yyyy/MM/dd"), m.MoveTypeName, m.StockStateName,
                m.Quantity, m.UnitCost, m.Amount, m.BalanceQty, source, m.Description ?? "", m.CreatedByName ?? "");
            row.Css("Type", m.MoveType switch
            {
                Codes.MoveIn => "text-accent",
                Codes.MoveOut => "text-warning",
                _ => "",
            });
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
        return Csv(Grid, "在庫");
    }

    /// <summary>入庫 (WinForms 版 InventoryReceiveForm)。</summary>
    public IActionResult OnPostReceive(string? productCode, string? stockState, string? qty, string? unitCost,
        DateTime? date, string? description)
    {
        var product = string.IsNullOrEmpty(productCode) ? null : S.Product.ListProducts().FirstOrDefault(p => p.ProductCode == productCode);
        if (product is null)
        {
            FlashWarn = "商品を選択してください。";
            return ReturnToSelf(new { receive = "true" });
        }

        var ok = TryRun(() => S.Inventory.Receive(Me, product.ProductCode,
            ReceiveStates.Contains(stockState) ? stockState! : Codes.StockMaterial,
            ParseDecimal(qty), ParseDecimal(unitCost),
            (date ?? DateTime.Today).Date, "MANUAL", null,
            string.IsNullOrWhiteSpace(description) ? null : description.Trim()));

        return ok ? ReturnToSelf(new { receive = "" }) : ReturnToSelf(new { receive = "true" });
    }

    /// <summary>棚卸調整。</summary>
    public IActionResult OnPostAdjust(string? qty, string? reason)
    {
        Load();
        if (Selected is not { } item)
        {
            FlashWarn = "対象の在庫を選択してください。";
            return ReturnToSelf(new { adjust = "" });
        }

        var ok = TryRun(() => S.Inventory.Adjust(Me, item.ProductCode, item.StockState,
            ParseDecimal(qty), DateTime.Today, reason ?? ""));
        return ok ? ReturnToSelf(new { adjust = "" }) : ReturnToSelf(new { adjust = "true" });
    }

    public static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;
}
