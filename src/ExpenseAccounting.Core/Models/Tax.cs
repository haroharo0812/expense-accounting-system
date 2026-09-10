namespace ExpenseAccounting.Core.Models;

/// <summary>税務申告で使うコード値。</summary>
public static class TaxCodes
{
    /*--- 消費税の課税方式 ---*/
    public const string MethodGeneral = "GENERAL";
    public const string MethodSimple = "SIMPLE";

    /*--- 申告書の種類 ---*/
    public const string ReturnConsumption = "CONSUMPTION";
    public const string ReturnCorporate = "CORPORATE";

    /*--- 申告書の状態 ---*/
    public const string ReturnDraft = "DRAFT";
    public const string ReturnFixed = "FIXED";

    /*--- 別表四の区分 ---*/
    public const string AdjustAdd = "ADD";
    public const string AdjustSubtract = "SUBTRACT";
    public const string DispositionReserve = "RESERVE";
    public const string DispositionOutflow = "OUTFLOW";

    /*--- 仕訳の消費税の端数処理 ---*/
    /// <summary>明細ごとに端数処理する (既定)。</summary>
    public const string CalcLine = "LINE";

    /// <summary>伝票 (仕訳) 単位で、税区分ごとに端数処理する。</summary>
    public const string CalcVoucher = "VOUCHER";

    /*--- 税区分の種別 (m_tax_class.TaxType) ---*/
    public const byte TypeOutOfScope = 0;   // 対象外
    public const byte TypePurchase = 1;     // 課税仕入
    public const byte TypeSales = 2;        // 課税売上
    public const byte TypeExempt = 3;       // 非課税
    public const byte TypeExport = 4;       // 免税 (輸出)

    public static string MethodName(string s) => s switch
    {
        MethodGeneral => "原則課税",
        MethodSimple => "簡易課税",
        _ => s,
    };

    public static string ReturnTypeName(string s) => s switch
    {
        ReturnConsumption => "消費税申告書",
        ReturnCorporate => "法人税申告書",
        _ => s,
    };

    public static string ReturnStatusName(string s) => s switch
    {
        ReturnDraft => "試算",
        ReturnFixed => "確定",
        _ => s,
    };

    public static string CalcModeName(string s) => s switch
    {
        CalcLine => "明細単位",
        CalcVoucher => "伝票単位",
        _ => s,
    };

    public static string TaxTypeName(byte t) => t switch
    {
        TypeOutOfScope => "対象外",
        TypePurchase => "課税仕入",
        TypeSales => "課税売上",
        TypeExempt => "非課税",
        TypeExport => "免税",
        _ => "",
    };

    public static string DispositionName(string s) => s switch
    {
        DispositionReserve => "留保",
        DispositionOutflow => "社外流出",
        _ => s,
    };

    /// <summary>簡易課税のみなし仕入率。</summary>
    public static decimal DeemedPurchaseRate(int category) => category switch
    {
        1 => 0.90m,   // 卸売業
        2 => 0.80m,   // 小売業
        3 => 0.70m,   // 製造業・建設業
        4 => 0.60m,   // その他 (飲食店業 等)
        5 => 0.50m,   // サービス業
        6 => 0.40m,   // 不動産業
        _ => 0.50m,
    };

    public static string SimpleCategoryName(int category) => category switch
    {
        1 => "第1種 卸売業 (90%)",
        2 => "第2種 小売業 (80%)",
        3 => "第3種 製造業・建設業 (70%)",
        4 => "第4種 その他 (60%)",
        5 => "第5種 サービス業 (50%)",
        6 => "第6種 不動産業 (40%)",
        _ => $"第{category}種",
    };
}

/// <summary>消費税額試算表の 1 行 (税区分ごとの集計)。</summary>
public sealed class ConsumptionTaxRow
{
    public string TaxCode { get; set; } = "";
    public string TaxName { get; set; } = "";
    public byte TaxType { get; set; }
    public decimal TaxRate { get; set; }

    /// <summary>国税分の税率 (10% なら 0.078)。</summary>
    public decimal NationalRate { get; set; }

    /// <summary>課税標準となる金額 (税抜)。</summary>
    public decimal NetAmount { get; set; }

    /// <summary>帳簿に計上されている消費税額。</summary>
    public decimal TaxAmount { get; set; }

    /// <summary>仕訳の件数。</summary>
    public int LineCount { get; set; }

    public string TaxTypeName => TaxCodes.TaxTypeName(TaxType);

