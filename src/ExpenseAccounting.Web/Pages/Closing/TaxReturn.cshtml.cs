using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Closing;

/// <summary>
/// 税務申告 (WinForms 版 TaxReturnView)。消費税額試算表・消費税申告書・法人税申告書を 1 画面で扱う。
/// 計算はいつでもやり直せ、提出した内容は「確定」として保存する。
///
/// WinForms 版の 3 つのタブは ?Tab=trial / ctax / corp で切り替える。
/// 法人税の別表四は、加算・減算の金額を入力すると (WinForms 版はセルの編集を終えたとき)
/// サーバーで所得金額と税額を計算し直して出し直す。保存・確定は、画面に入っている金額で行う。
/// </summary>
[Feature(Codes.Features.TaxReturn)]
public sealed class TaxReturnModel : KikanPageModel
{
    /// <summary>trial = 消費税額試算表 / ctax = 消費税申告書 / corp = 法人税申告書。</summary>
    [BindProperty(SupportsGet = true)] public string? Tab { get; set; }

    [BindProperty(SupportsGet = true)] public int? Year { get; set; }

    /*--- 消費税額試算表 ---*/
    [BindProperty(SupportsGet = true)] public int? FromPeriod { get; set; }
    [BindProperty(SupportsGet = true)] public int? ToPeriod { get; set; }

    /*--- 消費税申告書 ---*/
    [BindProperty(SupportsGet = true)] public string? Method { get; set; }
    [BindProperty(SupportsGet = true)] public int? Category { get; set; }

    /*--- 法人税申告書 : 別表四の金額 (加算・減算の項目コード → 金額) ---*/
    [BindProperty] public Dictionary<string, string?> Adj { get; set; } = new();

    public string CurrentTab => Tab is "ctax" or "corp" ? Tab : "trial";

    public List<FiscalYear> Years { get; private set; } = new();

    public GridModel CtaxTrial { get; } = new("ctaxTrial") { Selectable = false };
    public GridModel CtaxReturn { get; } = new("ctaxReturn") { Selectable = false };
    public GridModel CorpTax { get; } = new("corpTax") { Selectable = false };

    public string TrialSummary { get; private set; } = "";
    public string CtaxSummary { get; private set; } = "";
    public string CtaxStatus { get; private set; } = "";
    public bool CtaxFixed { get; private set; }
    public string CorpSummary { get; private set; } = "";
    public string CorpStatus { get; private set; } = "";
    public bool CorpFixed { get; private set; }

    public ConsumptionTaxReturn? Ctax { get; private set; }
    public CorporateTaxReturn? Corp { get; private set; }

    public static readonly string[] Methods = { TaxCodes.MethodGeneral, TaxCodes.MethodSimple };

    public static string PeriodName(int p) => p == 13 ? "決算整理" : $"第{p}期間";

    public bool IsSimple => Method == TaxCodes.MethodSimple;

    public void OnGet() => ReloadData();

    /*================================================================
     * 共通
     *==============================================================*/

    private void Prepare()
    {
        Years = S.Master.ListFiscalYears();
        if (Year is null || Years.All(y => y.Year != Year))
            Year = Years.Count > 0 ? Years[^1].Year : null;

        FromPeriod = FromPeriod is >= 1 and <= 13 ? FromPeriod : 1;
        ToPeriod = ToPeriod is >= 1 and <= 13 ? ToPeriod : 13;

        var config = S.Master.LoadConfig();
        if (Method is null || !Methods.Contains(Method))
        {
            Method = config.TryGetValue("CTAX_METHOD", out var m) ? m : TaxCodes.MethodGeneral;
            if (!Methods.Contains(Method)) Method = TaxCodes.MethodGeneral;
        }
        if (Category is null or < 1 or > 6)
        {
            var cat = config.TryGetValue("CTAX_SIMPLE_CATEGORY", out var c) && int.TryParse(c, out var ci) ? ci : 5;
            Category = cat is >= 1 and <= 6 ? cat : 5;
        }
    }

    private void ReloadData()
    {
        Prepare();
        switch (CurrentTab)
        {
            case "ctax": ReloadConsumption(); break;
            case "corp": ReloadCorporate(null); break;
            default: ReloadTrial(); break;
        }
    }

