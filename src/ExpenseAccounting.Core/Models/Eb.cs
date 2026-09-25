namespace ExpenseAccounting.Core.Models;

/*====================================================================
 * EB データ (銀行の入出金明細) の取り込み
 *
 * 会社口座に振り込まれた入金を読み込み、振込依頼人名から取引先を突き止めて
 * 入金明細として登録するための型。
 *
 * DB の CHECK 制約 (db/08_eb_schema.sql) と一致させること。
 *==================================================================*/

/// <summary>EB 取り込みのコード値。</summary>
public static class EbCodes
{
    /*--- ファイルの形 ---*/
    public const string FormatFixed = "FIXED";
    public const string FormatCsv = "CSV";
    public const string FormatTsv = "TSV";

    public static readonly string[] FileFormats = { FormatFixed, FormatCsv, FormatTsv };

    public static string FileFormatName(string f) => f switch
    {
        FormatFixed => "固定長",
        FormatCsv => "CSV",
        FormatTsv => "TSV (タブ区切り)",
        _ => f,
    };

    /*--- 桁の数え方 ---*/
    public const string UnitByte = "BYTE";
    public const string UnitChar = "CHAR";

    public static readonly string[] LengthUnits = { UnitByte, UnitChar };

    public static string LengthUnitName(string u) => u switch
    {
        UnitByte => "バイト",
        UnitChar => "文字",
        _ => u,
    };

    /*--- 行の種類 ---*/
    public const string RecordData = "DATA";
    public const string RecordHeader = "HEADER";

    public static readonly string[] RecordTypes = { RecordData, RecordHeader };

    public static string RecordTypeName(string r) => r switch
    {
        RecordData => "明細",
        RecordHeader => "ヘッダー",
        _ => r,
    };

    /*--- 項目の型 ---*/
    public const string TypeString = "STRING";
    public const string TypeKana = "KANA";
    public const string TypeNumber = "NUMBER";
    public const string TypeAmount = "AMOUNT";
    public const string TypeDate = "DATE";

    public static readonly string[] DataTypes = { TypeString, TypeKana, TypeNumber, TypeAmount, TypeDate };

    public static string DataTypeName(string t) => t switch
    {
        TypeString => "文字",
        TypeKana => "カナ",
        TypeNumber => "数値",
        TypeAmount => "金額",
        TypeDate => "日付",
        _ => t,
    };

    /*--- 突合の結果 ---*/
    public const string MatchAuto = "AUTO";
    public const string MatchConfirmed = "CONFIRMED";
    public const string MatchUnknown = "UNKNOWN";
    public const string MatchIgnored = "IGNORED";
    public const string MatchDone = "DONE";

    public static string MatchStatusName(string s) => s switch
    {
        MatchAuto => "自動一致",
        MatchConfirmed => "確定",
        MatchUnknown => "不明",
        MatchIgnored => "対象外",
        MatchDone => "入金済",
        _ => s,
    };

    /*--- 名義の出どころ ---*/
    public const string SourceManual = "MANUAL";
    public const string SourceLearned = "LEARNED";

    public static string SourceName(string s) => s switch
    {
        SourceManual => "手で登録",
        SourceLearned => "取込で学習",
        _ => s,
    };

    /*--- 取り込みの状態 ---*/
    public const string ImportImported = "IMPORTED";
    public const string ImportDone = "DONE";
    public const string ImportCanceled = "CANCELED";

    public static string ImportStatusName(string s) => s switch
    {
        ImportImported => "取込済",
        ImportDone => "処理済",
        ImportCanceled => "取消",
        _ => s,
    };

    /*================================================================
     * 取り込み先の論理項目
     *
     * ファイルの列や桁位置は銀行ごとに違うが、
     * 読み取ったあとの受け皿はここに挙げたものだけにする。
     *==============================================================*/

    public const string ValueDate = "VALUE_DATE";
    public const string StartDate = "START_DATE";
    public const string InOut = "INOUT";
    public const string Amount = "AMOUNT";
    public const string TranType = "TRAN_TYPE";
    public const string CheckNo = "CHECK_NO";
    public const string PayerName = "PAYER_NAME";
    public const string RemitBank = "REMIT_BANK";
    public const string RemitBranch = "REMIT_BRANCH";
    public const string Remarks = "REMARKS";
    public const string RefNo = "REF_NO";
    public const string EdiInfo = "EDI_INFO";

    /*--- 振込元の口座。CSV で付いてくる銀行がある ---*/
    public const string PayerBankCode = "PAYER_BANK_CODE";
    public const string PayerBranchCode = "PAYER_BRANCH_CODE";
    public const string PayerAccountNo = "PAYER_ACCOUNT_NO";

