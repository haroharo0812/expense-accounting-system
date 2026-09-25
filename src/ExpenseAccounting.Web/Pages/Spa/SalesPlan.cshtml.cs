using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Spa;

/// <summary>
/// 販売計画 (WinForms 版 SalesPlanView + SalesPlanEditForm + SalesPlanReleaseForm)。
///
/// 店舗 × 商品 × 月で「いくつ売るつもりか」を立て、
/// そこからいくつ作ればよいかを出して生産計画へ渡す。
///
/// 計画数をそのまま作ると作りすぎになる。
/// いま持っている在庫 (本部と店舗の合計) を引き、安全在庫を足したものが正味の所要量になる。
/// その内訳を出さないと、なぜその数なのかが誰にも分からない。
///
/// WinForms 版の明細は直接入力する表だった。
/// Web 版は明細を行ごとの入力欄 (name="lineStore[]" など) にして、まとめて保存する。
/// </summary>
[Feature(Codes.Features.SpaSalesPlan)]
public sealed class SalesPlanModel : KikanPageModel
{
    /// <summary>選んでいる計画。</summary>
    [BindProperty(SupportsGet = true, Name = "sel")] public int Sel { get; set; }

    /// <summary>編集中の計画。0 なら新規。null なら編集していない。</summary>
    [BindProperty(SupportsGet = true, Name = "edit")] public int? Edit { get; set; }

    /// <summary>生産計画へ展開する画面を出すか。</summary>
    [BindProperty(SupportsGet = true, Name = "release")] public bool ShowRelease { get; set; }

    public GridModel Grid { get; } = new() { MaxHeight = 280 };
    public GridModel Lines { get; } = new("lines") { Selectable = false };
    public GridModel Net { get; } = new("net") { Selectable = false };

    public List<SalesPlan> Plans { get; private set; } = new();
    public SalesPlan? Selected { get; private set; }
    public List<SalesPlanNetLine> NetLines { get; private set; } = new();

