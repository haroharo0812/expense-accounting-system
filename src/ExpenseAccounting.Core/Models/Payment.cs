namespace ExpenseAccounting.Core.Models;

public sealed class Payable
{
    public int PayableId { get; set; }
    public string PayableNo { get; set; } = "";
    public string PayeeType { get; set; } = Codes.PayeeEmployee;
    public int? PayeeUserId { get; set; }
    public string? PayeePartnerCode { get; set; }
    public string? PayeeName { get; set; }
    public string SourceType { get; set; } = "";
    public int? SourceId { get; set; }
    public string? SourceNo { get; set; }
    public string AccountCode { get; set; } = "";
    public string? AccountName { get; set; }
    public DateTime DueDate { get; set; }
    public decimal Amount { get; set; }
    public decimal PaidAmount { get; set; }
    public string Status { get; set; } = Codes.PayableOpen;
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }

    /*--- 振込先 (支払データ作成用) ---*/
    public string? BankCode { get; set; }
    public string? BranchCode { get; set; }
    public string? BankAccountType { get; set; }
    public string? BankAccountNo { get; set; }
    public string? BankAccountKana { get; set; }

    public decimal RemainingAmount => Amount - PaidAmount;
    public string StatusName => Codes.PayableStatusName(Status);
    public bool IsOverdue => Status is Codes.PayableOpen or Codes.PayablePartial && DueDate < DateTime.Today;

    /// <summary>振込に必要な口座情報が揃っているか。</summary>
    public bool HasBankAccount =>
        !string.IsNullOrWhiteSpace(BankCode) &&
        !string.IsNullOrWhiteSpace(BranchCode) &&
        !string.IsNullOrWhiteSpace(BankAccountType) &&
        !string.IsNullOrWhiteSpace(BankAccountNo) &&
        !string.IsNullOrWhiteSpace(BankAccountKana);
}

public sealed class Payment
{
    public int PaymentId { get; set; }
    public string PaymentNo { get; set; } = "";
    public DateTime PaymentDate { get; set; } = DateTime.Today;
    public string PayFromAccount { get; set; } = "";
    public string? PayFromAccountName { get; set; }
    public decimal TotalAmount { get; set; }
    public string Status { get; set; } = Codes.PaymentDraft;
    public int? JournalId { get; set; }
    public string? JournalNo { get; set; }
    public string? FbFileName { get; set; }
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public string? CreatedByName { get; set; }

    public List<PaymentDetail> Details { get; set; } = new();

    public string StatusName => Status switch
    {
        Codes.PaymentDraft     => "作成中",
        Codes.PaymentConfirmed => "確定",
        Codes.PaymentCanceled  => "取消",
        _                      => Status,
    };
}

public sealed class PaymentDetail
{
    public int PaymentDetailId { get; set; }
    public int PaymentId { get; set; }
    public int LineNo { get; set; }
    public int PayableId { get; set; }
    public decimal Amount { get; set; }

    public Payable? Payable { get; set; }
}

public sealed class AuditLog
{
    public long LogId { get; set; }
    public DateTime LoggedAt { get; set; }
    public int? UserId { get; set; }
    public string? LoginId { get; set; }
    public string EventType { get; set; } = "";
    public string? TargetType { get; set; }
    public string? TargetId { get; set; }
    public string? Detail { get; set; }
}