    /*================================================================
     * 消費税額試算表
     *==============================================================*/

    private void ReloadTrial()
    {
        CtaxTrial.Col("Code", "税区分", 90).Col("Name", "名称", 190).Col("Type", "種別", 90)
            .Col("Rate", "税率", 70, rightAlign: true)
            .Money("Net", "課税標準額 (税抜)", 150).Money("Tax", "消費税額 (帳簿)", 140)
            .Money("Theoretical", "理論値", 130).Money("Diff", "差額", 110).Money("Gross", "税込", 140)
            .Col("Count", "明細数", 80, rightAlign: true);

        if (Year is not { } year) return;

        try
        {
            var tb = S.TaxReturn.GetTrialBalance(year, FromPeriod ?? 1, ToPeriod ?? 13);

            foreach (var r in tb.Rows)
            {
                var row = CtaxTrial.Add(null,
                    r.TaxCode, r.TaxName, r.TaxTypeName, $"{r.TaxRate * 100:0.#}%",
                    r.NetAmount, r.TaxAmount, r.TheoreticalTax, r.Difference, r.GrossAmount, r.LineCount);

                if (r.LineCount == 0) row.RowClass = "muted";
                if (r.Difference != 0m) row.Css("Diff", "text-warning");
            }

            TrialSummary =
                $"課税売上 {tb.TaxableSalesNet:N0} 円 (消費税 {tb.TaxableSalesTax:N0} 円)"
                + $"   課税仕入 {tb.TaxablePurchaseNet:N0} 円 (消費税 {tb.TaxablePurchaseTax:N0} 円)"
                + $"   非課税売上 {tb.ExemptSales:N0} 円   免税売上 {tb.ExportSales:N0} 円";
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
        }
    }

    /*================================================================
     * 消費税申告書
     *==============================================================*/

    private void ReloadConsumption()
    {
        CtaxReturn.Col("Box", "欄", 60).Col("Item", "項目", 480).Money("Amount", "金額", 160).Col("Remarks", "備考", 400);

        if (Year is not { } year) return;

        try
        {
            Ctax = S.TaxReturn.CalculateConsumptionTax(year, Method, Category);

            foreach (var l in Ctax.Lines)
            {
                var row = CtaxReturn.Add(null, l.BoxNo ?? "", l.ItemName, l.Amount, l.Remarks ?? "");
                if (l.IsTotal) row.RowClass = "bold";
                if (l.Category == "REF") row.RowClass = ((row.RowClass ?? "") + " muted").Trim();
            }

            CtaxSummary =
                $"納付税額 {Ctax.TotalTaxDue:N0} 円   (国税 {Ctax.NationalTaxDue:N0} 円 / 地方 {Ctax.LocalTaxDue:N0} 円)";

            var saved = S.TaxReturn.GetReturn(year, TaxCodes.ReturnConsumption);
            CtaxStatus = saved is null
                ? "保存されていません"
                : $"{saved.StatusName}   {saved.MethodName}   納付税額 {saved.TotalTax:N0} 円"
                  + (saved.FixedAt is { } f ? $"   確定 {f:yyyy/MM/dd HH:mm} ({saved.FixedByName})" : "");
            CtaxFixed = saved?.IsFixed == true;
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
        }
    }

    public IActionResult OnPostSaveConsumption(string? comment) => SaveConsumption(fix: false, comment ?? "");

    public IActionResult OnPostFixConsumption() => SaveConsumption(fix: true, null);

    private IActionResult SaveConsumption(bool fix, string? remarks)
    {
        Prepare();
        if (Year is not { } year) return ReturnToSelf();

        ConsumptionTaxReturn ctax;
        try
        {
            ctax = S.TaxReturn.CalculateConsumptionTax(year, Method, Category);
        }
        catch (Exception ex)
        {
            FlashError = Describe(ex);
            return ReturnToSelf();
        }

        if (TryRun(() => S.TaxReturn.SaveConsumptionTaxReturn(Me, ctax, fix, remarks)))
            FlashInfo = fix ? "確定しました。" : "保存しました。";
        return ReturnToSelf();
    }

