using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 入金業務。得意先からの入金を登録し、発行済みの請求書に充当して売掛金を消し込む。
///
/// 確定時の仕訳 :
///   借) 普通預金 等      実際の入金額
///   借) 支払手数料       先方が差し引いた振込手数料 (税抜 + 控除対象外)
///   借) 仮払消費税等     手数料の控除対象消費税
///       貸) 売掛金       充当した合計
///       貸) 仮受金       充当しきれなかった額 (過入金)
/// </summary>
public sealed class ReceiptService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;
    private readonly InvoiceService _invoice;

    public ReceiptService(Database db, AuditService audit, MasterService master, InvoiceService invoice)
    {
        _db = db;
        _audit = audit;
        _master = master;
        _invoice = invoice;
    }

    /*================================================================
     * 参照
     *==============================================================*/

    private const string Select = @"
SELECT r.ReceiptId, r.ReceiptNo, r.PartnerCode, p.PartnerName, r.ReceiptDate,
       r.DepositAccountCode, a.AccountName AS DepositAccountName,
       r.Amount, r.FeeAmount, r.Status, r.JournalId, j.JournalNo,
       r.ConfirmedAt, r.ConfirmedByUserId, cu.UserName AS ConfirmedByName, r.Remarks,
       r.CreatedAt, r.CreatedByUserId, r.UpdatedAt, r.UpdatedByUserId, r.RowVer
