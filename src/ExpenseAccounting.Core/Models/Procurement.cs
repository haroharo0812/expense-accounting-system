namespace ExpenseAccounting.Core.Models;

/// <summary>
/// 見積。購買・稟議などの申請に紐づけて相見積を記録し、1件を採用する。
/// 単価・金額は本システム共通の扱いに合わせて税込。
/// </summary>
public sealed class Quotation
{
    public int QuotationId { get; set; }
    public string QuotationNo { get; set; } = "";

    /// <summary>紐づく汎用申請。単独の見積収集なら null。</summary>
    public int? RequestId { get; set; }
    public string? RequestNo { get; set; }
    public string? RequestTitle { get; set; }
    public string? RequestStatus { get; set; }

    public string PartnerCode { get; set; } = "";
    public string? PartnerName { get; set; }

    /// <summary>取引先が採番した見積番号。</summary>
    public string? PartnerQuoteNo { get; set; }

    public string Title { get; set; } = "";
    public DateTime QuotationDate { get; set; } = DateTime.Today;
    public DateTime? ValidUntil { get; set; }

    /// <summary>納期 (日数)。</summary>
    public int? DeliveryDays { get; set; }
    public string? PaymentTerms { get; set; }

    public decimal Amount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal NetAmount { get; set; }

    public string Status { get; set; } = Codes.QuoDraft;
    public DateTime? DecidedAt { get; set; }
    public int? DecidedByUserId { get; set; }
    public string? DecidedByName { get; set; }
    public string? DecisionReason { get; set; }

    public string? Remarks { get; set; }

    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    public List<QuotationLine> Lines { get; set; } = new();

    public string StatusName => Codes.QuotationStatusName(Status);

    /// <summary>採用が決まる前 (下書き・入手済) のみ編集できる。</summary>
    public bool IsEditable => Status is Codes.QuoDraft or Codes.QuoReceived;

    public bool IsAdopted => Status == Codes.QuoAdopted;

    /// <summary>有効期限を過ぎているか (期限なしは常に false)。</summary>
    public bool IsExpired => ValidUntil is { } v && v.Date < DateTime.Today;

    public string ValidUntilText => ValidUntil is { } v
        ? v.ToString("yyyy/MM/dd") + (IsExpired ? " (期限切れ)" : "")
        : "";

    public string DeliveryText => DeliveryDays is { } d ? $"{d} 日" : "";

    public override string ToString() => $"{QuotationNo} {PartnerName} {Amount:N0}円";
}

/// <summary>見積明細。</summary>
public sealed class QuotationLine
{
    public int QuotationLineId { get; set; }
    public int QuotationId { get; set; }
    public int LineNo { get; set; }

    public string ItemName { get; set; } = "";
    public string? Spec { get; set; }
    public decimal Quantity { get; set; } = 1m;
    public string? UnitName { get; set; }

    /// <summary>税込単価。</summary>
    public decimal UnitPrice { get; set; }

    /// <summary>税込金額 (数量 × 単価)。</summary>
    public decimal Amount { get; set; }

    public string TaxCode { get; set; } = "";
    public decimal TaxAmount { get; set; }
    public decimal NetAmount { get; set; }
    public string? Remarks { get; set; }

    public string QuantityText => Quantity == Math.Floor(Quantity)
        ? $"{Quantity:N0}{UnitName}"
        : $"{Quantity:N2}{UnitName}";
}

/// <summary>
/// 発注。承認済みの申請 (と採用見積) を根拠に発行し、検収で費用計上する。
/// </summary>
public sealed class PurchaseOrder
{
    public int PurchaseOrderId { get; set; }
    public string OrderNo { get; set; } = "";

    public int? RequestId { get; set; }
    public string? RequestNo { get; set; }
    public string? RequestStatus { get; set; }

    public int? QuotationId { get; set; }
    public string? QuotationNo { get; set; }

    /// <summary>展開元の販売見積 (物販)。</summary>
    public int? SalesQuotationId { get; set; }
    public string? SalesQuoteNo { get; set; }

    public string PartnerCode { get; set; } = "";
    public string? PartnerName { get; set; }

    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }

    public string Title { get; set; } = "";
    public DateTime OrderDate { get; set; } = DateTime.Today;
    public DateTime? DeliveryDate { get; set; }
    public string? DeliveryPlace { get; set; }
    public string? PaymentTerms { get; set; }

    public decimal Amount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal NetAmount { get; set; }
    public decimal DeductibleTax { get; set; }
    public decimal NonDeductibleTax { get; set; }

    public string Status { get; set; } = Codes.PoDraft;

    public DateTime? OrderedAt { get; set; }
    public int? OrderedByUserId { get; set; }
    public string? OrderedByName { get; set; }

    public DateTime? ReceivedDate { get; set; }
    public int? ReceivedByUserId { get; set; }
    public string? ReceivedByName { get; set; }
    public string? ReceiptNote { get; set; }

    public int? JournalId { get; set; }
    public string? JournalNo { get; set; }
    public int? PayableId { get; set; }
    public string? PayableNo { get; set; }

    public string? Remarks { get; set; }

    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    public List<PurchaseOrderLine> Lines { get; set; } = new();

    public string StatusName => Codes.OrderStatusName(Status);

    /// <summary>発注確定前のみ内容を変更できる。</summary>
    public bool IsEditable => Status == Codes.PoDraft;

    /// <summary>検収できるのは発注確定済みのものだけ。</summary>
    public bool CanReceive => Status == Codes.PoOrdered;

    /// <summary>費用として計上する額 (税抜 + 控除対象外消費税)。</summary>
    public decimal ExpenseCharge => NetAmount + NonDeductibleTax;

    public override string ToString() => $"{OrderNo} {PartnerName} {Amount:N0}円";
}

/// <summary>発注明細。</summary>
public sealed class PurchaseOrderLine
{
    public int OrderLineId { get; set; }
    public int PurchaseOrderId { get; set; }
    public int LineNo { get; set; }

    /// <summary>商品マスタから引いた場合の商品コード (物販)。</summary>
    public string? ProductCode { get; set; }

    public string ItemName { get; set; } = "";
    public string? Spec { get; set; }
    public decimal Quantity { get; set; } = 1m;
    public string? UnitName { get; set; }

    /// <summary>税込単価。</summary>
    public decimal UnitPrice { get; set; }

    /// <summary>税込金額 (数量 × 単価)。</summary>
    public decimal Amount { get; set; }

    /// <summary>検収時に借方へ計上する科目。</summary>
    public string AccountCode { get; set; } = "";
    public string? AccountName { get; set; }

    public string DeptCode { get; set; } = "";
    public string TaxCode { get; set; } = "";
    public decimal TaxAmount { get; set; }
    public decimal NetAmount { get; set; }
    public decimal DeductibleTax { get; set; }
    public decimal NonDeductibleTax { get; set; }
    public string? Remarks { get; set; }

    /// <summary>この明細を費用計上する額。</summary>
    public decimal ExpenseCharge => NetAmount + NonDeductibleTax;

    public string QuantityText => Quantity == Math.Floor(Quantity)
        ? $"{Quantity:N0}{UnitName}"
        : $"{Quantity:N2}{UnitName}";
}

/// <summary>見積・発注の検索条件。</summary>
public sealed class ProcurementFilter
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Status { get; set; }
    public string? PartnerCode { get; set; }
    public int? RequestId { get; set; }
    public string? Keyword { get; set; }

    /// <summary>自分が作成したものだけに絞る。</summary>
    public int? CreatedByUserId { get; set; }
}
