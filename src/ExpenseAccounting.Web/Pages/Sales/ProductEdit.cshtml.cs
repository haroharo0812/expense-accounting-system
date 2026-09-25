using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Sales;

/// <summary>
/// 商品の登録・編集 (WinForms 版 ProductEditForm)。
/// 「基本情報」「仕入先」「構成品」の 3 つ。
/// セット品・加工品を選ぶと構成品が有効になり、原価は構成品から積み上げる。
///
/// WinForms 版はタブで切り替えたが、Web 版は 3 つの枠を縦に並べる。
/// 仕入先・構成品の表は行を直接入力する (WinForms 版の DataGridView の直接編集と同じ)。
/// 構成品の単位原価・金額と粗利の表示は、画面の中で同じ式で計算し直す
/// ([再計算] を押すとサーバーで計算し直す。保存時も必ずサーバーで組み立て直す)。
/// </summary>
[Feature(Codes.Features.SalesProduct)]
public sealed class ProductEditModel : KikanPageModel
{
    public sealed class SupplierInput
    {
        public string? PartnerCode { get; set; }
        public string? SupplierItemNo { get; set; }
        public decimal PurchasePrice { get; set; }
        public decimal MinOrderQty { get; set; } = 1m;
        public int LeadTimeDays { get; set; }
        public int Priority { get; set; } = 100;
        public bool IsPrimary { get; set; }
        public bool IsActive { get; set; } = true;
        public string? Remarks { get; set; }
    }

    public sealed class ComponentInput
    {
        public string? ChildProductCode { get; set; }
        public decimal Quantity { get; set; } = 1m;
        public string? Remarks { get; set; }

        /* 表示用 (計算結果) */
        public string? UnitName { get; set; }
        public decimal UnitCost { get; set; }
        public decimal Amount { get; set; }
    }

