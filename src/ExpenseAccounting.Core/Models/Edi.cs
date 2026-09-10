namespace ExpenseAccounting.Core.Models;

/// <summary>EDI 連携で使うコード値。実装済みのものと、拡張枠として用意したものを分けて持つ。</summary>
public static class EdiCodes
{
    /*--- 方向 ---*/
    public const string Inbound = "INBOUND";
    public const string Outbound = "OUTBOUND";

    /*--- データ種別 ---*/
    /// <summary>発注データを取り込んで発注を作る。</summary>
    public const string DataPurchaseOrder = "PURCHASE_ORDER";

    /// <summary>検収データを取り込んで、既存の発注を検収する (仕訳と債務が発生する)。</summary>
    public const string DataOrderReceipt = "ORDER_RECEIPT";

    /*--- ファイル形式 ---*/
    public const string FormatCsv = "CSV";
    public const string FormatTsv = "TSV";
    public const string FormatFixed = "FIXED";

    /*--- 文字コード ---*/
    public const string EncodingUtf8 = "UTF-8";
    public const string EncodingShiftJis = "SHIFT_JIS";

    /*--- 取得方法 ---*/
    /// <summary>ローカル / 共有フォルダ (実装済)。</summary>
    public const string SourceLocalFolder = "LOCAL_FOLDER";

    /// <summary>拡張枠 : 未実装。設定はできるが実行時に拒否する。</summary>
    public const string SourceFtp = "FTP";
    public const string SourceSftp = "SFTP";
    public const string SourceHttps = "HTTPS";

    /*--- 取得後の処理 ---*/
    public const string AfterMove = "MOVE";
    public const string AfterDelete = "DELETE";
    public const string AfterNone = "NONE";

    /*--- スケジュール ---*/
    public const string ScheduleManual = "MANUAL";
    public const string ScheduleInterval = "INTERVAL";
    public const string ScheduleDaily = "DAILY";

    /*--- 項目の型 ---*/
    public const string TypeString = "STRING";
    public const string TypeNumber = "NUMBER";
    public const string TypeAmount = "AMOUNT";
    public const string TypeDate = "DATE";

    /*--- 実行状態 ---*/
    public const string StatusRunning = "RUNNING";
    public const string StatusSuccess = "SUCCESS";
    public const string StatusPartial = "PARTIAL";
    public const string StatusFailed = "FAILED";

    /*--- 実行の契機 ---*/
    public const string TriggerSchedule = "SCHEDULE";
    public const string TriggerManual = "MANUAL";

    /*--- 通知の状態 ---*/
    public const string NotifySent = "SENT";
    public const string NotifyFailed = "FAILED";
    public const string NotifySkipped = "SKIPPED";

    /*================================================================
     * 取り込み先の論理項目 (レイアウトの TargetField)
     *==============================================================*/
    public static class Target
    {
        /*--- 共通 ---*/
        public const string ExternalNo = "EXTERNAL_NO";
        public const string PartnerCode = "PARTNER_CODE";
        public const string DeptCode = "DEPT_CODE";
        public const string Remarks = "REMARKS";

        /*--- 発注データ ---*/
        public const string OrderDate = "ORDER_DATE";
        public const string DeliveryDate = "DELIVERY_DATE";
        public const string DeliveryPlace = "DELIVERY_PLACE";
        public const string Title = "TITLE";
        public const string ItemName = "ITEM_NAME";
        public const string Spec = "SPEC";
        public const string Quantity = "QUANTITY";
        public const string UnitName = "UNIT_NAME";
        public const string UnitPrice = "UNIT_PRICE";
        public const string AccountCode = "ACCOUNT_CODE";
        public const string TaxCode = "TAX_CODE";

        /*--- 検収データ ---*/
        public const string OrderNo = "ORDER_NO";
        public const string ReceivedDate = "RECEIVED_DATE";
        public const string ReceiptNote = "RECEIPT_NOTE";

        /// <summary>データ種別ごとに使える論理項目 (必須のものを先頭に置く)。</summary>
        public static IReadOnlyList<(string Field, string Name, bool Required)> For(string dataType) => dataType switch
        {
            DataPurchaseOrder => new (string, string, bool)[]
            {
                (ExternalNo, "先方伝票番号 (行のまとめキー)", true),
                (PartnerCode, "取引先コード", true),
                (OrderDate, "発注日", true),
                (ItemName, "品名", true),
                (Quantity, "数量", true),
                (UnitPrice, "単価 (税込)", true),
                (Title, "件名", false),
                (DeptCode, "負担部門コード", false),
                (DeliveryDate, "納期", false),
                (DeliveryPlace, "納入場所", false),
                (Spec, "仕様・型番", false),
                (UnitName, "単位", false),
                (AccountCode, "計上科目コード", false),
                (TaxCode, "税区分コード", false),
                (Remarks, "備考", false),
            },
            DataOrderReceipt => new (string, string, bool)[]
            {
                (OrderNo, "発注番号 (当社)", true),
                (ReceivedDate, "検収日", true),
                (ReceiptNote, "検収メモ", false),
            },
            _ => Array.Empty<(string, string, bool)>(),
        };
    }

