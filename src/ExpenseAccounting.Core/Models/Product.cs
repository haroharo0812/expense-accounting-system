namespace ExpenseAccounting.Core.Models;

/// <summary>
/// 商品マスタ。
///
/// 単品 (SINGLE) はそのまま仕入れて売る商品、セット品 (SET) は複数の商品を
/// 組み合わせて 1 つとして売る商品、加工品 (PROCESSED) は仕入れた商品に
/// 自社で手を加えて売る商品。セット品と加工品の原価は構成品の積み上げ + 加工費で求める。
///
/// 金額は本システム共通の扱いに合わせてすべて税込。
/// </summary>
public sealed class Product
{
    public string ProductCode { get; set; } = "";
    public string ProductName { get; set; } = "";
    public string? ProductKana { get; set; }
    public string ProductType { get; set; } = Codes.ProductSingle;
    public string? CategoryName { get; set; }
    public string? Spec { get; set; }
    public string? UnitName { get; set; }

    /// <summary>標準売価 (税込)。</summary>
    public decimal StandardPrice { get; set; }

    /// <summary>標準原価 (税込)。単品はこの値、セット品・加工品は構成品から積み上げる。</summary>
    public decimal StandardCost { get; set; }

    /// <summary>加工費 (税込)。セット品の組立費、加工品の加工賃。</summary>
    public decimal ProcessingCost { get; set; }

    public string TaxCode { get; set; } = "";
    public string PurchaseTaxCode { get; set; } = "";
    public string SalesAccountCode { get; set; } = "";
    public string PurchaseAccountCode { get; set; } = "";
    public string? Remarks { get; set; }
    public int DisplayOrder { get; set; } = 100;
    public bool IsActive { get; set; } = true;
    public byte[]? RowVer { get; set; }

    public List<ProductSupplier> Suppliers { get; set; } = new();
    public List<ProductComponent> Components { get; set; } = new();

    public string TypeName => Codes.ProductTypeName(ProductType);

    /// <summary>構成品を持つ種別か (セット品・加工品)。</summary>
    public bool IsComposite => ProductType is Codes.ProductSet or Codes.ProductProcessed;

    /// <summary>既定の仕入先。未設定なら優先順位の最も高いもの。</summary>
    public ProductSupplier? PrimarySupplier =>
        Suppliers.Where(s => s.IsActive).OrderByDescending(s => s.IsPrimary)
                 .ThenBy(s => s.Priority).ThenBy(s => s.PurchasePrice).FirstOrDefault();

    /// <summary>粗利 (税込ベースの目安)。原価の積み上げは ProductService で行う。</summary>
    public decimal StandardMargin => StandardPrice - StandardCost;

    /// <summary>粗利率 (%)。売価が 0 なら 0。</summary>
    public decimal StandardMarginRate =>
        StandardPrice == 0m ? 0m : Math.Round(StandardMargin * 100m / StandardPrice, 1, MidpointRounding.AwayFromZero);

    public string DisplayName => $"{ProductCode} {ProductName}";

    public override string ToString() => DisplayName;
}

/// <summary>商品ごとの仕入先。同じ商品を複数社から引けるようにするための情報。</summary>
public sealed class ProductSupplier
{
    public int ProductSupplierId { get; set; }
    public string ProductCode { get; set; } = "";
    public string PartnerCode { get; set; } = "";
    public string? PartnerName { get; set; }
    public string? SupplierItemNo { get; set; }

    /// <summary>仕入単価 (税込)。</summary>
    public decimal PurchasePrice { get; set; }

    public decimal MinOrderQty { get; set; } = 1m;
    public int LeadTimeDays { get; set; }
    public int Priority { get; set; } = 100;
    public bool IsPrimary { get; set; }
    public string? Remarks { get; set; }
    public bool IsActive { get; set; } = true;

    public string LeadTimeText => LeadTimeDays == 0 ? "即日" : $"{LeadTimeDays}日";

