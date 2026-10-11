using System.Security.Cryptography;
using System.Text;
using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// EB データ (銀行の入出金明細) の取り込み。
///
/// 流れ
///   1. 形式 (レイアウト) を選んでファイルを読む         → t_eb_import / t_eb_line
///   2. 振込依頼人名から取引先を突き止める               → MatchStatus
///        ・名義 (と分かれば口座) が完全一致 → AUTO
///        ・一致しない                       → UNKNOWN
///   3. 不明な行は候補を出し、人が選んで確定する         → CONFIRMED
///        このとき名義を m_partner_account に覚える (次回から AUTO になる)
///   4. 相手の決まった行から入金伝票を作る               → t_receipt
///
/// 入金伝票の作成は既存の <see cref="ReceiptService"/> を通す。
/// 消込のルールを二重に持たないため。
/// </summary>
public sealed class EbImportService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;
    private readonly InvoiceService _invoice;
    private readonly ReceiptService _receipt;

    public EbImportService(Database db, AuditService audit, MasterService master,
                           InvoiceService invoice, ReceiptService receipt)
    {
        _db = db;
        _audit = audit;
        _master = master;
        _invoice = invoice;
        _receipt = receipt;
    }

    private static void RequireAccounting(User? actor)
    {
        if (actor is null || !actor.IsAccountingStaff)
            throw new BusinessException("この操作は経理または管理者だけが行えます。");
    }

    /*================================================================
     * 形式 (レイアウト)
     *==============================================================*/

    private const string FormatSelect = @"
SELECT FormatCode, FormatName, Description, FileFormat, FileEncoding, Delimiter, QuoteChar,
       LengthUnit, HasHeaderLine, SkipLines, SkipFooterLines,
       RecordTypePos, RecordTypeLen, DataRecordValue, HeaderRecordValue,
       DateFormat, CenturyPivot, DepositValue, WithdrawValue,
       DepositAccountCode, IsDefault, IsActive