    public const string SelfBankCode = "SELF_BANK_CODE";
    public const string SelfBankName = "SELF_BANK_NAME";
    public const string SelfBranchCode = "SELF_BRANCH_CODE";
    public const string SelfBranchName = "SELF_BRANCH_NAME";
    public const string SelfAccountType = "SELF_ACCOUNT_TYPE";
    public const string SelfAccountNo = "SELF_ACCOUNT_NO";
    public const string SelfAccountName = "SELF_ACCOUNT_NAME";

    /// <summary>明細行に割り付けられる項目。</summary>
    public static readonly (string Key, string Name)[] DataTargets =
    {
        (ValueDate, "勘定日"),
        (StartDate, "起算日"),
        (InOut, "入払区分"),
        (Amount, "取引金額"),
        (TranType, "取引区分"),
        (CheckNo, "手形・小切手番号"),
        (PayerName, "振込依頼人名"),
        (RemitBank, "仕向銀行名"),
        (RemitBranch, "仕向店名"),
        (Remarks, "摘要"),
        (RefNo, "照会番号"),
        (EdiInfo, "EDI 情報"),
        (PayerBankCode, "振込元 銀行番号"),
        (PayerBranchCode, "振込元 支店番号"),
        (PayerAccountNo, "振込元 口座番号"),
    };

    /// <summary>ヘッダー行に割り付けられる項目 (自社の口座)。</summary>
    public static readonly (string Key, string Name)[] HeaderTargets =
    {
        (SelfBankCode, "銀行番号"),
        (SelfBankName, "銀行名"),
        (SelfBranchCode, "支店番号"),
        (SelfBranchName, "支店名"),
        (SelfAccountType, "預金種目"),
        (SelfAccountNo, "口座番号"),
        (SelfAccountName, "口座名義人"),
    };

    public static string TargetName(string key)
    {
        foreach (var (k, n) in DataTargets) if (k == key) return n;
        foreach (var (k, n) in HeaderTargets) if (k == key) return n;
        return key;
    }

    public static (string Key, string Name)[] TargetsFor(string recordType) =>
        recordType == RecordHeader ? HeaderTargets : DataTargets;
}

/*--------------------------------------------------------------------
 * 形式 (レイアウト)
 *------------------------------------------------------------------*/

/// <summary>取込形式の項目 1 つ。</summary>
public sealed class EbField
{
    public string FormatCode { get; set; } = "";
    public int FieldNo { get; set; }
    public string RecordType { get; set; } = EbCodes.RecordData;
    public string FieldName { get; set; } = "";
    public string TargetField { get; set; } = "";

    /// <summary>CSV : 0 起点の列位置。</summary>
    public int? ColumnIndex { get; set; }

    /// <summary>固定長 : 1 起点の開始位置。</summary>
    public int? StartPos { get; set; }
    public int? FieldLength { get; set; }

    public string DataType { get; set; } = EbCodes.TypeString;

    /// <summary>日付の書式。空なら形式の既定を使う。</summary>
    public string? FieldFormat { get; set; }

    public bool IsRequired { get; set; }
    public string? DefaultValue { get; set; }
    public int DisplayOrder { get; set; }

    public bool IsHeader => RecordType == EbCodes.RecordHeader;

    /// <summary>固定長での「次の桁」。位置の重なりを調べるのに使う。</summary>
    public int EndPos => (StartPos ?? 0) + (FieldLength ?? 0) - 1;

    public EbField Clone() => (EbField)MemberwiseClone();
}

/// <summary>銀行 1 つぶんの取込形式。</summary>
public sealed class EbFormat
{
    public string FormatCode { get; set; } = "";
    public string FormatName { get; set; } = "";
    public string? Description { get; set; }

    public string FileFormat { get; set; } = EbCodes.FormatFixed;
    public string FileEncoding { get; set; } = "SHIFT_JIS";
    public string? Delimiter { get; set; }
    public string? QuoteChar { get; set; }
    public string LengthUnit { get; set; } = EbCodes.UnitByte;
    public bool HasHeaderLine { get; set; }
    public int SkipLines { get; set; }
    public int SkipFooterLines { get; set; }

    /*--- 行の見分け方 ---*/
    public int? RecordTypePos { get; set; }
    public int? RecordTypeLen { get; set; }
    public string? DataRecordValue { get; set; }
    public string? HeaderRecordValue { get; set; }

    /*--- 値の読み方 ---*/
    public string DateFormat { get; set; } = "yyMMdd";
    public int CenturyPivot { get; set; } = 80;
    public string? DepositValue { get; set; } = "1";
    public string? WithdrawValue { get; set; } = "2";

