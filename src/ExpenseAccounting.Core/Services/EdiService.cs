using System.Text;
using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// EDI 連携。取引先とのファイル連携を、画面の設定だけで足せるようにした拡張枠。
///
///   設定 (m_edi_interface / m_edi_field)
///     ├ ファイル形式  : CSV / TSV / 固定長・文字コード・読み飛ばし行
///     ├ 取得方法      : フォルダ (実装済) / FTP・SFTP・HTTPS (拡張枠)
///     ├ レイアウト    : 列位置または開始位置+文字数 → 論理項目
///     └ スケジュール  : 手動 / 一定間隔 / 毎日
///
///   実行 : 取得 → 読込 → 取込 (転記) → 後処理 (移動/削除) → ログ → 失敗時に通知
///
/// 種別ごとの取込は <see cref="ImportPurchaseOrders"/> / <see cref="ImportOrderReceipts"/>
/// に分かれており、種別を足す場合はここに 1 メソッド追加して分岐に足す。
/// </summary>
public sealed class EdiService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;
    private readonly PurchaseOrderService _order;
    private readonly MailNotifier _mail;

    public EdiService(Database db, AuditService audit, MasterService master,
        PurchaseOrderService order, MailNotifier mail)
    {
        _db = db;
        _audit = audit;
        _master = master;
        _order = order;
        _mail = mail;
    }

    public MailNotifier Mail => _mail;

    /*================================================================
     * インターフェース定義の参照
     *==============================================================*/

    private const string InterfaceSelect = @"
SELECT i.InterfaceCode, i.InterfaceName, i.Description, i.Direction, i.DataType,
       i.PartnerCode, p.PartnerName, i.FileFormat, i.FileEncoding, i.Delimiter, i.QuoteChar,
       i.HasHeaderLine, i.SkipLines, i.SkipFooterLines,
       i.SourceType, i.SourcePath, i.FilePattern, i.AfterAction, i.ArchivePath,
       i.ScheduleType, i.IntervalMinutes, i.DailyTime, i.NextRunAt, i.RunningSince,
       i.AutoPost, i.AutoPlaceOrder, i.RunAsUserId, u.UserName AS RunAsUserName,
       i.NotifyEmail, i.NotifyOnSuccess, i.IsActive, i.DisplayOrder, i.LastRunAt, i.LastStatus
