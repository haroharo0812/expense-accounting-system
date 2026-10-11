using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Construction;

/// <summary>
/// 積算書の編集 (WinForms 版 EstimateEditForm + UnitPricePickerForm + CompositePickerForm)。
/// 明細は階層 (大科目 / 中科目 / 細目) を持ち、細目だけが金額を持つ。単価は単価マスタか複合単価から引ける。
///
/// ・明細は表の中で直接入力する。金額・諸経費・工事価格は WinForms 版と同じ式 (Estimate.Recalculate) を
///   画面の JS でその場で計算し、保存のときはサーバーで同じ計算をやり直す。
/// ・単価マスタ・複合単価の選択ダイアログは、この画面の中の小窓 (dialog) にした。
///   単価マスタの検索は WinForms 版と同じく EstimateService.ListUnitPrices(キーワード) を呼ぶ。
///   複合単価は EstimateService.ExpandComposite(複合単価, 1) で細目 1 行に展開する。
/// ・発注者・部門・工事の CodePickerBox は、候補付きの入力 (datalist) にした。
/// </summary>
[Feature(Codes.Features.ConstEstimate)]
public sealed class EstimateEditModel : KikanPageModel
{
    public sealed class LineInput
    {
        public int Level { get; set; } = 3;
        public string? ItemName { get; set; }
        public string? Spec { get; set; }
        public string? CostType { get; set; }
        public string? UnitName { get; set; }
        public string? Quantity { get; set; }
        public string? UnitPrice { get; set; }
        public string? Remarks { get; set; }

        /* C# 版の不具合を修正: 行が引いてきた元のコード (積算科目・複合単価・単価マスタ) を画面に持たせず、
           保存すると CompositeCode / PriceCode / CostItemCode が落ちていた。hidden で持ち回す。 */
        public string? CostItemCode { get; set; }
        public string? CompositeCode { get; set; }
        public string? PriceCode { get; set; }

        /// <summary>計算結果 (表示用)。</summary>
        public decimal Amount { get; set; }
    }

    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    /* 画面に出さないが保存に使う値 (WinForms 版はフォームが持っていた元の積算から引き継ぐ) */
    [BindProperty] public string? EstimateNo { get; set; }
    [BindProperty] public string? EstStatus { get; set; }
    [BindProperty] public string? TaxCode { get; set; }
    [BindProperty] public string? EstRemarks { get; set; }

    [BindProperty] public string? EstTitle { get; set; }
    [BindProperty] public DateTime EstimateDate { get; set; } = DateTime.Today;
    [BindProperty] public string? PartnerCode { get; set; }
    [BindProperty] public string? DeptCode { get; set; }
    [BindProperty] public string? ProjectCode { get; set; }
    [BindProperty] public string? ConstTypeCode { get; set; }
    [BindProperty] public string? SiteAddress { get; set; }
    [BindProperty] public decimal CommonTempRate { get; set; }
    [BindProperty] public decimal SiteMgmtRate { get; set; }
    [BindProperty] public decimal GeneralAdminRate { get; set; }
    [BindProperty] public string? QuotedAmount { get; set; }
    [BindProperty] public List<LineInput> Lines { get; set; } = new();

    /// <summary>単価マスタの検索キーワード。</summary>
    [BindProperty] public string? PriceKeyword { get; set; }

    /// <summary>画面を出したときに開いておく小窓 (price = 単価マスタ)。</summary>
    public string? OpenPicker { get; private set; }

