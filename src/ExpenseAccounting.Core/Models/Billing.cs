namespace ExpenseAccounting.Core.Models;

/// <summary>
/// 請求書。発行した時点で売上と売掛金を計上し、入金で消し込む。
/// 単価・金額は本システム共通の扱いに合わせて税込。
/// </summary>
public sealed class Invoice
{
    public int InvoiceId { get; set; }
    public string InvoiceNo { get; set; } = "";

    public string PartnerCode { get; set; } = "";
    public string? PartnerName { get; set; }

    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }

    public string Title { get; set; } = "";

    /// <summary>請求日 (= 売上の計上日)。</summary>
    public DateTime InvoiceDate { get; set; } = DateTime.Today;

    /// <summary>入金期日。得意先の支払条件から求める。</summary>
    public DateTime DueDate { get; set; } = DateTime.Today;

    public DateTime? PeriodFrom { get; set; }
    public DateTime? PeriodTo { get; set; }

    public decimal Amount { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal NetAmount { get; set; }
    public decimal ReceivedAmount { get; set; }

    /// <summary>原価 税込合計 (物販)。商品を伴わない請求では 0。</summary>
    public decimal CostAmount { get; set; }

    /// <summary>原価 税抜合計 (物販)。</summary>
    public decimal CostNetAmount { get; set; }

    /// <summary>粗利 (税抜売上 − 税抜原価)。</summary>
    public decimal GrossProfit { get; set; }

    /// <summary>展開元の販売見積 (物販)。</summary>
    public int? SalesQuotationId { get; set; }
    public string? SalesQuoteNo { get; set; }

    public string Status { get; set; } = Codes.InvDraft;

    public DateTime? IssuedAt { get; set; }
    public int? IssuedByUserId { get; set; }
    public string? IssuedByName { get; set; }

    public int? JournalId { get; set; }
    public string? JournalNo { get; set; }

    public string? Remarks { get; set; }

    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    public List<InvoiceLine> Lines { get; set; } = new();

    /// <summary>粗利率 (%)。税抜売上に対する割合。原価が未設定なら 0。</summary>
    public decimal MarginRate =>
        NetAmount == 0m ? 0m : Math.Round(GrossProfit * 100m / NetAmount, 1, MidpointRounding.AwayFromZero);

    /// <summary>原価が入っているか (物販の請求か)。</summary>
    public bool HasCost => CostAmount > 0m;

    public string StatusName => Codes.InvoiceStatusName(Status);

    /// <summary>未発行のみ内容を変更できる。</summary>
    public bool IsEditable => Status == Codes.InvDraft;

    /// <summary>入金の消込対象になるか。</summary>
    public bool IsOpen => Status is Codes.InvIssued or Codes.InvPartial;

    /// <summary>未入金の残額。</summary>
    public decimal OutstandingAmount => Amount - ReceivedAmount;

    /// <summary>入金期日を過ぎても残額があるか。</summary>
    public bool IsOverdue => IsOpen && DueDate.Date < DateTime.Today;

    public string PeriodText => PeriodFrom is { } f && PeriodTo is { } t
        ? $"{f:yyyy/MM/dd} 〜 {t:yyyy/MM/dd}"
        : "";

    public override string ToString() => $"{InvoiceNo}  {PartnerName}  {Amount:N0}円 (残 {OutstandingAmount:N0}円)";
}

/// <summary>請求明細。</summary>
public sealed class InvoiceLine
{
    public int InvoiceLineId { get; set; }
    public int InvoiceId { get; set; }
    public int LineNo { get; set; }

    /// <summary>商品マスタから引いた場合の商品コード (物販)。</summary>
    public string? ProductCode { get; set; }

    public string ItemName { get; set; } = "";
    public string? Spec { get; set; }
    public decimal Quantity { get; set; } = 1m;
    public string? UnitName { get; set; }

    /// <summary>税込単価。</summary>
    public decimal UnitPrice { get; set; }

    /// <summary>仕入単価 (税込・物販)。</summary>
    public decimal CostUnitPrice { get; set; }