FROM dbo.m_edi_interface i
LEFT JOIN dbo.m_partner p ON p.PartnerCode = i.PartnerCode
INNER JOIN dbo.m_user u ON u.UserId = i.RunAsUserId";

    private static EdiInterface MapInterface(SqlDataReader r) => new()
    {
        InterfaceCode = Database.GetString(r, "InterfaceCode"),
        InterfaceName = Database.GetString(r, "InterfaceName"),
        Description = Database.GetStringOrNull(r, "Description"),
        Direction = Database.GetString(r, "Direction"),
        DataType = Database.GetString(r, "DataType"),
        PartnerCode = Database.GetStringOrNull(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        FileFormat = Database.GetString(r, "FileFormat"),
        FileEncoding = Database.GetString(r, "FileEncoding"),
        Delimiter = Database.GetStringOrNull(r, "Delimiter"),
        QuoteChar = Database.GetStringOrNull(r, "QuoteChar"),
        HasHeaderLine = Database.GetBool(r, "HasHeaderLine"),
        SkipLines = Database.GetInt(r, "SkipLines"),
        SkipFooterLines = Database.GetInt(r, "SkipFooterLines"),
        SourceType = Database.GetString(r, "SourceType"),
        SourcePath = Database.GetString(r, "SourcePath"),
        FilePattern = Database.GetString(r, "FilePattern"),
        AfterAction = Database.GetString(r, "AfterAction"),
        ArchivePath = Database.GetStringOrNull(r, "ArchivePath"),
        ScheduleType = Database.GetString(r, "ScheduleType"),
        IntervalMinutes = Database.GetIntOrNull(r, "IntervalMinutes"),
        DailyTime = r.IsDBNull(r.GetOrdinal("DailyTime")) ? null : (TimeSpan)r["DailyTime"],
        NextRunAt = Database.GetDateOrNull(r, "NextRunAt"),
        RunningSince = Database.GetDateOrNull(r, "RunningSince"),
        AutoPost = Database.GetBool(r, "AutoPost"),
        AutoPlaceOrder = Database.GetBool(r, "AutoPlaceOrder"),
        RunAsUserId = Database.GetInt(r, "RunAsUserId"),
        RunAsUserName = Database.GetStringOrNull(r, "RunAsUserName"),
        NotifyEmail = Database.GetStringOrNull(r, "NotifyEmail"),
        NotifyOnSuccess = Database.GetBool(r, "NotifyOnSuccess"),
        IsActive = Database.GetBool(r, "IsActive"),
        DisplayOrder = Database.GetInt(r, "DisplayOrder"),
        LastRunAt = Database.GetDateOrNull(r, "LastRunAt"),
        LastStatus = Database.GetStringOrNull(r, "LastStatus"),
    };

    public List<EdiInterface> ListInterfaces(bool activeOnly = false, bool withFields = false)
    {
        var list = _db.Query(InterfaceSelect + @"
WHERE (@ActiveOnly = 0 OR i.IsActive = 1)
ORDER BY i.DisplayOrder, i.InterfaceCode;", MapInterface, ("@ActiveOnly", activeOnly));

        if (withFields)
        {
            var fields = ListAllFields();
            foreach (var i in list)
                i.Fields = fields.Where(f => f.InterfaceCode == i.InterfaceCode).ToList();
        }
        return list;
    }

    public EdiInterface? GetInterface(string code, bool withFields = true)
    {
        var i = _db.QueryFirst(InterfaceSelect + " WHERE i.InterfaceCode = @C;", MapInterface, ("@C", code));
        if (i is null) return null;
        if (withFields) i.Fields = ListFields(code);
        return i;
    }

    private static EdiField MapField(SqlDataReader r) => new()
    {
        InterfaceCode = Database.GetString(r, "InterfaceCode"),
        FieldNo = Database.GetInt(r, "FieldNo"),
        FieldName = Database.GetString(r, "FieldName"),
        TargetField = Database.GetString(r, "TargetField"),
        ColumnIndex = Database.GetIntOrNull(r, "ColumnIndex"),
        StartPos = Database.GetIntOrNull(r, "StartPos"),
        FieldLength = Database.GetIntOrNull(r, "FieldLength"),
        DataType = Database.GetString(r, "DataType"),
        FieldFormat = Database.GetStringOrNull(r, "FieldFormat"),
        IsRequired = Database.GetBool(r, "IsRequired"),
        DefaultValue = Database.GetStringOrNull(r, "DefaultValue"),
        DisplayOrder = Database.GetInt(r, "DisplayOrder"),
    };

    private const string FieldSelect = @"
SELECT InterfaceCode, FieldNo, FieldName, TargetField, ColumnIndex, StartPos, FieldLength,
       DataType, FieldFormat, IsRequired, DefaultValue, DisplayOrder
FROM dbo.m_edi_field";

    public List<EdiField> ListFields(string interfaceCode) =>
        _db.Query(FieldSelect + " WHERE InterfaceCode = @C ORDER BY DisplayOrder, FieldNo;",
            MapField, ("@C", interfaceCode));

    public List<EdiField> ListAllFields() =>
        _db.Query(FieldSelect + " ORDER BY InterfaceCode, DisplayOrder, FieldNo;", MapField);

    /*================================================================
     * インターフェース定義の保存
     *==============================================================*/

    public List<ValidationIssue> Validate(EdiInterface def)
    {
        var issues = new List<ValidationIssue>();

        if (string.IsNullOrWhiteSpace(def.InterfaceCode))
            issues.Add(new ValidationIssue(true, "連携コード", "連携コードを入力してください。"));
        if (string.IsNullOrWhiteSpace(def.InterfaceName))
            issues.Add(new ValidationIssue(true, "連携名", "連携名を入力してください。"));
        if (string.IsNullOrWhiteSpace(def.SourcePath))
            issues.Add(new ValidationIssue(true, "取得元", "取得元のフォルダを指定してください。"));
        if (string.IsNullOrWhiteSpace(def.FilePattern))
            issues.Add(new ValidationIssue(true, "ファイル名", "対象のファイル名パターンを入力してください (例 *.csv)。"));

        if (def.AfterAction == EdiCodes.AfterMove && string.IsNullOrWhiteSpace(def.ArchivePath))
            issues.Add(new ValidationIssue(true, "処理済みフォルダ", "移動先のフォルダを指定してください。"));

        if (def.ScheduleType == EdiCodes.ScheduleInterval && (def.IntervalMinutes is null || def.IntervalMinutes < 1))
            issues.Add(new ValidationIssue(true, "実行間隔", "実行間隔 (分) を 1 以上で入力してください。"));
        if (def.ScheduleType == EdiCodes.ScheduleDaily && def.DailyTime is null)
            issues.Add(new ValidationIssue(true, "実行時刻", "実行時刻を入力してください。"));

        /*--- レイアウト ---*/
        if (def.Fields.Count == 0)
        {
            issues.Add(new ValidationIssue(true, "レイアウト", "ファイルレイアウトを 1 項目以上定義してください。"));
        }

        foreach (var f in def.Fields)
        {
            if (string.IsNullOrWhiteSpace(f.FieldName))
                issues.Add(new ValidationIssue(true, $"項目{f.FieldNo}", "項目名を入力してください。"));
            if (string.IsNullOrWhiteSpace(f.TargetField))
                issues.Add(new ValidationIssue(true, $"項目{f.FieldNo}", "取り込み先を選択してください。"));

            if (def.IsFixedLength)
            {
                if (f.StartPos is null or < 1 || f.FieldLength is null or < 1)
                    issues.Add(new ValidationIssue(true, $"項目{f.FieldNo}", "固定長では開始位置と文字数が必要です。"));
            }
            else if (f.ColumnIndex is null or < 0)
            {
                issues.Add(new ValidationIssue(true, $"項目{f.FieldNo}", "列位置を指定してください。"));
            }
        }

        var duplicated = def.Fields.GroupBy(f => f.TargetField, StringComparer.OrdinalIgnoreCase)
            .Where(g => !string.IsNullOrWhiteSpace(g.Key) && g.Count() > 1)
            .Select(g => g.Key).ToList();
        foreach (var d in duplicated)
            issues.Add(new ValidationIssue(true, "レイアウト", $"取り込み先 '{d}' が重複しています。"));

        /*--- 種別ごとの必須項目 ---*/
        var mapped = def.Fields.Select(f => f.TargetField).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var (field, name, required) in EdiCodes.Target.For(def.DataType))
        {
            if (required && !mapped.Contains(field))
                issues.Add(new ValidationIssue(true, "レイアウト", $"必須の取り込み先「{name}」が割り当てられていません。"));
        }

        /*--- 拡張枠 ---*/
        if (def.Unsupported() is { } reason)
            issues.Add(new ValidationIssue(false, "拡張枠", reason + " 設定は保存できます。"));

        if (!string.IsNullOrWhiteSpace(def.SourcePath) && !Directory.Exists(def.SourcePath)
            && def.SourceType == EdiCodes.SourceLocalFolder)
        {
            issues.Add(new ValidationIssue(false, "取得元", $"フォルダが見つかりません : {def.SourcePath}"));
        }

        return issues;
    }

    public void SaveInterface(User actor, EdiInterface def, bool isNew)
    {
        RequireAdmin(actor);

        var errors = Validate(def).Where(i => i.IsError).ToList();
        if (errors.Count > 0)
            throw new BusinessException(string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}")));

        _db.InTransaction((con, tx) =>
        {
            if (isNew)
            {
                var exists = Database.Scalar(con, tx,
                    "SELECT 1 FROM dbo.m_edi_interface WHERE InterfaceCode = @C;", ("@C", def.InterfaceCode));
                if (exists is not null)
                    throw new BusinessException($"連携コード '{def.InterfaceCode}' は既に登録されています。");

                Database.Execute(con, tx, @"
INSERT INTO dbo.m_edi_interface
 (InterfaceCode, InterfaceName, Description, Direction, DataType, PartnerCode,
  FileFormat, FileEncoding, Delimiter, QuoteChar, HasHeaderLine, SkipLines, SkipFooterLines,
  SourceType, SourcePath, FilePattern, AfterAction, ArchivePath,
  ScheduleType, IntervalMinutes, DailyTime, AutoPost, AutoPlaceOrder, RunAsUserId,
  NotifyEmail, NotifyOnSuccess, IsActive, DisplayOrder, UpdatedByUserId)
VALUES (@Code, @Name, @Desc, @Dir, @Type, @Partner,
        @Format, @Enc, @Delim, @Quote, @Header, @Skip, @SkipF,
        @Src, @Path, @Pattern, @After, @Archive,
        @Sched, @Interval, @Daily, @Post, @Place, @RunAs,
        @Notify, @NotifyOk, @Active, @Order, @By);", InterfaceParams(def, actor));

                AuditService.Log(con, tx, actor, "EDI_INTERFACE_CREATED", "EDI", def.InterfaceCode, def.InterfaceName);
            }
            else
            {
                Database.Execute(con, tx, @"
UPDATE dbo.m_edi_interface
SET InterfaceName = @Name, Description = @Desc, Direction = @Dir, DataType = @Type, PartnerCode = @Partner,
    FileFormat = @Format, FileEncoding = @Enc, Delimiter = @Delim, QuoteChar = @Quote,
    HasHeaderLine = @Header, SkipLines = @Skip, SkipFooterLines = @SkipF,
    SourceType = @Src, SourcePath = @Path, FilePattern = @Pattern, AfterAction = @After, ArchivePath = @Archive,
    ScheduleType = @Sched, IntervalMinutes = @Interval, DailyTime = @Daily,
    AutoPost = @Post, AutoPlaceOrder = @Place, RunAsUserId = @RunAs,
    NotifyEmail = @Notify, NotifyOnSuccess = @NotifyOk, IsActive = @Active, DisplayOrder = @Order,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @By
WHERE InterfaceCode = @Code;", InterfaceParams(def, actor));

                AuditService.Log(con, tx, actor, "EDI_INTERFACE_UPDATED", "EDI", def.InterfaceCode, def.InterfaceName);
            }

            Database.Execute(con, tx, "DELETE FROM dbo.m_edi_field WHERE InterfaceCode = @C;", ("@C", def.InterfaceCode));

            var no = 1;
            foreach (var f in def.Fields)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.m_edi_field
 (InterfaceCode, FieldNo, FieldName, TargetField, ColumnIndex, StartPos, FieldLength,
  DataType, FieldFormat, IsRequired, DefaultValue, DisplayOrder)
VALUES (@C, @No, @Name, @Target, @Col, @Start, @Len, @Type, @Format, @Req, @Default, @Order);",
                    ("@C", def.InterfaceCode), ("@No", no), ("@Name", f.FieldName), ("@Target", f.TargetField),
                    ("@Col", def.IsFixedLength ? null : f.ColumnIndex),
                    ("@Start", def.IsFixedLength ? f.StartPos : null),
                    ("@Len", def.IsFixedLength ? f.FieldLength : null),
                    ("@Type", f.DataType), ("@Format", f.FieldFormat), ("@Req", f.IsRequired),
                    ("@Default", f.DefaultValue), ("@Order", no));
                no++;
            }
        });
    }

    private static (string, object?)[] InterfaceParams(EdiInterface d, User actor) => new (string, object?)[]
    {
        ("@Code", d.InterfaceCode), ("@Name", d.InterfaceName), ("@Desc", d.Description),
        ("@Dir", d.Direction), ("@Type", d.DataType), ("@Partner", d.PartnerCode),
        ("@Format", d.FileFormat), ("@Enc", d.FileEncoding), ("@Delim", d.Delimiter), ("@Quote", d.QuoteChar),
        ("@Header", d.HasHeaderLine), ("@Skip", d.SkipLines), ("@SkipF", d.SkipFooterLines),
        ("@Src", d.SourceType), ("@Path", d.SourcePath), ("@Pattern", d.FilePattern),
        ("@After", d.AfterAction), ("@Archive", d.ArchivePath),
        ("@Sched", d.ScheduleType), ("@Interval", d.IntervalMinutes), ("@Daily", d.DailyTime),
        ("@Post", d.AutoPost), ("@Place", d.AutoPlaceOrder), ("@RunAs", d.RunAsUserId),
        ("@Notify", d.NotifyEmail), ("@NotifyOk", d.NotifyOnSuccess),
        ("@Active", d.IsActive), ("@Order", d.DisplayOrder), ("@By", actor.UserId),
    };

    public void DeleteInterface(User actor, string code)
    {
        RequireAdmin(actor);

        _db.InTransaction((con, tx) =>
        {
            var used = Database.Scalar(con, tx,
                "SELECT COUNT(*) FROM dbo.t_edi_job_log WHERE InterfaceCode = @C;", ("@C", code));
            if (Convert.ToInt32(used) > 0)
                throw new BusinessException("実行ログが残っているため削除できません。無効にしてください。");

            Database.Execute(con, tx, "DELETE FROM dbo.m_edi_field WHERE InterfaceCode = @C;", ("@C", code));
            Database.Execute(con, tx, "DELETE FROM dbo.m_edi_interface WHERE InterfaceCode = @C;", ("@C", code));

            AuditService.Log(con, tx, actor, "EDI_INTERFACE_DELETED", "EDI", code);
        });
    }

    /*================================================================
     * 実行
     *==============================================================*/

    /// <summary>
    /// スケジュールが来ているインターフェースを実行する。
    /// 複数のクライアントが同時に動いても二重処理にならないよう、DB 側で 1 件ずつ確保してから実行する。
    /// </summary>
    public List<EdiJobLog> RunDue(DateTime? now = null)
    {
        var results = new List<EdiJobLog>();
        var at = now ?? DateTime.Now;

        while (true)
        {
            var code = ClaimNext(at);
            if (code is null) break;

            var def = GetInterface(code);
            if (def is null) continue;

            results.Add(Execute(def, EdiCodes.TriggerSchedule, runBy: null));
        }

        return results;
    }

    /// <summary>実行対象を 1 件だけ確保する。確保できたら次回予定を先に進めておく。</summary>
    private string? ClaimNext(DateTime at)
    {
        // 30 分以上「実行中」のままのものは、異常終了したとみなして再度実行できるようにする
        return _db.QueryFirst(@"
UPDATE TOP (1) dbo.m_edi_interface
SET RunningSince = SYSDATETIME()
OUTPUT INSERTED.InterfaceCode
WHERE IsActive = 1
  AND Direction = N'INBOUND'
  AND ScheduleType <> N'MANUAL'
  AND (NextRunAt IS NULL OR NextRunAt <= @At)
  AND (RunningSince IS NULL OR RunningSince < DATEADD(MINUTE, -30, SYSDATETIME()));",
            r => r.GetString(0), ("@At", at));
    }

    /// <summary>1 件のインターフェースを手動で実行する。</summary>
    public EdiJobLog RunNow(User actor, string interfaceCode)
    {
        RequireOperator(actor);

        var def = GetInterface(interfaceCode)
            ?? throw new BusinessException($"連携 '{interfaceCode}' が見つかりません。");

        if (def.Unsupported() is { } reason)
            throw new BusinessException(reason);

        return Execute(def, EdiCodes.TriggerManual, actor);
    }

    /// <summary>取得 → 読込 → 取込 → 後処理 → ログ → 通知。</summary>
    private EdiJobLog Execute(EdiInterface def, string trigger, User? runBy)
    {
        var job = new EdiJobLog
        {
            InterfaceCode = def.InterfaceCode,
            InterfaceName = def.InterfaceName,
            TriggeredBy = trigger,
            StartedAt = DateTime.Now,
            Status = EdiCodes.StatusRunning,
            RunByUserId = runBy?.UserId,
            RunByName = runBy?.UserName,
        };

        job.JobLogId = Convert.ToInt32(_db.Scalar(@"
INSERT INTO dbo.t_edi_job_log (InterfaceCode, TriggeredBy, StartedAt, Status, RunByUserId)
OUTPUT INSERTED.JobLogId
VALUES (@C, @T, @S, @Status, @U);",
            ("@C", def.InterfaceCode), ("@T", trigger), ("@S", job.StartedAt),
            ("@Status", EdiCodes.StatusRunning), ("@U", runBy?.UserId)));

        var actor = runBy ?? _master.GetUser(def.RunAsUserId);

        try
        {
            // C# 版の不具合を修正: 以前はジョブログを「実行中」で入れたあと、ここで例外を投げて抜けていた。
            // ジョブが実行中のまま残り、連携も 30 分間「実行中」扱いで止まり、予定分のまとめ実行も中断していた。
            // 失敗として記録し、通知まで行う。
            if (actor is null)
                throw new BusinessException("実行する利用者が見つかりません。");

            if (def.Unsupported() is { } reason)
                throw new BusinessException(reason);

            var files = CollectFiles(def);
            job.FileCount = files.Count;

            if (files.Count == 0)
            {
                job.Status = EdiCodes.StatusSuccess;
                job.Message = "対象のファイルはありませんでした。";
            }
            else
            {
                foreach (var path in files)
                {
                    var fileLog = ProcessFile(def, actor, job.JobLogId, path);
                    job.Files.Add(fileLog);
                    job.RecordCount += fileLog.RecordCount;
                    job.SuccessCount += fileLog.SuccessCount;
                    job.ErrorCount += fileLog.ErrorCount;
                }

                job.Status = job.ErrorCount == 0
                    ? EdiCodes.StatusSuccess
                    : job.SuccessCount > 0 ? EdiCodes.StatusPartial : EdiCodes.StatusFailed;

                job.Message = $"{job.FileCount} ファイル / {job.RecordCount} 行 : 取込 {job.SuccessCount} 件, エラー {job.ErrorCount} 件";
            }
        }
        catch (Exception ex)
        {
            job.Status = EdiCodes.StatusFailed;
            job.Message = $"{ex.GetType().Name} : {ex.Message}";
        }

        job.FinishedAt = DateTime.Now;

        _db.Execute(@"
UPDATE dbo.t_edi_job_log
SET FinishedAt = @F, Status = @Status, FileCount = @FC, RecordCount = @RC,
    SuccessCount = @SC, ErrorCount = @EC, Message = @Msg
WHERE JobLogId = @Id;",
            ("@Id", job.JobLogId), ("@F", job.FinishedAt), ("@Status", job.Status),
            ("@FC", job.FileCount), ("@RC", job.RecordCount), ("@SC", job.SuccessCount),
            ("@EC", job.ErrorCount), ("@Msg", Shorten(job.Message, 1000)));

        _db.Execute(@"
UPDATE dbo.m_edi_interface
SET LastRunAt = @At, LastStatus = @Status, RunningSince = NULL, NextRunAt = @Next
WHERE InterfaceCode = @C;",
            ("@C", def.InterfaceCode), ("@At", job.FinishedAt), ("@Status", job.Status),
            ("@Next", CalculateNextRun(def, job.FinishedAt.Value)));

        _audit.Log(actor, "EDI_RUN", "EDI", def.InterfaceCode,
            $"{def.InterfaceName} : {EdiCodes.StatusName(job.Status)} / {job.Message}");

        Notify(def, job);

        return job;
    }

    /// <summary>次回の実行予定を求める。手動のみの場合は null。</summary>
    public static DateTime? CalculateNextRun(EdiInterface def, DateTime from)
    {
        switch (def.ScheduleType)
        {
            case EdiCodes.ScheduleInterval:
                var minutes = def.IntervalMinutes is > 0 ? def.IntervalMinutes.Value : 60;
                return from.AddMinutes(minutes);

            case EdiCodes.ScheduleDaily:
                if (def.DailyTime is not { } time) return from.Date.AddDays(1);
                var today = from.Date.Add(time);
                return today > from ? today : today.AddDays(1);

            default:
                return null;
        }
    }

    /*================================================================
     * 取得 (拡張枠 : 現在はフォルダのみ)
     *==============================================================*/

    private static List<string> CollectFiles(EdiInterface def)
    {
        if (def.SourceType != EdiCodes.SourceLocalFolder)
            throw new BusinessException($"取得方法 '{EdiCodes.SourceTypeName(def.SourceType)}' は未実装です。");

        if (!Directory.Exists(def.SourcePath))
            throw new BusinessException($"取得元のフォルダが見つかりません : {def.SourcePath}");

        return Directory.GetFiles(def.SourcePath, def.FilePattern, SearchOption.TopDirectoryOnly)
            .OrderBy(f => f, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    /*================================================================
     * ファイル 1 件の処理
     *==============================================================*/

    private EdiFileLog ProcessFile(EdiInterface def, User actor, int jobLogId, string path)
    {
        var info = new FileInfo(path);
        var log = new EdiFileLog
        {
            JobLogId = jobLogId,
            FileName = info.Name,
            FilePath = path,
            FileSize = info.Exists ? info.Length : 0,
            ProcessedAt = DateTime.Now,
            Status = EdiCodes.StatusSuccess,
        };

        try
        {
            log.Sha256 = EvidenceService.ComputeSha256(path);

            var records = EdiFileReader.Read(path, def);
            log.RecordCount = records.Count;

            var (success, errors) = def.DataType switch
            {
                EdiCodes.DataPurchaseOrder => ImportPurchaseOrders(def, actor, records),
                EdiCodes.DataOrderReceipt => ImportOrderReceipts(def, actor, records),
                _ => throw new BusinessException($"データ種別 '{def.DataType}' に対応する取込処理がありません。"),
            };

            log.SuccessCount = success;
            log.Errors = errors;
            log.ErrorCount = errors.Count;
            log.Status = errors.Count == 0
                ? EdiCodes.StatusSuccess
                : success > 0 ? EdiCodes.StatusPartial : EdiCodes.StatusFailed;
        }
        catch (Exception ex)
        {
            log.Status = EdiCodes.StatusFailed;
            log.Message = $"{ex.GetType().Name} : {ex.Message}";
            log.ErrorCount = Math.Max(1, log.ErrorCount);
        }

        // 取込に成功したファイルだけを移動・削除する (失敗したファイルは原因調査のため残す)
        if (log.Status != EdiCodes.StatusFailed)
        {
            try { log.ArchivedPath = AfterProcess(def, path); }
            catch (Exception ex) { log.Message = Join(log.Message, $"後処理に失敗 : {ex.Message}"); }
        }

        SaveFileLog(log);
        return log;
    }

    private static string? AfterProcess(EdiInterface def, string path)
    {
        switch (def.AfterAction)
        {
            case EdiCodes.AfterDelete:
                File.Delete(path);
                return null;

            case EdiCodes.AfterMove:
                var dir = def.ArchivePath!;
                Directory.CreateDirectory(dir);

                var name = Path.GetFileNameWithoutExtension(path);
                var ext = Path.GetExtension(path);
                var dest = Path.Combine(dir, $"{name}_{DateTime.Now:yyyyMMddHHmmss}{ext}");

                File.Move(path, dest, overwrite: true);
                return dest;

            default:
                return null;
        }
    }

    private void SaveFileLog(EdiFileLog log)
    {
        log.FileLogId = Convert.ToInt32(_db.Scalar(@"
INSERT INTO dbo.t_edi_file_log
 (JobLogId, FileName, FilePath, FileSize, Sha256, Status, RecordCount, SuccessCount, ErrorCount,
  ArchivedPath, Message, ProcessedAt)
OUTPUT INSERTED.FileLogId
VALUES (@Job, @Name, @Path, @Size, @Hash, @Status, @RC, @SC, @EC, @Archive, @Msg, @At);",
            ("@Job", log.JobLogId), ("@Name", Shorten(log.FileName, 260)), ("@Path", Shorten(log.FilePath, 500)),
            ("@Size", log.FileSize), ("@Hash", log.Sha256), ("@Status", log.Status),
            ("@RC", log.RecordCount), ("@SC", log.SuccessCount), ("@EC", log.ErrorCount),
            ("@Archive", Shorten(log.ArchivedPath, 500)), ("@Msg", Shorten(log.Message, 1000)),
            ("@At", log.ProcessedAt)));

        foreach (var e in log.Errors.Take(500))
        {
            _db.Execute(@"
INSERT INTO dbo.t_edi_error (FileLogId, [LineNo], FieldName, RawValue, Message)
VALUES (@F, @L, @Field, @Raw, @Msg);",
                ("@F", log.FileLogId), ("@L", e.LineNo), ("@Field", Shorten(e.FieldName, 60)),
                ("@Raw", Shorten(e.RawValue, 200)), ("@Msg", Shorten(e.Message, 500)!));
        }
    }

    /*================================================================
     * 取込 : 発注データ
     *==============================================================*/

    /// <summary>
    /// 発注データを取り込む。先方伝票番号 (EXTERNAL_NO) で行をまとめ、1 伝票 = 1 発注にする。
    /// 同じ取引先・同じ伝票番号が既に取り込まれている場合は読み飛ばす (再取込の防止)。
    /// </summary>
    private (int Success, List<EdiError> Errors) ImportPurchaseOrders(EdiInterface def, User actor, List<EdiRecord> records)
    {
        var errors = new List<EdiError>();
        var success = 0;

        var accounts = _master.ListAccounts(activeOnly: false, includeSummary: true)
            .ToDictionary(a => a.AccountCode, StringComparer.OrdinalIgnoreCase);
        var partners = _master.ListPartners(activeOnly: false)
            .ToDictionary(p => p.PartnerCode, StringComparer.OrdinalIgnoreCase);
        var depts = _master.ListDepartments(activeOnly: false, includeCommon: true)
            .ToDictionary(d => d.DeptCode, StringComparer.OrdinalIgnoreCase);
        var taxes = _master.ListTaxClasses(activeOnly: false)
            .ToDictionary(t => t.TaxCode, StringComparer.OrdinalIgnoreCase);

        var defaultAccount = _master.GetConfig("EDI_DEFAULT_ORDER_ACCOUNT", "6250");
        var defaultTax = "T10";

        // 行の変換に失敗したものは、その時点で除外する
        var usable = new List<EdiRecord>();
        foreach (var r in records)
        {
            if (r.HasError) { errors.AddRange(r.Errors); continue; }
            usable.Add(r);
        }

        foreach (var group in usable.GroupBy(r => r.Text(EdiCodes.Target.ExternalNo) ?? ""))
        {
            var externalNo = group.Key;
            var first = group.First();

            if (string.IsNullOrWhiteSpace(externalNo))
            {
                errors.Add(Error(first, EdiCodes.Target.ExternalNo, "先方伝票番号が空のため取り込めません。"));
                continue;
            }

            var partnerCode = first.Text(EdiCodes.Target.PartnerCode) ?? def.PartnerCode ?? "";
            if (!partners.TryGetValue(partnerCode, out var partner))
            {
                errors.Add(Error(first, EdiCodes.Target.PartnerCode, $"取引先コード '{partnerCode}' がマスタにありません。"));
                continue;
            }

            var already = _db.QueryFirst(
                "SELECT OrderNo FROM dbo.t_purchase_order WHERE PartnerCode = @P AND ExternalNo = @E;",
                r => r.GetString(0), ("@P", partner.PartnerCode), ("@E", externalNo));
            if (already is not null)
            {
                errors.Add(Error(first, EdiCodes.Target.ExternalNo,
                    $"伝票番号 '{externalNo}' は既に {already} として取り込まれています。"));
                continue;
            }

            var orderDate = first.Date(EdiCodes.Target.OrderDate);
            if (orderDate is null)
            {
                errors.Add(Error(first, EdiCodes.Target.OrderDate, "発注日を読み取れません。"));
                continue;
            }

            var deptCode = first.Text(EdiCodes.Target.DeptCode) ?? actor.DeptCode;
            if (!depts.ContainsKey(deptCode))
            {
                errors.Add(Error(first, EdiCodes.Target.DeptCode, $"部門コード '{deptCode}' がマスタにありません。"));
                continue;
            }

            var order = new PurchaseOrder
            {
                PartnerCode = partner.PartnerCode,
                DeptCode = deptCode,
                Title = first.Text(EdiCodes.Target.Title) ?? $"EDI 取込 {externalNo}",
                OrderDate = orderDate.Value,
                DeliveryDate = first.Date(EdiCodes.Target.DeliveryDate),
                DeliveryPlace = first.Text(EdiCodes.Target.DeliveryPlace),
                Remarks = Join(first.Text(EdiCodes.Target.Remarks), $"EDI 連携 {def.InterfaceCode} / 伝票 {externalNo}"),
                Status = Codes.PoDraft,
            };

            var lineError = false;
            foreach (var r in group)
            {
                var itemName = r.Text(EdiCodes.Target.ItemName);
                if (string.IsNullOrWhiteSpace(itemName))
                {
                    errors.Add(Error(r, EdiCodes.Target.ItemName, "品名が空です。"));
                    lineError = true;
                    continue;
                }

                var qty = r.Decimal(EdiCodes.Target.Quantity);
                if (qty <= 0m)
                {
                    errors.Add(Error(r, EdiCodes.Target.Quantity, "数量が 0 以下です。"));
                    lineError = true;
                    continue;
                }

                var accountCode = r.Text(EdiCodes.Target.AccountCode) ?? defaultAccount;
                if (!accounts.TryGetValue(accountCode, out var account) || account.IsControl)
                {
                    errors.Add(Error(r, EdiCodes.Target.AccountCode, $"計上科目 '{accountCode}' が使えません。"));
                    lineError = true;
                    continue;
                }

                var taxCode = r.Text(EdiCodes.Target.TaxCode) ?? defaultTax;
                if (!taxes.ContainsKey(taxCode))
                {
                    errors.Add(Error(r, EdiCodes.Target.TaxCode, $"税区分 '{taxCode}' がマスタにありません。"));
                    lineError = true;
                    continue;
                }

                order.Lines.Add(new PurchaseOrderLine
                {
                    ItemName = itemName,
                    Spec = r.Text(EdiCodes.Target.Spec),
                    Quantity = qty,
                    UnitName = r.Text(EdiCodes.Target.UnitName),
                    UnitPrice = r.Decimal(EdiCodes.Target.UnitPrice),
                    AccountCode = accountCode,
                    DeptCode = deptCode,
                    TaxCode = taxCode,
                });
            }

            if (lineError || order.Lines.Count == 0)
            {
                if (order.Lines.Count == 0)
                    errors.Add(Error(first, null, $"伝票 '{externalNo}' に有効な明細がありません。"));
                continue;
            }

            try
            {
                var orderId = _order.Save(actor, order);

                _db.Execute("UPDATE dbo.t_purchase_order SET ExternalNo = @E WHERE PurchaseOrderId = @Id;",
                    ("@E", externalNo), ("@Id", orderId));

                if (def.AutoPlaceOrder) _order.PlaceOrder(actor, orderId);

                success++;
            }
            catch (BusinessException ex)
            {
                errors.Add(Error(first, null, $"伝票 '{externalNo}' : {ex.Message}"));
            }
        }

        return (success, errors);
    }

    /*================================================================
     * 取込 : 検収データ
     *==============================================================*/

    /// <summary>検収データを取り込み、発注番号で特定した発注を検収する (仕訳と債務が発生する)。</summary>
    private (int Success, List<EdiError> Errors) ImportOrderReceipts(EdiInterface def, User actor, List<EdiRecord> records)
    {
        var errors = new List<EdiError>();
        var success = 0;

        foreach (var r in records)
        {
            if (r.HasError) { errors.AddRange(r.Errors); continue; }

            var orderNo = r.Text(EdiCodes.Target.OrderNo);
            if (string.IsNullOrWhiteSpace(orderNo))
            {
                errors.Add(Error(r, EdiCodes.Target.OrderNo, "発注番号が空です。"));
                continue;
            }

            var receivedDate = r.Date(EdiCodes.Target.ReceivedDate);
            if (receivedDate is null)
            {
                errors.Add(Error(r, EdiCodes.Target.ReceivedDate, "検収日を読み取れません。"));
                continue;
            }

            var found = _db.QueryFirst(
                "SELECT PurchaseOrderId, Status FROM dbo.t_purchase_order WHERE OrderNo = @No;",
                x => new { Id = x.GetInt32(0), Status = x.GetString(1) }, ("@No", orderNo));

            if (found is null)
            {
                errors.Add(Error(r, EdiCodes.Target.OrderNo, $"発注番号 '{orderNo}' が見つかりません。"));
                continue;
            }

            if (found.Status != Codes.PoOrdered)
            {
                errors.Add(Error(r, EdiCodes.Target.OrderNo,
                    $"{orderNo} : ステータスが「{Codes.OrderStatusName(found.Status)}」のため検収できません。"));
                continue;
            }

            try
            {
                _order.Receive(actor, found.Id, receivedDate.Value,
                    Join(r.Text(EdiCodes.Target.ReceiptNote), $"EDI 連携 {def.InterfaceCode} により検収"),
                    def.AutoPost);
                success++;
            }
            catch (BusinessException ex)
            {
                errors.Add(Error(r, null, $"{orderNo} : {ex.Message}"));
            }
        }

        return (success, errors);
    }

    /*================================================================
     * 失敗通知
     *==============================================================*/

    private void Notify(EdiInterface def, EdiJobLog job)
    {
        var shouldNotify = job.IsFailure || (def.NotifyOnSuccess && job.Status == EdiCodes.StatusSuccess);
        if (!shouldNotify) return;

        var addresses = def.NotifyAddresses.ToList();
        if (addresses.Count == 0) addresses = _mail.DefaultRecipients.ToList();

        var subject = $"[{EdiCodes.StatusName(job.Status)}] EDI 連携 {def.InterfaceName} ({def.InterfaceCode})";
        var body = BuildNotificationBody(def, job);

        var result = _mail.Send(addresses, subject, body);

        var status = result.Sent ? EdiCodes.NotifySent
            : result.ErrorMessage is null ? EdiCodes.NotifySkipped
            : addresses.Count == 0 || !_mail.IsConfigured ? EdiCodes.NotifySkipped
            : EdiCodes.NotifyFailed;

        _db.Execute(@"
INSERT INTO dbo.t_edi_notification (JobLogId, ToAddress, Subject, Body, Status, SentAt, ErrorMessage)
VALUES (@Job, @To, @Subject, @Body, @Status, @SentAt, @Err);",
            ("@Job", job.JobLogId), ("@To", Shorten(string.Join(", ", addresses), 400) ?? ""),
            ("@Subject", Shorten(subject, 200)!), ("@Body", body), ("@Status", status),
            ("@SentAt", result.Sent ? DateTime.Now : null), ("@Err", Shorten(result.ErrorMessage, 1000)));
    }

    /// <summary>通知メールの本文。エラーの中身が分かるように、先頭 20 件を並べる。</summary>
    public static string BuildNotificationBody(EdiInterface def, EdiJobLog job)
    {
        var sb = new StringBuilder();
        sb.AppendLine("EDI 連携の実行結果をお知らせします。");
        sb.AppendLine();
        sb.AppendLine($"連携        : {def.InterfaceName} ({def.InterfaceCode})");
        sb.AppendLine($"データ種別  : {def.DataTypeName}");
        sb.AppendLine($"取得元      : {def.SourcePath}\\{def.FilePattern}");
        sb.AppendLine($"実行の契機  : {job.TriggeredByName}");
        sb.AppendLine($"開始 / 終了 : {job.StartedAt:yyyy/MM/dd HH:mm:ss} 〜 {job.FinishedAt:yyyy/MM/dd HH:mm:ss}");
        sb.AppendLine($"結果        : {EdiCodes.StatusName(job.Status)}");
        sb.AppendLine($"件数        : ファイル {job.FileCount} / 行 {job.RecordCount} / 取込 {job.SuccessCount} / エラー {job.ErrorCount}");
        if (!string.IsNullOrWhiteSpace(job.Message))
            sb.AppendLine($"メッセージ  : {job.Message}");

        foreach (var file in job.Files)
        {
            sb.AppendLine();
            sb.AppendLine($"--- {file.FileName} ({EdiCodes.StatusName(file.Status)}) ---");
            sb.AppendLine($"  行 {file.RecordCount} / 取込 {file.SuccessCount} / エラー {file.ErrorCount}");
            if (!string.IsNullOrWhiteSpace(file.Message)) sb.AppendLine($"  {file.Message}");

            foreach (var e in file.Errors.Take(20))
                sb.AppendLine("  " + e);

            if (file.Errors.Count > 20)
                sb.AppendLine($"  ... 他 {file.Errors.Count - 20} 件 (詳細はアプリの EDI 実行ログを参照してください)");
        }

        sb.AppendLine();
        sb.AppendLine("※ このメールはシステムが自動送信しています。");
        return sb.ToString();
    }

    /*================================================================
     * 実行ログの参照
     *==============================================================*/

    private const string JobSelect = @"
SELECT j.JobLogId, j.InterfaceCode, i.InterfaceName, j.TriggeredBy, j.StartedAt, j.FinishedAt,
       j.Status, j.FileCount, j.RecordCount, j.SuccessCount, j.ErrorCount, j.Message,
       j.RunByUserId, u.UserName AS RunByName
FROM dbo.t_edi_job_log j
INNER JOIN dbo.m_edi_interface i ON i.InterfaceCode = j.InterfaceCode
LEFT JOIN dbo.m_user u ON u.UserId = j.RunByUserId";

    private static EdiJobLog MapJob(SqlDataReader r) => new()
    {
        JobLogId = Database.GetInt(r, "JobLogId"),
        InterfaceCode = Database.GetString(r, "InterfaceCode"),
        InterfaceName = Database.GetStringOrNull(r, "InterfaceName"),
        TriggeredBy = Database.GetString(r, "TriggeredBy"),
        StartedAt = Database.GetDate(r, "StartedAt"),
        FinishedAt = Database.GetDateOrNull(r, "FinishedAt"),
        Status = Database.GetString(r, "Status"),
        FileCount = Database.GetInt(r, "FileCount"),
        RecordCount = Database.GetInt(r, "RecordCount"),
        SuccessCount = Database.GetInt(r, "SuccessCount"),
        ErrorCount = Database.GetInt(r, "ErrorCount"),
        Message = Database.GetStringOrNull(r, "Message"),
        RunByUserId = Database.GetIntOrNull(r, "RunByUserId"),
        RunByName = Database.GetStringOrNull(r, "RunByName"),
    };

    public List<EdiJobLog> SearchJobs(EdiLogFilter f) => _db.Query(JobSelect + @"
WHERE (@From IS NULL OR j.StartedAt >= @From)
  AND (@To IS NULL OR j.StartedAt < DATEADD(DAY, 1, @To))
  AND (@Code IS NULL OR j.InterfaceCode = @Code)
  AND (@Status IS NULL OR j.Status = @Status)
  AND (@FailureOnly = 0 OR j.Status IN (N'FAILED', N'PARTIAL'))
ORDER BY j.StartedAt DESC, j.JobLogId DESC;",
        MapJob,
        ("@From", f.From?.Date), ("@To", f.To?.Date), ("@Code", f.InterfaceCode),
        ("@Status", f.Status), ("@FailureOnly", f.FailureOnly));

    public EdiJobLog? GetJob(int jobLogId)
    {
        var job = _db.QueryFirst(JobSelect + " WHERE j.JobLogId = @Id;", MapJob, ("@Id", jobLogId));
        if (job is null) return null;

        job.Files = _db.Query(@"
SELECT FileLogId, JobLogId, FileName, FilePath, FileSize, Sha256, Status,
       RecordCount, SuccessCount, ErrorCount, ArchivedPath, Message, ProcessedAt
FROM dbo.t_edi_file_log WHERE JobLogId = @Id ORDER BY FileLogId;", r => new EdiFileLog
        {
            FileLogId = Database.GetInt(r, "FileLogId"),
            JobLogId = Database.GetInt(r, "JobLogId"),
            FileName = Database.GetString(r, "FileName"),
            FilePath = Database.GetString(r, "FilePath"),
            FileSize = Database.GetLong(r, "FileSize"),
            Sha256 = Database.GetStringOrNull(r, "Sha256"),
            Status = Database.GetString(r, "Status"),
            RecordCount = Database.GetInt(r, "RecordCount"),
            SuccessCount = Database.GetInt(r, "SuccessCount"),
            ErrorCount = Database.GetInt(r, "ErrorCount"),
            ArchivedPath = Database.GetStringOrNull(r, "ArchivedPath"),
            Message = Database.GetStringOrNull(r, "Message"),
            ProcessedAt = Database.GetDate(r, "ProcessedAt"),
        }, ("@Id", jobLogId));

        foreach (var file in job.Files)
        {
            file.Errors = _db.Query(@"
SELECT EdiErrorId, FileLogId, [LineNo], FieldName, RawValue, Message
FROM dbo.t_edi_error WHERE FileLogId = @Id ORDER BY [LineNo], EdiErrorId;", r => new EdiError
            {
                EdiErrorId = Database.GetInt(r, "EdiErrorId"),
                FileLogId = Database.GetInt(r, "FileLogId"),
                LineNo = Database.GetInt(r, "LineNo"),
                FieldName = Database.GetStringOrNull(r, "FieldName"),
                RawValue = Database.GetStringOrNull(r, "RawValue"),
                Message = Database.GetString(r, "Message"),
            }, ("@Id", file.FileLogId));
        }

        return job;
    }

    public List<EdiNotification> ListNotifications(int jobLogId) => _db.Query(@"
SELECT NotificationId, JobLogId, ToAddress, Subject, Body, Status, SentAt, ErrorMessage, CreatedAt
FROM dbo.t_edi_notification WHERE JobLogId = @Id ORDER BY NotificationId;", r => new EdiNotification
    {
        NotificationId = Database.GetInt(r, "NotificationId"),
        JobLogId = Database.GetInt(r, "JobLogId"),
        ToAddress = Database.GetString(r, "ToAddress"),
        Subject = Database.GetString(r, "Subject"),
        Body = Database.GetString(r, "Body"),
        Status = Database.GetString(r, "Status"),
        SentAt = Database.GetDateOrNull(r, "SentAt"),
        ErrorMessage = Database.GetStringOrNull(r, "ErrorMessage"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
    }, ("@Id", jobLogId));

    /// <summary>通知の再送。設定を直したあとに送り直すために使う。</summary>
    public MailResult ResendNotification(User actor, int notificationId)
    {
        RequireOperator(actor);

        var n = _db.QueryFirst(@"
SELECT NotificationId, JobLogId, ToAddress, Subject, Body, Status, SentAt, ErrorMessage, CreatedAt
FROM dbo.t_edi_notification WHERE NotificationId = @Id;", r => new EdiNotification
        {
            NotificationId = Database.GetInt(r, "NotificationId"),
            JobLogId = Database.GetInt(r, "JobLogId"),
            ToAddress = Database.GetString(r, "ToAddress"),
            Subject = Database.GetString(r, "Subject"),
            Body = Database.GetString(r, "Body"),
            Status = Database.GetString(r, "Status"),
        }, ("@Id", notificationId))
            ?? throw new BusinessException("対象の通知が見つかりません。");

        var result = _mail.Send(MailNotifier.Split(n.ToAddress), n.Subject, n.Body);

        _db.Execute(@"
UPDATE dbo.t_edi_notification
SET Status = @Status, SentAt = @SentAt, ErrorMessage = @Err
WHERE NotificationId = @Id;",
            ("@Id", notificationId),
            ("@Status", result.Sent ? EdiCodes.NotifySent : EdiCodes.NotifyFailed),
            ("@SentAt", result.Sent ? DateTime.Now : null),
            ("@Err", Shorten(result.ErrorMessage, 1000)));

        _audit.Log(actor, "EDI_NOTIFICATION_RESENT", "EDI", notificationId.ToString(),
            result.Sent ? "送信成功" : result.ErrorMessage ?? "送信失敗");

        return result;
    }

    /*================================================================
     * 権限・ヘルパー
     *==============================================================*/

    /// <summary>連携の定義を変更できるのはシステム管理者だけ。</summary>
    private static void RequireAdmin(User actor)
    {
        if (!actor.IsAdmin)
            throw new BusinessException("EDI 連携の設定を変更する権限がありません。");
    }

    /// <summary>手動実行・再送は経理とシステム管理者。</summary>
    private static void RequireOperator(User actor)
    {
        if (!actor.IsAccountingStaff)
            throw new BusinessException("EDI 連携を実行する権限がありません。経理担当者に依頼してください。");
    }

    private static EdiError Error(EdiRecord record, string? field, string message) => new()
    {
        LineNo = record.LineNo,
        FieldName = field,
        RawValue = record.RawLine.Length <= 200 ? record.RawLine : record.RawLine[..200],
        Message = message,
    };

    private static string? Shorten(string? s, int max) =>
        s is null ? null : s.Length <= max ? s : s[..max];

    private static string Join(string? a, string b) =>
        string.IsNullOrWhiteSpace(a) ? b : $"{a} / {b}";
}