FROM dbo.t_receipt r
INNER JOIN dbo.m_partner p ON p.PartnerCode = r.PartnerCode
INNER JOIN dbo.m_account a ON a.AccountCode = r.DepositAccountCode
LEFT JOIN dbo.t_journal j ON j.JournalId = r.JournalId
LEFT JOIN dbo.m_user cu ON cu.UserId = r.ConfirmedByUserId";

    private static Receipt Map(SqlDataReader r) => new()
    {
        ReceiptId = Database.GetInt(r, "ReceiptId"),
        ReceiptNo = Database.GetString(r, "ReceiptNo"),
        PartnerCode = Database.GetString(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        ReceiptDate = Database.GetDate(r, "ReceiptDate"),
        DepositAccountCode = Database.GetString(r, "DepositAccountCode"),
        DepositAccountName = Database.GetStringOrNull(r, "DepositAccountName"),
        Amount = Database.GetDecimal(r, "Amount"),
        FeeAmount = Database.GetDecimal(r, "FeeAmount"),
        Status = Database.GetString(r, "Status"),
        JournalId = Database.GetIntOrNull(r, "JournalId"),
        JournalNo = Database.GetStringOrNull(r, "JournalNo"),
        ConfirmedAt = Database.GetDateOrNull(r, "ConfirmedAt"),
        ConfirmedByUserId = Database.GetIntOrNull(r, "ConfirmedByUserId"),
        ConfirmedByName = Database.GetStringOrNull(r, "ConfirmedByName"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    public Receipt? Get(int receiptId, bool withDetails = true)
    {
        var r = _db.QueryFirst(Select + " WHERE r.ReceiptId = @Id;", Map, ("@Id", receiptId));
        if (r is null) return null;
        if (withDetails) r.Details = ListDetails(receiptId);
        return r;
    }

    public List<ReceiptDetail> ListDetails(int receiptId) => _db.Query(@"
SELECT d.ReceiptDetailId, d.ReceiptId, d.InvoiceId, d.AppliedAmount,
       i.InvoiceNo, i.Title, i.InvoiceDate, i.DueDate, i.Amount,
       /* 確定済みの入金は請求書の入金済額に反映されているため、自分の充当分を差し引く */
       i.ReceivedAmount - CASE WHEN r.Status = N'CONFIRMED' THEN d.AppliedAmount ELSE 0 END AS AlreadyReceived
FROM dbo.t_receipt_detail d
INNER JOIN dbo.t_receipt r ON r.ReceiptId = d.ReceiptId
INNER JOIN dbo.t_invoice i ON i.InvoiceId = d.InvoiceId
WHERE d.ReceiptId = @Id
ORDER BY i.DueDate, i.InvoiceNo;", r => new ReceiptDetail
    {
        ReceiptDetailId = Database.GetInt(r, "ReceiptDetailId"),
        ReceiptId = Database.GetInt(r, "ReceiptId"),
        InvoiceId = Database.GetInt(r, "InvoiceId"),
        AppliedAmount = Database.GetDecimal(r, "AppliedAmount"),
        InvoiceNo = Database.GetStringOrNull(r, "InvoiceNo"),
        InvoiceTitle = Database.GetStringOrNull(r, "Title"),
        InvoiceDate = Database.GetDateOrNull(r, "InvoiceDate"),
        DueDate = Database.GetDateOrNull(r, "DueDate"),
        InvoiceAmount = Database.GetDecimal(r, "Amount"),
        AlreadyReceived = Database.GetDecimal(r, "AlreadyReceived"),
    }, ("@Id", receiptId));

    public List<Receipt> Search(BillingFilter f) => _db.Query(Select + @"
WHERE (@From IS NULL OR r.ReceiptDate >= @From)
  AND (@To IS NULL OR r.ReceiptDate <= @To)
  AND (@Status IS NULL OR r.Status = @Status)
  AND (@Partner IS NULL OR r.PartnerCode = @Partner)
  AND (@Keyword IS NULL OR r.ReceiptNo LIKE @Keyword OR p.PartnerName LIKE @Keyword OR r.Remarks LIKE @Keyword)
ORDER BY r.ReceiptDate DESC, r.ReceiptNo DESC;",
        Map,
        ("@From", f.From?.Date), ("@To", f.To?.Date), ("@Status", f.Status),
        ("@Partner", f.PartnerCode),
        ("@Keyword", string.IsNullOrWhiteSpace(f.Keyword) ? null : $"%{f.Keyword.Trim()}%"));

    /// <summary>
    /// 得意先の未入金の請求書を、消込の候補として並べる。
    /// 期日の古い順に、入金額を自動で割り当てる。
    /// </summary>
    /// <summary>
    /// 入金額を、未入金の請求書へ古い順に充当した案を作る。
    ///
    /// <paramref name="reserved"/> には「まだ確定していない入金が、
    /// その請求書に対して既に押さえている額」を渡せる。
    /// 請求書の入金済額は確定した入金しか数えないため、
    /// 渡さないと同じ請求書を二重に充当した案ができてしまう。
    /// </summary>
    public List<ReceiptDetail> BuildCandidates(
        string partnerCode, decimal available, IReadOnlyDictionary<int, decimal>? reserved = null)
    {
        var remaining = available;
        var list = new List<ReceiptDetail>();

        foreach (var inv in _invoice.ListOpenByPartner(partnerCode))
        {
            var outstanding = inv.OutstandingAmount;
            if (reserved is not null && reserved.TryGetValue(inv.InvoiceId, out var taken))
                outstanding -= taken;

            if (outstanding <= 0m) continue;

            var applied = Math.Min(remaining, outstanding);
            if (applied < 0m) applied = 0m;
            remaining -= applied;

            list.Add(new ReceiptDetail
            {
                InvoiceId = inv.InvoiceId,
                InvoiceNo = inv.InvoiceNo,
                InvoiceTitle = inv.Title,
                InvoiceDate = inv.InvoiceDate,
                DueDate = inv.DueDate,
                InvoiceAmount = inv.Amount,
                AlreadyReceived = inv.ReceivedAmount,
                AppliedAmount = applied,
            });
        }

        return list;
    }

    /*================================================================
     * 入力チェック
     *==============================================================*/

    public List<ValidationIssue> Validate(Receipt receipt)
    {
        var issues = new List<ValidationIssue>();

        if (string.IsNullOrWhiteSpace(receipt.PartnerCode))
            issues.Add(new ValidationIssue(true, "得意先", "入金元の得意先を選択してください。"));

        if (receipt.Amount <= 0m)
            issues.Add(new ValidationIssue(true, "入金額", "入金額は 0 より大きい値にしてください。"));

        if (receipt.FeeAmount < 0m)
            issues.Add(new ValidationIssue(true, "振込手数料", "振込手数料に負の値は入力できません。"));

        if (string.IsNullOrWhiteSpace(receipt.DepositAccountCode))
            issues.Add(new ValidationIssue(true, "入金口座", "入金先の口座科目を選択してください。"));

        var applied = receipt.Details.Where(d => d.AppliedAmount > 0m).ToList();

        if (applied.Count == 0)
        {
            issues.Add(new ValidationIssue(false, "消込",
                "充当する請求書がありません。入金額の全額が仮受金に計上されます。"));
        }

        if (receipt.AppliedTotal > receipt.AvailableAmount)
        {
            issues.Add(new ValidationIssue(true, "消込",
                $"充当額の合計 {receipt.AppliedTotal:N0} 円が、入金額と手数料の合計 {receipt.AvailableAmount:N0} 円を超えています。"));
        }

        // 残額は画面の表示値ではなく、請求書の実データで判定する
        foreach (var d in applied)
        {
            var inv = _invoice.Get(d.InvoiceId, withLines: false);
            if (inv is null)
            {
                issues.Add(new ValidationIssue(true, "消込", "充当先の請求書が見つかりません。"));
                continue;
            }

            if (!inv.IsOpen)
            {
                issues.Add(new ValidationIssue(true, inv.InvoiceNo,
                    $"ステータスが「{inv.StatusName}」のため消し込めません。"));
                continue;
            }

            if (d.AppliedAmount > inv.OutstandingAmount)
            {
                issues.Add(new ValidationIssue(true, inv.InvoiceNo,
                    $"充当額 {d.AppliedAmount:N0} 円が残額 {inv.OutstandingAmount:N0} 円を超えています。"));
            }
        }

        if (receipt.SuspenseAmount > 0m)
        {
            issues.Add(new ValidationIssue(false, "過入金",
                $"充当しきれない {receipt.SuspenseAmount:N0} 円は仮受金に計上されます。"));
        }

        return issues;
    }

    /*================================================================
     * 登録・更新
     *==============================================================*/

    public int Save(User actor, Receipt receipt)
    {
        RequireAccounting(actor);

        if (receipt.ReceiptId != 0 && !receipt.IsEditable)
            throw new BusinessException($"ステータスが「{receipt.StatusName}」の入金は編集できません。");

        var errors = Validate(receipt).Where(i => i.IsError).ToList();
        if (errors.Count > 0)
            throw new BusinessException(string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}")));

        return _db.InTransaction((con, tx) =>
        {
            if (receipt.ReceiptId == 0)
            {
                receipt.ReceiptNo = NumberGenerator.NextReceiptNo(con, tx, receipt.ReceiptDate);
                receipt.Status = Codes.RcpDraft;

                var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_receipt
 (ReceiptNo, PartnerCode, ReceiptDate, DepositAccountCode, Amount, FeeAmount, Status,
  Remarks, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.ReceiptId
VALUES (@No, @Partner, @Date, @Acc, @Amount, @Fee, @Status, @Remarks, @User, @User);",
                    ("@No", receipt.ReceiptNo), ("@Partner", receipt.PartnerCode),
                    ("@Date", receipt.ReceiptDate.Date), ("@Acc", receipt.DepositAccountCode),
                    ("@Amount", receipt.Amount), ("@Fee", receipt.FeeAmount),
                    ("@Status", receipt.Status), ("@Remarks", receipt.Remarks), ("@User", actor.UserId));

                receipt.ReceiptId = Convert.ToInt32(id);
                AuditService.Log(con, tx, actor, "RECEIPT_CREATED", "RECEIPT", receipt.ReceiptId.ToString(),
                    $"{receipt.ReceiptNo} {receipt.PartnerName} {receipt.Amount:N0}円");
            }
            else
            {
                var cur = Database.QueryFirst(con, tx,
                    "SELECT Status, RowVer FROM dbo.t_receipt WITH (UPDLOCK) WHERE ReceiptId = @Id;",
                    r => new { Status = r.GetString(0), RowVer = (byte[])r[1] }, ("@Id", receipt.ReceiptId))
                    ?? throw new BusinessException("対象の入金が見つかりません。");

                if (cur.Status != Codes.RcpDraft)
                    throw new BusinessException($"ステータスが「{Codes.ReceiptStatusName(cur.Status)}」に変わっています。画面を再表示してください。");

                if (receipt.RowVer is not null && !cur.RowVer.SequenceEqual(receipt.RowVer))
                    throw new BusinessException("他の利用者がこの入金を更新しました。画面を再表示してからやり直してください。");

                Database.Execute(con, tx, @"
UPDATE dbo.t_receipt
SET PartnerCode = @Partner, ReceiptDate = @Date, DepositAccountCode = @Acc,
    Amount = @Amount, FeeAmount = @Fee, Remarks = @Remarks,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE ReceiptId = @Id;",
                    ("@Id", receipt.ReceiptId), ("@Partner", receipt.PartnerCode),
                    ("@Date", receipt.ReceiptDate.Date), ("@Acc", receipt.DepositAccountCode),
                    ("@Amount", receipt.Amount), ("@Fee", receipt.FeeAmount),
                    ("@Remarks", receipt.Remarks), ("@User", actor.UserId));

                Database.Execute(con, tx,
                    "DELETE FROM dbo.t_receipt_detail WHERE ReceiptId = @Id;", ("@Id", receipt.ReceiptId));

                AuditService.Log(con, tx, actor, "RECEIPT_UPDATED", "RECEIPT", receipt.ReceiptId.ToString(), receipt.ReceiptNo);
            }

            foreach (var d in receipt.Details.Where(x => x.AppliedAmount > 0m))
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_receipt_detail (ReceiptId, InvoiceId, AppliedAmount)
VALUES (@R, @I, @A);",
                    ("@R", receipt.ReceiptId), ("@I", d.InvoiceId), ("@A", d.AppliedAmount));
            }

            return receipt.ReceiptId;
        });
    }

    /*================================================================
     * 確定 (消込と仕訳)
     *==============================================================*/

    /// <summary>入金を確定し、売掛金を消し込んで仕訳を起票する。</summary>
    public int Confirm(User actor, int receiptId, bool postJournal)
    {
        RequireAccounting(actor);

        return _db.InTransaction((con, tx) =>
        {
            var head = LoadForUpdate(con, tx, receiptId);

            if (head.Status != Codes.RcpDraft)
                throw new BusinessException($"ステータスが「{head.StatusName}」の入金は確定できません。");

            var receipt = Get(receiptId) ?? throw new BusinessException("対象の入金が見つかりません。");

            /*--- 請求書ごとに残額を確認しながら消し込む ---*/
            foreach (var d in receipt.Details)
            {
                var inv = Database.QueryFirst(con, tx, @"
SELECT InvoiceNo, Status, Amount, ReceivedAmount
FROM dbo.t_invoice WITH (UPDLOCK) WHERE InvoiceId = @Id;",
                    r => new
                    {
                        No = r.GetString(0),
                        Status = r.GetString(1),
                        Amount = r.GetDecimal(2),
                        Received = r.GetDecimal(3),
                    }, ("@Id", d.InvoiceId))
                    ?? throw new BusinessException("充当先の請求書が見つかりません。");

                if (inv.Status is not (Codes.InvIssued or Codes.InvPartial))
                    throw new BusinessException($"{inv.No} : ステータスが「{Codes.InvoiceStatusName(inv.Status)}」のため消し込めません。");

                var outstanding = inv.Amount - inv.Received;
                if (d.AppliedAmount > outstanding)
                    throw new BusinessException($"{inv.No} : 充当額 {d.AppliedAmount:N0} 円が残額 {outstanding:N0} 円を超えています。");

                var received = inv.Received + d.AppliedAmount;
                var status = received >= inv.Amount ? Codes.InvPaid : Codes.InvPartial;

                Database.Execute(con, tx, @"
UPDATE dbo.t_invoice
SET ReceivedAmount = @Received, Status = @Status, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE InvoiceId = @Id;",
                    ("@Id", d.InvoiceId), ("@Received", received), ("@Status", status), ("@User", actor.UserId));
            }

            /*--- 仕訳 ---*/
            var journal = BuildReceiptJournal(receipt);
            var journalId = JournalService.CreateInternal(con, tx, actor, journal);
            if (postJournal) JournalService.PostInternal(con, tx, actor, journalId);

            Database.Execute(con, tx, @"
UPDATE dbo.t_receipt
SET Status = @Status, JournalId = @Jid, ConfirmedAt = SYSDATETIME(), ConfirmedByUserId = @User,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE ReceiptId = @Id;",
                ("@Id", receiptId), ("@Status", Codes.RcpConfirmed), ("@Jid", journalId), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "RECEIPT_CONFIRMED", "RECEIPT", receiptId.ToString(),
                $"{receipt.ReceiptNo} {receipt.Amount:N0}円 / 消込 {receipt.Details.Count} 件 → 仕訳 {journal.JournalNo}");

            return journalId;
        });
    }

    /// <summary>確定時に起票する仕訳 (画面のプレビューにも使う)。</summary>
    public Journal PreviewReceiptJournal(Receipt receipt) => BuildReceiptJournal(receipt);

    private Journal BuildReceiptJournal(Receipt receipt)
    {
        var accReceivable = _master.GetConfig(Codes.CfgAccReceivable, "1140");
        var accFee = _master.GetConfig(Codes.CfgAccBankFee, "6290");
        var accInputTax = _master.GetConfig(Codes.CfgAccInputTax, "1210");
        var accSuspense = _master.GetConfig(Codes.CfgAccSuspenseReceipt, "2150");

        var journal = new Journal
        {
            JournalDate = receipt.ReceiptDate.Date,
            JournalType = Codes.JnlNormal,
            Description = $"入金 {receipt.ReceiptNo} {receipt.PartnerName}",
            Status = Codes.JnlDraft,
            SourceType = "RECEIPT",
            SourceId = receipt.ReceiptId,
        };

        /*--- 借方 : 入金口座 ---*/
        journal.Lines.Add(new JournalLine
        {
            DrCr = Codes.Debit,
            AccountCode = receipt.DepositAccountCode,
            DeptCode = Codes.DeptCommon,
            Amount = receipt.Amount,
            Description = $"{receipt.PartnerName} 入金",
        });

        /*--- 借方 : 振込手数料 (税抜 + 控除対象外) と仮払消費税 ---*/
        if (receipt.FeeAmount > 0m)
        {
            var taxes = _master.ListTaxClasses(activeOnly: false)
                .ToDictionary(t => t.TaxCode, StringComparer.OrdinalIgnoreCase);
            var mode = TaxCalculator.ParseRounding(_master.GetConfig(Codes.CfgTaxRounding, "FLOOR"));

            // 振込手数料は金融機関からの課税仕入れ。適格請求書があるものとして扱う
            var feeTax = taxes.TryGetValue("T10", out var t) ? t : null;
            var fee = feeTax is null
                ? new TaxResult(receipt.FeeAmount, 0m, receipt.FeeAmount, 0m, 0m)
                : TaxCalculator.Calculate(receipt.FeeAmount, feeTax, hasInvoiceReg: true, transitionRate: 1m, mode);

            journal.Lines.Add(new JournalLine
            {
                DrCr = Codes.Debit,
                AccountCode = accFee,
                DeptCode = Codes.DeptCommon,
                Amount = fee.ExpenseCharge,
                TaxCode = feeTax?.TaxCode,
                TaxAmount = fee.DeductibleTax,
                Description = $"振込手数料 ({receipt.PartnerName} 負担分の当社控除)",
            });

            if (fee.DeductibleTax > 0m)
            {
                journal.Lines.Add(new JournalLine
                {
                    DrCr = Codes.Debit,
                    AccountCode = accInputTax,
                    DeptCode = Codes.DeptCommon,
                    Amount = fee.DeductibleTax,
                    Description = $"入金 {receipt.ReceiptNo} 手数料消費税",
                });
            }
        }

        /*--- 貸方 : 売掛金 ---*/
        var applied = receipt.AppliedTotal;
        if (applied > 0m)
        {
            journal.Lines.Add(new JournalLine
            {
                DrCr = Codes.Credit,
                AccountCode = accReceivable,
                DeptCode = Codes.DeptCommon,
                PartnerCode = receipt.PartnerCode,
                Amount = applied,
                Description = $"{receipt.PartnerName} 売掛金の消込",
            });
        }

        /*--- 貸方 : 仮受金 (過入金) ---*/
        var suspense = receipt.SuspenseAmount;
        if (suspense > 0m)
        {
            journal.Lines.Add(new JournalLine
            {
                DrCr = Codes.Credit,
                AccountCode = accSuspense,
                DeptCode = Codes.DeptCommon,
                PartnerCode = receipt.PartnerCode,
                Amount = suspense,
                Description = $"{receipt.PartnerName} 過入金 (充当先未定)",
            });
        }

        return journal;
    }

    /// <summary>入金の確定を取り消し、消込と仕訳を戻す。</summary>
    public void CancelConfirm(User actor, int receiptId, string reason)
    {
        RequireAccounting(actor);
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("確定を取り消す理由を入力してください。");

        _db.InTransaction((con, tx) =>
        {
            var head = LoadForUpdate(con, tx, receiptId);

            if (head.Status != Codes.RcpConfirmed)
                throw new BusinessException($"ステータスが「{head.StatusName}」の入金は取り消せません。");

            foreach (var d in ListDetails(receiptId))
            {
                var inv = Database.QueryFirst(con, tx, @"
SELECT InvoiceNo, Amount, ReceivedAmount FROM dbo.t_invoice WITH (UPDLOCK) WHERE InvoiceId = @Id;",
                    r => new { No = r.GetString(0), Amount = r.GetDecimal(1), Received = r.GetDecimal(2) },
                    ("@Id", d.InvoiceId));
                if (inv is null) continue;

                var received = inv.Received - d.AppliedAmount;
                if (received < 0m) received = 0m;
                var status = received <= 0m ? Codes.InvIssued
                    : received >= inv.Amount ? Codes.InvPaid
                    : Codes.InvPartial;

                Database.Execute(con, tx, @"
UPDATE dbo.t_invoice
SET ReceivedAmount = @Received, Status = @Status, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE InvoiceId = @Id;",
                    ("@Id", d.InvoiceId), ("@Received", received), ("@Status", status), ("@User", actor.UserId));
            }

            int? draftJournal = null;
            if (head.JournalId is { } journalId)
            {
                var status = Database.QueryFirst(con, tx,
                    "SELECT Status FROM dbo.t_journal WHERE JournalId = @Id;", r => r.GetString(0), ("@Id", journalId));

                if (status == Codes.JnlPosted)
                {
                    JournalService.ReverseInternal(con, tx, actor, journalId, DateTime.Today,
                        $"入金 {head.ReceiptNo} の確定取消 : {reason.Trim()}");
                }
                else if (status == Codes.JnlDraft)
                {
                    // C# 版の不具合を修正: 伝票の JournalId が外部キーで参照したまま仕訳を消すと FK 違反になるため、
                    // 参照を外した後 (下の UPDATE の後) に消す。
                    draftJournal = journalId;
                }
            }

            Database.Execute(con, tx, @"
UPDATE dbo.t_receipt
SET Status = @Status, JournalId = NULL, ConfirmedAt = NULL, ConfirmedByUserId = NULL,
    Remarks = LEFT(ISNULL(Remarks + N' / ', N'') + @Reason, 500),
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE ReceiptId = @Id;",
                ("@Id", receiptId), ("@Status", Codes.RcpDraft),
                ("@Reason", $"確定取消 : {reason.Trim()}"), ("@User", actor.UserId));

            if (draftJournal is { } draftId)
            {
                Database.Execute(con, tx, "DELETE FROM dbo.t_journal_line WHERE JournalId = @Id;", ("@Id", draftId));
                Database.Execute(con, tx, "DELETE FROM dbo.t_journal WHERE JournalId = @Id;", ("@Id", draftId));
            }

            AuditService.Log(con, tx, actor, "RECEIPT_CONFIRM_CANCELED", "RECEIPT", receiptId.ToString(),
                $"{head.ReceiptNo} の確定を取消 : {reason.Trim()}");
        });
    }

    public void Delete(User actor, int receiptId)
    {
        RequireAccounting(actor);

        _db.InTransaction((con, tx) =>
        {
            var head = LoadForUpdate(con, tx, receiptId);

            if (head.Status != Codes.RcpDraft)
                throw new BusinessException($"ステータスが「{head.StatusName}」の入金は削除できません。先に確定を取り消してください。");

            Database.Execute(con, tx, "DELETE FROM dbo.t_receipt_detail WHERE ReceiptId = @Id;", ("@Id", receiptId));
            Database.Execute(con, tx, "DELETE FROM dbo.t_receipt WHERE ReceiptId = @Id;", ("@Id", receiptId));

            AuditService.Log(con, tx, actor, "RECEIPT_DELETED", "RECEIPT", receiptId.ToString(), head.ReceiptNo);
        });
    }

    /*================================================================
     * 権限・ヘルパー
     *==============================================================*/

    private static void RequireAccounting(User actor)
    {
        if (!actor.IsAccountingStaff)
            throw new BusinessException("入金を登録・確定する権限がありません。経理担当者に依頼してください。");
    }

    private static Receipt LoadForUpdate(SqlConnection con, SqlTransaction tx, int receiptId)
        => Database.QueryFirst(con, tx, @"
SELECT ReceiptId, ReceiptNo, Status, Amount, FeeAmount, JournalId, CreatedByUserId
FROM dbo.t_receipt WITH (UPDLOCK) WHERE ReceiptId = @Id;", r => new Receipt
        {
            ReceiptId = Database.GetInt(r, "ReceiptId"),
            ReceiptNo = Database.GetString(r, "ReceiptNo"),
            Status = Database.GetString(r, "Status"),
            Amount = Database.GetDecimal(r, "Amount"),
            FeeAmount = Database.GetDecimal(r, "FeeAmount"),
            JournalId = Database.GetIntOrNull(r, "JournalId"),
            CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        }, ("@Id", receiptId))
            ?? throw new BusinessException("対象の入金が見つかりません。");
}