    /*================================================================
     * 法人税申告書
     *==============================================================*/

    /// <summary>
    /// 法人税を計算して出す。posted に画面の金額があれば、それを反映して計算し直す
    /// (WinForms 版の RecalculateSchedule4)。
    /// </summary>
    private void ReloadCorporate(Dictionary<string, decimal>? posted)
    {
        CorpTax.Col("Box", "欄", 54).Col("Item", "項目", 460).Money("Amount", "金額", 150).Col("Remarks", "備考", 300);

        if (Year is not { } year) return;

        try
        {
            Corp = CalculateCorporate(year, posted);
            RenderCorporateTax(Corp);

            var saved = S.TaxReturn.GetReturn(year, TaxCodes.ReturnCorporate);
            CorpStatus = saved is null
                ? "保存されていません"
                : $"{saved.StatusName}   納付税額 {saved.TotalTax:N0} 円"
                  + (saved.FixedAt is { } f ? $"   確定 {f:yyyy/MM/dd HH:mm} ({saved.FixedByName})" : "");
            CorpFixed = saved?.IsFixed == true;
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
        }
    }

    private CorporateTaxReturn CalculateCorporate(int year, Dictionary<string, decimal>? posted)
    {
        var corp = S.TaxReturn.CalculateCorporateTax(year);
        if (posted is null || posted.Count == 0) return corp;

        // 所得金額と税額は、入力された加算・減算をそのまま反映して計算し直す
        var changed = false;
        foreach (var row in corp.Schedule4)
        {
            if (row.AdjustItemCode is null || !posted.TryGetValue(row.AdjustItemCode, out var amount)) continue;
            if (row.Amount != amount) changed = true;
            row.Amount = amount;
        }

        if (changed) RecomputeTotals(corp);
        return corp;
    }

    private void RenderCorporateTax(CorporateTaxReturn corp)
    {
        foreach (var l in corp.TaxCalculation)
        {
            var row = CorpTax.Add(null, l.BoxNo ?? "", l.ItemName, l.Amount, l.Remarks ?? "");
            if (l.IsTotal) row.RowClass = "bold";
            if (l.Category == "NOTE") row.RowClass = ((row.RowClass ?? "") + " text-warning").Trim();
        }

        CorpSummary =
            $"所得金額 {corp.RoundedIncome:N0} 円   納付税額 {corp.TotalTaxDue:N0} 円"
            + $"   (法人税 {corp.CorporateTax:N0} / 地方法人税 {corp.LocalCorporateTax:N0})";
    }

