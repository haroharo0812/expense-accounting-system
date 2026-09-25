using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Spa;

/// <summary>
/// 店舗・店舗在庫 (WinForms 版 StoreView + StoreEditForm + StoreMoveForm)。
///
/// 作ったものを自分の店で売る形 (製造小売) のうち、
/// 店をどこに持っていて、どの店に何がいくつあるかを扱う。
///
/// 本部 (倉庫) の在庫は「在庫管理」が持っている。
/// ここから出荷すると、本部の在庫が減って店舗の在庫が増える。
/// 片方だけ動くことが無いよう、出荷は 1 つの処理としてまとめてある。
///
/// WinForms 版のダイアログ (店舗の登録・在庫を動かす) は、
/// 同じ画面の中の入力枠 (?edit=コード / ?move=種類) にした。
/// </summary>
[Feature(Codes.Features.SpaStore)]
public sealed class StoresModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public string? Store { get; set; }
    [BindProperty(SupportsGet = true)] public string? Keyword { get; set; }
    [BindProperty(SupportsGet = true)] public bool HideZero { get; set; }

    /// <summary>登録・修正する店舗コード。"new" なら新規。</summary>
    [BindProperty(SupportsGet = true, Name = "edit")] public string? Edit { get; set; }

    /// <summary>動かす種類 (SHIP / TRANSFER / RETURN / ADJUST)。</summary>
    [BindProperty(SupportsGet = true, Name = "move")] public string? MoveType { get; set; }

    public GridModel Grid { get; } = new() { MaxHeight = 300 };
    public GridModel Stock { get; } = new("stock") { Selectable = false, MaxHeight = 420 };
    public GridModel Moves { get; } = new("moves") { Selectable = false };

    public List<Store> Stores { get; private set; } = new();
    public List<StoreStock> StockRows { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public List<Product> Products { get; private set; } = new();

    /// <summary>修正する店舗。新規のときは既定値の入った空の店舗。</summary>
    public Store? Editing { get; private set; }
    public bool IsNewStore { get; private set; }

    public string Summary { get; private set; } = "";
    public decimal WarnPercent { get; private set; } = 60m;

    public static readonly (string Value, string Label)[] MoveTypes =
    {
        (Codes.SMoveShip,     "本部から出荷"),
        (Codes.SMoveTransfer, "店舗間の移動"),
        (Codes.SMoveReturn,   "本部へ返品"),
        (Codes.SMoveAdjust,   "棚卸調整"),
    };

    public string MoveTypeLabel =>
        MoveTypes.FirstOrDefault(t => t.Value == MoveType).Label ?? "";

    public void OnGet()
    {
        Load();

        if (Edit is { Length: > 0 })
        {
            Departments = S.Master.ListDepartments();
            IsNewStore = Edit == "new";
            Editing = IsNewStore
                ? new Store { IsActive = true }
                : Stores.FirstOrDefault(s => s.StoreCode == Edit);

            if (Editing is null) { FlashWarn = "店舗が見つかりません。"; Edit = null; }
        }

        if (MoveType is { Length: > 0 })
        {
            if (!MoveTypes.Any(t => t.Value == MoveType)) MoveType = null;
            else Products = S.Product.ListProducts();
        }
    }

    private void Load()
    {
        Stores = TryGet(() => S.Spa.ListStores(activeOnly: false)) ?? new List<Store>();
        StockRows = TryGet(() => S.Spa.ListStoreStock()) ?? new List<StoreStock>();
        WarnPercent = TryGet(() => S.Spa.WarnPercent) is { } w && w > 0 ? w : 60m;

        FillStores();
        FillStock();
        FillMoves();
    }

    private void FillStores()
    {
        Grid.Col("Code", "コード", 80).Col("Name", "店舗名", 180).Col("Type", "種類", 110)
            .Col("Area", "エリア", 100).Col("Dept", "部門", 120)
            .Num("Floor", "売場面積", 90, "#,##0.0").Num("Items", "品目", 70, "#,##0")
            .Money("Stock", "在庫金額", 120)
            .Date("Open", "開店", 100).Date("Close", "閉店", 100).Col("State", "状態", 80);

        foreach (var s in Stores)
        {
            var mine = StockRows.Where(k => k.StoreCode == s.StoreCode).ToList();
            var state = !s.IsActive ? "無効" : s.IsClosedOn(DateTime.Today) ? "閉店" : "営業中";

            var row = Grid.Add(s.StoreCode,
                s.StoreCode, s.StoreName, s.StoreTypeName, s.AreaName ?? "", s.DeptName ?? "",
                s.FloorSpace, mine.Count(k => k.Quantity != 0), mine.Sum(k => k.Amount),
                s.OpenDate, s.CloseDate, state);

            row.Label = s.StoreName;
            if (state != "営業中") row.RowClass = "muted";
        }

        Grid.SelectedKey = Store;

        Summary = $"店舗 {Stores.Count(s => s.IsActive)} 店 ／ 在庫 {GridModel.Yen(StockRows.Sum(k => k.Amount))} 円";
    }

    private void FillStock()
    {
        Stock.Col("Store", "店舗", 150).Col("Code", "商品コード", 110).Col("Name", "商品名", 220)
             .Col("Category", "分類", 120)
             .Num("Qty", "在庫", 90, "#,##0.###").Num("Cost", "単価", 100, "#,##0.00")
             .Money("Amount", "在庫金額", 120)
             .Num("Recv", "投入数", 90, "#,##0.###").Num("Sold", "販売数", 90, "#,##0.###")
             .Col("Rate", "消化率", 80, rightAlign: true)
             .Money("Sales", "売上", 120).Money("Profit", "粗利", 120)
             .Date("Last", "最終販売", 100);

        var text = Keyword?.Trim() ?? "";

        var rows = StockRows.Where(k =>
            (string.IsNullOrEmpty(Store) || k.StoreCode == Store)
            && (text.Length == 0
                || k.ProductCode.Contains(text, StringComparison.OrdinalIgnoreCase)
                || (k.ProductName ?? "").Contains(text, StringComparison.OrdinalIgnoreCase))
            && (!HideZero || k.Quantity != 0));

        foreach (var k in rows)
        {
            var row = Stock.Add(null,
                k.StoreName ?? k.StoreCode, k.ProductCode, k.ProductName ?? "", k.CategoryName ?? "",
                k.Quantity, k.UnitCost, k.Amount, k.ReceivedQty, k.SoldQty,
                k.ReceivedQty == 0 ? "—" : $"{k.SellThroughRate:0.0}%",
                k.SalesAmount, k.GrossProfit, k.LastSoldAt);

            // 売れ残っている行は色を変える。次の生産計画で減らす対象になる
            if (k.ReceivedQty > 0 && k.SellThroughRate < WarnPercent) row.Css("Rate", "text-warning");
        }
    }

    private void FillMoves()
    {
        Moves.Date("Date", "日付", 100).Col("Type", "種類", 110)
             .Col("From", "移動元", 140).Col("To", "移動先", 140).Col("Name", "商品", 220)
             .Num("Qty", "数量", 90, "#,##0.###").Num("Cost", "単価", 100, "#,##0.00")
             .Money("Amount", "原価", 110).Money("Sale", "売上", 110)
             .Col("Desc", "内容", 240).Col("User", "登録者", 110);

        var to = DateTime.Today;
        var from = to.AddMonths(-3);
        var moves = TryGet(() => S.Spa.ListMoves(from, to, string.IsNullOrEmpty(Store) ? null : Store, max: 300))
                    ?? new List<StoreMove>();

        foreach (var m in moves)
        {
            var row = Moves.Add(null,
                m.MoveDate, m.MoveTypeName,
                m.FromStoreName ?? (m.MoveType == Codes.SMoveShip ? "本部" : ""),
                m.ToStoreName ?? (m.MoveType == Codes.SMoveReturn ? "本部" : ""),
                m.ProductName ?? m.ProductCode, m.Quantity, m.UnitCost, m.Amount,
                m.SaleAmount ?? 0m, m.Description ?? "", m.CreatedByName ?? "");

            row.Css("Type", m.MoveType switch
            {
                Codes.SMoveShip => "text-accent",
                Codes.SMoveSale => "text-primary",
                Codes.SMoveAdjust => "text-warning",
                _ => "",
            });
        }
    }

    /*================================================================
     * 操作
     *==============================================================*/

    public IActionResult OnGetCsv()
    {
        Load();
        return Stock.Rows.Count == 0 ? Warn("出力する在庫がありません。") : Csv(Stock, "店舗在庫");
    }

    private IActionResult Warn(string message)
    {
        FlashWarn = message;
        return ReturnToSelf();
    }

    /// <summary>店舗の登録・修正。</summary>
    public IActionResult OnPostSaveStore(string? code, string? name, string? kana, string? storeType,
        string? deptCode, string? area, string? floor, DateTime? openDate, DateTime? closeDate,
        string? remarks, string? displayOrder, bool isActive, bool isNew)
    {
        var store = new Store
        {
            StoreCode = code?.Trim() ?? "",
            StoreName = name?.Trim() ?? "",
            StoreKana = Empty(kana),
            StoreType = Codes.StoreTypes.Any(t => t.Value == storeType) ? storeType! : Codes.StoreDirect,
            DeptCode = Empty(deptCode),
            AreaName = Empty(area),
            FloorSpace = string.IsNullOrWhiteSpace(floor) ? null : ParseDecimal(floor),
            OpenDate = openDate?.Date,
            CloseDate = closeDate?.Date,
            Remarks = Empty(remarks),
            DisplayOrder = int.TryParse(displayOrder, out var order) ? order : 0,
            IsActive = isActive,
        };

        var ok = TryRun(() => S.Spa.SaveStore(Me, store, isNew));
        if (ok) FlashInfo = $"{store.StoreName} を保存しました。";

        return ok ? ReturnToSelf(new { edit = "" }) : ReturnToSelf(new { edit = isNew ? "new" : store.StoreCode });
    }

    public IActionResult OnPostDeleteStore(string? code)
    {
        if (string.IsNullOrEmpty(code)) return Warn("店舗を選んでください。");

        var ok = TryRun(() => S.Spa.DeleteStore(Me, code));
        if (ok) FlashInfo = "店舗を削除しました。";
        return ReturnToSelf(new { edit = "" });
    }

    /// <summary>店舗在庫を動かす (出荷・移動・返品・棚卸調整)。</summary>
    public IActionResult OnPostMove(string? moveType, string? fromStore, string? toStore,
        string? productCode, string? qty, DateTime? date, string? description)
    {
        if (string.IsNullOrEmpty(productCode)) return Warn("商品を選んでください。");

        var quantity = ParseDecimal(qty);
        var day = (date ?? DateTime.Today).Date;
        var note = Empty(description);

        var ok = TryRun(() =>
        {
            switch (moveType)
            {
                case Codes.SMoveShip:
                    S.Spa.ShipToStore(Me, Need(toStore, "出荷先の店舗"), productCode, quantity, day,
                        description: note);
                    break;

                case Codes.SMoveTransfer:
                    S.Spa.TransferBetweenStores(Me, Need(fromStore, "移動元の店舗"), Need(toStore, "移動先の店舗"),
                        productCode, quantity, day, note);
                    break;

                case Codes.SMoveReturn:
                    S.Spa.ReturnToWarehouse(Me, Need(fromStore, "返品する店舗"), productCode, quantity, day,
                        description: note);
                    break;

                case Codes.SMoveAdjust:
                    S.Spa.AdjustStoreStock(Me, Need(fromStore, "店舗"), productCode, quantity, day,
                        note ?? "棚卸");
                    break;

                default:
                    throw new BusinessException("動かす種類を選んでください。");
            }
        });

        if (ok) FlashInfo = "店舗在庫を動かしました。";
        return ok ? ReturnToSelf(new { move = "" }) : ReturnToSelf(new { move = moveType });
    }

    private static string Need(string? value, string label) =>
        string.IsNullOrWhiteSpace(value) ? throw new BusinessException($"{label} を選んでください。") : value;

    private static string? Empty(string? text) =>
        string.IsNullOrWhiteSpace(text) ? null : text.Trim();

    public static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;
}