    public decimal GrossAmount => NetAmount + TaxAmount;

    /// <summary>税抜額から計算し直した理論上の消費税額 (帳簿値との差を確認するため)。</summary>
    public decimal TheoreticalTax => Math.Floor(NetAmount * TaxRate);

    public decimal Difference => TaxAmount - TheoreticalTax;

    /// <summary>国税相当額 (課税標準 × 国税率)。</summary>
    public decimal NationalTax => Math.Floor(NetAmount * NationalRate);
}

/// <summary>消費税額試算表。</summary>
public sealed class ConsumptionTaxTrialBalance
{
    public int FiscalYear { get; set; }
    public DateTime From { get; set; }
    public DateTime To { get; set; }

    public List<ConsumptionTaxRow> Rows { get; set; } = new();

    public IEnumerable<ConsumptionTaxRow> Sales =>
        Rows.Where(r => r.TaxType is TaxCodes.TypeSales);

    public IEnumerable<ConsumptionTaxRow> Purchases =>
        Rows.Where(r => r.TaxType is TaxCodes.TypePurchase);

    public IEnumerable<ConsumptionTaxRow> Others =>
        Rows.Where(r => r.TaxType is not (TaxCodes.TypeSales or TaxCodes.TypePurchase));

    public decimal TaxableSalesNet => Sales.Sum(r => r.NetAmount);
    public decimal TaxableSalesTax => Sales.Sum(r => r.TaxAmount);
    public decimal TaxablePurchaseNet => Purchases.Sum(r => r.NetAmount);
    public decimal TaxablePurchaseTax => Purchases.Sum(r => r.TaxAmount);

    /// <summary>非課税売上 (課税売上割合の計算に使う)。</summary>
    public decimal ExemptSales =>
        Rows.Where(r => r.TaxType == TaxCodes.TypeExempt && r.NetAmount > 0).Sum(r => r.NetAmount);

    /// <summary>免税売上 (輸出等)。課税売上割合では分子に含める。</summary>
    public decimal ExportSales =>
        Rows.Where(r => r.TaxType == TaxCodes.TypeExport).Sum(r => r.NetAmount);
}

/// <summary>消費税申告書の計算結果。</summary>
public sealed class ConsumptionTaxReturn
{
    public int FiscalYear { get; set; }
    public DateTime PeriodFrom { get; set; }
    public DateTime PeriodTo { get; set; }
    public string Method { get; set; } = TaxCodes.MethodGeneral;
    public int SimpleCategory { get; set; } = 5;

    /// <summary>課税標準額 (千円未満切捨)。</summary>
    public decimal TaxableBase { get; set; }

    /// <summary>課税標準額に対する消費税額 (国税)。</summary>
    public decimal NationalTaxOnSales { get; set; }

    /// <summary>控除対象仕入税額 (国税)。</summary>
    public decimal DeductiblePurchaseTax { get; set; }

    /// <summary>差引税額 (国税、百円未満切捨)。</summary>
    public decimal NationalTaxDue { get; set; }

    /// <summary>地方消費税 (譲渡割額、百円未満切捨)。</summary>
    public decimal LocalTaxDue { get; set; }

    /// <summary>合計納付税額。</summary>
    public decimal TotalTaxDue { get; set; }

    /// <summary>課税売上割合 (%)。</summary>
    public decimal TaxableSalesRatio { get; set; }

    /// <summary>計算の内訳 (画面と申告書の明細に使う)。</summary>
    public List<TaxReturnLine> Lines { get; set; } = new();

    public string MethodName => TaxCodes.MethodName(Method);
}

/// <summary>法人税 別表四の 1 行。</summary>
public sealed class Schedule4Row
{
    public string? BoxNo { get; set; }
    public string ItemName { get; set; } = "";
    public string? AdjustItemCode { get; set; }

    /// <summary>加算 / 減算 / 小計・合計 (null)。</summary>
    public string? AdjustType { get; set; }

    /// <summary>留保 / 社外流出。</summary>
    public string? Disposition { get; set; }

    public decimal Amount { get; set; }

    /// <summary>会計データから提示する参考値 (SourceAccount がある項目)。</summary>
    public decimal? SuggestedAmount { get; set; }

    public bool IsTotal { get; set; }
    public bool IsEditable { get; set; }
    public string? Remarks { get; set; }

    public string DispositionName => Disposition is null ? "" : TaxCodes.DispositionName(Disposition);
}