    /// <summary>加算・減算の合計と所得金額・税額を、画面の入力値から求め直す (WinForms 版と同じ式)。</summary>
    private static void RecomputeTotals(CorporateTaxReturn corp)
    {
        corp.TotalAdditions = corp.Schedule4.Where(r => r.AdjustType == TaxCodes.AdjustAdd).Sum(r => r.Amount);
        corp.TotalSubtractions = corp.Schedule4.Where(r => r.AdjustType == TaxCodes.AdjustSubtract).Sum(r => r.Amount);
        corp.TaxableIncome = corp.NetIncome + corp.TotalAdditions - corp.TotalSubtractions;

        foreach (var r in corp.Schedule4)
        {
            if (r.BoxNo == "11") r.Amount = corp.TotalAdditions;
            if (r.BoxNo == "21") r.Amount = corp.TotalSubtractions;
            if (r.BoxNo == "52") r.Amount = corp.TaxableIncome;
        }

        corp.RoundedIncome = corp.TaxableIncome <= 0m ? 0m
            : TaxReturnService.FloorTo(corp.TaxableIncome, 1000m);

        const decimal LowBracketLimit = 8_000_000m;
        var lowBase = corp.IsSmallCompany ? Math.Min(corp.RoundedIncome, LowBracketLimit) : 0m;
        var highBase = corp.RoundedIncome - lowBase;

        corp.LowBracketTax = Math.Floor(lowBase * corp.LowRate / 100m);
        corp.HighBracketTax = Math.Floor(highBase * corp.HighRate / 100m);
        corp.CorporateTax = TaxReturnService.FloorTo(corp.LowBracketTax + corp.HighBracketTax, 100m);
        corp.LocalCorporateTax = TaxReturnService.FloorTo(corp.CorporateTax * corp.LocalRate / 100m, 100m);
        corp.TotalTaxDue = corp.CorporateTax + corp.LocalCorporateTax;

        corp.TaxCalculation.Clear();
        corp.TaxCalculation.Add(new TaxReturnLine("1", "所得金額 (千円未満切捨)", corp.RoundedIncome, isTotal: true));
        if (corp.IsSmallCompany)
        {
            corp.TaxCalculation.Add(new TaxReturnLine(null,
                $"　年800万円以下の部分 {lowBase:N0} 円 × {corp.LowRate:0.#}%", corp.LowBracketTax));
            corp.TaxCalculation.Add(new TaxReturnLine(null,
                $"　年800万円超の部分 {highBase:N0} 円 × {corp.HighRate:0.#}%", corp.HighBracketTax));
        }
        else
        {
            corp.TaxCalculation.Add(new TaxReturnLine(null,
                $"　所得金額 {corp.RoundedIncome:N0} 円 × {corp.HighRate:0.#}%", corp.HighBracketTax));
        }
        corp.TaxCalculation.Add(new TaxReturnLine("2", "法人税額 (百円未満切捨)", corp.CorporateTax, isTotal: true));
        corp.TaxCalculation.Add(new TaxReturnLine("3",
            $"地方法人税額 (法人税額 × {corp.LocalRate:0.#}%)", corp.LocalCorporateTax, isTotal: true));
        corp.TaxCalculation.Add(new TaxReturnLine("4", "納付すべき法人税等の合計", corp.TotalTaxDue, isTotal: true));
    }

    /// <summary>画面で入れた別表四の金額。</summary>
    private Dictionary<string, decimal> PostedAdjustments()
    {
        var result = new Dictionary<string, decimal>();
        foreach (var (code, text) in Adj)
            result[code] = ParseDecimal(text);
        return result;
    }

    private static decimal ParseDecimal(string? value)
    {
        var s = value?.Replace(",", "").Replace("△", "-").Trim();
        return decimal.TryParse(s, out var parsed) ? parsed : 0m;
    }

    /// <summary>画面で入力した加算・減算額から、所得金額と税額を計算し直す (保存しない)。</summary>
    public IActionResult OnPostApply()
    {
        Tab = "corp";
        Prepare();
        ReloadCorporate(PostedAdjustments());
        ModelState.Clear();
        return Page();
    }

    public IActionResult OnPostSaveAdjustments()
    {
        Prepare();
        if (Year is not { } year) return ReturnToSelf();

        CorporateTaxReturn corp;
        try { corp = CalculateCorporate(year, PostedAdjustments()); }
        catch (Exception ex) { FlashError = Describe(ex); return ReturnToSelf(); }

        var values = corp.Schedule4
            .Where(r => r.AdjustItemCode is not null)
            .Select(r => (r.AdjustItemCode!, r.Amount))
            .ToList();

        if (TryRun(() => S.TaxReturn.SaveAdjustments(Me, corp.FiscalYear, values)))
            FlashInfo = "別表四の加算・減算を保存しました。";
        return ReturnToSelf();
    }

    public IActionResult OnPostSaveCorporate() => SaveCorporate(fix: false);

    public IActionResult OnPostFixCorporate() => SaveCorporate(fix: true);

    private IActionResult SaveCorporate(bool fix)
    {
        Prepare();
        if (Year is not { } year) return ReturnToSelf();

        CorporateTaxReturn corp;
        try { corp = CalculateCorporate(year, PostedAdjustments()); }
        catch (Exception ex) { FlashError = Describe(ex); return ReturnToSelf(); }

        if (TryRun(() =>
        {
            var values = corp.Schedule4
                .Where(r => r.AdjustItemCode is not null)
                .Select(r => (r.AdjustItemCode!, r.Amount))
                .ToList();
            S.TaxReturn.SaveAdjustments(Me, corp.FiscalYear, values);
            S.TaxReturn.SaveCorporateTaxReturn(Me, corp, fix, null);
        }))
        {
            FlashInfo = fix ? "確定しました。" : "保存しました。";
        }
        return ReturnToSelf();
    }