    /*================================================================
     * 表示名
     *==============================================================*/

    public static string DataTypeName(string s) => s switch
    {
        DataPurchaseOrder => "発注データの取込",
        DataOrderReceipt => "検収データの取込",
        _ => s,
    };

    public static string SourceTypeName(string s) => s switch
    {
        SourceLocalFolder => "フォルダ (ローカル / 共有)",
        SourceFtp => "FTP (未実装)",
        SourceSftp => "SFTP (未実装)",
        SourceHttps => "HTTPS (未実装)",
        _ => s,
    };

    public static string ScheduleTypeName(string s) => s switch
    {
        ScheduleManual => "手動のみ",
        ScheduleInterval => "一定間隔",
        ScheduleDaily => "毎日",
        _ => s,
    };

    public static string AfterActionName(string s) => s switch
    {
        AfterMove => "処理済みフォルダへ移動",
        AfterDelete => "削除",
        AfterNone => "そのまま残す",
        _ => s,
    };

    public static string StatusName(string s) => s switch
    {
        StatusRunning => "実行中",
        StatusSuccess => "成功",
        StatusPartial => "一部エラー",
        StatusFailed => "失敗",
        _ => s,
    };

    public static string NotifyStatusName(string s) => s switch
    {
        NotifySent => "送信済",
        NotifyFailed => "送信失敗",
        NotifySkipped => "未送信",
        _ => s,
    };

    /// <summary>この取得方法が実装済みか。未実装のものは設定できても実行時に拒否する。</summary>
    public static bool IsSourceImplemented(string sourceType) => sourceType == SourceLocalFolder;

    /// <summary>このデータ種別が実装済みか。</summary>
    public static bool IsDataTypeImplemented(string dataType) =>
        dataType is DataPurchaseOrder or DataOrderReceipt;
}

/// <summary>EDI 連携インターフェースの定義。</summary>
public sealed class EdiInterface
{
    public string InterfaceCode { get; set; } = "";
    public string InterfaceName { get; set; } = "";
    public string? Description { get; set; }
    public string Direction { get; set; } = EdiCodes.Inbound;
    public string DataType { get; set; } = EdiCodes.DataPurchaseOrder;
    public string? PartnerCode { get; set; }
    public string? PartnerName { get; set; }

    /*--- ファイル形式 ---*/
    public string FileFormat { get; set; } = EdiCodes.FormatCsv;
    public string FileEncoding { get; set; } = EdiCodes.EncodingUtf8;
    public string? Delimiter { get; set; }
    public string? QuoteChar { get; set; }
    public bool HasHeaderLine { get; set; } = true;
    public int SkipLines { get; set; }
    public int SkipFooterLines { get; set; }

    /*--- 取得方法 ---*/
    public string SourceType { get; set; } = EdiCodes.SourceLocalFolder;
    public string SourcePath { get; set; } = "";
    public string FilePattern { get; set; } = "*.csv";
    public string AfterAction { get; set; } = EdiCodes.AfterMove;
    public string? ArchivePath { get; set; }

    /*--- スケジュール ---*/
    public string ScheduleType { get; set; } = EdiCodes.ScheduleManual;
    public int? IntervalMinutes { get; set; }
    public TimeSpan? DailyTime { get; set; }
    public DateTime? NextRunAt { get; set; }
    public DateTime? RunningSince { get; set; }

    /*--- 取込後の処理 ---*/
    public bool AutoPost { get; set; }
    public bool AutoPlaceOrder { get; set; }
    public int RunAsUserId { get; set; }
    public string? RunAsUserName { get; set; }

    /*--- 通知 ---*/
    public string? NotifyEmail { get; set; }
    public bool NotifyOnSuccess { get; set; }

    public bool IsActive { get; set; } = true;
    public int DisplayOrder { get; set; }
    public DateTime? LastRunAt { get; set; }
    public string? LastStatus { get; set; }

    public List<EdiField> Fields { get; set; } = new();

    public string DataTypeName => EdiCodes.DataTypeName(DataType);
    public string SourceTypeName => EdiCodes.SourceTypeName(SourceType);
    public string ScheduleTypeName => EdiCodes.ScheduleTypeName(ScheduleType);
    public string LastStatusName => LastStatus is null ? "" : EdiCodes.StatusName(LastStatus);

    /// <summary>区切り文字 (TSV はタブ、CSV は既定でカンマ)。</summary>
    public char EffectiveDelimiter => FileFormat switch
    {
        EdiCodes.FormatTsv => '\t',
        _ => string.IsNullOrEmpty(Delimiter) ? ',' : Delimiter[0],
    };

    public char EffectiveQuote => string.IsNullOrEmpty(QuoteChar) ? '"' : QuoteChar[0];

    public bool IsFixedLength => FileFormat == EdiCodes.FormatFixed;

