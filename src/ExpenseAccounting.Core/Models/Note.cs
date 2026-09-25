using System.Text.Json.Serialization;

namespace ExpenseAccounting.Core.Models;

/// <summary>
/// 証書 1 枚 — 手形・電子記録債権 (でんさい)・ファクタリング・小切手。
///
/// 受け取ったもの (NoteReceivable) と振り出したもの (NotePayable) を
/// 同じ形で持つ。違いは向きと、載せる勘定科目だけ。
/// </summary>
public sealed class Note
{
    public int NoteId { get; set; }
    public string NoteNo { get; set; } = "";
    public string NoteKind { get; set; } = Codes.NoteReceivable;
    public string InstrumentType { get; set; } = Codes.InstBill;
    public string PartnerCode { get; set; } = "";
    public string? PartnerName { get; set; }

    /// <summary>手形番号・記録番号。券面に書かれているもの。</summary>
    public string? DraftNo { get; set; }

    public DateTime IssueDate { get; set; } = DateTime.Today;
    public DateTime DueDate { get; set; } = DateTime.Today;
    public decimal Amount { get; set; }
    public string Status { get; set; } = Codes.NoteHeld;

    /*--- 手形の券面 ---*/
    public string? DrawerName { get; set; }
    public string? PayerBankName { get; set; }
    public string? PayerBranchName { get; set; }

    /*--- 勘定 ---*/
    public string CustodyAccountCode { get; set; } = "";
    public string? CustodyAccountName { get; set; }
    public string? SettleAccountCode { get; set; }
    public DateTime? SettledDate { get; set; }

    /*--- どこから生まれたか ---*/
    public string? SourceType { get; set; }
    public int? SourceId { get; set; }

    public int? JournalId { get; set; }
    public string? JournalNo { get; set; }
    public string? Remarks { get; set; }

    public DateTime CreatedAt { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<NoteEvent> Events { get; set; } = new();
    public List<NoteApplication> Applications { get; set; } = new();

    /*--- 表示用 (保存しない) ---*/

    [JsonIgnore]
    public string KindName => Codes.NoteKindName(NoteKind);

    [JsonIgnore]
    public string InstrumentName => Codes.InstrumentName(InstrumentType);

    [JsonIgnore]
    public string StatusName => Codes.NoteStatusName(Status);

    /// <summary>受け取ったものか。</summary>
    [JsonIgnore]
    public bool IsReceivable => NoteKind == Codes.NoteReceivable;

    /// <summary>まだ手元にあり、動かせる状態か。</summary>
    [JsonIgnore]
    public bool IsOpen => Status == Codes.NoteHeld;

    /// <summary>期日を過ぎても決済されていない。</summary>
    [JsonIgnore]
    public bool IsOverdue => IsOpen && DueDate < DateTime.Today;

    /// <summary>期日までの日数。過ぎていれば負。</summary>
    [JsonIgnore]
    public int DaysToDue => (DueDate.Date - DateTime.Today).Days;

    /// <summary>振出日から期日までの日数 (サイト)。</summary>
    [JsonIgnore]
    public int SiteDays => (DueDate.Date - IssueDate.Date).Days;
}

/// <summary>
/// 証書に起きたこと。受取・振出から決済までを 1 行ずつ残す。
/// </summary>
public sealed class NoteEvent
{
    public int NoteEventId { get; set; }
    public int NoteId { get; set; }
    public int EventNo { get; set; }
    public string EventType { get; set; } = "";
    public DateTime EventDate { get; set; } = DateTime.Today;
    public decimal Amount { get; set; }

    /// <summary>割引料・ファクタリング手数料。</summary>
    public decimal FeeAmount { get; set; }

    public string? CounterPartnerCode { get; set; }
    public string? CounterPartnerName { get; set; }
    public string? BankAccountCode { get; set; }
    public string? BankAccountName { get; set; }

    /// <summary>ジャンプ後の期日。</summary>
    public DateTime? NewDueDate { get; set; }

    public int? JournalId { get; set; }
    public string? JournalNo { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? CreatedByName { get; set; }
    public string? Remarks { get; set; }

    [JsonIgnore]
    public string EventTypeName => Codes.NoteEventName(EventType);

    /// <summary>手数料を引いたあとの手取り。</summary>
    [JsonIgnore]
    public decimal NetAmount => Amount - FeeAmount;
}

/// <summary>
/// 証書と、請求書 / 債務 の消し込み。
/// 1 枚でまとめて複数の請求書を回収することがあるため、別に持つ。
/// </summary>
public sealed class NoteApplication
{
    public int NoteAppId { get; set; }
    public int NoteId { get; set; }
    public string TargetType { get; set; } = Codes.NoteTargetInvoice;
    public int TargetId { get; set; }
    public decimal AppliedAmount { get; set; }

    /*--- 表示用 ---*/
    public string? TargetNo { get; set; }
    public DateTime? TargetDueDate { get; set; }
    public string? TargetTitle { get; set; }

    [JsonIgnore]
    public bool IsInvoice => TargetType == Codes.NoteTargetInvoice;
}

/// <summary>証書の検索条件。</summary>
public sealed class NoteFilter
{
    public string? NoteKind { get; set; }
    public string? InstrumentType { get; set; }
    public string? Status { get; set; }
    public string? PartnerCode { get; set; }
    public DateTime? DueFrom { get; set; }
    public DateTime? DueTo { get; set; }
    public string? Keyword { get; set; }

    /// <summary>true なら、まだ手元にあるものだけを返す。</summary>
    public bool OpenOnly { get; set; }
}

/// <summary>
/// 消し込む相手 (請求書・債務) の 1 件。
/// 画面で「どれにいくら充てるか」を選ぶのに使う。
/// </summary>
public sealed class NoteTarget
{
    public string TargetType { get; set; } = Codes.NoteTargetInvoice;
    public int TargetId { get; set; }
    public string TargetNo { get; set; } = "";
    public string PartnerCode { get; set; } = "";
    public string? PartnerName { get; set; }
    public DateTime DueDate { get; set; }
    public decimal Amount { get; set; }
    public decimal SettledAmount { get; set; }
    public string? Title { get; set; }

    /// <summary>まだ消し込まれていない額。</summary>
    public decimal Outstanding => Amount - SettledAmount;
}