    /// <summary>別表四の CSV (画面に入っている金額で出す)。</summary>
    public IActionResult OnPostCsvSchedule4()
    {
        Tab = "corp";
        Prepare();
        if (Year is not { } year) return ReturnToSelf();

        CorporateTaxReturn corp;
        try { corp = CalculateCorporate(year, PostedAdjustments()); }
        catch (Exception ex) { FlashError = Describe(ex); return ReturnToSelf(); }

        var grid = new GridModel();
        grid.Col("Box", "欄", 54).Col("Item", "区分", 320).Num("Amount", "金額", 140, "#,##0")
            .Num("Suggested", "帳簿の参考値", 130, "#,##0").Col("Disposition", "処分", 90).Col("Remarks", "説明", 420);
        foreach (var r in corp.Schedule4)
            grid.Add(null, r.BoxNo ?? "", r.ItemName, r.Amount, r.SuggestedAmount, r.DispositionName, r.Remarks ?? "");

        if (grid.Rows.Count == 0)
        {
            FlashWarn = "出力する明細がありません。";
            return ReturnToSelf();
        }
        return Csv(grid, $"法人税申告書_別表四_{year}");
    }

    /*================================================================
     * 確定の解除
     *==============================================================*/

    public IActionResult OnPostUnfix(string? returnType, string? comment)
    {
        Prepare();
        if (Year is not { } year) return ReturnToSelf();
        if (returnType is not (TaxCodes.ReturnConsumption or TaxCodes.ReturnCorporate)) return ReturnToSelf();

        if (string.IsNullOrWhiteSpace(comment))
        {
            FlashWarn = "理由を入力してください。";
            return ReturnToSelf();
        }

        if (TryRun(() => S.TaxReturn.UnfixReturn(Me, year, returnType, comment)))
            FlashInfo = "確定を解除しました。";
        return ReturnToSelf();
    }

    /*================================================================
     * CSV (試算表・消費税申告書)
     *==============================================================*/

    public IActionResult OnGetCsv()
    {
        ReloadData();
        var (grid, name) = CurrentTab == "ctax" ? (CtaxReturn, "消費税申告書") : (CtaxTrial, "消費税額試算表");
        if (grid.Rows.Count == 0)
        {
            FlashWarn = "出力する明細がありません。";
            return ReturnToSelf();
        }
        return Csv(grid, $"{name}_{Year}");
    }

    /*================================================================
     * 表示用
     *==============================================================*/

    /// <summary>タブを切り替える URL (年度などの条件はそのまま)。</summary>
    public string TabUrl(string tab)
    {
        var q = Request.Query
            .Where(x => !string.Equals(x.Key, "handler", StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(x.Key, "Tab", StringComparison.OrdinalIgnoreCase))
            .Select(x => new KeyValuePair<string, string?>(x.Key, x.Value.ToString()))
            .Append(new("Tab", tab));
        return Request.Path + QueryString.Create(q).ToUriComponent();
    }

    public string UnfixPrompt(string returnType) =>
        $"{Year} 年度の{TaxCodes.ReturnTypeName(returnType)}の確定を解除します。理由を入力してください。";

    public string CtaxFixConfirm => Ctax is null ? "" :
        $"{Ctax.FiscalYear} 年度の消費税申告書を確定します。\n\n"
        + $"納付税額 {Ctax.TotalTaxDue:N0} 円 ({Ctax.MethodName})\n\n"
        + "確定すると上書きできなくなります (確定解除は可能です)。よろしいですか?";

    public string CorpFixConfirm => Corp is null ? "" :
        $"{Corp.FiscalYear} 年度の法人税申告書を確定します。\n\n"
        + $"所得金額 {Corp.RoundedIncome:N0} 円 / 納付税額 {Corp.TotalTaxDue:N0} 円\n\n"
        + "確定すると上書きできなくなります (確定解除は可能です)。よろしいですか?";
}