    public string? DepositAccountCode { get; set; }

    public bool IsDefault { get; set; }
    public bool IsActive { get; set; } = true;

    public List<EbField> Fields { get; set; } = new();

    public bool IsFixedLength => FileFormat == EbCodes.FormatFixed;
    public bool IsByteLength => LengthUnit == EbCodes.UnitByte;

    public string EffectiveDelimiter =>
        !string.IsNullOrEmpty(Delimiter) ? Delimiter!
        : FileFormat == EbCodes.FormatTsv ? "\t" : ",";

    public char EffectiveQuote =>
        string.IsNullOrEmpty(QuoteChar) ? '"' : QuoteChar![0];

    /// <summary>レコード区分で行を見分けるか。空なら全部の行を明細とみなす。</summary>
    public bool UsesRecordType =>
        RecordTypePos is > 0 && RecordTypeLen is > 0 && !string.IsNullOrEmpty(DataRecordValue);

    public List<EbField> DataFields =>
        Fields.Where(f => !f.IsHeader).OrderBy(f => f.DisplayOrder).ThenBy(f => f.FieldNo).ToList();

    public List<EbField> HeaderFields =>
        Fields.Where(f => f.IsHeader).OrderBy(f => f.DisplayOrder).ThenBy(f => f.FieldNo).ToList();

    public EbFormat Clone() => new()
    {
        FormatCode = FormatCode,
        FormatName = FormatName,
        Description = Description,
        FileFormat = FileFormat,
        FileEncoding = FileEncoding,
        Delimiter = Delimiter,
        QuoteChar = QuoteChar,
        LengthUnit = LengthUnit,
        HasHeaderLine = HasHeaderLine,
        SkipLines = SkipLines,
        SkipFooterLines = SkipFooterLines,
        RecordTypePos = RecordTypePos,
        RecordTypeLen = RecordTypeLen,
        DataRecordValue = DataRecordValue,
        HeaderRecordValue = HeaderRecordValue,
        DateFormat = DateFormat,
        CenturyPivot = CenturyPivot,
        DepositValue = DepositValue,
        WithdrawValue = WithdrawValue,
        DepositAccountCode = DepositAccountCode,
        IsDefault = IsDefault,
        IsActive = IsActive,
        Fields = Fields.Select(f => f.Clone()).ToList(),
    };
}

/*--------------------------------------------------------------------
 * 取引先の入金元口座・名義
 *------------------------------------------------------------------*/

/// <summary>
/// 取引先が振り込んでくるときの名義。
/// <c>m_partner</c> の銀行欄は「こちらから払う先」なので、それとは別に持つ。
/// </summary>
public sealed class PartnerAccount
{
    public int AccountId { get; set; }
    public string PartnerCode { get; set; } = "";
    public string? PartnerName { get; set; }

    /// <summary>明細に出てくる振込依頼人名 (見たまま)。</summary>
    public string PayerName { get; set; } = "";

    /// <summary>突合に使う形 (半角カナ・法人格や空白を落としたもの)。</summary>
    public string NormalizedName { get; set; } = "";

    public string? BankCode { get; set; }
    public string? BranchCode { get; set; }
    public string? AccountType { get; set; }
    public string? AccountNo { get; set; }

    public string Source { get; set; } = EbCodes.SourceManual;
    public int MatchCount { get; set; }
    public DateTime? LastMatchedAt { get; set; }
    public bool IsActive { get; set; } = true;

    public string SourceName => EbCodes.SourceName(Source);

    public bool HasAccount => !string.IsNullOrWhiteSpace(AccountNo);

    public string AccountText =>
        HasAccount
            ? $"{BankCode}-{BranchCode} {(AccountType == "2" ? "当座" : "普通")} {AccountNo}"
            : "";
}

/*--------------------------------------------------------------------
 * 取り込み
 *------------------------------------------------------------------*/

/// <summary>取り込み 1 回ぶん。</summary>
public sealed class EbImport
{
    public int ImportId { get; set; }
    public string ImportNo { get; set; } = "";
    public string FormatCode { get; set; } = "";
    public string? FormatName { get; set; }
    public string FileName { get; set; } = "";
    public string? FileHash { get; set; }

    public string? SelfBankCode { get; set; }
    public string? SelfBankName { get; set; }
    public string? SelfBranchCode { get; set; }
    public string? SelfBranchName { get; set; }
    public string? SelfAccountType { get; set; }
    public string? SelfAccountNo { get; set; }
    public string? SelfAccountName { get; set; }