    /// <summary>編集する商品のコード (新規・複製では空)。</summary>
    [BindProperty(SupportsGet = true)] public string? Code { get; set; }
    [BindProperty(SupportsGet = true)] public string? CopyFrom { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public string? ProductCode { get; set; }
    [BindProperty] public string? ProductName { get; set; }
    [BindProperty] public string? ProductKana { get; set; }
    [BindProperty] public string ProductType { get; set; } = Codes.ProductSingle;
    [BindProperty] public string? CategoryName { get; set; }
    [BindProperty] public string? Spec { get; set; }
    [BindProperty] public string? UnitName { get; set; }
    [BindProperty] public decimal StandardPrice { get; set; }
    [BindProperty] public decimal StandardCost { get; set; }
    [BindProperty] public decimal ProcessingCost { get; set; }
    [BindProperty] public string? TaxCode { get; set; }
    [BindProperty] public string? PurchaseTaxCode { get; set; }
    [BindProperty] public string? SalesAccountCode { get; set; }
    [BindProperty] public string? PurchaseAccountCode { get; set; }
    [BindProperty] public string? DisplayOrder { get; set; }
    [BindProperty] public string? Remarks { get; set; }
    [BindProperty] public bool IsActive { get; set; } = true;
    [BindProperty] public List<SupplierInput> Suppliers { get; set; } = new();
    [BindProperty] public List<ComponentInput> Components { get; set; } = new();

    /// <summary>[構成から原価を反映] のあとは標準原価を手で直せるようにする (WinForms 版と同じ)。</summary>
    [BindProperty] public bool CostUnlocked { get; set; }
    [BindProperty] public bool WarningsConfirmed { get; set; }

    public List<Partner> Partners { get; private set; } = new();
    public List<Product> AllProducts { get; private set; } = new();
    public List<TaxClass> Taxes { get; private set; } = new();
    public List<Account> Accounts { get; private set; } = new();

    /// <summary>構成品の候補ごとの単位原価 (子がセット品ならその積み上げ済み原価)。</summary>
    public Dictionary<string, decimal> UnitCosts { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<ValidationIssue>? PendingWarnings { get; private set; }

    public bool IsNew => string.IsNullOrEmpty(Code);
    public bool IsComposite => ProductType is Codes.ProductSet or Codes.ProductProcessed;
    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Sales/Products" : ReturnUrl;

    /// <summary>構成品の合計。</summary>
    public decimal ComponentTotal => Components.Sum(c => c.Amount);

    /// <summary>標準原価を入力できないか (セット品・加工品で構成品があるとき)。</summary>
    public bool CostReadOnly => IsComposite && Components.Count > 0 && !CostUnlocked;

    /*================================================================
     * 読み込み
     *==============================================================*/

    private void LoadMasters()
    {
        Partners = S.Master.ListPartners();
        AllProducts = S.Product.ListProducts(activeOnly: false)
            .Where(p => !string.Equals(p.ProductCode, Code ?? "", StringComparison.OrdinalIgnoreCase)).ToList();
        Taxes = S.Master.ListTaxClasses();
        Accounts = S.Master.ListAccounts().Where(a => a.IsActive).ToList();

        foreach (var p in AllProducts)
            UnitCosts[p.ProductCode] = p.IsComposite ? SafeCost(p.ProductCode, p.StandardCost) : p.StandardCost;
    }

    private decimal SafeCost(string code, decimal fallback)
    {
        try { return S.Product.CalculateCost(code).TotalCost; }
        catch (Exception) { return fallback; }
    }

    public IActionResult OnGet()
    {
        Product? p;
        if (!IsNew)
        {
            p = TryGet(() => S.Product.Get(Code!));
            if (p is null)
            {
                FlashWarn ??= "商品が見つかりません。";
                return Redirect(Back);
            }
        }
        else if (!string.IsNullOrEmpty(CopyFrom))
        {
            p = TryGet(() => S.Product.Get(CopyFrom));
            if (p is null)
            {
                FlashWarn ??= "商品が見つかりません。";
                return Redirect(Back);
            }
            p.ProductCode = "";
            p.ProductName = p.ProductName + " (複製)";
            p.RowVer = null;
            foreach (var s in p.Suppliers) s.ProductSupplierId = 0;
            foreach (var c in p.Components) c.ComponentId = 0;
        }
        else
        {
            p = S.Product.CreateNew();
        }

        LoadMasters();
        FromModel(p);
        Recalculate();
        return Page();
    }

    /// <summary>モデル → 画面の入力欄。</summary>
    private void FromModel(Product p)
    {
        ProductCode = p.ProductCode;
        ProductName = p.ProductName;
        ProductKana = p.ProductKana;
        ProductType = p.ProductType is Codes.ProductSingle or Codes.ProductSet or Codes.ProductProcessed ? p.ProductType : Codes.ProductSingle;
        CategoryName = p.CategoryName;
        Spec = p.Spec;
        UnitName = p.UnitName;
        StandardPrice = (long)p.StandardPrice;
        StandardCost = (long)p.StandardCost;
        ProcessingCost = (long)p.ProcessingCost;
        TaxCode = p.TaxCode;
        PurchaseTaxCode = p.PurchaseTaxCode;
        SalesAccountCode = p.SalesAccountCode;
        PurchaseAccountCode = p.PurchaseAccountCode;
        DisplayOrder = p.DisplayOrder.ToString();
        Remarks = p.Remarks;
        IsActive = p.IsActive;

        Suppliers = p.Suppliers.Select(s => new SupplierInput
        {
            PartnerCode = Partners.Any(x => x.PartnerCode == s.PartnerCode) ? s.PartnerCode : "",
            SupplierItemNo = s.SupplierItemNo,
            PurchasePrice = s.PurchasePrice,
            MinOrderQty = s.MinOrderQty,
            LeadTimeDays = s.LeadTimeDays,
            Priority = s.Priority,
            IsPrimary = s.IsPrimary,
            IsActive = s.IsActive,
            Remarks = s.Remarks,
        }).ToList();

        Components = p.Components.Select(c => new ComponentInput
        {
            ChildProductCode = AllProducts.Any(x => x.ProductCode == c.ChildProductCode) ? c.ChildProductCode : "",
            Quantity = c.Quantity,
            Remarks = c.Remarks,
        }).ToList();

        ModelState.Clear();
    }

    /*================================================================
     * 計算と表示
     *==============================================================*/

    /// <summary>構成品の単位原価・金額を入れ直す (WinForms 版 RecalculateComponents)。</summary>
    private void Recalculate()
    {
        var byCode = AllProducts.ToDictionary(p => p.ProductCode, StringComparer.OrdinalIgnoreCase);
        foreach (var c in Components)
        {
            c.UnitName = null;
            c.UnitCost = 0m;
            c.Amount = 0m;

            if (string.IsNullOrWhiteSpace(c.ChildProductCode) || !byCode.TryGetValue(c.ChildProductCode, out var child)) continue;

            var qty = c.Quantity <= 0 ? 1m : c.Quantity;
            var unitCost = UnitCosts.TryGetValue(child.ProductCode, out var uc) ? uc : child.StandardCost;

            c.UnitName = child.UnitName ?? "";
            c.UnitCost = unitCost;
            c.Amount = qty * unitCost;
        }
    }

    /// <summary>粗利の表示 (WinForms 版 UpdateMargin)。</summary>
    public (string Text, bool Negative, string CostText) Margin
    {
        get
        {
            var components = ComponentTotal;
            var processing = IsComposite ? ProcessingCost : 0m;
            var cost = IsComposite ? components + processing : StandardCost;
            var margin = StandardPrice - cost;
            var rate = StandardPrice == 0m ? 0m : Math.Round(margin * 100m / StandardPrice, 1, MidpointRounding.AwayFromZero);

            return ($"粗利 {margin:N0} 円 (粗利率 {rate:0.#}%)   ※ 税込どうしの目安",
                margin < 0,
                IsComposite ? $"原価 {cost:N0} 円 = 構成品 {components:N0} 円 + 加工費 {processing:N0} 円" : "");
        }
    }

    /// <summary>[再計算] : 構成品の原価と粗利を出し直す (保存しない)。</summary>
    public IActionResult OnPostRecalc()
    {
        LoadMasters();
        Normalize();
        Recalculate();
        return Page();
    }

    /// <summary>[構成から原価を反映] (WinForms 版 ApplyComponentCost)。</summary>
    public IActionResult OnPostApplyCost()
    {
        LoadMasters();
        Normalize();
        Recalculate();

        if (!IsComposite)
        {
            ViewData["Warn"] = "単品には構成品がありません。標準原価を直接入力してください。";
            return Page();
        }

        ModelState.Remove(nameof(StandardCost));
        ModelState.Remove(nameof(CostUnlocked));
        CostUnlocked = true;
        StandardCost = (long)(ComponentTotal + ProcessingCost);
        ViewData["Info"] = "構成品の積み上げ結果を標準原価に反映しました。";
        return Page();
    }

    /// <summary>入力のうち、画面に出し直すときに整えるもの。</summary>
    private void Normalize()
    {
        if (!IsNew) ProductCode = Code;
        if (ProductType is not (Codes.ProductSingle or Codes.ProductSet or Codes.ProductProcessed))
            ProductType = Codes.ProductSingle;
        if (!IsComposite) Components = new();
        ModelState.Clear();
    }

    /*================================================================
     * 保存
     *==============================================================*/

    public IActionResult OnPostSave()
    {
        LoadMasters();
        Normalize();
        Recalculate();

        Product product;
        if (IsNew)
        {
            product = S.Product.CreateNew();
        }
        else
        {
            var current = TryGet(() => S.Product.Get(Code!));
            if (current is null)
            {
                FlashWarn ??= "商品が見つかりません。";
                return Redirect(Back);
            }
            product = current;
        }

        try
        {
            product.ProductCode = IsNew ? (ProductCode ?? "").Trim() : product.ProductCode;
            product.ProductName = (ProductName ?? "").Trim();
            product.ProductKana = Blank(ProductKana);
            product.ProductType = ProductType;
            product.CategoryName = Blank(CategoryName);
            product.Spec = Blank(Spec);
            product.UnitName = Blank(UnitName);
            product.StandardPrice = StandardPrice;
            product.StandardCost = StandardCost;
            product.ProcessingCost = IsComposite ? ProcessingCost : 0m;
            product.TaxCode = Taxes.FirstOrDefault(t => t.TaxCode == TaxCode)?.TaxCode ?? Taxes.FirstOrDefault()?.TaxCode ?? "";
            product.PurchaseTaxCode = Taxes.FirstOrDefault(t => t.TaxCode == PurchaseTaxCode)?.TaxCode ?? Taxes.FirstOrDefault()?.TaxCode ?? "";
            product.SalesAccountCode = Accounts.FirstOrDefault(a => a.AccountCode == SalesAccountCode)?.AccountCode ?? Accounts.FirstOrDefault()?.AccountCode ?? "";
            product.PurchaseAccountCode = Accounts.FirstOrDefault(a => a.AccountCode == PurchaseAccountCode)?.AccountCode ?? Accounts.FirstOrDefault()?.AccountCode ?? "";
            product.DisplayOrder = ParseInt(DisplayOrder) is var o && o > 0 ? o : 100;
            product.Remarks = Blank(Remarks);
            product.IsActive = IsActive;

            product.Suppliers = CollectSuppliers(product.ProductCode);
            product.Components = CollectComponents(product.ProductCode);

            var issues = S.Product.Validate(product, IsNew);
            var warnings = issues.Where(i => !i.IsError).ToList();
            if (issues.Any(i => i.IsError))
            {
                ViewData["Error"] = string.Join("\n",
                    issues.Where(i => i.IsError).Select(i => $"[{i.Target}] {i.Message}"));
                return Page();
            }

            if (warnings.Count > 0 && !WarningsConfirmed)
            {
                PendingWarnings = warnings;
                return Page();
            }

            S.Product.Save(Me, product, IsNew);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        return Redirect(Back);
    }

    private List<ProductSupplier> CollectSuppliers(string productCode)
    {
        var list = new List<ProductSupplier>();

        foreach (var r in Suppliers)
        {
            if (string.IsNullOrWhiteSpace(r.PartnerCode)) continue;

            list.Add(new ProductSupplier
            {
                ProductCode = productCode,
                PartnerCode = r.PartnerCode,
                SupplierItemNo = Blank(r.SupplierItemNo),
                PurchasePrice = r.PurchasePrice,
                MinOrderQty = r.MinOrderQty > 0 ? r.MinOrderQty : 1m,
                LeadTimeDays = r.LeadTimeDays,
                Priority = r.Priority > 0 ? r.Priority : 100,
                IsPrimary = r.IsPrimary,
                IsActive = r.IsActive,
                Remarks = Blank(r.Remarks),
            });
        }

        // 既定が未指定なら、優先順位が最も高いものを既定にする
        if (list.Count > 0 && !list.Any(s => s.IsPrimary))
            list.OrderBy(s => s.Priority).First().IsPrimary = true;

        return list;
    }

    private List<ProductComponent> CollectComponents(string productCode)
    {
        var list = new List<ProductComponent>();
        if (!IsComposite) return list;

        var no = 1;
        foreach (var r in Components)
        {
            if (string.IsNullOrWhiteSpace(r.ChildProductCode)) continue;

            list.Add(new ProductComponent
            {
                ParentProductCode = productCode,
                LineNo = no++,
                ChildProductCode = r.ChildProductCode,
                Quantity = r.Quantity > 0 ? r.Quantity : 1m,
                Remarks = Blank(r.Remarks),
            });
        }

        return list;
    }

    private static int ParseInt(string? s) =>
        int.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0;

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