    public override string ToString() =>
        $"{PartnerName ?? PartnerCode} {PurchasePrice:N0}円 ({LeadTimeText})";
}

/// <summary>セット品・加工品の構成 (子商品と数量)。</summary>
public sealed class ProductComponent
{
    public int ComponentId { get; set; }
    public string ParentProductCode { get; set; } = "";
    public int LineNo { get; set; }
    public string ChildProductCode { get; set; } = "";
    public string? ChildProductName { get; set; }
    public string? ChildUnitName { get; set; }
    public decimal Quantity { get; set; } = 1m;
    public string? Remarks { get; set; }

    /// <summary>構成品 1 個あたりの原価 (税込)。原価計算のときに埋める。</summary>
    public decimal UnitCost { get; set; }

    public decimal Amount => Quantity * UnitCost;

    public override string ToString() => $"{ChildProductName ?? ChildProductCode} × {Quantity:0.###}";
}

/// <summary>
/// 商品の原価計算の内訳。
/// セット品・加工品は、構成品の原価を積み上げたうえで加工費を足す。
/// </summary>
public sealed class ProductCostBreakdown
{
    public string ProductCode { get; set; } = "";
    public string ProductName { get; set; } = "";
    public string ProductType { get; set; } = Codes.ProductSingle;

    /// <summary>構成品の原価合計 (税込)。単品なら 0。</summary>
    public decimal ComponentCost { get; set; }

    /// <summary>加工費 (税込)。</summary>
    public decimal ProcessingCost { get; set; }

    /// <summary>単品として登録されている原価 (税込)。</summary>
    public decimal OwnCost { get; set; }

    public List<ProductComponent> Components { get; set; } = new();

    /// <summary>計算した原価 (税込)。</summary>
    public decimal TotalCost =>
        ProductType == Codes.ProductSingle ? OwnCost : ComponentCost + ProcessingCost;

    public string TypeName => Codes.ProductTypeName(ProductType);
}

/// <summary>
/// 販売見積 (得意先向け)。
///
/// 明細ごとに「売価」と「原価 (どの仕入先からいくらで引くか)」を並べて持たせ、
/// 見積の時点で粗利が分かるようにする。受注したら発注と請求へ展開できる。
/// </summary>
public sealed class SalesQuotation
{
    public int SalesQuotationId { get; set; }
    public string QuoteNo { get; set; } = "";
    public string PartnerCode { get; set; } = "";
    public string? PartnerName { get; set; }
    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }
    public string Title { get; set; } = "";
    public DateTime QuoteDate { get; set; } = DateTime.Today;
    public DateTime? ExpiryDate { get; set; }
    public DateTime? DeliveryDate { get; set; }
    public string? DeliveryPlace { get; set; }
    public string? PaymentTerms { get; set; }

    public decimal Amount { get; set; }          // 売価 税込
    public decimal TaxAmount { get; set; }
    public decimal NetAmount { get; set; }       // 売価 税抜
    public decimal CostAmount { get; set; }      // 原価 税込
    public decimal CostNetAmount { get; set; }   // 原価 税抜
    public decimal GrossProfit { get; set; }     // 税抜売上 − 税抜原価

    public string Status { get; set; } = Codes.SqDraft;
    public DateTime? DecidedAt { get; set; }
    public int? DecidedByUserId { get; set; }
    public string? DecidedByName { get; set; }
    public string? ResultReason { get; set; }
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public string? CreatedByName { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    public List<SalesQuotationLine> Lines { get; set; } = new();

    public string StatusName => Codes.SalesQuoteStatusName(Status);

    public bool IsEditable => Status is Codes.SqDraft or Codes.SqSubmitted;

    public bool IsExpired =>
        ExpiryDate is { } d && d.Date < DateTime.Today && Status is Codes.SqDraft or Codes.SqSubmitted;

    /// <summary>粗利率 (%)。税抜売上に対する割合。</summary>
    public decimal MarginRate =>
        NetAmount == 0m ? 0m : Math.Round(GrossProfit * 100m / NetAmount, 1, MidpointRounding.AwayFromZero);

    /// <summary>明細に登場する仕入先 (発注はこの単位で分かれる)。</summary>
    public IEnumerable<string> SupplierCodes =>
        Lines.Where(l => !string.IsNullOrWhiteSpace(l.SupplierPartnerCode))
             .Select(l => l.SupplierPartnerCode!)
             .Distinct(StringComparer.OrdinalIgnoreCase);
}

