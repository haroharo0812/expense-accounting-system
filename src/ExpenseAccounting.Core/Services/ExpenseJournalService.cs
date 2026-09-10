using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 経費精算 → 会計 の連携。承認済みの申請から仕訳と債務を自動起票する。
///
/// 仕訳パターン (税抜経理方式)
///
///  ■ 立替精算 (REIMBURSE)
///     借) 各費用科目        税抜額 + 控除対象外消費税
///     借) 仮払消費税等      控除対象消費税
///        貸) 未払金 (従業員)  税込合計
///
///  ■ 仮払精算 (ADVANCE)
///     借) 各費用科目 / 仮払消費税等
///        貸) 仮払金          仮払額
///     ・精算額 > 仮払額 : 貸) 未払金 (差額)      … 追加支給
///     ・精算額 < 仮払額 : 借) 未収入金 (差額)    … 返金対象
///
///  ■ 法人カード (CARD)
///     借) 各費用科目 / 仮払消費税等
///        貸) 未払金 (カード会社)  税込合計
/// </summary>
public sealed class ExpenseJournalService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly ExpenseService _expense;

    public ExpenseJournalService(Database db, AuditService audit, ExpenseService expense)
    {
        _db = db;
        _audit = audit;
        _expense = expense;
    }

    /// <summary>
    /// 承認済みの申請から仕訳 (未転記) と債務を起票する。戻り値は JournalId。
    /// </summary>
    /// <param name="journalDate">計上日。null なら承認完了日 (なければ申請日)。</param>
    public int Journalize(User actor, int requestId, DateTime? journalDate = null)
    {
        if (!actor.IsAccountingStaff)
            throw new BusinessException("仕訳を起票する権限がありません。経理担当者に依頼してください。");

        return _db.InTransaction((con, tx) => JournalizeInternal(con, tx, actor, requestId, journalDate));
    }

    /// <summary>複数申請の一括起票。</summary>
    public (List<int> JournalIds, List<string> Errors) JournalizeMany(User actor, IEnumerable<int> requestIds, DateTime? journalDate = null)
    {
        if (!actor.IsAccountingStaff)
            throw new BusinessException("仕訳を起票する権限がありません。経理担当者に依頼してください。");

        var ids = new List<int>();
        var errors = new List<string>();

        foreach (var reqId in requestIds)
        {
            try
            {
                ids.Add(_db.InTransaction((con, tx) => JournalizeInternal(con, tx, actor, reqId, journalDate)));
            }
            catch (BusinessException ex)
            {
                errors.Add($"申請ID {reqId}: {ex.Message}");
            }
        }
        return (ids, errors);
    }

    private int JournalizeInternal(SqlConnection con, SqlTransaction tx, User actor, int requestId, DateTime? journalDate)
    {
        var req = Database.QueryFirst(con, tx, @"
SELECT r.RequestId, r.RequestNo, r.ApplicantUserId, u.UserName AS ApplicantName, r.DeptCode,
       r.RequestDate, r.Title, r.PaymentMethod, r.AdvanceAmount, r.PartnerCode,
       r.TotalAmount, r.TotalTax, r.TotalNet, r.Status, r.CompletedAt, r.JournalId,
       u.BankCode, u.BranchCode, u.BankAccountType, u.BankAccountNo, u.BankAccountKana
FROM dbo.t_expense_request r WITH (UPDLOCK)
INNER JOIN dbo.m_user u ON u.UserId = r.ApplicantUserId
WHERE r.RequestId = @Id;", r => new
        {
            Id = Database.GetInt(r, "RequestId"),
            No = Database.GetString(r, "RequestNo"),
            ApplicantId = Database.GetInt(r, "ApplicantUserId"),
            ApplicantName = Database.GetString(r, "ApplicantName"),
            DeptCode = Database.GetString(r, "DeptCode"),
            RequestDate = Database.GetDate(r, "RequestDate"),
            Title = Database.GetString(r, "Title"),
            PaymentMethod = Database.GetString(r, "PaymentMethod"),
            AdvanceAmount = Database.GetDecimal(r, "AdvanceAmount"),
            PartnerCode = Database.GetStringOrNull(r, "PartnerCode"),
            TotalAmount = Database.GetDecimal(r, "TotalAmount"),
            TotalTax = Database.GetDecimal(r, "TotalTax"),
            Status = Database.GetString(r, "Status"),
            CompletedAt = Database.GetDateOrNull(r, "CompletedAt"),
            JournalId = Database.GetIntOrNull(r, "JournalId"),
        }, ("@Id", requestId))
            ?? throw new BusinessException("対象の申請が見つかりません。");

        if (req.Status != Codes.ReqApproved)
            throw new BusinessException($"{req.No} : ステータスが「{Codes.RequestStatusName(req.Status)}」です。承認済みの申請のみ起票できます。");

        if (req.JournalId is not null)
            throw new BusinessException($"{req.No} : 既に仕訳が起票されています。");

        var lines = Database.Query(con, tx, @"
SELECT [LineNo], ExpenseDate, CategoryCode, AccountCode, DeptCode, PartnerCode, Description,
       Amount, TaxCode, TaxAmount, NetAmount, DeductibleTax, NonDeductibleTax
FROM dbo.t_expense_line WHERE RequestId = @Id ORDER BY [LineNo];", r => new
        {
            LineNo = Database.GetInt(r, "LineNo"),
            AccountCode = Database.GetString(r, "AccountCode"),
            DeptCode = Database.GetString(r, "DeptCode"),
            PartnerCode = Database.GetStringOrNull(r, "PartnerCode"),
            Description = Database.GetString(r, "Description"),
            Amount = Database.GetDecimal(r, "Amount"),
            TaxCode = Database.GetString(r, "TaxCode"),
            NetAmount = Database.GetDecimal(r, "NetAmount"),
            DeductibleTax = Database.GetDecimal(r, "DeductibleTax"),
            NonDeductibleTax = Database.GetDecimal(r, "NonDeductibleTax"),
        }, ("@Id", requestId));

        if (lines.Count == 0)
            throw new BusinessException($"{req.No} : 明細がありません。");

        var accInputTax = MasterService.GetConfig(con, tx, Codes.CfgAccInputTax, "1210");
        var accAdvance = MasterService.GetConfig(con, tx, Codes.CfgAccAdvance, "1160");
        var accPayable = MasterService.GetConfig(con, tx, Codes.CfgAccPayableOther, "2120");
        var accReceivable = MasterService.GetConfig(con, tx, Codes.CfgAccReceivableOther, "1180");

        var date = (journalDate ?? req.CompletedAt ?? req.RequestDate).Date;

        var journal = new Journal
        {
            JournalDate = date,
            JournalType = Codes.JnlExpense,
            Description = $"経費精算 {req.No} {req.Title} ({req.ApplicantName})",
            Status = Codes.JnlDraft,
            SourceType = "EXPENSE_REQUEST",
            SourceId = requestId,
        };

        /*--- 借方 : 費用 (勘定科目 × 部門で集約) ---*/
        var groups = lines
            .GroupBy(l => (l.AccountCode, l.DeptCode))
            .OrderBy(g => g.Key.AccountCode).ThenBy(g => g.Key.DeptCode);

        foreach (var g in groups)
        {
            var amount = g.Sum(l => l.NetAmount + l.NonDeductibleTax);
            if (amount == 0m) continue;

            journal.Lines.Add(new JournalLine
            {
                DrCr = Codes.Debit,
                AccountCode = g.Key.AccountCode,
                DeptCode = g.Key.DeptCode,
                PartnerCode = g.Select(l => l.PartnerCode).Distinct().Count() == 1 ? g.First().PartnerCode : null,
                Amount = amount,
                TaxCode = g.Select(l => l.TaxCode).Distinct().Count() == 1 ? g.First().TaxCode : null,
                TaxAmount = g.Sum(l => l.DeductibleTax),
                Description = Shorten(string.Join(" / ", g.Select(l => l.Description).Distinct()), 200),
            });
        }

        /*--- 借方 : 仮払消費税等 ---*/
        var inputTax = lines.Sum(l => l.DeductibleTax);
        if (inputTax > 0m)
        {
            journal.Lines.Add(new JournalLine
            {
                DrCr = Codes.Debit,
                AccountCode = accInputTax,
                DeptCode = Codes.DeptCommon,
                Amount = inputTax,
                Description = $"経費精算 {req.No} 消費税",
            });
        }

        var debitTotal = journal.Lines.Sum(l => l.Amount);

        /*--- 貸方 ---*/
        int? payableId = null;
        decimal payableAmount = 0m;
        string payeeType = Codes.PayeeEmployee;
        string? payeePartner = null;

        switch (req.PaymentMethod)
        {
            case Codes.PayReimburse:
                journal.Lines.Add(new JournalLine
                {
                    DrCr = Codes.Credit,
                    AccountCode = accPayable,
                    DeptCode = Codes.DeptCommon,
                    Amount = debitTotal,
                    Description = $"{req.ApplicantName} 立替分",
                });
                payableAmount = debitTotal;
                payeeType = Codes.PayeeEmployee;
                break;

            case Codes.PayAdvance:
                {
                    journal.Lines.Add(new JournalLine
                    {
                        DrCr = Codes.Credit,
                        AccountCode = accAdvance,
                        DeptCode = req.DeptCode,
                        Amount = req.AdvanceAmount,
                        Description = $"{req.ApplicantName} 仮払金精算",
                    });

                    var diff = debitTotal - req.AdvanceAmount;
                    if (diff > 0m)
                    {
                        journal.Lines.Add(new JournalLine
                        {
                            DrCr = Codes.Credit,
                            AccountCode = accPayable,
                            DeptCode = Codes.DeptCommon,
                            Amount = diff,
                            Description = $"{req.ApplicantName} 仮払超過分 (追加支給)",
                        });
                        payableAmount = diff;
                        payeeType = Codes.PayeeEmployee;
                    }
                    else if (diff < 0m)
                    {
                        journal.Lines.Add(new JournalLine
                        {
                            DrCr = Codes.Debit,
                            AccountCode = accReceivable,
                            DeptCode = Codes.DeptCommon,
                            Amount = -diff,
                            Description = $"{req.ApplicantName} 仮払残 (返金予定)",
                        });
                    }
                    break;
                }

            case Codes.PayCard:
                if (string.IsNullOrWhiteSpace(req.PartnerCode))
                    throw new BusinessException($"{req.No} : 法人カードの取引先 (カード会社) が設定されていません。");

                journal.Lines.Add(new JournalLine
                {
                    DrCr = Codes.Credit,
                    AccountCode = accPayable,
                    DeptCode = Codes.DeptCommon,
                    PartnerCode = req.PartnerCode,
                    Amount = debitTotal,
                    Description = "法人カード利用分",
                });
                payableAmount = debitTotal;
                payeeType = Codes.PayeePartner;
                payeePartner = req.PartnerCode;
                break;

            default:
                throw new BusinessException($"{req.No} : 支払方法 '{req.PaymentMethod}' に対応する仕訳パターンがありません。");
        }

        var journalId = JournalService.CreateInternal(con, tx, actor, journal);

        /*--- 債務の登録 ---*/
        if (payableAmount > 0m)
        {
            var dueDate = new DateTime(date.Year, date.Month, 1).AddMonths(2).AddDays(-1); // 翌月末
            var payableNo = NumberGenerator.NextPayableNo(con, tx, date);

            var pid = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_payable
 (PayableNo, PayeeType, PayeeUserId, PayeePartnerCode, SourceType, SourceId,
  AccountCode, DueDate, Amount, PaidAmount, Status, Description)
OUTPUT INSERTED.PayableId
VALUES (@No, @Type, @UserId, @Partner, @SrcType, @SrcId, @Acc, @Due, @Amount, 0, @Status, @Desc);",
                ("@No", payableNo),
                ("@Type", payeeType),
                ("@UserId", payeeType == Codes.PayeeEmployee ? req.ApplicantId : (int?)null),
                ("@Partner", payeePartner),
                ("@SrcType", "EXPENSE_REQUEST"),
                ("@SrcId", requestId),
                ("@Acc", accPayable),
                ("@Due", dueDate),
                ("@Amount", payableAmount),
                ("@Status", Codes.PayableOpen),
                ("@Desc", $"経費精算 {req.No} {req.Title}"));

            payableId = Convert.ToInt32(pid);
        }

        Database.Execute(con, tx, @"
UPDATE dbo.t_expense_request
SET Status = @Status, JournalId = @Jid, PayableId = @Pid,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Id;",
            ("@Status", Codes.ReqJournalized), ("@Jid", journalId), ("@Pid", payableId),
            ("@User", actor.UserId), ("@Id", requestId));

        Database.Execute(con, tx, @"
INSERT INTO dbo.t_approval_history (RequestId, StepNo, ActionCode, ActorUserId, Comment)
VALUES (@Req, 0, @Action, @User, @Comment);",
            ("@Req", requestId), ("@Action", Codes.ActJournal), ("@User", actor.UserId),
            ("@Comment", $"仕訳 {journal.JournalNo} を起票 (計上日 {date:yyyy/MM/dd})"));

        AuditService.Log(con, tx, actor, "EXPENSE_JOURNALIZED", "EXPENSE", requestId.ToString(),
            $"{req.No} → 仕訳 {journal.JournalNo} / {debitTotal:N0}円");

        return journalId;
    }

    /// <summary>
    /// 起票済みの仕訳を取消して、申請を「承認済 (未起票)」に戻す。
    /// 転記済みの場合は赤伝を作成する。
    /// </summary>
    public void Unjournalize(User actor, int requestId, string reason)
    {
        if (!actor.IsAccountingStaff)
            throw new BusinessException("権限がありません。");
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("取消理由を入力してください。");

        _db.InTransaction((con, tx) =>
        {
            var req = Database.QueryFirst(con, tx, @"
SELECT RequestNo, Status, JournalId, PayableId
FROM dbo.t_expense_request WITH (UPDLOCK) WHERE RequestId = @Id;",
                r => new
                {
                    No = r.GetString(0),
                    Status = r.GetString(1),
                    JournalId = r.IsDBNull(2) ? (int?)null : r.GetInt32(2),
                    PayableId = r.IsDBNull(3) ? (int?)null : r.GetInt32(3),
                }, ("@Id", requestId))
                ?? throw new BusinessException("対象の申請が見つかりません。");

            if (req.Status != Codes.ReqJournalized)
                throw new BusinessException($"ステータスが「{Codes.RequestStatusName(req.Status)}」のため取消できません。支払済みの場合は支払を先に取消してください。");

            if (req.JournalId is null)
                throw new BusinessException("紐づく仕訳がありません。");

            if (req.PayableId is { } payableId)
            {
                var paid = Database.Scalar(con, tx,
                    "SELECT PaidAmount FROM dbo.t_payable WHERE PayableId = @Id;", ("@Id", payableId));
                if (paid is decimal p && p > 0m)
                    throw new BusinessException("既に一部または全部が支払われています。支払を先に取消してください。");

                Database.Execute(con, tx,
                    "UPDATE dbo.t_payable SET Status = @Status WHERE PayableId = @Id;",
                    ("@Status", Codes.PayableCanceled), ("@Id", payableId));
            }

            var jStatus = Database.Scalar(con, tx,
                "SELECT Status FROM dbo.t_journal WHERE JournalId = @Id;", ("@Id", req.JournalId.Value)) as string;

            if (jStatus == Codes.JnlDraft)
            {
                Database.Execute(con, tx,
                    "UPDATE dbo.t_expense_request SET JournalId = NULL WHERE RequestId = @Id;", ("@Id", requestId));
                Database.Execute(con, tx,
                    "DELETE FROM dbo.t_journal WHERE JournalId = @Id;", ("@Id", req.JournalId.Value));
            }
            else if (jStatus == Codes.JnlPosted)
            {
                // 転記済みは削除せず、赤伝で取消す
                var src = Database.QueryFirst(con, tx, @"
SELECT JournalNo, JournalDate, JournalType, Description FROM dbo.t_journal WHERE JournalId = @Id;",
                    r => new { No = r.GetString(0), Date = r.GetDateTime(1), Type = r.GetString(2), Desc = r.GetString(3) },
                    ("@Id", req.JournalId.Value))!;

                var srcLines = Database.Query(con, tx, @"
SELECT [LineNo], DrCr, AccountCode, DeptCode, PartnerCode, Amount, TaxCode, TaxAmount, Description
FROM dbo.t_journal_line WHERE JournalId = @Id ORDER BY [LineNo];", r => new JournalLine
                {
                    DrCr = r.GetString(1)[0] == Codes.Debit ? Codes.Credit : Codes.Debit,
                    AccountCode = r.GetString(2),
                    DeptCode = r.GetString(3),
                    PartnerCode = r.IsDBNull(4) ? null : r.GetString(4),
                    Amount = r.GetDecimal(5),
                    TaxCode = r.IsDBNull(6) ? null : r.GetString(6),
                    TaxAmount = -r.GetDecimal(7),
                    Description = r.IsDBNull(8) ? null : r.GetString(8),
                }, ("@Id", req.JournalId.Value));

                var rev = new Journal
                {
                    JournalDate = DateTime.Today,
                    JournalType = src.Type,
                    Description = $"【取消】{src.No} {src.Desc} / 理由: {reason}",
                    Status = Codes.JnlPosted,
                    SourceType = "EXPENSE_REQUEST",
                    SourceId = requestId,
                    ReversalOfId = req.JournalId,
                    Lines = srcLines,
                };
                rev.Recalculate();

                var newId = JournalService.CreateInternal(con, tx, actor, rev);
                Database.Execute(con, tx, @"
UPDATE dbo.t_journal SET Status = @Posted, PostedAt = SYSDATETIME(), PostedByUserId = @User
WHERE JournalId = @Id;", ("@Posted", Codes.JnlPosted), ("@User", actor.UserId), ("@Id", newId));

                Database.Execute(con, tx,
                    "UPDATE dbo.t_journal SET Status = @Rev WHERE JournalId = @Id;",
                    ("@Rev", Codes.JnlReversed), ("@Id", req.JournalId.Value));
            }
            else
            {
                throw new BusinessException("この仕訳は既に取消済みです。");
            }

            Database.Execute(con, tx, @"
UPDATE dbo.t_expense_request
SET Status = @Status, JournalId = NULL, PayableId = NULL,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Id;",
                ("@Status", Codes.ReqApproved), ("@User", actor.UserId), ("@Id", requestId));

            Database.Execute(con, tx, @"
INSERT INTO dbo.t_approval_history (RequestId, StepNo, ActionCode, ActorUserId, Comment)
VALUES (@Req, 0, @Action, @User, @Comment);",
                ("@Req", requestId), ("@Action", Codes.ActJournal), ("@User", actor.UserId),
                ("@Comment", $"仕訳起票を取消 / 理由: {reason}"));

            AuditService.Log(con, tx, actor, "EXPENSE_UNJOURNALIZED", "EXPENSE", requestId.ToString(),
                $"{req.No} / 理由: {reason}");
        });
    }

    /// <summary>起票前に仕訳イメージを組み立てて画面に表示するための試算 (DB更新なし)。</summary>
    public Journal PreviewJournal(int requestId, DateTime? journalDate = null)
    {
        var req = _expense.Get(requestId)
            ?? throw new BusinessException("対象の申請が見つかりません。");

        var accInputTax = _dbConfig(Codes.CfgAccInputTax, "1210");
        var accAdvance = _dbConfig(Codes.CfgAccAdvance, "1160");
        var accPayable = _dbConfig(Codes.CfgAccPayableOther, "2120");
        var accReceivable = _dbConfig(Codes.CfgAccReceivableOther, "1180");

        var date = (journalDate ?? req.CompletedAt ?? req.RequestDate).Date;
        var j = new Journal
        {
            JournalDate = date,
            JournalType = Codes.JnlExpense,
            Description = $"経費精算 {req.RequestNo} {req.Title} ({req.ApplicantName})",
            Status = Codes.JnlDraft,
        };

        foreach (var g in req.Lines.GroupBy(l => (l.AccountCode, l.DeptCode))
                                   .OrderBy(g => g.Key.AccountCode).ThenBy(g => g.Key.DeptCode))
        {
            var amount = g.Sum(l => l.ExpenseChargeAmount);
            if (amount == 0m) continue;
            j.Lines.Add(new JournalLine
            {
                DrCr = Codes.Debit,
                AccountCode = g.Key.AccountCode,
                AccountName = g.First().AccountName,
                DeptCode = g.Key.DeptCode,
                DeptName = g.First().DeptName,
                Amount = amount,
                TaxAmount = g.Sum(l => l.DeductibleTax),
                Description = Shorten(string.Join(" / ", g.Select(l => l.Description).Distinct()), 200),
            });
        }

        var inputTax = req.Lines.Sum(l => l.DeductibleTax);
        if (inputTax > 0m)
        {
            j.Lines.Add(new JournalLine
            {
                DrCr = Codes.Debit,
                AccountCode = accInputTax,
                DeptCode = Codes.DeptCommon,
                Amount = inputTax,
                Description = "消費税",
            });
        }

        var debitTotal = j.Lines.Sum(l => l.Amount);

        switch (req.PaymentMethod)
        {
            case Codes.PayReimburse:
                j.Lines.Add(new JournalLine { DrCr = Codes.Credit, AccountCode = accPayable, DeptCode = Codes.DeptCommon, Amount = debitTotal, Description = $"{req.ApplicantName} 立替分" });
                break;

            case Codes.PayAdvance:
                j.Lines.Add(new JournalLine { DrCr = Codes.Credit, AccountCode = accAdvance, DeptCode = req.DeptCode, Amount = req.AdvanceAmount, Description = "仮払金精算" });
                var diff = debitTotal - req.AdvanceAmount;
                if (diff > 0m)
                    j.Lines.Add(new JournalLine { DrCr = Codes.Credit, AccountCode = accPayable, DeptCode = Codes.DeptCommon, Amount = diff, Description = "仮払超過分 (追加支給)" });
                else if (diff < 0m)
                    j.Lines.Add(new JournalLine { DrCr = Codes.Debit, AccountCode = accReceivable, DeptCode = Codes.DeptCommon, Amount = -diff, Description = "仮払残 (返金予定)" });
                break;

            case Codes.PayCard:
                j.Lines.Add(new JournalLine { DrCr = Codes.Credit, AccountCode = accPayable, DeptCode = Codes.DeptCommon, PartnerCode = req.PartnerCode, PartnerName = req.PartnerName, Amount = debitTotal, Description = "法人カード利用分" });
                break;
        }

        // 科目名を補完する
        var accounts = _accountNames();
        foreach (var l in j.Lines)
        {
            if (string.IsNullOrEmpty(l.AccountName) && accounts.TryGetValue(l.AccountCode, out var name))
                l.AccountName = name;
        }

        j.Recalculate();
        return j;
    }

    private string _dbConfig(string key, string fallback) =>
        _db.Scalar("SELECT ConfigValue FROM dbo.m_system_config WHERE ConfigKey = @K;", ("@K", key)) as string ?? fallback;

    private Dictionary<string, string> _accountNames() =>
        _db.Query("SELECT AccountCode, AccountName FROM dbo.m_account;", r => (r.GetString(0), r.GetString(1)))
           .ToDictionary(x => x.Item1, x => x.Item2, StringComparer.OrdinalIgnoreCase);

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
}