    /// <summary>原価 税込金額。</summary>
    public decimal CostAmount { get; set; }

    /// <summary>原価 税抜金額。</summary>
    public decimal CostNetAmount { get; set; }

    /// <summary>税込金額 (数量 × 単価)。</summary>
    public decimal Amount { get; set; }

    /// <summary>売上として貸方に計上する科目。</summary>
    public string AccountCode { get; set; } = "";
    public string? AccountName { get; set; }

    public string DeptCode { get; set; } = "";
    public string TaxCode { get; set; } = "";
    public decimal TaxAmount { get; set; }
    public decimal NetAmount { get; set; }
    public string? Remarks { get; set; }

    public string QuantityText => Quantity == Math.Floor(Quantity)
        ? $"{Quantity:N0}{UnitName}"
        : $"{Quantity:N2}{UnitName}";
}

/// <summary>入金。得意先からの入金を登録し、請求書に充当する。</summary>
public sealed class Receipt
{
    public int ReceiptId { get; set; }
    public string ReceiptNo { get; set; } = "";

    public string PartnerCode { get; set; } = "";
    public string? PartnerName { get; set; }

    public DateTime ReceiptDate { get; set; } = DateTime.Today;

    /// <summary>入金先の口座科目 (普通預金 など)。</summary>
    public string DepositAccountCode { get; set; } = "";
    public string? DepositAccountName { get; set; }

    /// <summary>実際に入金された額。</summary>
    public decimal Amount { get; set; }

    /// <summary>先方が差し引いた振込手数料 (当社負担分)。</summary>
    public decimal FeeAmount { get; set; }

    public string Status { get; set; } = Codes.RcpDraft;

    public int? JournalId { get; set; }
    public string? JournalNo { get; set; }

    public DateTime? ConfirmedAt { get; set; }
    public int? ConfirmedByUserId { get; set; }
    public string? ConfirmedByName { get; set; }

    public string? Remarks { get; set; }

    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    public List<ReceiptDetail> Details { get; set; } = new();

    public string StatusName => Codes.ReceiptStatusName(Status);

    public bool IsEditable => Status == Codes.RcpDraft;

    /// <summary>消し込む売掛金の合計。</summary>
    public decimal AppliedTotal => Details.Sum(d => d.AppliedAmount);

    /// <summary>入金額と手数料の合計 (= 消し込める上限)。</summary>
    public decimal AvailableAmount => Amount + FeeAmount;

    /// <summary>消し込みきれずに残った額 (過入金)。仮受金に計上する。</summary>
    public decimal SuspenseAmount => Math.Max(0m, AvailableAmount - AppliedTotal);

    public override string ToString() => $"{ReceiptNo}  {PartnerName}  {Amount:N0}円";
}

/// <summary>入金の消込明細。</summary>
public sealed class ReceiptDetail
{
    public int ReceiptDetailId { get; set; }
    public int ReceiptId { get; set; }
    public int InvoiceId { get; set; }

    public string? InvoiceNo { get; set; }
    public string? InvoiceTitle { get; set; }
    public DateTime? InvoiceDate { get; set; }
    public DateTime? DueDate { get; set; }

    /// <summary>請求の税込金額。</summary>
    public decimal InvoiceAmount { get; set; }

    /// <summary>この入金より前の入金済額。</summary>
    public decimal AlreadyReceived { get; set; }

    /// <summary>この入金で充当する額。</summary>
    public decimal AppliedAmount { get; set; }

    /// <summary>充当後の残額。</summary>
    public decimal RemainingAmount => InvoiceAmount - AlreadyReceived - AppliedAmount;
}

/// <summary>請求・入金の検索条件。</summary>
public sealed class BillingFilter
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Status { get; set; }
    public string? PartnerCode { get; set; }
    public string? Keyword { get; set; }

    /// <summary>未入金 (発行済・一部入金) のみに絞る。</summary>
    public bool OpenOnly { get; set; }

    /// <summary>入金期日を過ぎたものだけに絞る。</summary>
    public bool OverdueOnly { get; set; }
}