/// <summary>販売見積の明細。売価と原価を 1 行に並べて持つ。</summary>
public sealed class SalesQuotationLine
{
    public int SalesQuotationLineId { get; set; }
    public int SalesQuotationId { get; set; }
    public int LineNo { get; set; }
    public string? ProductCode { get; set; }
    public string ItemName { get; set; } = "";
    public string? Spec { get; set; }
    public decimal Quantity { get; set; } = 1m;
    public string? UnitName { get; set; }

    public decimal UnitPrice { get; set; }   // 売価 (税込)
    public decimal Amount { get; set; }
    public string TaxCode { get; set; } = "";
    public decimal TaxAmount { get; set; }
    public decimal NetAmount { get; set; }

    public string? SupplierPartnerCode { get; set; }
    public string? SupplierName { get; set; }
    public decimal CostUnitPrice { get; set; }   // 仕入単価 (税込)
    public decimal CostAmount { get; set; }
    public decimal CostTaxAmount { get; set; }
    public decimal CostNetAmount { get; set; }

    public string AccountCode { get; set; } = "";
    public string DeptCode { get; set; } = "";
    public string? Remarks { get; set; }

    /// <summary>明細の粗利 (税抜)。</summary>
    public decimal GrossProfit => NetAmount - CostNetAmount;

    /// <summary>明細の粗利率 (%)。</summary>
    public decimal MarginRate =>
        NetAmount == 0m ? 0m : Math.Round(GrossProfit * 100m / NetAmount, 1, MidpointRounding.AwayFromZero);
}

/// <summary>販売見積の予定粗利と、そこから展開した請求・発注の実績粗利。</summary>
public sealed class SalesProfitRow
{
    public int SalesQuotationId { get; set; }
    public string QuoteNo { get; set; } = "";
    public string PartnerCode { get; set; } = "";
    public string PartnerName { get; set; } = "";
    public string DeptCode { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime QuoteDate { get; set; }
    public string Status { get; set; } = "";

    public decimal PlanSalesNet { get; set; }
    public decimal PlanCostNet { get; set; }
    public decimal PlanGrossProfit { get; set; }
    public decimal ActualSalesNet { get; set; }
    public decimal ActualCostNet { get; set; }
    public decimal ActualGrossProfit { get; set; }
    public int InvoiceCount { get; set; }
    public int OrderCount { get; set; }

    public string StatusName => Codes.SalesQuoteStatusName(Status);

    public decimal PlanMarginRate =>
        PlanSalesNet == 0m ? 0m : Math.Round(PlanGrossProfit * 100m / PlanSalesNet, 1, MidpointRounding.AwayFromZero);

    public decimal ActualMarginRate =>
        ActualSalesNet == 0m ? 0m : Math.Round(ActualGrossProfit * 100m / ActualSalesNet, 1, MidpointRounding.AwayFromZero);

    /// <summary>実績と予定の差 (プラスなら予定より儲かった)。</summary>
    public decimal ProfitDifference => ActualGrossProfit - PlanGrossProfit;

    /// <summary>請求も発注もまだ無い = 実績が出ていない。</summary>
    public bool HasActual => InvoiceCount > 0 || OrderCount > 0;
}

/// <summary>販売見積・粗利の検索条件。</summary>
public sealed class SalesFilter
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Status { get; set; }
    public string? PartnerCode { get; set; }
    public string? DeptCode { get; set; }
    public int? CreatedByUserId { get; set; }
    public string? Keyword { get; set; }
}