    public int TotalCount { get; set; }
    public decimal TotalAmount { get; set; }
    public string Status { get; set; } = EbCodes.ImportImported;
    public DateTime ImportedAt { get; set; }
    public int? ImportedByUserId { get; set; }
    public string? ImportedByName { get; set; }
    public string? Remarks { get; set; }

    public List<EbLine> Lines { get; set; } = new();

    public string StatusName => EbCodes.ImportStatusName(Status);

    public string SelfAccountText =>
        string.IsNullOrWhiteSpace(SelfAccountNo)
            ? ""
            : $"{SelfBankName} {SelfBranchName} {(SelfAccountType == "2" ? "当座" : "普通")} {SelfAccountNo}";

    /*--- 件数の内訳 (画面の見出しに出す) ---*/
    public int AutoCount { get; set; }
    public int ConfirmedCount { get; set; }
    public int UnknownCount { get; set; }
    public int IgnoredCount { get; set; }
    public int DoneCount { get; set; }
}

/// <summary>読み取った明細 1 行と、突合の結果。</summary>
public sealed class EbLine
{
    public int LineId { get; set; }
    public int ImportId { get; set; }
    public int LineNo { get; set; }
    public string? RawLine { get; set; }

    public DateTime? ValueDate { get; set; }
    public DateTime? StartDate { get; set; }
    public string? InOut { get; set; }
    public decimal Amount { get; set; }
    public string? TranType { get; set; }
    public string? PayerName { get; set; }
    public string? NormalizedName { get; set; }
    public string? RemitBankName { get; set; }
    public string? RemitBranchName { get; set; }

    /// <summary>振込元の口座。ファイルに入っていれば名義と併せて判定に使う。</summary>
    public string? PayerBankCode { get; set; }
    public string? PayerBranchCode { get; set; }
    public string? PayerAccountNo { get; set; }
    public string? Remarks { get; set; }
    public string? RefNo { get; set; }

    public string MatchStatus { get; set; } = EbCodes.MatchUnknown;
    public string? PartnerCode { get; set; }
    public string? PartnerName { get; set; }
    public int? MatchedAccountId { get; set; }
    public string? MatchReason { get; set; }
    public int? ReceiptId { get; set; }
    public string? ReceiptNo { get; set; }
    public DateTime? ConfirmedAt { get; set; }
    public int? ConfirmedByUserId { get; set; }

    /// <summary>
    /// 表示用の状態。
    /// 入金伝票を消すと結び付きだけが外れるので、
    /// 「入金済」のまま伝票が無い状態にならないよう、確定に戻して見せる。
    /// </summary>
    public string MatchStatusName =>
        MatchStatus == EbCodes.MatchDone && ReceiptId is null
            ? EbCodes.MatchStatusName(EbCodes.MatchConfirmed)
            : EbCodes.MatchStatusName(MatchStatus);

    /// <summary>
    /// 入金伝票をまだ作っていない、相手の決まった行。
    /// 一度作った伝票を消した行も、ここに戻ってくる (作り直せる)。
    /// </summary>
    public bool CanCreateReceipt =>
        ReceiptId is null
        && MatchStatus is EbCodes.MatchAuto or EbCodes.MatchConfirmed or EbCodes.MatchDone
        && !string.IsNullOrEmpty(PartnerCode)
        && Amount > 0m;

    public bool IsUnknown => MatchStatus == EbCodes.MatchUnknown;
}

/// <summary>不明な行に対して出す、取引先の候補。</summary>
public sealed class EbCandidate
{
    public string PartnerCode { get; set; } = "";
    public string PartnerName { get; set; } = "";

    /// <summary>似ている度合い (0〜100)。</summary>
    public int Score { get; set; }

    /// <summary>なぜ候補に挙がったか (画面にそのまま出す)。</summary>
    public string Reason { get; set; } = "";

    /// <summary>その取引先の未入金の請求書の残額合計。</summary>
    public decimal OpenAmount { get; set; }

    /// <summary>金額がぴったり合う請求書があるか。</summary>
    public bool AmountMatches { get; set; }

    /// <summary>照合のもとになった名義 (登録済みのもの)。</summary>
    public string? KnownName { get; set; }
}

/// <summary>取り込みの結果。画面に出す要約。</summary>
public sealed class EbImportResult
{
    public int ImportId { get; set; }
    public string ImportNo { get; set; } = "";
    public int TotalCount { get; set; }
    public int DepositCount { get; set; }
    public int SkippedCount { get; set; }
    public int AutoCount { get; set; }
    public int UnknownCount { get; set; }
    public decimal TotalAmount { get; set; }
    public List<string> Warnings { get; set; } = new();
}
