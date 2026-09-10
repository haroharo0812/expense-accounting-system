namespace ExpenseAccounting.Core.Models;

public sealed class ExpenseRequest
{
    public int RequestId { get; set; }
    public string RequestNo { get; set; } = "";
    public int ApplicantUserId { get; set; }
    public string? ApplicantName { get; set; }
    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }
    public DateTime RequestDate { get; set; } = DateTime.Today;
    public string Title { get; set; } = "";
    public string PaymentMethod { get; set; } = Codes.PayReimburse;
    public decimal AdvanceAmount { get; set; }
    public string? PartnerCode { get; set; }
    public string? PartnerName { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal TotalTax { get; set; }
    public decimal TotalNet { get; set; }
    public string Status { get; set; } = Codes.ReqDraft;
    public int CurrentStepNo { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public int? JournalId { get; set; }
    public string? JournalNo { get; set; }
    public int? PayableId { get; set; }
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    public List<ExpenseLine> Lines { get; set; } = new();
    public List<ApprovalTask> Tasks { get; set; } = new();

    public string StatusName => Codes.RequestStatusName(Status);
    public string PaymentMethodName => Codes.PaymentMethodName(PaymentMethod);

    /// <summary>申請者が編集できる状態か。</summary>
    public bool IsEditable => Status is Codes.ReqDraft or Codes.ReqReturned;

    /// <summary>ワークフローが終了している状態か。</summary>
    public bool IsClosed => Status is Codes.ReqRejected or Codes.ReqCanceled or Codes.ReqPaid;

    /// <summary>仮払精算での差額 (正=追加支給 / 負=従業員からの返金)。</summary>
    public decimal AdvanceDifference => TotalAmount - AdvanceAmount;
}

public sealed class ExpenseLine
{
    public int LineId { get; set; }
    public int RequestId { get; set; }
    public int LineNo { get; set; }
    public DateTime ExpenseDate { get; set; } = DateTime.Today;
    public string CategoryCode { get; set; } = "";
    public string? CategoryName { get; set; }
    public string AccountCode { get; set; } = "";
    public string? AccountName { get; set; }
    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }
    public string? PartnerCode { get; set; }
    public string? PartnerName { get; set; }
    public string Description { get; set; } = "";
    public string? Attendees { get; set; }
    public decimal Amount { get; set; }
    public string TaxCode { get; set; } = "";
    public string? TaxName { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal NetAmount { get; set; }
    public decimal DeductibleTax { get; set; }
    public decimal NonDeductibleTax { get; set; }
    public bool HasReceipt { get; set; }
    public bool HasInvoiceReg { get; set; }
    public string? InvoiceRegNo { get; set; }
    public string? ReceiptFileName { get; set; }

    /// <summary>費用計上額 = 税抜額 + 控除対象外消費税。</summary>
    public decimal ExpenseChargeAmount => NetAmount + NonDeductibleTax;

    public ExpenseLine Clone() => (ExpenseLine)MemberwiseClone();
}

public sealed class ApprovalTask
{
    public int TaskId { get; set; }
    public int RequestId { get; set; }
    public int StepNo { get; set; }
    public string StepName { get; set; } = "";
    public string ApproverType { get; set; } = "";
    public string? ApproverRole { get; set; }
    public int? ApproverUserId { get; set; }
    public string? ApproverName { get; set; }
    public string Status { get; set; } = Codes.TaskWaiting;
    public int? ActedByUserId { get; set; }
    public string? ActedByName { get; set; }
    public DateTime? ActedAt { get; set; }
    public string? Comment { get; set; }

    public string StatusName => Codes.TaskStatusName(Status);

    public string ApproverDisplay => ApproverType switch
    {
        Codes.ApproverDeptManager => ApproverName is null ? "部門長" : $"部門長 ({ApproverName})",
        Codes.ApproverRole        => $"{Codes.RoleName(ApproverRole ?? "")} 担当",
        Codes.ApproverUser        => ApproverName ?? "指定者",
        _                         => ApproverType,
    };
}

public sealed class ApprovalHistory
{
    public int HistoryId { get; set; }
    public int RequestId { get; set; }
    public int StepNo { get; set; }
    public string ActionCode { get; set; } = "";
    public int ActorUserId { get; set; }
    public string? ActorName { get; set; }
    public string? Comment { get; set; }
    public DateTime ActedAt { get; set; }

    public string ActionName => Codes.ActionName(ActionCode);
}

/// <summary>承認待ち一覧の1行。</summary>
public sealed class ApprovalInboxItem
{
    public int RequestId { get; set; }
    public string RequestNo { get; set; } = "";
    public DateTime RequestDate { get; set; }
    public string ApplicantName { get; set; } = "";
    public string DeptName { get; set; } = "";
    public string Title { get; set; } = "";
    public decimal TotalAmount { get; set; }
    public int StepNo { get; set; }
    public string StepName { get; set; } = "";
    public DateTime? SubmittedAt { get; set; }

    /// <summary>申請からの経過日数。</summary>
    public int ElapsedDays => SubmittedAt is null ? 0 : (int)(DateTime.Today - SubmittedAt.Value.Date).TotalDays;
}

/// <summary>入力チェック結果の1件。</summary>
public sealed class ValidationIssue
{
    public ValidationIssue(bool isError, string target, string message)
    {
        IsError = isError;
        Target = target;
        Message = message;
    }

    /// <summary>true=エラー (申請不可) / false=警告 (理由付きで申請可)。</summary>
    public bool IsError { get; }
    public string Target { get; }
    public string Message { get; }

    public string Level => IsError ? "エラー" : "警告";

    public override string ToString() => $"[{Level}] {Target} : {Message}";
}