    public List<Store> Stores { get; private set; } = new();
    public List<Product> Products { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();

    /// <summary>編集中の計画 (新規なら既定値入り)。</summary>
    public SalesPlan? Editing { get; private set; }

    public string Summary { get; private set; } = "";
    public string NetNote { get; private set; } = "";
    public string ReleaseNote { get; private set; } = "";

    public void OnGet()
    {
        Load();

        if (Edit is { } editId)
        {
            Stores = S.Spa.ListStores();
            Products = S.Product.ListProducts();

            if (editId == 0)
            {
                var first = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
                Editing = new SalesPlan { PlanFrom = first, PlanTo = first.AddMonths(3).AddDays(-1) };
            }
            else
            {
                Editing = TryGet(() => S.Spa.GetPlan(editId));
                if (Editing is null) { FlashWarn = "販売計画が見つかりません。"; Edit = null; }
                else if (!Editing.IsEditable) { FlashWarn = "確定した計画は変更できません。"; Edit = null; Editing = null; }
            }
        }

        if (ShowRelease)
        {
            if (Selected is null) { FlashWarn = "計画を選んでください。"; ShowRelease = false; }
            else Departments = S.Master.ListDepartments();
        }
    }

    private void Load()
    {
        Plans = TryGet(() => S.Spa.ListPlans()) ?? new List<SalesPlan>();
        foreach (var p in Plans) p.Lines = S.Spa.ListPlanLines(p.PlanId);

        Grid.Col("No", "計画番号", 130).Col("Title", "名称", 240)
            .Date("From", "開始", 100).Date("To", "終了", 100).Col("Status", "状態", 80)
            .Num("Lines", "明細", 70, "#,##0").Num("Qty", "計画数", 100, "#,##0.###")
            .Money("Amount", "計画金額", 130)
            .Col("Mps", "展開先の生産計画", 160).Col("Created", "作成者", 110);

        foreach (var p in Plans)
        {
            var row = Grid.Add(p.PlanId,
                p.PlanNo, p.Title, p.PlanFrom, p.PlanTo, p.StatusName,
                p.Lines.Count, p.TotalQty, p.TotalAmount,
                p.ProductionPlanNo ?? "", p.CreatedByName ?? "");
            row.Label = $"{p.PlanNo} {p.Title}";
            if (p.IsReleased) row.Css("Mps", "text-accent");
        }

        // WinForms 版は読み込み直後に先頭行が選ばれた状態になる
        Selected = Plans.FirstOrDefault(p => p.PlanId == Sel) ?? (Sel == 0 ? Plans.FirstOrDefault() : null);
        if (Selected is not null) Grid.SelectedKey = Selected.PlanId.ToString();

        Summary = $"計画 {Plans.Count} 本 ／ 確定 {Plans.Count(p => p.Status == Codes.PlanFixed)} 本"
            + $" ／ 展開済 {Plans.Count(p => p.IsReleased)} 本";

        FillLines();
        FillNet();
    }

    private void FillLines()
    {
        Lines.Num("No", "行", 50, "#,##0").Col("Store", "店舗", 160)
             .Col("Code", "商品コード", 110).Col("Name", "商品名", 240).Col("Month", "対象月", 90)
             .Num("Qty", "計画数", 100, "#,##0.###").Num("Price", "計画売価", 110, "#,##0")
             .Money("Amount", "計画金額", 130).Num("Released", "展開数", 100, "#,##0.###")
             .Col("Remarks", "備考", 220);

        if (Selected is null) return;

        foreach (var l in Selected.Lines)
        {
            Lines.Add(null, l.LineNo, l.StoreLabel, l.ProductCode, l.ProductName ?? "", l.TargetMonth,
                l.PlanQty, l.PlanPrice, l.PlanAmount, l.ReleasedQty, l.Remarks ?? "");
        }
    }

    private void FillNet()
    {
        Net.Col("Code", "商品コード", 110).Col("Name", "商品名", 220).Col("Month", "対象月", 90)
           .Num("Plan", "計画数", 100, "#,##0.###")
           .Num("Warehouse", "本部在庫", 100, "#,##0.###").Num("Store", "店舗在庫", 100, "#,##0.###")
           .Num("Safety", "安全在庫", 100, "#,##0.###").Num("Lot", "ロット単位", 100, "#,##0.###")
           .Num("Net", "作る数", 100, "#,##0.###").Col("Reason", "計算の内訳", 320);

        if (Selected is null) return;

        NetLines = TryGet(() => S.Spa.CalculateNet(Selected.PlanId)) ?? new List<SalesPlanNetLine>();

        foreach (var n in NetLines)
        {
            var row = Net.Add(null, n.ProductCode, n.ProductName ?? "", n.TargetMonth,
                n.PlanQty, n.WarehouseQty, n.StoreQty, n.SafetyStock, n.LotSize, n.NetQty, n.Reason);

            // 作らなくてよい行は薄く出す
            if (n.IsCovered) row.RowClass = "muted";
        }

        var make = NetLines.Count(n => !n.IsCovered);
        var useSafety = TryGet(() => S.Spa.UseSafetyStock);
        NetNote = useSafety == true
            ? $"作る行 {make} / 全 {NetLines.Count} 行。安全在庫を上乗せしています (設定 SPA_PLAN_USE_SAFETY)。"
            : $"作る行 {make} / 全 {NetLines.Count} 行。安全在庫は上乗せしていません。";

        ReleaseNote = Selected.Status != Codes.PlanFixed
            ? "この計画はまだ確定していません。確定してから展開してください。"
            : Selected.IsReleased
                ? $"この計画は既に生産計画 {Selected.ProductionPlanNo} へ展開済みです。"
                : "在庫でまかなえる行 (薄い行) は生産計画に入りません。";
    }

    /*================================================================
     * 操作
     *==============================================================*/

    /// <summary>明細ごと保存する。行の入力欄は同じ名前で並んでいる。</summary>
    public IActionResult OnPostSave(int planId, string? title, DateTime? planFrom, DateTime? planTo,
        string? remarks, string[]? lineStore, string[]? lineProduct, string[]? lineMonth,
        string[]? lineQty, string[]? linePrice, string[]? lineRemarks)
    {
        var plan = new SalesPlan
        {
            PlanId = planId,
            Title = title?.Trim() ?? "",
            PlanFrom = (planFrom ?? DateTime.Today).Date,
            PlanTo = (planTo ?? DateTime.Today).Date,
            Remarks = string.IsNullOrWhiteSpace(remarks) ? null : remarks.Trim(),
        };

        var count = lineProduct?.Length ?? 0;
        for (var i = 0; i < count; i++)
        {
            var product = lineProduct![i];
            if (string.IsNullOrWhiteSpace(product)) continue;

            var qty = ParseDecimal(At(lineQty, i));
            var price = ParseDecimal(At(linePrice, i));

            plan.Lines.Add(new SalesPlanLine
            {
                StoreCode = string.IsNullOrWhiteSpace(At(lineStore, i)) ? null : At(lineStore, i),
                ProductCode = product,
                TargetMonth = (At(lineMonth, i) ?? "").Trim(),
                PlanQty = qty,
                PlanPrice = price,
                PlanAmount = decimal.Round(qty * price, 0, MidpointRounding.AwayFromZero),
                Remarks = string.IsNullOrWhiteSpace(At(lineRemarks, i)) ? null : At(lineRemarks, i),
            });
        }

        if (plan.Lines.Count == 0)
        {
            FlashWarn = "明細を 1 行以上入力してください。";
            return ReturnToSelf(new { edit = planId });
        }

        var newId = 0;
        var ok = TryRun(() => newId = S.Spa.SavePlan(Me, plan));
        if (!ok) return ReturnToSelf(new { edit = planId });

        FlashInfo = "販売計画を保存しました。";
        return ReturnToSelf(new { edit = "", sel = newId });
    }

    public IActionResult OnPostFix(int planId)
    {
        if (TryRun(() => S.Spa.FixPlan(Me, planId)))
            FlashInfo = "販売計画を確定しました。生産計画へ展開できます。";
        return ReturnToSelf(new { sel = planId });
    }

    public IActionResult OnPostDelete(int planId)
    {
        if (TryRun(() => S.Spa.DeletePlan(Me, planId)))
            FlashInfo = "販売計画を削除しました。";
        return ReturnToSelf(new { sel = 0 });
    }

    public IActionResult OnPostRelease(int planId, string? deptCode)
    {
        if (string.IsNullOrWhiteSpace(deptCode))
        {
            FlashWarn = "作る部門を選んでください。";
            return ReturnToSelf(new { sel = planId, release = "true" });
        }

        SalesPlanReleaseResult? result = null;
        var ok = TryRun(() => result = S.Spa.ReleaseToProduction(Me, planId, deptCode));

        if (ok)
        {
            FlashInfo = $"生産計画 {result!.ProductionPlanNo} を作りました。\n"
                + $"作る行 {result.CreatedLineCount} 件 / 在庫でまかなえた行 {result.SkippedLineCount} 件"
                + $" / 合計 {result.TotalQty:N0} 個\n"
                + "作った生産計画は「生産計画」の画面で確認し、確定してください。";
        }

        return ok ? ReturnToSelf(new { sel = planId, release = "" })
                  : ReturnToSelf(new { sel = planId, release = "true" });
    }

    public IActionResult OnGetCsv()
    {
        Load();
        return Lines.Rows.Count == 0
            ? WarnAndReturn("出力する明細がありません。")
            : Csv(Lines, "販売計画");
    }

    private IActionResult WarnAndReturn(string message)
    {
        FlashWarn = message;
        return ReturnToSelf();
    }

    private static string? At(string[]? array, int index) =>
        array is not null && index < array.Length ? array[index] : null;

    public static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;
}