/// <summary>法人税申告書 (別表四 + 税額計算) の結果。</summary>
public sealed class CorporateTaxReturn
{
    public int FiscalYear { get; set; }
    public DateTime PeriodFrom { get; set; }
    public DateTime PeriodTo { get; set; }

    /// <summary>当期利益 (損益計算書の当期純利益)。</summary>
    public decimal NetIncome { get; set; }

    public decimal TotalAdditions { get; set; }
    public decimal TotalSubtractions { get; set; }

    /// <summary>所得金額 (当期利益 + 加算 − 減算)。</summary>
    public decimal TaxableIncome { get; set; }

    /// <summary>課税所得金額 (千円未満切捨)。</summary>
    public decimal RoundedIncome { get; set; }

    /// <summary>年800万円以下の部分に対する法人税額。</summary>
    public decimal LowBracketTax { get; set; }

    /// <summary>年800万円超の部分に対する法人税額。</summary>
    public decimal HighBracketTax { get; set; }

    /// <summary>法人税額 (百円未満切捨)。</summary>
    public decimal CorporateTax { get; set; }

    /// <summary>地方法人税額 (百円未満切捨)。</summary>
    public decimal LocalCorporateTax { get; set; }

    /// <summary>納付税額の合計。</summary>
    public decimal TotalTaxDue { get; set; }

    public bool IsSmallCompany { get; set; }
    public decimal LowRate { get; set; }
    public decimal HighRate { get; set; }
    public decimal LocalRate { get; set; }

    /// <summary>別表四。</summary>
    public List<Schedule4Row> Schedule4 { get; set; } = new();

    /// <summary>税額計算の内訳。</summary>
    public List<TaxReturnLine> TaxCalculation { get; set; } = new();
}

/// <summary>法人税 別表四の項目マスタ。</summary>
public sealed class TaxAdjustItem
{
    public string AdjustItemCode { get; set; } = "";
    public string ItemName { get; set; } = "";
    public string AdjustType { get; set; } = TaxCodes.AdjustAdd;
    public string Disposition { get; set; } = TaxCodes.DispositionReserve;
    public string? Description { get; set; }
    public string? SourceAccount { get; set; }
    public string? SourceAccountName { get; set; }
    public bool IsBuiltIn { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public string AdjustTypeName => AdjustType == TaxCodes.AdjustAdd ? "加算" : "減算";
    public string DispositionName => TaxCodes.DispositionName(Disposition);

    public override string ToString() => $"{AdjustTypeName} {ItemName}";
}

/// <summary>申告書 (確定保存)。</summary>
public sealed class TaxReturn
{
    public int TaxReturnId { get; set; }
    public int FiscalYear { get; set; }
    public string ReturnType { get; set; } = TaxCodes.ReturnConsumption;
    public string? TaxMethod { get; set; }
    public DateTime PeriodFrom { get; set; }
    public DateTime PeriodTo { get; set; }
    public decimal TaxableBase { get; set; }
    public decimal NationalTax { get; set; }
    public decimal LocalTax { get; set; }
    public decimal TotalTax { get; set; }
    public string Status { get; set; } = TaxCodes.ReturnDraft;
    public DateTime? FixedAt { get; set; }
    public int? FixedByUserId { get; set; }
    public string? FixedByName { get; set; }
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }

    public List<TaxReturnLine> Lines { get; set; } = new();

    public string ReturnTypeName => TaxCodes.ReturnTypeName(ReturnType);
    public string StatusName => TaxCodes.ReturnStatusName(Status);
    public string MethodName => TaxMethod is null ? "" : TaxCodes.MethodName(TaxMethod);
    public bool IsFixed => Status == TaxCodes.ReturnFixed;
}

/// <summary>申告書の 1 行。</summary>
public sealed class TaxReturnLine
{
    public int TaxReturnLineId { get; set; }
    public int TaxReturnId { get; set; }
    public int LineNo { get; set; }
    public string? BoxNo { get; set; }
    public string ItemName { get; set; } = "";
    public decimal Amount { get; set; }
    public decimal? SubAmount { get; set; }
    public string? Category { get; set; }
    public bool IsTotal { get; set; }
    public string? Remarks { get; set; }

    public TaxReturnLine() { }

    public TaxReturnLine(string? boxNo, string itemName, decimal amount,
        bool isTotal = false, string? category = null, string? remarks = null)
    {
        BoxNo = boxNo;
        ItemName = itemName;
        Amount = amount;
        IsTotal = isTotal;
        Category = category;
        Remarks = remarks;
    }
}