    public List<Partner> Partners { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public List<Project> Projects { get; private set; } = new();
    public List<ConstructionType> Types { get; private set; } = new();
    public List<UnitPrice> UnitPrices { get; private set; } = new();
    public List<CompositePrice> Composites { get; private set; } = new();

    /// <summary>複合単価を細目 1 行に展開した結果 (複合単価 ID ごと)。</summary>
    public Dictionary<int, EstimateLine> Expanded { get; } = new();

    /// <summary>計算結果 (合計欄)。</summary>
    public Estimate Calc { get; private set; } = new();

    public static readonly (int Level, string Name)[] Levels = { (1, "大科目"), (2, "中科目"), (3, "細目") };

    public static readonly string[] CostTypes =
        { Codes.CostMaterial, Codes.CostLabor, Codes.CostSubcon, Codes.CostMachine, Codes.CostExpense };

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Construction/Estimates" : ReturnUrl;

    private void LoadMasters()
    {
        Partners = S.Master.ListPartners();
        Departments = S.Master.ListDepartments();
        Projects = S.Projects.Search(new ProjectFilter());
        Types = S.Keishin.ListConstructionTypes();
        UnitPrices = S.Estimates.ListUnitPrices(string.IsNullOrWhiteSpace(PriceKeyword) ? null : PriceKeyword.Trim());
        Composites = S.Estimates.ListComposites(withLines: true);
        foreach (var c in Composites) Expanded[c.CompositeId] = S.Estimates.ExpandComposite(c, 1m);
    }

    public IActionResult OnGet(int? copyFrom)
    {
        try
        {
            LoadMasters();

            Estimate target;
            if (Id > 0)
            {
                var e = S.Estimates.Get(Id);
                if (e is null)
                {
                    FlashWarn = "積算を選んでください。";
                    return Redirect(Back);
                }
                target = e;
            }
            else if (copyFrom is > 0)
            {
                var src = S.Estimates.Get(copyFrom.Value);
                if (src is null)
                {
                    FlashWarn = "複写する積算を選んでください。";
                    return Redirect(Back);
                }
                target = new Estimate
                {
                    ProjectId = null,
                    PartnerCode = src.PartnerCode,
                    DeptCode = src.DeptCode,
                    Title = src.Title + " (複写)",
                    ConstTypeCode = src.ConstTypeCode,
                    SiteAddress = src.SiteAddress,
                    EstimateDate = DateTime.Today,
                    CommonTempRate = src.CommonTempRate,
                    SiteMgmtRate = src.SiteMgmtRate,
                    GeneralAdminRate = src.GeneralAdminRate,
                    TaxCode = src.TaxCode,
                    Remarks = src.Remarks,
                    Lines = src.Lines.Select(l => new EstimateLine
                    {
                        LineNo = l.LineNo,
                        ItemLevel = l.ItemLevel,
                        CostItemCode = l.CostItemCode,
                        CompositeCode = l.CompositeCode,
                        PriceCode = l.PriceCode,
                        ItemName = l.ItemName,
                        Spec = l.Spec,
                        CostType = l.CostType,
                        UnitName = l.UnitName,
                        Quantity = l.Quantity,
                        UnitPrice = l.UnitPrice,
                        Remarks = l.Remarks,
                    }).ToList(),
                };
            }
            else
            {
                var (ct, sm, ga) = S.Estimates.DefaultRates();
                target = new Estimate
                {
                    DeptCode = Me.DeptCode,
                    EstimateDate = DateTime.Today,
                    CommonTempRate = ct,
                    SiteMgmtRate = sm,
                    GeneralAdminRate = ga,
                    TaxCode = "T10",
                };
            }

            FromModel(target);
        }
        catch (Exception ex)
        {
            FlashError = Describe(ex);
            return Redirect(Back);
        }

        Recalculate();
        return Page();
    }

    private void FromModel(Estimate e)
    {
        Id = e.EstimateId;
        EstimateNo = e.EstimateNo;
        EstStatus = e.Status;
        TaxCode = e.TaxCode;
        EstRemarks = e.Remarks;
        EstTitle = e.Title;
        EstimateDate = e.EstimateDate;
        PartnerCode = e.PartnerCode;
        DeptCode = e.DeptCode;
        ProjectCode = e.ProjectId is { } pid ? Projects.FirstOrDefault(p => p.ProjectId == pid)?.ProjectCode ?? e.ProjectCode : e.ProjectCode;
        ConstTypeCode = Types.Any(t => t.ConstTypeCode == e.ConstTypeCode) ? e.ConstTypeCode : null;
        SiteAddress = e.SiteAddress ?? "";
        CommonTempRate = Math.Clamp(e.CommonTempRate, 0, 100);
        SiteMgmtRate = Math.Clamp(e.SiteMgmtRate, 0, 100);
        GeneralAdminRate = Math.Clamp(e.GeneralAdminRate, 0, 100);
        QuotedAmount = Math.Clamp(e.QuotedAmount, 0, 999999999999m).ToString("0");

        Lines = e.Lines.OrderBy(l => l.LineNo).Select(l => new LineInput
        {
            Level = l.ItemLevel switch { 1 => 1, 2 => 2, _ => 3 },
            ItemName = l.ItemName,
            Spec = l.Spec,
            CostType = l.CostType,
            UnitName = l.UnitName,
            Quantity = l.Quantity == 0 ? "" : l.Quantity.ToString("0.####"),
            UnitPrice = l.UnitPrice == 0 ? "" : l.UnitPrice.ToString("0.##"),
            Remarks = l.Remarks,
            Amount = l.Amount,
            CostItemCode = l.CostItemCode,
            CompositeCode = l.CompositeCode,
            PriceCode = l.PriceCode,
        }).ToList();
    }

    /// <summary>画面の入力から積算を組み立てる (WinForms 版 Collect と同じ)。</summary>
    private Estimate Collect()
    {
        var e = new Estimate
        {
            EstimateId = Id,
            EstimateNo = EstimateNo ?? "",
            Status = string.IsNullOrEmpty(EstStatus) ? Codes.EstDraft : EstStatus,
            Title = EstTitle?.Trim() ?? "",
            EstimateDate = EstimateDate.Date,
            PartnerCode = Partners.FirstOrDefault(p => p.PartnerCode == PartnerCode?.Trim())?.PartnerCode,
            DeptCode = Departments.FirstOrDefault(d => d.DeptCode == DeptCode?.Trim())?.DeptCode ?? "",
            SiteAddress = string.IsNullOrWhiteSpace(SiteAddress) ? null : SiteAddress.Trim(),
            CommonTempRate = Math.Clamp(CommonTempRate, 0, 100),
            SiteMgmtRate = Math.Clamp(SiteMgmtRate, 0, 100),
            GeneralAdminRate = Math.Clamp(GeneralAdminRate, 0, 100),
            QuotedAmount = Math.Clamp(ParseDecimal(QuotedAmount), 0, 999999999999m),
            TaxCode = string.IsNullOrEmpty(TaxCode) ? "T10" : TaxCode,
            Remarks = EstRemarks,
        };

        if (Types.FirstOrDefault(t => t.ConstTypeCode == ConstTypeCode) is { } type)
            e.ConstTypeCode = type.ConstTypeCode;

        if (!string.IsNullOrWhiteSpace(ProjectCode))
            e.ProjectId = Projects.FirstOrDefault(p => p.ProjectCode == ProjectCode.Trim())?.ProjectId;

        var no = 0;
        foreach (var row in Lines)
        {
            if (string.IsNullOrWhiteSpace(row.ItemName)) continue;

            no++;
            e.Lines.Add(new EstimateLine
            {
                LineNo = no,
                ItemLevel = row.Level switch { 1 => 1, 2 => 2, _ => 3 },
                ItemName = row.ItemName.Trim(),
                Spec = row.Spec,
                CostType = CostTypes.Contains(row.CostType) ? row.CostType! : Codes.CostMaterial,
                UnitName = row.UnitName,
                Quantity = ParseDecimal(row.Quantity),
                UnitPrice = ParseDecimal(row.UnitPrice),
                Remarks = row.Remarks,
                CostItemCode = string.IsNullOrWhiteSpace(row.CostItemCode) ? null : row.CostItemCode,
                CompositeCode = string.IsNullOrWhiteSpace(row.CompositeCode) ? null : row.CompositeCode,
                PriceCode = string.IsNullOrWhiteSpace(row.PriceCode) ? null : row.PriceCode,
            });
        }

        return e;
    }

    /// <summary>金額と合計を計算し直す (WinForms 版 Recalculate と同じく税率 10% で表示)。</summary>
    private void Recalculate()
    {
        try
        {
            var e = Collect();
            e.Recalculate(0.10m);

            var i = 0;
            foreach (var row in Lines)
            {
                if (string.IsNullOrWhiteSpace(row.ItemName)) { row.Amount = 0; continue; }
                if (i < e.Lines.Count) row.Amount = e.Lines[i].Amount;
                i++;
            }
            Calc = e;
        }
        catch (Exception)
        {
            /* 入力の途中は計算できないことがあるので無視する */
        }
    }

    public string TotalsText
    {
        get
        {
            var e = Calc;
            return $"直接工事費 {e.DirectCost:N0}　(材料 {e.MaterialCost:N0} / 労務 {e.LaborCost:N0} / " +
                   $"外注 {e.SubconCost:N0} / 機械 {e.MachineCost:N0} / 経費 {e.OtherCost:N0})\n" +
                   $"共通仮設費 {e.CommonTempCost:N0}　現場管理費 {e.SiteMgmtCost:N0}　" +
                   $"工事原価 {e.ConstructionCost:N0}　一般管理費等 {e.GeneralAdminCost:N0}\n" +
                   $"工事価格 (税抜) {e.NetAmount:N0}　消費税 {e.TaxAmount:N0}　工事費 (税込) {e.TotalAmount:N0}" +
                   (e.Discount > 0 ? $"　値引 {e.Discount:N0} → 提出 {e.SubmitAmount:N0}" : "") +
                   $"　予定粗利率 {e.GrossMarginRate:0.0}%";
        }
    }

    public bool TotalsBad => Calc.GrossMarginRate < 5m && Calc.NetAmount > 0;

    /*================================================================
     * 操作
     *==============================================================*/

    /// <summary>単価マスタの検索 (入力中の内容はそのまま)。</summary>
    public IActionResult OnPostSearchPrice()
    {
        LoadMasters();
        ModelState.Clear();
        Recalculate();
        OpenPicker = "price";
        return Page();
    }

    public IActionResult OnPostSave()
    {
        LoadMasters();
        ModelState.Clear();
        Recalculate();

        try
        {
            var e = Collect();
            if (string.IsNullOrWhiteSpace(e.Title)) { ViewData["Error"] = "件名を入力してください。"; return Page(); }
            if (string.IsNullOrWhiteSpace(e.DeptCode)) { ViewData["Error"] = "部門を選んでください。"; return Page(); }

            S.Estimates.Save(Me, e);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        FlashInfo = "保存しました。";
        return Redirect(Back);
    }

    public static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;
}
