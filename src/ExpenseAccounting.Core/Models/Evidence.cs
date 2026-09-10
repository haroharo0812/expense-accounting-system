namespace ExpenseAccounting.Core.Models;

public static class EvidenceSource
{
    public const string ExpenseRequest = "EXPENSE_REQUEST";
    public const string GeneralRequest = "GENERAL_REQUEST";
    public const string Quotation = "QUOTATION";
    public const string PurchaseOrder = "PURCHASE_ORDER";
    public const string Invoice = "INVOICE";
}

public static class EvidenceStorage
{
    /// <summary>証憑保管フォルダへ取り込む。</summary>
    public const string Copy = "COPY";

    /// <summary>元の場所のパスをそのまま登録する。</summary>
    public const string Link = "LINK";
}

/// <summary>証憑 (領収書・請求書・見積書などの添付ファイル)。</summary>
public sealed class Evidence
{
    public int EvidenceId { get; set; }
    public string SourceType { get; set; } = EvidenceSource.ExpenseRequest;
    public int SourceId { get; set; }

    /// <summary>経費明細に紐づく場合の明細番号。申請全体に付ける場合は null。</summary>
    public int? LineNo { get; set; }

    public string FileName { get; set; } = "";
    public string FilePath { get; set; } = "";
    public string FolderPath { get; set; } = "";
    public long FileSize { get; set; }
    public string Sha256 { get; set; } = "";
    public string StorageMode { get; set; } = EvidenceStorage.Copy;
    public bool IsFolderLocked { get; set; }
    public DateTime? LockedAt { get; set; }
    public string? Remarks { get; set; }
    public DateTime RegisteredAt { get; set; }
    public int RegisteredByUserId { get; set; }
    public string? RegisteredByName { get; set; }

    public string StorageModeName => StorageMode == EvidenceStorage.Copy ? "保管フォルダへ取込" : "元の場所を参照";

    public string SizeText => FileSize switch
    {
        < 1024 => $"{FileSize} B",
        < 1024 * 1024 => $"{FileSize / 1024.0:0.#} KB",
        _ => $"{FileSize / 1024.0 / 1024.0:0.##} MB",
    };

    public bool Exists => !string.IsNullOrEmpty(FilePath) && File.Exists(FilePath);
}

/// <summary>登録済み証憑の検証結果。</summary>
public sealed class EvidenceCheck
{
    public EvidenceCheck(Evidence evidence, bool exists, bool hashMatches, string message)
    {
        Evidence = evidence;
        FileExists = exists;
        HashMatches = hashMatches;
        Message = message;
    }

    public Evidence Evidence { get; }
    public bool FileExists { get; }
    public bool HashMatches { get; }
    public string Message { get; }

    public bool IsHealthy => FileExists && HashMatches;
}