    public IEnumerable<string> NotifyAddresses =>
        (NotifyEmail ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    public string ScheduleText => ScheduleType switch
    {
        EdiCodes.ScheduleInterval => $"{IntervalMinutes} 分ごと",
        EdiCodes.ScheduleDaily => DailyTime is { } t ? $"毎日 {t:hh\\:mm}" : "毎日",
        _ => "手動のみ",
    };

    /// <summary>この設定で実際に実行できるか。できない場合は理由を返す。</summary>
    public string? Unsupported()
    {
        if (Direction != EdiCodes.Inbound)
            return "送信 (OUTBOUND) は拡張枠のため、まだ実行できません。";
        if (!EdiCodes.IsSourceImplemented(SourceType))
            return $"取得方法 '{EdiCodes.SourceTypeName(SourceType)}' は拡張枠のため、まだ実行できません。";
        if (!EdiCodes.IsDataTypeImplemented(DataType))
            return $"データ種別 '{DataType}' に対応する取込処理がありません。";
        return null;
    }

    public override string ToString() => $"{InterfaceCode} {InterfaceName}";
}

/// <summary>ファイルレイアウトの 1 項目。</summary>
public sealed class EdiField
{
    public string InterfaceCode { get; set; } = "";
    public int FieldNo { get; set; }
    public string FieldName { get; set; } = "";
    public string TargetField { get; set; } = "";

    /// <summary>CSV / TSV での列位置 (0 起点)。</summary>
    public int? ColumnIndex { get; set; }

    /// <summary>固定長での開始位置 (1 起点の文字数)。</summary>
    public int? StartPos { get; set; }

    /// <summary>固定長での文字数。</summary>
    public int? FieldLength { get; set; }

    public string DataType { get; set; } = EdiCodes.TypeString;
    public string? FieldFormat { get; set; }
    public bool IsRequired { get; set; }
    public string? DefaultValue { get; set; }
    public int DisplayOrder { get; set; }

    public string PositionText => ColumnIndex is { } c
        ? $"{c + 1} 列目"
        : StartPos is { } p && FieldLength is { } len ? $"{p} 文字目から {len} 文字" : "";

    public override string ToString() => $"{FieldName} → {TargetField}";
}

/// <summary>EDI 実行のジョブログ。</summary>
public sealed class EdiJobLog
{
    public int JobLogId { get; set; }
    public string InterfaceCode { get; set; } = "";
    public string? InterfaceName { get; set; }
    public string TriggeredBy { get; set; } = EdiCodes.TriggerManual;
    public DateTime StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string Status { get; set; } = EdiCodes.StatusRunning;
    public int FileCount { get; set; }
    public int RecordCount { get; set; }
    public int SuccessCount { get; set; }
    public int ErrorCount { get; set; }
    public string? Message { get; set; }
    public int? RunByUserId { get; set; }
    public string? RunByName { get; set; }

    public List<EdiFileLog> Files { get; set; } = new();

    public string StatusName => EdiCodes.StatusName(Status);
    public string TriggeredByName => TriggeredBy == EdiCodes.TriggerSchedule ? "スケジュール" : "手動";
    public bool IsFailure => Status is EdiCodes.StatusFailed or EdiCodes.StatusPartial;

    public string DurationText => FinishedAt is { } f
        ? $"{(f - StartedAt).TotalSeconds:0.0} 秒"
        : "";
}

/// <summary>取り込んだファイル 1 件分のログ。</summary>
public sealed class EdiFileLog
{
    public int FileLogId { get; set; }
    public int JobLogId { get; set; }
    public string FileName { get; set; } = "";
    public string FilePath { get; set; } = "";
    public long FileSize { get; set; }
    public string? Sha256 { get; set; }
    public string Status { get; set; } = EdiCodes.StatusSuccess;
    public int RecordCount { get; set; }
    public int SuccessCount { get; set; }
    public int ErrorCount { get; set; }
    public string? ArchivedPath { get; set; }
    public string? Message { get; set; }
    public DateTime ProcessedAt { get; set; }

    public List<EdiError> Errors { get; set; } = new();

    public string StatusName => EdiCodes.StatusName(Status);
}

/// <summary>明細レベルのエラー。</summary>
public sealed class EdiError
{
    public int EdiErrorId { get; set; }
    public int FileLogId { get; set; }
    public int LineNo { get; set; }
    public string? FieldName { get; set; }
    public string? RawValue { get; set; }
    public string Message { get; set; } = "";

    public override string ToString() =>
        $"{LineNo} 行目" + (FieldName is null ? "" : $" [{FieldName}]") + $" : {Message}";
}

/// <summary>失敗通知の記録。</summary>
public sealed class EdiNotification
{
    public int NotificationId { get; set; }
    public int JobLogId { get; set; }
    public string ToAddress { get; set; } = "";
    public string Subject { get; set; } = "";
    public string Body { get; set; } = "";
    public string Status { get; set; } = EdiCodes.NotifySkipped;
    public DateTime? SentAt { get; set; }
    public string? ErrorMessage { get; set; }
    public DateTime CreatedAt { get; set; }

    public string StatusName => EdiCodes.NotifyStatusName(Status);
}

/// <summary>EDI 実行ログの検索条件。</summary>
public sealed class EdiLogFilter
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? InterfaceCode { get; set; }
    public string? Status { get; set; }

    /// <summary>失敗と一部エラーだけに絞る。</summary>
    public bool FailureOnly { get; set; }
}
