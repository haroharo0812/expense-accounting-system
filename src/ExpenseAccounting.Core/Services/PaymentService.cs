using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>債務管理と支払 (振込データ作成・消込)。</summary>
public sealed class PaymentService
{
    private readonly Database _db;
    private readonly AuditService _audit;

    public PaymentService(Database db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    /*================================================================
     * 債務
     *==============================================================*/

    private const string PayableSelect = @"
SELECT p.PayableId, p.PayableNo, p.PayeeType, p.PayeeUserId, p.PayeePartnerCode,
       CASE WHEN p.PayeeType = N'EMPLOYEE' THEN u.UserName ELSE pt.PartnerName END AS PayeeName,
       p.SourceType, p.SourceId, COALESCE(er.RequestNo, po.OrderNo) AS SourceNo,
       p.AccountCode, a.AccountName, p.DueDate, p.Amount, p.PaidAmount, p.Status,
       p.Description, p.CreatedAt,
       CASE WHEN p.PayeeType = N'EMPLOYEE' THEN u.BankCode        ELSE pt.BankCode        END AS BankCode,
       CASE WHEN p.PayeeType = N'EMPLOYEE' THEN u.BranchCode      ELSE pt.BranchCode      END AS BranchCode,
       CASE WHEN p.PayeeType = N'EMPLOYEE' THEN u.BankAccountType ELSE pt.BankAccountType END AS BankAccountType,
       CASE WHEN p.PayeeType = N'EMPLOYEE' THEN u.BankAccountNo   ELSE pt.BankAccountNo   END AS BankAccountNo,
       CASE WHEN p.PayeeType = N'EMPLOYEE' THEN u.BankAccountKana ELSE pt.BankAccountKana END AS BankAccountKana
FROM dbo.t_payable p
LEFT JOIN dbo.m_user u ON u.UserId = p.PayeeUserId
LEFT JOIN dbo.m_partner pt ON pt.PartnerCode = p.PayeePartnerCode
LEFT JOIN dbo.m_account a ON a.AccountCode = p.AccountCode
LEFT JOIN dbo.t_expense_request er ON er.RequestId = p.SourceId AND p.SourceType = N'EXPENSE_REQUEST'
LEFT JOIN dbo.t_purchase_order po ON po.PurchaseOrderId = p.SourceId AND p.SourceType = N'PURCHASE_ORDER'";

    private static Payable MapPayable(SqlDataReader r) => new()
    {
        PayableId = Database.GetInt(r, "PayableId"),
        PayableNo = Database.GetString(r, "PayableNo"),
        PayeeType = Database.GetString(r, "PayeeType"),
        PayeeUserId = Database.GetIntOrNull(r, "PayeeUserId"),
        PayeePartnerCode = Database.GetStringOrNull(r, "PayeePartnerCode"),
        PayeeName = Database.GetStringOrNull(r, "PayeeName"),
        SourceType = Database.GetString(r, "SourceType"),
        SourceId = Database.GetIntOrNull(r, "SourceId"),
        SourceNo = Database.GetStringOrNull(r, "SourceNo"),
        AccountCode = Database.GetString(r, "AccountCode"),
        AccountName = Database.GetStringOrNull(r, "AccountName"),
        DueDate = Database.GetDate(r, "DueDate"),
        Amount = Database.GetDecimal(r, "Amount"),
        PaidAmount = Database.GetDecimal(r, "PaidAmount"),
        Status = Database.GetString(r, "Status"),
        Description = Database.GetStringOrNull(r, "Description"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        BankCode = Database.GetStringOrNull(r, "BankCode"),
        BranchCode = Database.GetStringOrNull(r, "BranchCode"),
        BankAccountType = Database.GetStringOrNull(r, "BankAccountType"),
        BankAccountNo = Database.GetStringOrNull(r, "BankAccountNo"),
        BankAccountKana = Database.GetStringOrNull(r, "BankAccountKana"),
    };

    /// <summary>債務の一覧。dueTo を指定すると支払期日で絞り込む。</summary>
    public List<Payable> ListPayables(string? status = null, DateTime? dueTo = null, string? payeeType = null)
    {
        return _db.Query(PayableSelect + @"
WHERE (@Status IS NULL OR p.Status = @Status)
  AND (@DueTo IS NULL OR p.DueDate <= @DueTo)
  AND (@PayeeType IS NULL OR p.PayeeType = @PayeeType)
ORDER BY p.DueDate, p.PayableId;", MapPayable,
            ("@Status", string.IsNullOrWhiteSpace(status) ? null : status),
            ("@DueTo", dueTo?.Date),
            ("@PayeeType", string.IsNullOrWhiteSpace(payeeType) ? null : payeeType));
    }

    /// <summary>未払 (OPEN / PARTIAL) の債務。</summary>
    public List<Payable> ListOpenPayables(DateTime? dueTo = null)
    {
        return _db.Query(PayableSelect + @"
WHERE p.Status IN (@Open, @Partial)
  AND (@DueTo IS NULL OR p.DueDate <= @DueTo)
ORDER BY p.DueDate, p.PayableId;", MapPayable,
            ("@Open", Codes.PayableOpen), ("@Partial", Codes.PayablePartial), ("@DueTo", dueTo?.Date));
    }

    public Payable? GetPayable(int payableId)
        => _db.QueryFirst(PayableSelect + " WHERE p.PayableId = @Id;", MapPayable, ("@Id", payableId));

    /*================================================================
     * 支払
     *==============================================================*/

    private const string PaymentSelect = @"
SELECT p.PaymentId, p.PaymentNo, p.PaymentDate, p.PayFromAccount, a.AccountName AS PayFromAccountName,
       p.TotalAmount, p.Status, p.JournalId, j.JournalNo, p.FbFileName, p.Remarks,
       p.CreatedAt, p.CreatedByUserId, u.UserName AS CreatedByName
FROM dbo.t_payment p
LEFT JOIN dbo.m_account a ON a.AccountCode = p.PayFromAccount
LEFT JOIN dbo.t_journal j ON j.JournalId = p.JournalId
LEFT JOIN dbo.m_user u ON u.UserId = p.CreatedByUserId";

    private static Payment MapPayment(SqlDataReader r) => new()
    {
        PaymentId = Database.GetInt(r, "PaymentId"),
        PaymentNo = Database.GetString(r, "PaymentNo"),
        PaymentDate = Database.GetDate(r, "PaymentDate"),
        PayFromAccount = Database.GetString(r, "PayFromAccount"),
        PayFromAccountName = Database.GetStringOrNull(r, "PayFromAccountName"),
        TotalAmount = Database.GetDecimal(r, "TotalAmount"),
        Status = Database.GetString(r, "Status"),
        JournalId = Database.GetIntOrNull(r, "JournalId"),
        JournalNo = Database.GetStringOrNull(r, "JournalNo"),
        FbFileName = Database.GetStringOrNull(r, "FbFileName"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        CreatedByName = Database.GetStringOrNull(r, "CreatedByName"),
    };

    public List<Payment> ListPayments(DateTime from, DateTime to)
    {
        return _db.Query(PaymentSelect + @"
WHERE p.PaymentDate BETWEEN @From AND @To
ORDER BY p.PaymentDate DESC, p.PaymentId DESC;", MapPayment,
            ("@From", from.Date), ("@To", to.Date));
    }

    public Payment? GetPayment(int paymentId)
    {
        var p = _db.QueryFirst(PaymentSelect + " WHERE p.PaymentId = @Id;", MapPayment, ("@Id", paymentId));
        if (p is null) return null;

        p.Details = _db.Query(@"
SELECT PaymentDetailId, PaymentId, [LineNo], PayableId, Amount
FROM dbo.t_payment_detail WHERE PaymentId = @Id ORDER BY [LineNo];",
            r => new PaymentDetail
            {
                PaymentDetailId = Database.GetInt(r, "PaymentDetailId"),
                PaymentId = Database.GetInt(r, "PaymentId"),
                LineNo = Database.GetInt(r, "LineNo"),
                PayableId = Database.GetInt(r, "PayableId"),
                Amount = Database.GetDecimal(r, "Amount"),
            }, ("@Id", paymentId));

        foreach (var d in p.Details)
            d.Payable = GetPayable(d.PayableId);

        return p;
    }

    /// <summary>支払データを作成する (未確定)。</summary>
    public int CreatePayment(User actor, DateTime paymentDate, string payFromAccount,
        IReadOnlyList<int> payableIds, string? remarks = null)
    {
        RequireAccounting(actor);

        if (payableIds.Count == 0)
            throw new BusinessException("支払対象を1件以上選択してください。");

        return _db.InTransaction((con, tx) =>
        {
            var paymentNo = NumberGenerator.NextPaymentNo(con, tx, paymentDate);
            decimal total = 0m;
            var lineNo = 1;

            var pid = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_payment
 (PaymentNo, PaymentDate, PayFromAccount, TotalAmount, Status, Remarks, CreatedByUserId)
OUTPUT INSERTED.PaymentId
VALUES (@No, @Date, @Acc, 0, @Status, @Remarks, @User);",
                ("@No", paymentNo), ("@Date", paymentDate.Date), ("@Acc", payFromAccount),
                ("@Status", Codes.PaymentDraft), ("@Remarks", remarks), ("@User", actor.UserId));

            var paymentId = Convert.ToInt32(pid);

            foreach (var payableId in payableIds.Distinct())
            {
                var pay = Database.QueryFirst(con, tx, @"
SELECT PayableNo, Amount, PaidAmount, Status
FROM dbo.t_payable WITH (UPDLOCK) WHERE PayableId = @Id;",
                    r => new
                    {
                        No = r.GetString(0),
                        Amount = r.GetDecimal(1),
                        Paid = r.GetDecimal(2),
                        Status = r.GetString(3),
                    }, ("@Id", payableId))
                    ?? throw new BusinessException($"債務ID {payableId} が見つかりません。");

                if (pay.Status is Codes.PayablePaid or Codes.PayableCanceled)
                    throw new BusinessException($"{pay.No} は既に「{Codes.PayableStatusName(pay.Status)}」です。");

                var remaining = pay.Amount - pay.Paid;
                if (remaining <= 0m)
                    throw new BusinessException($"{pay.No} の未払残高がありません。");

                var already = Database.Scalar(con, tx, @"
SELECT 1 FROM dbo.t_payment_detail d
INNER JOIN dbo.t_payment pm ON pm.PaymentId = d.PaymentId
WHERE d.PayableId = @Id AND pm.Status = @Draft;", ("@Id", payableId), ("@Draft", Codes.PaymentDraft));
                if (already is not null)
                    throw new BusinessException($"{pay.No} は作成中の別の支払データに含まれています。");

                Database.Execute(con, tx, @"
INSERT INTO dbo.t_payment_detail (PaymentId, [LineNo], PayableId, Amount)
VALUES (@Pm, @No, @Pa, @Amount);",
                    ("@Pm", paymentId), ("@No", lineNo++), ("@Pa", payableId), ("@Amount", remaining));

                total += remaining;
            }

            Database.Execute(con, tx,
                "UPDATE dbo.t_payment SET TotalAmount = @T WHERE PaymentId = @Id;",
                ("@T", total), ("@Id", paymentId));

            AuditService.Log(con, tx, actor, "PAYMENT_CREATED", "PAYMENT", paymentId.ToString(),
                $"{paymentNo} {payableIds.Count}件 {total:N0}円");

            return paymentId;
        });
    }

    /// <summary>
    /// 支払を確定する。支払仕訳 (借) 未払金 / (貸) 預金 を作成・転記し、債務を消し込む。
    /// 経費精算から発生した債務は、申請のステータスも「支払済」にする。
    /// </summary>
    public int ConfirmPayment(User actor, int paymentId)
    {
        RequireAccounting(actor);

        return _db.InTransaction((con, tx) =>
        {
            var pm = Database.QueryFirst(con, tx, @"
SELECT PaymentNo, PaymentDate, PayFromAccount, TotalAmount, Status
FROM dbo.t_payment WITH (UPDLOCK) WHERE PaymentId = @Id;",
                r => new
                {
                    No = r.GetString(0),
                    Date = r.GetDateTime(1),
                    Account = r.GetString(2),
                    Total = r.GetDecimal(3),
                    Status = r.GetString(4),
                }, ("@Id", paymentId))
                ?? throw new BusinessException("対象の支払データが見つかりません。");

            if (pm.Status != Codes.PaymentDraft)
                throw new BusinessException($"この支払データは「{Codes.PayableStatusName(pm.Status)}」のため確定できません。");

            var details = Database.Query(con, tx, @"
SELECT d.PayableId, d.Amount, p.PayeeType, p.PayeeUserId, p.PayeePartnerCode,
       p.AccountCode, p.Amount AS PayableAmount, p.PaidAmount, p.SourceType, p.SourceId,
       CASE WHEN p.PayeeType = N'EMPLOYEE' THEN u.UserName ELSE pt.PartnerName END AS PayeeName
FROM dbo.t_payment_detail d
INNER JOIN dbo.t_payable p WITH (UPDLOCK) ON p.PayableId = d.PayableId
LEFT JOIN dbo.m_user u ON u.UserId = p.PayeeUserId
LEFT JOIN dbo.m_partner pt ON pt.PartnerCode = p.PayeePartnerCode
WHERE d.PaymentId = @Id
ORDER BY d.[LineNo];", r => new
            {
                PayableId = Database.GetInt(r, "PayableId"),
                Amount = Database.GetDecimal(r, "Amount"),
                PayeeType = Database.GetString(r, "PayeeType"),
                PartnerCode = Database.GetStringOrNull(r, "PayeePartnerCode"),
                AccountCode = Database.GetString(r, "AccountCode"),
                PayableAmount = Database.GetDecimal(r, "PayableAmount"),
                PaidAmount = Database.GetDecimal(r, "PaidAmount"),
                SourceType = Database.GetString(r, "SourceType"),
                SourceId = Database.GetIntOrNull(r, "SourceId"),
                PayeeName = Database.GetStringOrNull(r, "PayeeName"),
            }, ("@Id", paymentId));

            if (details.Count == 0)
                throw new BusinessException("支払明細がありません。");

            /*--- 支払仕訳 ---*/
            var journal = new Journal
            {
                JournalDate = pm.Date,
                JournalType = Codes.JnlPayment,
                Description = $"支払 {pm.No}",
                Status = Codes.JnlPosted,
                SourceType = "PAYMENT",
                SourceId = paymentId,
            };

            foreach (var g in details.GroupBy(d => (d.AccountCode, d.PartnerCode)))
            {
                journal.Lines.Add(new JournalLine
                {
                    DrCr = Codes.Debit,
                    AccountCode = g.Key.AccountCode,
                    DeptCode = Codes.DeptCommon,
                    PartnerCode = g.Key.PartnerCode,
                    Amount = g.Sum(d => d.Amount),
                    Description = $"支払 {pm.No} 消込",
                });
            }

            journal.Lines.Add(new JournalLine
            {
                DrCr = Codes.Credit,
                AccountCode = pm.Account,
                DeptCode = Codes.DeptCommon,
                Amount = details.Sum(d => d.Amount),
                Description = $"支払 {pm.No} 出金",
            });

            journal.Recalculate();
            var journalId = JournalService.CreateInternal(con, tx, actor, journal);
            Database.Execute(con, tx, @"
UPDATE dbo.t_journal SET Status = @Posted, PostedAt = SYSDATETIME(), PostedByUserId = @User
WHERE JournalId = @Id;",
                ("@Posted", Codes.JnlPosted), ("@User", actor.UserId), ("@Id", journalId));

            /*--- 債務の消込 ---*/
            foreach (var d in details)
            {
                var newPaid = d.PaidAmount + d.Amount;
                var status = newPaid >= d.PayableAmount ? Codes.PayablePaid : Codes.PayablePartial;

                Database.Execute(con, tx, @"
UPDATE dbo.t_payable SET PaidAmount = @Paid, Status = @Status WHERE PayableId = @Id;",
                    ("@Paid", newPaid), ("@Status", status), ("@Id", d.PayableId));

                if (status == Codes.PayablePaid && d.SourceType == "EXPENSE_REQUEST" && d.SourceId is { } reqId)
                {
                    Database.Execute(con, tx, @"
UPDATE dbo.t_expense_request
SET Status = @Paid, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Id AND Status = @Journalized;",
                        ("@Paid", Codes.ReqPaid), ("@Journalized", Codes.ReqJournalized),
                        ("@User", actor.UserId), ("@Id", reqId));

                    Database.Execute(con, tx, @"
INSERT INTO dbo.t_approval_history (RequestId, StepNo, ActionCode, ActorUserId, Comment)
VALUES (@Req, 0, @Action, @User, @Comment);",
                        ("@Req", reqId), ("@Action", Codes.ActPay), ("@User", actor.UserId),
                        ("@Comment", $"支払 {pm.No} ({pm.Date:yyyy/MM/dd}) で精算"));
                }
            }

            Database.Execute(con, tx, @"
UPDATE dbo.t_payment SET Status = @Confirmed, JournalId = @Jid WHERE PaymentId = @Id;",
                ("@Confirmed", Codes.PaymentConfirmed), ("@Jid", journalId), ("@Id", paymentId));

            AuditService.Log(con, tx, actor, "PAYMENT_CONFIRMED", "PAYMENT", paymentId.ToString(),
                $"{pm.No} {pm.Total:N0}円 → 仕訳 {journal.JournalNo}");

            return journalId;
        });
    }

    /// <summary>未確定の支払データを削除する。</summary>
    public void DeletePayment(User actor, int paymentId)
    {
        RequireAccounting(actor);

        _db.InTransaction((con, tx) =>
        {
            var status = Database.Scalar(con, tx,
                "SELECT Status FROM dbo.t_payment WITH (UPDLOCK) WHERE PaymentId = @Id;", ("@Id", paymentId)) as string
                ?? throw new BusinessException("対象の支払データが見つかりません。");

            if (status != Codes.PaymentDraft)
                throw new BusinessException("確定済みの支払データは削除できません。仕訳の取消で対応してください。");

            Database.Execute(con, tx, "DELETE FROM dbo.t_payment WHERE PaymentId = @Id;", ("@Id", paymentId));
            AuditService.Log(con, tx, actor, "PAYMENT_DELETED", "PAYMENT", paymentId.ToString());
        });
    }

    /*================================================================
     * 全銀データ
     *==============================================================*/

    /// <summary>支払データから全銀協 総合振込フォーマットのファイルを出力する。</summary>
    public (string FilePath, int Count, decimal Total, List<string> Warnings) ExportZengin(
        User actor, int paymentId, string exportFolder, Dictionary<string, string> config)
    {
        RequireAccounting(actor);

        var payment = GetPayment(paymentId)
            ?? throw new BusinessException("対象の支払データが見つかりません。");

        var warnings = new List<string>();
        var records = new List<ZenginRecord>();

        foreach (var d in payment.Details)
        {
            var p = d.Payable;
            if (p is null) continue;

            if (!p.HasBankAccount)
            {
                warnings.Add($"{p.PayableNo} {p.PayeeName} : 振込先口座が未登録のため除外しました。");
                continue;
            }

            records.Add(new ZenginRecord
            {
                BankCode = p.BankCode!,
                BankName = "",
                BranchCode = p.BranchCode!,
                BranchName = "",
                AccountType = p.BankAccountType!,
                AccountNo = p.BankAccountNo!,
                PayeeName = p.BankAccountKana!,
                Amount = d.Amount,
                // 顧客コード1 : 支払先コード / 顧客コード2 : 債務番号の連番部分 (各10桁)
                CustomerCode1 = p.PayeeType == Codes.PayeeEmployee
                    ? $"EMP{p.PayeeUserId:D7}"
                    : p.PayeePartnerCode ?? "",
                CustomerCode2 = p.PayableNo.Replace("PAY-", "").Replace("-", ""),
            });
        }

        if (records.Count == 0)
            throw new BusinessException("振込可能な明細がありません。振込先口座の登録状況を確認してください。");

        string Cfg(string key, string fallback) =>
            config.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v : fallback;

        var header = new ZenginHeader
        {
            RequestorCode = Cfg("FB_REQUESTOR_CODE", "0000000000"),
            RequestorName = Cfg("FB_REQUESTOR_NAME", ""),
            TransferDate = payment.PaymentDate,
            BankCode = Cfg("FB_BANK_CODE", "0000"),
            BankName = Cfg("FB_BANK_NAME", ""),
            BranchCode = Cfg("FB_BRANCH_CODE", "000"),
            BranchName = Cfg("FB_BRANCH_NAME", ""),
            AccountType = Cfg("FB_ACCOUNT_TYPE", "1"),
            AccountNo = Cfg("FB_ACCOUNT_NO", "0000000"),
        };

        Directory.CreateDirectory(exportFolder);
        var fileName = $"FB_{payment.PaymentNo}_{DateTime.Now:yyyyMMddHHmmss}.txt";
        var path = Path.Combine(exportFolder, fileName);

        ZenginWriter.WriteFile(path, header, records);

        _db.Execute("UPDATE dbo.t_payment SET FbFileName = @F WHERE PaymentId = @Id;",
            ("@F", fileName), ("@Id", paymentId));

        _audit.Log(actor, "FB_EXPORTED", "PAYMENT", paymentId.ToString(),
            $"{fileName} {records.Count}件 {records.Sum(r => r.Amount):N0}円");

        return (path, records.Count, records.Sum(r => r.Amount), warnings);
    }

    private static void RequireAccounting(User actor)
    {
        if (!actor.IsAccountingStaff)
            throw new BusinessException("支払処理を行う権限がありません。経理担当者に依頼してください。");
    }
}