FROM dbo.m_eb_format";

    private static EbFormat MapFormat(SqlDataReader r) => new()
    {
        FormatCode = Database.GetString(r, "FormatCode"),
        FormatName = Database.GetString(r, "FormatName"),
        Description = Database.GetStringOrNull(r, "Description"),
        FileFormat = Database.GetString(r, "FileFormat"),
        FileEncoding = Database.GetString(r, "FileEncoding"),
        Delimiter = Database.GetStringOrNull(r, "Delimiter"),
        QuoteChar = Database.GetStringOrNull(r, "QuoteChar"),
        LengthUnit = Database.GetString(r, "LengthUnit"),
        HasHeaderLine = Database.GetBool(r, "HasHeaderLine"),
        SkipLines = Database.GetInt(r, "SkipLines"),
        SkipFooterLines = Database.GetInt(r, "SkipFooterLines"),
        RecordTypePos = Database.GetIntOrNull(r, "RecordTypePos"),
        RecordTypeLen = Database.GetIntOrNull(r, "RecordTypeLen"),
        DataRecordValue = Database.GetStringOrNull(r, "DataRecordValue"),
        HeaderRecordValue = Database.GetStringOrNull(r, "HeaderRecordValue"),
        DateFormat = Database.GetString(r, "DateFormat"),
        CenturyPivot = Database.GetInt(r, "CenturyPivot"),
        DepositValue = Database.GetStringOrNull(r, "DepositValue"),
        WithdrawValue = Database.GetStringOrNull(r, "WithdrawValue"),
        DepositAccountCode = Database.GetStringOrNull(r, "DepositAccountCode"),
        IsDefault = Database.GetBool(r, "IsDefault"),
        IsActive = Database.GetBool(r, "IsActive"),
    };

    private static EbField MapField(SqlDataReader r) => new()
    {
        FormatCode = Database.GetString(r, "FormatCode"),
        FieldNo = Database.GetInt(r, "FieldNo"),
        RecordType = Database.GetString(r, "RecordType"),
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

    public List<EbFormat> ListFormats(bool activeOnly = true)
    {
        var list = _db.Query(FormatSelect + @"
WHERE (@ActiveOnly = 0 OR IsActive = 1)
ORDER BY CASE WHEN IsDefault = 1 THEN 0 ELSE 1 END, FormatName;",
            MapFormat, ("@ActiveOnly", activeOnly));

        foreach (var f in list) f.Fields = ListFields(f.FormatCode);
        return list;
    }

    public List<EbField> ListFields(string formatCode) => _db.Query(@"
SELECT FormatCode, FieldNo, RecordType, FieldName, TargetField, ColumnIndex, StartPos,
       FieldLength, DataType, FieldFormat, IsRequired, DefaultValue, DisplayOrder
FROM dbo.m_eb_field
WHERE FormatCode = @Code
ORDER BY RecordType DESC, DisplayOrder, FieldNo;", MapField, ("@Code", formatCode));

    public EbFormat? GetFormat(string formatCode)
    {
        var f = _db.QueryFirst(FormatSelect + " WHERE FormatCode = @Code;", MapFormat, ("@Code", formatCode));
        if (f is not null) f.Fields = ListFields(formatCode);
        return f;
    }

    /// <summary>既定の形式。無ければ最初のもの。</summary>
    public EbFormat? DefaultFormat() => ListFormats().FirstOrDefault();

    /// <summary>形式の入力チェック。画面にそのまま出せる形で返す。</summary>
    public List<ValidationIssue> ValidateFormat(EbFormat format)
    {
        var issues = new List<ValidationIssue>();

        void Error(string target, string message) =>
            issues.Add(new ValidationIssue(true, target, message));

        void Warn(string target, string message) =>
            issues.Add(new ValidationIssue(false, target, message));

        if (string.IsNullOrWhiteSpace(format.FormatCode)) Error("形式コード", "入力してください。");
        if (string.IsNullOrWhiteSpace(format.FormatName)) Error("形式名", "入力してください。");

        if (!EbCodes.FileFormats.Contains(format.FileFormat)) Error("ファイルの形", "不正な値です。");
        if (!EbCodes.LengthUnits.Contains(format.LengthUnit)) Error("桁の数え方", "不正な値です。");

        var data = format.DataFields;
        if (data.Count == 0) Error("項目", "明細の項目が 1 つもありません。");

        if (!data.Any(f => f.TargetField == EbCodes.Amount))
            Error("項目", "取引金額 (AMOUNT) の項目が要ります。");

        if (!data.Any(f => f.TargetField == EbCodes.ValueDate))
            Error("項目", "勘定日 (VALUE_DATE) の項目が要ります。");

        if (!data.Any(f => f.TargetField == EbCodes.PayerName))
            Warn("項目", "振込依頼人名 (PAYER_NAME) がありません。取引先の自動判定ができません。");

        if (!data.Any(f => f.TargetField == EbCodes.InOut))
            Warn("項目", "入払区分 (INOUT) がありません。すべての行を入金として扱います。");

        /*--- 同じ受け皿を 2 つの項目に割り付けない ---*/
        foreach (var group in format.Fields.GroupBy(f => (f.RecordType, f.TargetField)).Where(g => g.Count() > 1))
            Error("項目", $"{EbCodes.TargetName(group.Key.TargetField)} が {group.Count()} 回出てきます。");

        /*--- 位置の指定 ---*/
        foreach (var f in format.Fields)
        {
            if (format.IsFixedLength)
            {
                if (f.StartPos is null or <= 0 || f.FieldLength is null or <= 0)
                    Error(f.FieldName, "開始位置と長さを入れてください。");
            }
            else if (f.ColumnIndex is null or < 0)
            {
                Error(f.FieldName, "列の位置を入れてください。");
            }
        }

        /*--- 固定長は桁の重なりを見る。位置のずれは黙って間違った値を拾うので、必ず知らせる ---*/
        if (format.IsFixedLength)
        {
            foreach (var group in format.Fields.GroupBy(f => f.RecordType))
            {
                var sorted = group.Where(f => f.StartPos is > 0 && f.FieldLength is > 0)
                                  .OrderBy(f => f.StartPos).ToList();

                for (var i = 1; i < sorted.Count; i++)
                {
                    if (sorted[i].StartPos <= sorted[i - 1].EndPos)
                    {
                        Warn(sorted[i].FieldName,
                            $"{sorted[i - 1].FieldName} ({sorted[i - 1].StartPos}〜{sorted[i - 1].EndPos}) と桁が重なっています。");
                    }
                }
            }

            if (format.UsesRecordType && format.RecordTypePos is null or <= 0)
                Error("レコード区分", "位置を入れてください。");
        }

        return issues;
    }

    public void SaveFormat(User actor, EbFormat format)
    {
        RequireAccounting(actor);

        var errors = ValidateFormat(format).Where(i => i.IsError).ToList();
        if (errors.Count > 0)
            throw new BusinessException(string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}")));

        _db.InTransaction((con, tx) =>
        {
            var exists = Convert.ToInt32(Database.Scalar(con, tx,
                "SELECT COUNT(*) FROM dbo.m_eb_format WHERE FormatCode = @Code;",
                ("@Code", format.FormatCode))) > 0;

            var p = new (string, object?)[]
            {
                ("@Code", format.FormatCode),
                ("@Name", format.FormatName),
                ("@Desc", Blank(format.Description)),
                ("@Fmt", format.FileFormat),
                ("@Enc", format.FileEncoding),
                ("@Delim", Blank(format.Delimiter)),
                ("@Quote", Blank(format.QuoteChar)),
                ("@Unit", format.LengthUnit),
                ("@Head", format.HasHeaderLine),
                ("@Skip", format.SkipLines),
                ("@SkipF", format.SkipFooterLines),
                ("@RtPos", format.RecordTypePos),
                ("@RtLen", format.RecordTypeLen),
                ("@RtData", Blank(format.DataRecordValue)),
                ("@RtHead", Blank(format.HeaderRecordValue)),
                ("@DateFmt", format.DateFormat),
                ("@Pivot", format.CenturyPivot),
                ("@In", Blank(format.DepositValue)),
                ("@Out", Blank(format.WithdrawValue)),
                ("@Acc", Blank(format.DepositAccountCode)),
                ("@Def", format.IsDefault),
                ("@Active", format.IsActive),
            };

            if (exists)
            {
                Database.Execute(con, tx, @"
UPDATE dbo.m_eb_format
   SET FormatName = @Name, Description = @Desc, FileFormat = @Fmt, FileEncoding = @Enc,
       Delimiter = @Delim, QuoteChar = @Quote, LengthUnit = @Unit, HasHeaderLine = @Head,
       SkipLines = @Skip, SkipFooterLines = @SkipF,
       RecordTypePos = @RtPos, RecordTypeLen = @RtLen,
       DataRecordValue = @RtData, HeaderRecordValue = @RtHead,
       DateFormat = @DateFmt, CenturyPivot = @Pivot,
       DepositValue = @In, WithdrawValue = @Out, DepositAccountCode = @Acc,
       IsDefault = @Def, IsActive = @Active, UpdatedAt = SYSDATETIME()
 WHERE FormatCode = @Code;", p);
            }
            else
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.m_eb_format
 (FormatCode, FormatName, Description, FileFormat, FileEncoding, Delimiter, QuoteChar,
  LengthUnit, HasHeaderLine, SkipLines, SkipFooterLines,
  RecordTypePos, RecordTypeLen, DataRecordValue, HeaderRecordValue,
  DateFormat, CenturyPivot, DepositValue, WithdrawValue, DepositAccountCode, IsDefault, IsActive)
VALUES (@Code, @Name, @Desc, @Fmt, @Enc, @Delim, @Quote,
        @Unit, @Head, @Skip, @SkipF,
        @RtPos, @RtLen, @RtData, @RtHead,
        @DateFmt, @Pivot, @In, @Out, @Acc, @Def, @Active);", p);
            }

            if (format.IsDefault)
            {
                Database.Execute(con, tx,
                    "UPDATE dbo.m_eb_format SET IsDefault = 0 WHERE FormatCode <> @Code;",
                    ("@Code", format.FormatCode));
            }

            /* 項目は作り直す。数が減ることもあるため、消してから入れ直す */
            Database.Execute(con, tx, "DELETE FROM dbo.m_eb_field WHERE FormatCode = @Code;",
                ("@Code", format.FormatCode));

            var no = 0;
            foreach (var f in format.Fields)
            {
                no++;
                Database.Execute(con, tx, @"
INSERT INTO dbo.m_eb_field
 (FormatCode, FieldNo, RecordType, FieldName, TargetField, ColumnIndex, StartPos, FieldLength,
  DataType, FieldFormat, IsRequired, DefaultValue, DisplayOrder)
VALUES (@Code, @No, @Rec, @Name, @Target, @Col, @Start, @Len, @Type, @Format, @Req, @Default, @Order);",
                    ("@Code", format.FormatCode), ("@No", no), ("@Rec", f.RecordType),
                    ("@Name", f.FieldName), ("@Target", f.TargetField),
                    ("@Col", f.ColumnIndex), ("@Start", f.StartPos), ("@Len", f.FieldLength),
                    ("@Type", f.DataType), ("@Format", Blank(f.FieldFormat)),
                    ("@Req", f.IsRequired), ("@Default", Blank(f.DefaultValue)),
                    ("@Order", f.DisplayOrder == 0 ? no * 10 : f.DisplayOrder));
            }

            _audit.Log(actor, "EB_FORMAT_SAVE", "m_eb_format", format.FormatCode,
                $"{format.FormatName} / 項目 {format.Fields.Count}");
            return 0;
        });
    }

    public void DeleteFormat(User actor, string formatCode)
    {
        RequireAccounting(actor);

        var used = Convert.ToInt32(_db.Scalar(
            "SELECT COUNT(*) FROM dbo.t_eb_import WHERE FormatCode = @Code;", ("@Code", formatCode)));

        if (used > 0)
            throw new BusinessException($"この形式で取り込んだ記録が {used} 件あるため、削除できません。使わないなら「使用しない」にしてください。");

        _db.Execute("DELETE FROM dbo.m_eb_format WHERE FormatCode = @Code;", ("@Code", formatCode));
        _audit.Log(actor, "EB_FORMAT_DELETE", "m_eb_format", formatCode);
    }

    private static object? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /*================================================================
     * 取引先の名義 (m_partner_account)
     *==============================================================*/

    private const string AccountSelect = @"
SELECT a.AccountId, a.PartnerCode, p.PartnerName, a.PayerName, a.NormalizedName,
       a.BankCode, a.BranchCode, a.AccountType, a.AccountNo,
       a.Source, a.MatchCount, a.LastMatchedAt, a.IsActive
FROM dbo.m_partner_account a
JOIN dbo.m_partner p ON p.PartnerCode = a.PartnerCode";

    private static PartnerAccount MapAccount(SqlDataReader r) => new()
    {
        AccountId = Database.GetInt(r, "AccountId"),
        PartnerCode = Database.GetString(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        PayerName = Database.GetString(r, "PayerName"),
        NormalizedName = Database.GetString(r, "NormalizedName"),
        BankCode = Database.GetStringOrNull(r, "BankCode"),
        BranchCode = Database.GetStringOrNull(r, "BranchCode"),
        AccountType = Database.GetStringOrNull(r, "AccountType"),
        AccountNo = Database.GetStringOrNull(r, "AccountNo"),
        Source = Database.GetString(r, "Source"),
        MatchCount = Database.GetInt(r, "MatchCount"),
        LastMatchedAt = Database.GetDateOrNull(r, "LastMatchedAt"),
        IsActive = Database.GetBool(r, "IsActive"),
    };

    public List<PartnerAccount> ListAccounts(string? partnerCode = null, bool activeOnly = true) =>
        _db.Query(AccountSelect + @"
WHERE (@Partner IS NULL OR a.PartnerCode = @Partner)
  AND (@ActiveOnly = 0 OR a.IsActive = 1)
ORDER BY p.PartnerName, a.PayerName;",
            MapAccount, ("@Partner", Blank(partnerCode)), ("@ActiveOnly", activeOnly));

    public PartnerAccount? GetAccount(int accountId) =>
        _db.QueryFirst(AccountSelect + " WHERE a.AccountId = @Id;", MapAccount, ("@Id", accountId));

    /// <summary>
    /// 名義を登録する。正規化した形は必ずここで作る
    /// (画面から来た値をそのまま入れると、突合できない形のまま入りうるため)。
    /// </summary>
    public int SaveAccount(User actor, PartnerAccount account)
    {
        RequireAccounting(actor);

        if (string.IsNullOrWhiteSpace(account.PartnerCode))
            throw new BusinessException("取引先を選んでください。");

        if (string.IsNullOrWhiteSpace(account.PayerName))
            throw new BusinessException("振込依頼人名を入れてください。");

        var normalized = PayerNameMatcher.Normalize(account.PayerName);
        if (normalized.Length == 0)
            throw new BusinessException("振込依頼人名に、突き合わせに使える文字がありません。");

        /* 同じ名義を別の取引先が持っていないか。持っていると、どちらに付けるか決まらない */
        var conflict = _db.QueryFirst(AccountSelect + @"
WHERE a.NormalizedName = @Norm AND a.IsActive = 1 AND a.AccountId <> @Id
  AND (@AccountNo IS NULL OR a.AccountNo IS NULL OR a.AccountNo = @AccountNo);",
            MapAccount,
            ("@Norm", normalized), ("@Id", account.AccountId), ("@AccountNo", Blank(account.AccountNo)));

        if (conflict is not null && conflict.PartnerCode != account.PartnerCode)
        {
            throw new BusinessException(
                $"同じ名義が {conflict.PartnerCode} {conflict.PartnerName} に登録されています。"
                + "どちらの入金か決まらなくなるため、口座番号まで入れて区別してください。");
        }

        var p = new (string, object?)[]
        {
            ("@Id", account.AccountId),
            ("@Partner", account.PartnerCode),
            ("@Name", account.PayerName.Trim()),
            ("@Norm", normalized),
            ("@Bank", Blank(account.BankCode)),
            ("@Branch", Blank(account.BranchCode)),
            ("@Type", Blank(account.AccountType)),
            ("@No", Blank(account.AccountNo)),
            ("@Source", account.Source),
            ("@Active", account.IsActive),
            ("@User", actor.UserId),
        };

        if (account.AccountId == 0)
        {
            var id = Convert.ToInt32(_db.Scalar(@"
INSERT INTO dbo.m_partner_account
 (PartnerCode, PayerName, NormalizedName, BankCode, BranchCode, AccountType, AccountNo,
  Source, IsActive, CreatedByUserId)
OUTPUT INSERTED.AccountId
VALUES (@Partner, @Name, @Norm, @Bank, @Branch, @Type, @No, @Source, @Active, @User);", p));

            _audit.Log(actor, "EB_ACCOUNT_SAVE", "m_partner_account", id.ToString(),
                $"{account.PartnerCode} / {account.PayerName}");
            return id;
        }

        _db.Execute(@"
UPDATE dbo.m_partner_account
   SET PartnerCode = @Partner, PayerName = @Name, NormalizedName = @Norm,
       BankCode = @Bank, BranchCode = @Branch, AccountType = @Type, AccountNo = @No,
       Source = @Source, IsActive = @Active
 WHERE AccountId = @Id;", p);

        _audit.Log(actor, "EB_ACCOUNT_SAVE", "m_partner_account", account.AccountId.ToString(),
            $"{account.PartnerCode} / {account.PayerName}");

        return account.AccountId;
    }

    public void DeleteAccount(User actor, int accountId)
    {
        RequireAccounting(actor);

        /* 取り込んだ行から参照されている場合は、消さずに使用しないへ倒す */
        var used = Convert.ToInt32(_db.Scalar(
            "SELECT COUNT(*) FROM dbo.t_eb_line WHERE MatchedAccountId = @Id;", ("@Id", accountId)));

        if (used > 0)
        {
            _db.Execute("UPDATE dbo.m_partner_account SET IsActive = 0 WHERE AccountId = @Id;",
                ("@Id", accountId));
            _audit.Log(actor, "EB_ACCOUNT_DISABLE", "m_partner_account", accountId.ToString(),
                $"取込 {used} 件から参照されているため無効化");
            return;
        }

        _db.Execute("DELETE FROM dbo.m_partner_account WHERE AccountId = @Id;", ("@Id", accountId));
        _audit.Log(actor, "EB_ACCOUNT_DELETE", "m_partner_account", accountId.ToString());
    }

    /*================================================================
     * 取り込み
     *==============================================================*/

    /// <summary>読むだけ。取り込む前に中身を見せるために使う。</summary>
    public EbReadResult Preview(string path, EbFormat format) => EbFileReader.ReadFile(path, format);

    /// <summary>
    /// ファイルを取り込み、入金の行だけを残して突合まで行う。
    /// 出金・0 円・日付の読めない行は取り込まない (理由を Warnings に残す)。
    /// </summary>
    public EbImportResult Import(User actor, string path, string formatCode)
    {
        RequireAccounting(actor);

        var format = GetFormat(formatCode)
            ?? throw new BusinessException($"取込形式 {formatCode} が見つかりません。");

        if (!File.Exists(path)) throw new BusinessException($"ファイルが見つかりません。\n{path}");

        var hash = FileHash(path);
        var already = _db.QueryFirst(
            "SELECT ImportNo, ImportedAt FROM dbo.t_eb_import WHERE FileHash = @Hash AND Status <> @Canceled;",
            r => (No: Database.GetString(r, "ImportNo"), At: Database.GetDate(r, "ImportedAt")),
            ("@Hash", hash), ("@Canceled", EbCodes.ImportCanceled));

        if (already.No is not null)
        {
            throw new BusinessException(
                $"同じ内容のファイルが {already.At:yyyy/MM/dd HH:mm} に {already.No} で取り込まれています。");
        }

        var read = EbFileReader.ReadFile(path, format);
        var result = new EbImportResult { TotalCount = read.Records.Count, SkippedCount = read.SkippedCount };
        result.Warnings.AddRange(read.Warnings);

        /* 取り込む行を選ぶ。ここで落としたものは、あとから見えないので必ず理由を残す */
        var deposits = new List<EbRecord>();
        foreach (var rec in read.Records)
        {
            foreach (var e in rec.Errors) result.Warnings.Add($"{rec.LineNo} 行目 : {e}");

            if (!IsDeposit(rec, format))
            {
                result.SkippedCount++;
                continue;
            }

            var amount = rec.Money(EbCodes.Amount);
            if (amount <= 0m)
            {
                result.Warnings.Add($"{rec.LineNo} 行目 : 金額が 0 のため取り込みません。");
                result.SkippedCount++;
                continue;
            }

            // C# 版の不具合を修正: 説明では「日付の読めない行は取り込まない」としているが、取り込んでいた。
            // 勘定日の無い入金は、入金伝票を作るときに今日の日付で計上されてしまう。理由を残して読み飛ばす。
            if (rec.Date(EbCodes.ValueDate) is null)
            {
                result.Warnings.Add($"{rec.LineNo} 行目 : 勘定日を読めないため取り込みません。");
                result.SkippedCount++;
                continue;
            }

            deposits.Add(rec);
        }

        result.DepositCount = deposits.Count;
        if (deposits.Count == 0)
            throw new BusinessException("取り込める入金の行がありませんでした。形式の設定を確認してください。");

        var accounts = ListAccounts();

        var importId = _db.InTransaction((con, tx) =>
        {
            var no = NumberGenerator.NextByPrefix(con, tx, "EB", DateTime.Today);

            var id = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_eb_import
 (ImportNo, FormatCode, FileName, FileHash,
  SelfBankCode, SelfBankName, SelfBranchCode, SelfBranchName,
  SelfAccountType, SelfAccountNo, SelfAccountName,
  TotalCount, TotalAmount, Status, ImportedByUserId)
OUTPUT INSERTED.ImportId
VALUES (@No, @Format, @File, @Hash,
        @BankCode, @BankName, @BranchCode, @BranchName,
        @AccType, @AccNo, @AccName,
        @Count, @Amount, @Status, @User);",
                ("@No", no), ("@Format", format.FormatCode),
                ("@File", Path.GetFileName(path)), ("@Hash", hash),
                ("@BankCode", read.Header?.Text(EbCodes.SelfBankCode)),
                ("@BankName", read.Header?.Text(EbCodes.SelfBankName)),
                ("@BranchCode", read.Header?.Text(EbCodes.SelfBranchCode)),
                ("@BranchName", read.Header?.Text(EbCodes.SelfBranchName)),
                ("@AccType", read.Header?.Text(EbCodes.SelfAccountType)),
                ("@AccNo", read.Header?.Text(EbCodes.SelfAccountNo)),
                ("@AccName", read.Header?.Text(EbCodes.SelfAccountName)),
                ("@Count", deposits.Count),
                ("@Amount", deposits.Sum(r => r.Money(EbCodes.Amount))),
                ("@Status", EbCodes.ImportImported),
                ("@User", actor.UserId)));

            foreach (var rec in deposits)
            {
                var line = ToLine(rec);
                var match = Match(line, accounts);

                Database.Execute(con, tx, @"
INSERT INTO dbo.t_eb_line
 (ImportId, [LineNo], RawLine, ValueDate, StartDate, InOut, Amount, TranType,
  PayerName, NormalizedName, RemitBankName, RemitBranchName, Remarks, RefNo,
  PayerBankCode, PayerBranchCode, PayerAccountNo,
  MatchStatus, PartnerCode, MatchedAccountId, MatchReason)
VALUES (@Import, @LineNo, @Raw, @ValueDate, @StartDate, @InOut, @Amount, @TranType,
        @Payer, @Norm, @Bank, @Branch, @Remarks, @Ref,
        @PBank, @PBranch, @PAcc,
        @Status, @Partner, @AccountId, @Reason);",
                    ("@Import", id), ("@LineNo", line.LineNo),
                    ("@Raw", Cut(rec.RawLine, 500)),
                    ("@ValueDate", line.ValueDate), ("@StartDate", line.StartDate),
                    ("@InOut", line.InOut), ("@Amount", line.Amount), ("@TranType", line.TranType),
                    ("@Payer", Cut(line.PayerName, 80)), ("@Norm", Cut(line.NormalizedName, 80)),
                    ("@Bank", Cut(line.RemitBankName, 40)), ("@Branch", Cut(line.RemitBranchName, 40)),
                    ("@Remarks", Cut(line.Remarks, 200)), ("@Ref", Cut(line.RefNo, 30)),
                    ("@PBank", Cut(line.PayerBankCode, 4)), ("@PBranch", Cut(line.PayerBranchCode, 3)),
                    ("@PAcc", Cut(line.PayerAccountNo, 10)),
                    ("@Status", match.Status), ("@Partner", match.PartnerCode),
                    ("@AccountId", match.AccountId), ("@Reason", Cut(match.Reason, 200)));

                if (match.Status == EbCodes.MatchAuto)
                {
                    result.AutoCount++;
                    Database.Execute(con, tx, @"
UPDATE dbo.m_partner_account
   SET MatchCount = MatchCount + 1, LastMatchedAt = SYSDATETIME()
 WHERE AccountId = @Id;", ("@Id", match.AccountId));
                }
                else
                {
                    result.UnknownCount++;
                }
            }

            result.ImportId = id;
            result.ImportNo = no;
            result.TotalAmount = deposits.Sum(r => r.Money(EbCodes.Amount));

            _audit.Log(actor, "EB_IMPORT", "t_eb_import", id.ToString(),
                $"{Path.GetFileName(path)} / {deposits.Count} 件 / 自動一致 {result.AutoCount}");

            return id;
        });

        result.ImportId = importId;
        return result;
    }

    /// <summary>入金の行か。入払区分が無い形式なら、すべて入金として扱う。</summary>
    private static bool IsDeposit(EbRecord rec, EbFormat format)
    {
        var value = rec.Text(EbCodes.InOut);
        if (string.IsNullOrEmpty(value)) return true;
        if (string.IsNullOrEmpty(format.DepositValue)) return true;

        return string.Equals(value, format.DepositValue, StringComparison.OrdinalIgnoreCase);
    }

    private static EbLine ToLine(EbRecord rec)
    {
        var payer = rec.Text(EbCodes.PayerName);

        return new EbLine
        {
            LineNo = rec.LineNo,
            RawLine = rec.RawLine,
            ValueDate = rec.Date(EbCodes.ValueDate),
            StartDate = rec.Date(EbCodes.StartDate),
            InOut = rec.Text(EbCodes.InOut),
            Amount = rec.Money(EbCodes.Amount),
            TranType = rec.Text(EbCodes.TranType),
            PayerName = payer,
            NormalizedName = PayerNameMatcher.Normalize(payer),
            RemitBankName = rec.Text(EbCodes.RemitBank),
            RemitBranchName = rec.Text(EbCodes.RemitBranch),
            Remarks = rec.Text(EbCodes.Remarks),
            RefNo = rec.Text(EbCodes.RefNo),
            PayerBankCode = rec.Text(EbCodes.PayerBankCode),
            PayerBranchCode = rec.Text(EbCodes.PayerBranchCode),
            PayerAccountNo = rec.Text(EbCodes.PayerAccountNo),
        };
    }

    private static string? Cut(string? s, int length) =>
        string.IsNullOrEmpty(s) ? null : (s.Length > length ? s[..length] : s);

    /*================================================================
     * 突合
     *==============================================================*/

    /// <summary>突合の結果。</summary>
    public readonly record struct MatchResult(string Status, string? PartnerCode, int? AccountId, string? Reason);

    /// <summary>
    /// 1 行を、登録済みの名義と突き合わせる。
    ///
    ///   ・口座 (銀行・支店・口座番号) と名義が完全一致 → 自動で確定
    ///   ・名義が完全一致し、その名義を持つ取引先が 1 つだけ → 自動で確定
    ///   ・名義が完全一致するが取引先が 2 つ以上 → 不明 (どちらか決められない)
    ///   ・それ以外 → 不明
    /// </summary>
    public static MatchResult Match(EbLine line, List<PartnerAccount> accounts)
    {
        var normalized = line.NormalizedName ?? "";
        if (normalized.Length == 0)
            return new MatchResult(EbCodes.MatchUnknown, null, null, "振込依頼人名がありません。");

        var sameName = accounts.Where(a => a.IsActive && a.NormalizedName == normalized).ToList();

        if (sameName.Count == 0)
            return new MatchResult(EbCodes.MatchUnknown, null, null, "登録されている名義と一致しません。");

        /*--- 口座まで一致するものがあれば、それが最も確か ---*/
        if (!string.IsNullOrEmpty(line.PayerAccountNo))
        {
            var byAccount = sameName.Where(a =>
                    Same(a.AccountNo, line.PayerAccountNo)
                    && (string.IsNullOrEmpty(a.BankCode) || Same(a.BankCode, line.PayerBankCode))
                    && (string.IsNullOrEmpty(a.BranchCode) || Same(a.BranchCode, line.PayerBranchCode)))
                .ToList();

            if (byAccount.Count == 1)
            {
                return new MatchResult(EbCodes.MatchAuto, byAccount[0].PartnerCode, byAccount[0].AccountId,
                    "口座と名義が一致しました。");
            }
        }

        var partners = sameName.Select(a => a.PartnerCode).Distinct(StringComparer.Ordinal).ToList();

        if (partners.Count == 1)
        {
            var hit = sameName[0];
            return new MatchResult(EbCodes.MatchAuto, hit.PartnerCode, hit.AccountId,
                $"名義が一致しました ({hit.PayerName})。");
        }

        return new MatchResult(EbCodes.MatchUnknown, null, null,
            $"同じ名義が {partners.Count} 社に登録されているため、決められません。");
    }

    private static bool Same(string? a, string? b) =>
        !string.IsNullOrEmpty(a) && !string.IsNullOrEmpty(b)
        && string.Equals(a.TrimStart('0'), b.TrimStart('0'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// 不明な行に対して、取引先の候補を出す。
    ///
    /// 見るのは 3 つ。
    ///   ・登録済みの名義との似ている度合い (過去に覚えたもの)
    ///   ・取引先名・カナとの似ている度合い (まだ覚えていない相手)
    ///   ・未入金の請求書。金額がぴったり合えば強く推す
    /// </summary>
    public List<EbCandidate> Candidates(EbLine line, int max = 10)
    {
        var minScore = ConfigInt("EB_CANDIDATE_MIN_SCORE", 40);
        var normalized = line.NormalizedName ?? "";

        var best = new Dictionary<string, EbCandidate>(StringComparer.Ordinal);

        void Consider(string partnerCode, string partnerName, int score, string reason, string? knownName)
        {
            if (score <= 0) return;

            if (best.TryGetValue(partnerCode, out var exist))
            {
                if (score <= exist.Score) return;
                exist.Score = score;
                exist.Reason = reason;
                exist.KnownName = knownName;
                return;
            }

            best[partnerCode] = new EbCandidate
            {
                PartnerCode = partnerCode,
                PartnerName = partnerName,
                Score = score,
                Reason = reason,
                KnownName = knownName,
            };
        }

        /*--- 1. 登録済みの名義 ---*/
        foreach (var a in ListAccounts())
        {
            var score = PayerNameMatcher.Similarity(normalized, a.NormalizedName);
            if (score >= minScore)
                Consider(a.PartnerCode, a.PartnerName ?? a.PartnerCode, score,
                    $"登録済みの名義に似ています ({a.PayerName})", a.PayerName);
        }

        /*--- 2. 取引先名・カナ ---*/
        /* 効くのは実質<b>カナ</b>のほう。銀行の明細はカナしか入らないので、
           漢字の取引先名は正規化すると空になり、何とも一致しない。
           取引先名も見るのは、社名がカナや英字で登録されている場合のため。 */
        foreach (var p in _master.ListPartners())
        {
            var byName = PayerNameMatcher.Similarity(normalized, p.PartnerName);
            var byKana = PayerNameMatcher.Similarity(normalized, p.PartnerKana);
            var score = Math.Max(byName, byKana);

            if (score >= minScore)
            {
                Consider(p.PartnerCode, p.PartnerName, score,
                    byKana >= byName ? "取引先のカナに似ています" : "取引先名に似ています", null);
            }
        }

        /*--- 3. 未入金の請求書 ---*/
        foreach (var c in best.Values.ToList())
        {
            var open = _invoice.ListOpenByPartner(c.PartnerCode);
            c.OpenAmount = open.Sum(i => i.OutstandingAmount);
            c.AmountMatches = open.Any(i => i.OutstandingAmount == line.Amount);

            if (c.AmountMatches)
            {
                /* 金額がぴったり合うのは強い手がかり。ただし名前の一致を置き換えはしない */
                c.Score = Math.Min(100, c.Score + 20);
                c.Reason += " / 同じ金額の未入金があります";
            }
        }

        /*--- 名前が似ていなくても、金額がぴったり合う相手は拾う ---*/
        foreach (var inv in OpenInvoicesByAmount(line.Amount))
        {
            if (best.ContainsKey(inv.PartnerCode)) continue;

            Consider(inv.PartnerCode, inv.PartnerName ?? inv.PartnerCode, 45,
                "名義は似ていませんが、同じ金額の未入金があります", null);

            var c = best[inv.PartnerCode];
            c.AmountMatches = true;
            c.OpenAmount = _invoice.ListOpenByPartner(inv.PartnerCode).Sum(i => i.OutstandingAmount);
        }

        return best.Values
            .OrderByDescending(c => c.Score)
            .ThenByDescending(c => c.AmountMatches)
            .Take(max)
            .ToList();
    }

    /// <summary>残額がその金額とぴったり合う、未入金の請求書。</summary>
    private List<Invoice> OpenInvoicesByAmount(decimal amount) => _db.Query(@"
SELECT i.InvoiceId, i.InvoiceNo, i.PartnerCode, p.PartnerName, i.Amount, i.ReceivedAmount
FROM dbo.t_invoice i
JOIN dbo.m_partner p ON p.PartnerCode = i.PartnerCode
WHERE i.Status IN (@Issued, @Partial)
  AND i.Amount - i.ReceivedAmount = @Amount;",
        r => new Invoice
        {
            InvoiceId = Database.GetInt(r, "InvoiceId"),
            InvoiceNo = Database.GetString(r, "InvoiceNo"),
            PartnerCode = Database.GetString(r, "PartnerCode"),
            PartnerName = Database.GetStringOrNull(r, "PartnerName"),
            Amount = Database.GetDecimal(r, "Amount"),
            ReceivedAmount = Database.GetDecimal(r, "ReceivedAmount"),
        },
        ("@Issued", Codes.InvIssued), ("@Partial", Codes.InvPartial), ("@Amount", amount));

    private int ConfigInt(string key, int fallback)
    {
        var value = _master.GetConfig(key);
        return int.TryParse(value, out var n) ? n : fallback;
    }

    /*================================================================
     * 一覧
     *==============================================================*/

    private const string ImportSelect = @"
SELECT i.ImportId, i.ImportNo, i.FormatCode, f.FormatName, i.FileName, i.FileHash,
       i.SelfBankCode, i.SelfBankName, i.SelfBranchCode, i.SelfBranchName,
       i.SelfAccountType, i.SelfAccountNo, i.SelfAccountName,
       i.TotalCount, i.TotalAmount, i.Status, i.ImportedAt, i.ImportedByUserId,
       u.UserName AS ImportedByName, i.Remarks
FROM dbo.t_eb_import i
JOIN dbo.m_eb_format f ON f.FormatCode = i.FormatCode
LEFT JOIN dbo.m_user u ON u.UserId = i.ImportedByUserId";

    private static EbImport MapImport(SqlDataReader r) => new()
    {
        ImportId = Database.GetInt(r, "ImportId"),
        ImportNo = Database.GetString(r, "ImportNo"),
        FormatCode = Database.GetString(r, "FormatCode"),
        FormatName = Database.GetStringOrNull(r, "FormatName"),
        FileName = Database.GetString(r, "FileName"),
        FileHash = Database.GetStringOrNull(r, "FileHash"),
        SelfBankCode = Database.GetStringOrNull(r, "SelfBankCode"),
        SelfBankName = Database.GetStringOrNull(r, "SelfBankName"),
        SelfBranchCode = Database.GetStringOrNull(r, "SelfBranchCode"),
        SelfBranchName = Database.GetStringOrNull(r, "SelfBranchName"),
        SelfAccountType = Database.GetStringOrNull(r, "SelfAccountType"),
        SelfAccountNo = Database.GetStringOrNull(r, "SelfAccountNo"),
        SelfAccountName = Database.GetStringOrNull(r, "SelfAccountName"),
        TotalCount = Database.GetInt(r, "TotalCount"),
        TotalAmount = Database.GetDecimal(r, "TotalAmount"),
        Status = Database.GetString(r, "Status"),
        ImportedAt = Database.GetDate(r, "ImportedAt"),
        ImportedByUserId = Database.GetIntOrNull(r, "ImportedByUserId"),
        ImportedByName = Database.GetStringOrNull(r, "ImportedByName"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
    };

    public List<EbImport> ListImports(DateTime? from = null, DateTime? to = null)
    {
        var list = _db.Query(ImportSelect + @"
WHERE (@From IS NULL OR CAST(i.ImportedAt AS DATE) >= @From)
  AND (@To   IS NULL OR CAST(i.ImportedAt AS DATE) <= @To)
ORDER BY i.ImportId DESC;",
            MapImport, ("@From", from), ("@To", to));

        foreach (var imp in list) FillCounts(imp);
        return list;
    }

    public EbImport? GetImport(int importId, bool withLines = true)
    {
        var imp = _db.QueryFirst(ImportSelect + " WHERE i.ImportId = @Id;", MapImport, ("@Id", importId));
        if (imp is null) return null;

        FillCounts(imp);
        if (withLines) imp.Lines = ListLines(importId);
        return imp;
    }

    private void FillCounts(EbImport imp)
    {
        foreach (var (status, count) in _db.Query(@"
SELECT MatchStatus, COUNT(*) AS Cnt FROM dbo.t_eb_line WHERE ImportId = @Id GROUP BY MatchStatus;",
            r => (Database.GetString(r, "MatchStatus"), Database.GetInt(r, "Cnt")),
            ("@Id", imp.ImportId)))
        {
            switch (status)
            {
                case EbCodes.MatchAuto: imp.AutoCount = count; break;
                case EbCodes.MatchConfirmed: imp.ConfirmedCount = count; break;
                case EbCodes.MatchUnknown: imp.UnknownCount = count; break;
                case EbCodes.MatchIgnored: imp.IgnoredCount = count; break;
                case EbCodes.MatchDone: imp.DoneCount = count; break;
            }
        }
    }

    private const string LineSelect = @"
SELECT l.LineId, l.ImportId, l.[LineNo], l.RawLine, l.ValueDate, l.StartDate, l.InOut, l.Amount,
       l.TranType, l.PayerName, l.NormalizedName, l.RemitBankName, l.RemitBranchName,
       l.Remarks, l.RefNo, l.PayerBankCode, l.PayerBranchCode, l.PayerAccountNo,
       l.MatchStatus, l.PartnerCode, p.PartnerName, l.MatchedAccountId, l.MatchReason,
       l.ReceiptId, rc.ReceiptNo, l.ConfirmedAt, l.ConfirmedByUserId
FROM dbo.t_eb_line l
LEFT JOIN dbo.m_partner p ON p.PartnerCode = l.PartnerCode
LEFT JOIN dbo.t_receipt rc ON rc.ReceiptId = l.ReceiptId";

    private static EbLine MapLine(SqlDataReader r) => new()
    {
        LineId = Database.GetInt(r, "LineId"),
        ImportId = Database.GetInt(r, "ImportId"),
        LineNo = Database.GetInt(r, "LineNo"),
        RawLine = Database.GetStringOrNull(r, "RawLine"),
        ValueDate = Database.GetDateOrNull(r, "ValueDate"),
        StartDate = Database.GetDateOrNull(r, "StartDate"),
        InOut = Database.GetStringOrNull(r, "InOut"),
        Amount = Database.GetDecimal(r, "Amount"),
        TranType = Database.GetStringOrNull(r, "TranType"),
        PayerName = Database.GetStringOrNull(r, "PayerName"),
        NormalizedName = Database.GetStringOrNull(r, "NormalizedName"),
        RemitBankName = Database.GetStringOrNull(r, "RemitBankName"),
        RemitBranchName = Database.GetStringOrNull(r, "RemitBranchName"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        RefNo = Database.GetStringOrNull(r, "RefNo"),
        PayerBankCode = Database.GetStringOrNull(r, "PayerBankCode"),
        PayerBranchCode = Database.GetStringOrNull(r, "PayerBranchCode"),
        PayerAccountNo = Database.GetStringOrNull(r, "PayerAccountNo"),
        MatchStatus = Database.GetString(r, "MatchStatus"),
        PartnerCode = Database.GetStringOrNull(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        MatchedAccountId = Database.GetIntOrNull(r, "MatchedAccountId"),
        MatchReason = Database.GetStringOrNull(r, "MatchReason"),
        ReceiptId = Database.GetIntOrNull(r, "ReceiptId"),
        ReceiptNo = Database.GetStringOrNull(r, "ReceiptNo"),
        ConfirmedAt = Database.GetDateOrNull(r, "ConfirmedAt"),
        ConfirmedByUserId = Database.GetIntOrNull(r, "ConfirmedByUserId"),
    };

    public List<EbLine> ListLines(int importId, string? matchStatus = null) => _db.Query(LineSelect + @"
WHERE l.ImportId = @Id AND (@Status IS NULL OR l.MatchStatus = @Status)
ORDER BY l.[LineNo];", MapLine, ("@Id", importId), ("@Status", Blank(matchStatus)));

    public EbLine? GetLine(int lineId) =>
        _db.QueryFirst(LineSelect + " WHERE l.LineId = @Id;", MapLine, ("@Id", lineId));

    /// <summary>取り込み全体をまたいで、まだ相手の決まっていない行。</summary>
    public List<EbLine> ListUnknown(DateTime? from = null, DateTime? to = null) => _db.Query(LineSelect + @"
WHERE l.MatchStatus = @Unknown
  AND (@From IS NULL OR l.ValueDate >= @From)
  AND (@To   IS NULL OR l.ValueDate <= @To)
ORDER BY l.ValueDate, l.LineId;",
        MapLine, ("@Unknown", EbCodes.MatchUnknown), ("@From", from), ("@To", to));

    /*================================================================
     * 確定・学習
     *==============================================================*/

    /// <summary>
    /// 不明な行に取引先を割り当てる。
    ///
    /// <paramref name="learn"/> が true のとき、その名義を
    /// <c>m_partner_account</c> に覚える。次回から自動で一致するようになる。
    /// </summary>
    public void Confirm(User actor, int lineId, string partnerCode, bool learn = true)
    {
        RequireAccounting(actor);

        var line = GetLine(lineId) ?? throw new BusinessException("対象の明細が見つかりません。");

        if (line.ReceiptId is not null)
            throw new BusinessException("入金伝票を作成済みのため、取引先を変えられません。");

        if (string.IsNullOrWhiteSpace(partnerCode))
            throw new BusinessException("取引先を選んでください。");

        var partner = _master.GetPartner(partnerCode)
            ?? throw new BusinessException($"取引先 {partnerCode} が見つかりません。");

        int? accountId = null;

        if (learn && !string.IsNullOrWhiteSpace(line.NormalizedName))
        {
            accountId = Learn(actor, line, partnerCode);
        }

        _db.Execute(@"
UPDATE dbo.t_eb_line
   SET MatchStatus = @Status, PartnerCode = @Partner, MatchedAccountId = @AccountId,
       MatchReason = @Reason, ConfirmedAt = SYSDATETIME(), ConfirmedByUserId = @User
 WHERE LineId = @Id;",
            ("@Id", lineId), ("@Status", EbCodes.MatchConfirmed), ("@Partner", partnerCode),
            ("@AccountId", accountId),
            ("@Reason", learn ? "人が確定し、名義を登録しました。" : "人が確定しました (名義は登録していません)。"),
            ("@User", actor.UserId));

        _audit.Log(actor, "EB_CONFIRM", "t_eb_line", lineId.ToString(),
            $"{line.PayerName} → {partnerCode} {partner.PartnerName}{(learn ? " (名義を登録)" : "")}");
    }

    /// <summary>
    /// 名義を覚える。既に同じ名義があれば使い回す (同じ行を何度も確定しても増えない)。
    /// </summary>
    private int Learn(User actor, EbLine line, string partnerCode)
    {
        var existing = _db.QueryFirst(AccountSelect + @"
WHERE a.NormalizedName = @Norm AND a.PartnerCode = @Partner AND a.IsActive = 1;",
            MapAccount, ("@Norm", line.NormalizedName), ("@Partner", partnerCode));

        if (existing is not null) return existing.AccountId;

        return SaveAccount(actor, new PartnerAccount
        {
            PartnerCode = partnerCode,
            PayerName = line.PayerName ?? line.NormalizedName ?? "",
            BankCode = line.PayerBankCode,
            BranchCode = line.PayerBranchCode,
            AccountNo = line.PayerAccountNo,
            Source = EbCodes.SourceLearned,
        });
    }

    /// <summary>取り込まない行にする (自社間の移動・利息など)。</summary>
    public void Ignore(User actor, int lineId, string? reason = null)
    {
        RequireAccounting(actor);

        var line = GetLine(lineId) ?? throw new BusinessException("対象の明細が見つかりません。");
        if (line.ReceiptId is not null)
            throw new BusinessException("入金伝票を作成済みのため、対象外にできません。");

        _db.Execute(@"
UPDATE dbo.t_eb_line
   SET MatchStatus = @Status, PartnerCode = NULL, MatchedAccountId = NULL,
       MatchReason = @Reason, ConfirmedAt = SYSDATETIME(), ConfirmedByUserId = @User
 WHERE LineId = @Id;",
            ("@Id", lineId), ("@Status", EbCodes.MatchIgnored),
            ("@Reason", Cut(string.IsNullOrWhiteSpace(reason) ? "対象外にしました。" : reason, 200)),
            ("@User", actor.UserId));

        _audit.Log(actor, "EB_IGNORE", "t_eb_line", lineId.ToString(), reason);
    }

    /// <summary>確定を取り消して、不明に戻す。</summary>
    public void Reset(User actor, int lineId)
    {
        RequireAccounting(actor);

        var line = GetLine(lineId) ?? throw new BusinessException("対象の明細が見つかりません。");
        if (line.ReceiptId is not null)
            throw new BusinessException("入金伝票を作成済みのため、戻せません。先に入金を取り消してください。");

        _db.Execute(@"
UPDATE dbo.t_eb_line
   SET MatchStatus = @Status, PartnerCode = NULL, MatchedAccountId = NULL,
       MatchReason = N'確定を取り消しました。', ConfirmedAt = NULL, ConfirmedByUserId = NULL
 WHERE LineId = @Id;", ("@Id", lineId), ("@Status", EbCodes.MatchUnknown));

        _audit.Log(actor, "EB_RESET", "t_eb_line", lineId.ToString());
    }

    /*================================================================
     * 入金伝票を作る
     *==============================================================*/

    /// <summary>
    /// 相手の決まった行から入金伝票を作る。
    ///
    /// 設定 <c>EB_AUTO_APPLY</c> が 1 のときは、未入金の請求書へ古い順に充当する。
    /// 伝票は未確定で作る。仕訳を立てるかどうかは、入金の画面で人が決める。
    /// </summary>
    public int CreateReceipt(User actor, int lineId)
    {
        RequireAccounting(actor);

        var line = GetLine(lineId) ?? throw new BusinessException("対象の明細が見つかりません。");

        if (line.ReceiptId is not null)
            throw new BusinessException($"すでに入金 {line.ReceiptNo} を作成しています。");

        if (!line.CanCreateReceipt)
            throw new BusinessException("取引先が決まっていないか、金額が 0 のため入金を作れません。");

        var format = GetFormat(ImportFormatOf(line.ImportId));
        /* 入金先は、形式に指定があればそれ。無ければ設定の普通預金 (ACC_BANK) */
        // C# 版の不具合を修正: 設定が無いと GetConfig は "" を返すため「?? throw」が効かず、
        // 入金先の科目が空のまま入金伝票を作ろうとしていた。空も「決まっていない」として扱う。
        var account = format?.DepositAccountCode;
        if (string.IsNullOrWhiteSpace(account)) account = _master.GetConfig(Codes.CfgAccBank);
        if (string.IsNullOrWhiteSpace(account))
            throw new BusinessException("入金先の口座科目が決まっていません。設定 ACC_BANK を確認してください。");

        var receipt = new Receipt
        {
            PartnerCode = line.PartnerCode!,
            ReceiptDate = line.ValueDate ?? DateTime.Today,
            DepositAccountCode = account,
            Amount = line.Amount,
            Remarks = $"EB 取込 : {line.PayerName}"
                      + (string.IsNullOrWhiteSpace(line.Remarks) ? "" : $" / {line.Remarks}"),
        };

        if (ConfigInt("EB_AUTO_APPLY", 1) == 1)
        {
            /* まとめて入金を作ると、同じ金額の行が 2 つあったときに
               同じ請求書を二重に充当してしまう。未確定の入金が押さえている分を引く */
            receipt.Details = _receipt.BuildCandidates(
                line.PartnerCode!, line.Amount, ReservedByDrafts(line.PartnerCode!));
        }

        var receiptId = _receipt.Save(actor, receipt);

        _db.Execute(@"
UPDATE dbo.t_eb_line SET ReceiptId = @Receipt, MatchStatus = @Status WHERE LineId = @Id;",
            ("@Id", lineId), ("@Receipt", receiptId), ("@Status", EbCodes.MatchDone));

        _audit.Log(actor, "EB_RECEIPT", "t_eb_line", lineId.ToString(),
            $"{line.PartnerCode} / {line.Amount:N0} 円");

        return receiptId;
    }

    /// <summary>取り込み 1 回ぶんの、作れる行をまとめて入金にする。</summary>
    public (int Created, List<string> Errors) CreateReceipts(User actor, int importId)
    {
        RequireAccounting(actor);

        var created = 0;
        var errors = new List<string>();

        foreach (var line in ListLines(importId).Where(l => l.CanCreateReceipt))
        {
            try
            {
                CreateReceipt(actor, line.LineId);
                created++;
            }
            catch (BusinessException ex)
            {
                /* 1 行の失敗で全部を止めない。作れたものは作り、残りを画面に出す */
                errors.Add($"{line.LineNo} 行目 ({line.PayerName}) : {ex.Message}");
            }
        }

        if (created > 0)
        {
            _db.Execute(@"
UPDATE dbo.t_eb_import SET Status = @Status
 WHERE ImportId = @Id
   AND NOT EXISTS (SELECT 1 FROM dbo.t_eb_line
                    WHERE ImportId = @Id AND MatchStatus IN (@Unknown, @Auto, @Confirmed));",
                ("@Id", importId), ("@Status", EbCodes.ImportDone),
                ("@Unknown", EbCodes.MatchUnknown), ("@Auto", EbCodes.MatchAuto),
                ("@Confirmed", EbCodes.MatchConfirmed));
        }

        _audit.Log(actor, "EB_RECEIPTS", "t_eb_import", importId.ToString(),
            $"作成 {created} 件 / 失敗 {errors.Count} 件");

        return (created, errors);
    }

    /// <summary>その取引先に対して、まだ確定していない入金が押さえている額。</summary>
    private Dictionary<int, decimal> ReservedByDrafts(string partnerCode)
    {
        var rows = _db.Query(@"
SELECT d.InvoiceId, SUM(d.AppliedAmount) AS Applied
FROM dbo.t_receipt_detail d
JOIN dbo.t_receipt r ON r.ReceiptId = d.ReceiptId
WHERE r.PartnerCode = @Partner AND r.Status = @Draft
GROUP BY d.InvoiceId;",
            r => (Id: Database.GetInt(r, "InvoiceId"), Applied: Database.GetDecimal(r, "Applied")),
            ("@Partner", partnerCode), ("@Draft", Codes.RcpDraft));

        return rows.ToDictionary(x => x.Id, x => x.Applied);
    }

    /// <summary>
    /// 作った入金伝票を取り消す。行は「確定」に戻り、作り直せる。
    /// </summary>
    public void CancelReceipt(User actor, int lineId)
    {
        RequireAccounting(actor);

        var line = GetLine(lineId) ?? throw new BusinessException("対象の明細が見つかりません。");
        if (line.ReceiptId is null) throw new BusinessException("入金伝票を作成していません。");

        /* 先に結び付きを外す。外部キーは ON DELETE SET NULL にしてあるが、
           状態も戻す必要があるためここで明示的に行う */
        _db.Execute(@"
UPDATE dbo.t_eb_line SET ReceiptId = NULL, MatchStatus = @Status WHERE LineId = @Id;",
            ("@Id", lineId), ("@Status", EbCodes.MatchConfirmed));

        _receipt.Delete(actor, line.ReceiptId.Value);

        _audit.Log(actor, "EB_RECEIPT_CANCEL", "t_eb_line", lineId.ToString(), line.ReceiptNo);
    }

    private string ImportFormatOf(int importId) =>
        _db.Scalar("SELECT FormatCode FROM dbo.t_eb_import WHERE ImportId = @Id;",
            ("@Id", importId)) as string ?? "";

    /// <summary>取り込みを取り消す。入金伝票を作っていない場合だけ。</summary>
    public void CancelImport(User actor, int importId)
    {
        RequireAccounting(actor);

        var withReceipt = Convert.ToInt32(_db.Scalar(
            "SELECT COUNT(*) FROM dbo.t_eb_line WHERE ImportId = @Id AND ReceiptId IS NOT NULL;",
            ("@Id", importId)));

        if (withReceipt > 0)
            throw new BusinessException($"入金伝票を {withReceipt} 件作成しているため、取り消せません。");

        _db.Execute("DELETE FROM dbo.t_eb_import WHERE ImportId = @Id;", ("@Id", importId));
        _audit.Log(actor, "EB_IMPORT_CANCEL", "t_eb_import", importId.ToString());
    }

    /*================================================================
     * ファイルの見本
     *==============================================================*/

    /// <summary>
    /// いまの未入金の請求書から、取り込みの見本になるファイルの中身を作る。
    ///
    /// 銀行のファイルが手元に無くても動きを確かめられるようにするためのもの。
    /// <b>実際の入金データではない</b>ことが分かるよう、画面でも断っている。
    /// </summary>
    public List<string> BuildSample(EbFormat format, int maxLines = 8)
    {
        var lines = new List<string>();

        var open = _db.Query(@"
SELECT TOP (@Max) i.PartnerCode, p.PartnerName, p.PartnerKana,
       i.Amount - i.ReceivedAmount AS Outstanding
FROM dbo.t_invoice i
JOIN dbo.m_partner p ON p.PartnerCode = i.PartnerCode
WHERE i.Status IN (@Issued, @Partial) AND i.Amount - i.ReceivedAmount > 0
ORDER BY i.InvoiceDate;",
            r => (Name: Database.GetString(r, "PartnerName"),
                  Kana: Database.GetStringOrNull(r, "PartnerKana"),
                  Amount: Database.GetDecimal(r, "Outstanding")),
            ("@Max", maxLines), ("@Issued", Codes.InvIssued), ("@Partial", Codes.InvPartial));

        if (open.Count == 0)
            throw new BusinessException("未入金の請求書がないため、見本を作れません。");

        var date = DateTime.Today;

        if (format.IsFixedLength)
        {
            lines.Add(BuildFixedHeader(format));
            foreach (var (name, kana, amount) in open)
                lines.Add(BuildFixedData(format, date, amount, kana ?? name));

            lines.Add("8" + new string('0', 199));   // トレーラ
            lines.Add("9" + new string(' ', 199));   // エンド
            return lines;
        }

        var delimiter = format.EffectiveDelimiter;
        if (format.HasHeaderLine)
            lines.Add(string.Join(delimiter, "勘定日", "入出金区分", "金額", "振込依頼人名", "摘要"));

        foreach (var (name, kana, amount) in open)
        {
            lines.Add(string.Join(delimiter,
                date.ToString(format.DateFormat),
                format.DepositValue ?? "1",
                ((long)amount).ToString(),
                ZenginWriter.ToHalfWidthKana(kana ?? name).Trim(),
                "ﾌﾘｺﾐ"));
        }

        return lines;
    }

    private static string BuildFixedHeader(EbFormat format)
    {
        var buffer = new StringBuilder(new string(' ', 200));
        buffer[0] = (format.HeaderRecordValue ?? "1")[0];

        void Put(string target, string value)
        {
            var f = format.HeaderFields.FirstOrDefault(x => x.TargetField == target);
            if (f?.StartPos is null || f.FieldLength is null) return;

            var text = value.Length > f.FieldLength ? value[..f.FieldLength.Value] : value.PadRight(f.FieldLength.Value);
            for (var i = 0; i < text.Length && f.StartPos.Value - 1 + i < buffer.Length; i++)
                buffer[f.StartPos.Value - 1 + i] = text[i];
        }

        Put(EbCodes.SelfBankCode, "0001");
        Put(EbCodes.SelfBankName, "ﾐﾎﾝｷﾞﾝｺｳ");
        Put(EbCodes.SelfBranchCode, "001");
        Put(EbCodes.SelfBranchName, "ﾎﾝﾃﾝ");
        Put(EbCodes.SelfAccountType, "1");
        Put(EbCodes.SelfAccountNo, "1234567");
        Put(EbCodes.SelfAccountName, "ｻﾝﾌﾟﾙｸｳﾁｮｳｾﾂﾋﾞ(ｶ");

        return buffer.ToString();
    }

    private static string BuildFixedData(EbFormat format, DateTime date, decimal amount, string payer)
    {
        var buffer = new StringBuilder(new string(' ', 200));
        buffer[0] = (format.DataRecordValue ?? "2")[0];

        void Put(string target, Func<EbField, string> build)
        {
            var f = format.DataFields.FirstOrDefault(x => x.TargetField == target);
            if (f?.StartPos is null || f.FieldLength is null) return;

            var text = build(f);
            text = text.Length > f.FieldLength ? text[..f.FieldLength.Value] : text;

            for (var i = 0; i < text.Length && f.StartPos.Value - 1 + i < buffer.Length; i++)
                buffer[f.StartPos.Value - 1 + i] = text[i];
        }

        Put(EbCodes.ValueDate, _ => date.ToString(format.DateFormat));
        Put(EbCodes.StartDate, _ => date.ToString(format.DateFormat));
        Put(EbCodes.InOut, _ => format.DepositValue ?? "1");
        Put(EbCodes.Amount, f => ((long)amount).ToString().PadLeft(f.FieldLength!.Value, '0'));
        Put(EbCodes.TranType, _ => "  ");
        Put(EbCodes.PayerName, f => ZenginWriter.Kana(payer, f.FieldLength!.Value));
        Put(EbCodes.RemitBank, f => ZenginWriter.Kana("ﾐﾎﾝｷﾞﾝｺｳ", f.FieldLength!.Value));
        Put(EbCodes.RemitBranch, f => ZenginWriter.Kana("ﾎﾝﾃﾝ", f.FieldLength!.Value));

        return buffer.ToString();
    }

    private static string FileHash(string path)
    {
        using var stream = File.OpenRead(path);
        return System.Convert.ToHexString(SHA256.HashData(stream)).ToLowerInvariant();
    }
}
