namespace ExpenseAccounting.Core.Models;

/// <summary>申請種別 (稟議・購買・出張・押印・休暇など)。</summary>
public sealed class RequestType
{
    public string RequestTypeCode { get; set; } = "";
    public string TypeName { get; set; } = "";
    public string? Description { get; set; }
    public string NumberPrefix { get; set; } = "GEN";
    public bool HasAmount { get; set; }
    public string? AmountLabel { get; set; }
    public string RuleGroup { get; set; } = "SIMPLE";
    public string? BodyLabel { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public List<RequestField> Fields { get; set; } = new();

    public string AmountCaption => AmountLabel ?? "金額";
    public string BodyCaption => BodyLabel ?? "内容";

    public override string ToString() => TypeName;
}

public static class FieldTypes
{
    public const string Text = "TEXT";
    public const string Multiline = "MULTILINE";
    public const string Number = "NUMBER";
    public const string Amount = "AMOUNT";
    public const string Date = "DATE";
    public const string Choice = "CHOICE";
}

/// <summary>申請種別ごとの入力項目。</summary>
public sealed class RequestField
{
    public string RequestTypeCode { get; set; } = "";
    public int FieldNo { get; set; }
    public string FieldName { get; set; } = "";
    public string FieldType { get; set; } = FieldTypes.Text;
    public bool IsRequired { get; set; }

    /// <summary>CHOICE の選択肢。'|' 区切りで保持する。</summary>
    public string? Choices { get; set; }

    public string? HintText { get; set; }
    public int DisplayOrder { get; set; }

    public string[] ChoiceList =>
        string.IsNullOrWhiteSpace(Choices)
            ? Array.Empty<string>()
            : Choices.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public override string ToString() => FieldName;
}

/// <summary>汎用申請。</summary>
public sealed class GeneralRequest
{
    public int RequestId { get; set; }
    public string RequestNo { get; set; } = "";
    public string RequestTypeCode { get; set; } = "";
    public string? TypeName { get; set; }
    public int ApplicantUserId { get; set; }
    public string? ApplicantName { get; set; }
    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }
    public DateTime RequestDate { get; set; } = DateTime.Today;
    public string Title { get; set; } = "";
    public decimal Amount { get; set; }
    public string? Body { get; set; }
    public string Status { get; set; } = Codes.ReqDraft;
    public int CurrentStepNo { get; set; }
    public DateTime? SubmittedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    /// <summary>FieldNo → 入力値。</summary>
    public Dictionary<int, string?> Values { get; set; } = new();

    public List<ApprovalTask> Tasks { get; set; } = new();

    public string StatusName => Codes.RequestStatusName(Status);

    public bool IsEditable => Status is Codes.ReqDraft or Codes.ReqReturned;

    public bool IsClosed => Status is Codes.ReqRejected or Codes.ReqCanceled or Codes.ReqApproved;

    public override string ToString() => $"{RequestNo}  {Title}  ({StatusName})";
}

/// <summary>汎用申請の検索条件。</summary>
public sealed class GeneralRequestFilter
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Status { get; set; }
    public string? RequestTypeCode { get; set; }
    public int? ApplicantUserId { get; set; }
    public string? DeptCode { get; set; }
    public string? Keyword { get; set; }
}
