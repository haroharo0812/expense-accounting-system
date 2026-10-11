using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>経費申請の検索条件。</summary>
public sealed class ExpenseFilter
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Status { get; set; }
    public int? ApplicantUserId { get; set; }
    public string? DeptCode { get; set; }
    public string? Keyword { get; set; }
    /// <summary>true の場合、仕訳未起票 (承認済) のものだけを返す。</summary>
    public bool ApprovedOnly { get; set; }
}

/// <summary>経費精算ワークフロー。</summary>
public sealed class ExpenseService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;

    public ExpenseService(Database db, AuditService audit, MasterService master)
    {
        _db = db;
        _audit = audit;
        _master = master;
    }

    /*================================================================
     * 参照
     *==============================================================*/

    private const string RequestSelect = @"
SELECT r.RequestId, r.RequestNo, r.ApplicantUserId, u.UserName AS ApplicantName,
       r.DeptCode, d.DeptName, r.RequestDate, r.Title, r.PaymentMethod, r.AdvanceAmount,
       r.PartnerCode, p.PartnerName, r.TotalAmount, r.TotalTax, r.TotalNet, r.Status,
       r.CurrentStepNo, r.SubmittedAt, r.CompletedAt, r.JournalId, j.JournalNo, r.PayableId,
       r.Remarks, r.CreatedAt, r.CreatedByUserId, r.UpdatedAt, r.UpdatedByUserId, r.RowVer
FROM dbo.t_expense_request r
INNER JOIN dbo.m_user u ON u.UserId = r.ApplicantUserId
INNER JOIN dbo.m_department d ON d.DeptCode = r.DeptCode
LEFT JOIN dbo.m_partner p ON p.PartnerCode = r.PartnerCode
LEFT JOIN dbo.t_journal j ON j.JournalId = r.JournalId";

    private static ExpenseRequest MapRequest(SqlDataReader r) => new()
    {
        RequestId = Database.GetInt(r, "RequestId"),
        RequestNo = Database.GetString(r, "RequestNo"),
        ApplicantUserId = Database.GetInt(r, "ApplicantUserId"),
        ApplicantName = Database.GetStringOrNull(r, "ApplicantName"),
        DeptCode = Database.GetString(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        RequestDate = Database.GetDate(r, "RequestDate"),
        Title = Database.GetString(r, "Title"),
        PaymentMethod = Database.GetString(r, "PaymentMethod"),
        AdvanceAmount = Database.GetDecimal(r, "AdvanceAmount"),
        PartnerCode = Database.GetStringOrNull(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        TotalAmount = Database.GetDecimal(r, "TotalAmount"),
        TotalTax = Database.GetDecimal(r, "TotalTax"),
        TotalNet = Database.GetDecimal(r, "TotalNet"),
        Status = Database.GetString(r, "Status"),
        CurrentStepNo = Database.GetInt(r, "CurrentStepNo"),
        SubmittedAt = Database.GetDateOrNull(r, "SubmittedAt"),
        CompletedAt = Database.GetDateOrNull(r, "CompletedAt"),
        JournalId = Database.GetIntOrNull(r, "JournalId"),
        JournalNo = Database.GetStringOrNull(r, "JournalNo"),
        PayableId = Database.GetIntOrNull(r, "PayableId"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    private const string LineSelect = @"
SELECT l.LineId, l.RequestId, l.[LineNo], l.ExpenseDate, l.CategoryCode, c.CategoryName,
       l.AccountCode, a.AccountName, l.DeptCode, d.DeptName, l.PartnerCode, p.PartnerName,
       l.Description, l.Attendees, l.Amount, l.TaxCode, t.TaxName, l.TaxAmount, l.NetAmount,
       l.DeductibleTax, l.NonDeductibleTax, l.HasReceipt, l.HasInvoiceReg, l.InvoiceRegNo, l.ReceiptFileName
FROM dbo.t_expense_line l
INNER JOIN dbo.m_expense_category c ON c.CategoryCode = l.CategoryCode
INNER JOIN dbo.m_account a ON a.AccountCode = l.AccountCode
INNER JOIN dbo.m_department d ON d.DeptCode = l.DeptCode
INNER JOIN dbo.m_tax_class t ON t.TaxCode = l.TaxCode
LEFT JOIN dbo.m_partner p ON p.PartnerCode = l.PartnerCode";

    private static ExpenseLine MapLine(SqlDataReader r) => new()
    {
        LineId = Database.GetInt(r, "LineId"),
        RequestId = Database.GetInt(r, "RequestId"),
        LineNo = Database.GetInt(r, "LineNo"),
        ExpenseDate = Database.GetDate(r, "ExpenseDate"),
        CategoryCode = Database.GetString(r, "CategoryCode"),
        CategoryName = Database.GetStringOrNull(r, "CategoryName"),
        AccountCode = Database.GetString(r, "AccountCode"),
        AccountName = Database.GetStringOrNull(r, "AccountName"),
        DeptCode = Database.GetString(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        PartnerCode = Database.GetStringOrNull(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        Description = Database.GetString(r, "Description"),
        Attendees = Database.GetStringOrNull(r, "Attendees"),
        Amount = Database.GetDecimal(r, "Amount"),
        TaxCode = Database.GetString(r, "TaxCode"),
        TaxName = Database.GetStringOrNull(r, "TaxName"),
        TaxAmount = Database.GetDecimal(r, "TaxAmount"),
        NetAmount = Database.GetDecimal(r, "NetAmount"),
        DeductibleTax = Database.GetDecimal(r, "DeductibleTax"),
        NonDeductibleTax = Database.GetDecimal(r, "NonDeductibleTax"),
        HasReceipt = Database.GetBool(r, "HasReceipt"),
        HasInvoiceReg = Database.GetBool(r, "HasInvoiceReg"),
        InvoiceRegNo = Database.GetStringOrNull(r, "InvoiceRegNo"),
        ReceiptFileName = Database.GetStringOrNull(r, "ReceiptFileName"),
    };

    private const string TaskSelect = @"
SELECT t.TaskId, t.RequestId, t.StepNo, t.StepName, t.ApproverType, t.ApproverRole,
       t.ApproverUserId, au.UserName AS ApproverName, t.Status, t.ActedByUserId,
       cu.UserName AS ActedByName, t.ActedAt, t.Comment
FROM dbo.t_approval_task t
LEFT JOIN dbo.m_user au ON au.UserId = t.ApproverUserId
LEFT JOIN dbo.m_user cu ON cu.UserId = t.ActedByUserId";

    private static ApprovalTask MapTask(SqlDataReader r) => new()
    {
        TaskId = Database.GetInt(r, "TaskId"),
        RequestId = Database.GetInt(r, "RequestId"),
        StepNo = Database.GetInt(r, "StepNo"),
        StepName = Database.GetString(r, "StepName"),
        ApproverType = Database.GetString(r, "ApproverType"),
        ApproverRole = Database.GetStringOrNull(r, "ApproverRole"),
        ApproverUserId = Database.GetIntOrNull(r, "ApproverUserId"),
        ApproverName = Database.GetStringOrNull(r, "ApproverName"),
        Status = Database.GetString(r, "Status"),
        ActedByUserId = Database.GetIntOrNull(r, "ActedByUserId"),
        ActedByName = Database.GetStringOrNull(r, "ActedByName"),
        ActedAt = Database.GetDateOrNull(r, "ActedAt"),
        Comment = Database.GetStringOrNull(r, "Comment"),
    };

    public ExpenseRequest? Get(int requestId)
    {
        var req = _db.QueryFirst(RequestSelect + " WHERE r.RequestId = @Id;", MapRequest, ("@Id", requestId));
        if (req is null) return null;
        req.Lines = _db.Query(LineSelect + " WHERE l.RequestId = @Id ORDER BY l.[LineNo];", MapLine, ("@Id", requestId));
        req.Tasks = _db.Query(TaskSelect + " WHERE t.RequestId = @Id ORDER BY t.StepNo;", MapTask, ("@Id", requestId));
        return req;
    }

    public List<ExpenseRequest> Search(ExpenseFilter f)
    {
        return _db.Query(RequestSelect + @"
WHERE (@From IS NULL OR r.RequestDate >= @From)
  AND (@To IS NULL OR r.RequestDate <= @To)
  AND (@Status IS NULL OR r.Status = @Status)
  AND (@Applicant IS NULL OR r.ApplicantUserId = @Applicant)
  AND (@Dept IS NULL OR r.DeptCode = @Dept)
  AND (@Kw IS NULL OR r.Title LIKE @Kw OR r.RequestNo LIKE @Kw)
  AND (@ApprovedOnly = 0 OR (r.Status = @Approved AND r.JournalId IS NULL))
ORDER BY r.RequestId DESC;", MapRequest,
            ("@From", f.From?.Date), ("@To", f.To?.Date),
            ("@Status", string.IsNullOrWhiteSpace(f.Status) ? null : f.Status),
            ("@Applicant", f.ApplicantUserId),
            ("@Dept", string.IsNullOrWhiteSpace(f.DeptCode) ? null : f.DeptCode),
            ("@Kw", string.IsNullOrWhiteSpace(f.Keyword) ? null : $"%{f.Keyword}%"),
            ("@ApprovedOnly", f.ApprovedOnly),
            ("@Approved", Codes.ReqApproved));
    }

    public List<ApprovalHistory> GetHistory(int requestId)
    {
        return _db.Query(@"
SELECT h.HistoryId, h.RequestId, h.StepNo, h.ActionCode, h.ActorUserId,
       u.UserName AS ActorName, h.Comment, h.ActedAt
FROM dbo.t_approval_history h
INNER JOIN dbo.m_user u ON u.UserId = h.ActorUserId
WHERE h.RequestId = @Id
ORDER BY h.HistoryId;", r => new ApprovalHistory
        {
            HistoryId = Database.GetInt(r, "HistoryId"),
            RequestId = Database.GetInt(r, "RequestId"),
            StepNo = Database.GetInt(r, "StepNo"),
            ActionCode = Database.GetString(r, "ActionCode"),
            ActorUserId = Database.GetInt(r, "ActorUserId"),
            ActorName = Database.GetStringOrNull(r, "ActorName"),
            Comment = Database.GetStringOrNull(r, "Comment"),
            ActedAt = Database.GetDate(r, "ActedAt"),
        }, ("@Id", requestId));
    }

    /// <summary>自分が承認すべき申請の一覧。</summary>
    public List<ApprovalInboxItem> GetApprovalInbox(User user)
    {
        return _db.Query(@"
SELECT r.RequestId, r.RequestNo, r.RequestDate, u.UserName AS ApplicantName,
       d.DeptName, r.Title, r.TotalAmount, t.StepNo, t.StepName, r.SubmittedAt
FROM dbo.t_approval_task t
INNER JOIN dbo.t_expense_request r ON r.RequestId = t.RequestId
INNER JOIN dbo.m_user u ON u.UserId = r.ApplicantUserId
INNER JOIN dbo.m_department d ON d.DeptCode = r.DeptCode
WHERE t.Status = @Waiting
  AND r.Status = @Pending
  AND t.StepNo = r.CurrentStepNo
  AND r.ApplicantUserId <> @Me
  AND ( t.ApproverUserId = @Me
     OR (t.ApproverType = @RoleType AND t.ApproverRole = @MyRole) )
ORDER BY r.SubmittedAt;", r => new ApprovalInboxItem
        {
            RequestId = Database.GetInt(r, "RequestId"),
            RequestNo = Database.GetString(r, "RequestNo"),
            RequestDate = Database.GetDate(r, "RequestDate"),
            ApplicantName = Database.GetString(r, "ApplicantName"),
            DeptName = Database.GetString(r, "DeptName"),
            Title = Database.GetString(r, "Title"),
            TotalAmount = Database.GetDecimal(r, "TotalAmount"),
            StepNo = Database.GetInt(r, "StepNo"),
            StepName = Database.GetString(r, "StepName"),
            SubmittedAt = Database.GetDateOrNull(r, "SubmittedAt"),
        },
        ("@Waiting", Codes.TaskWaiting), ("@Pending", Codes.ReqPending),
        ("@Me", user.UserId), ("@RoleType", Codes.ApproverRole), ("@MyRole", user.RoleCode));
    }

    /*================================================================
     * 計算
     *==============================================================*/

    /// <summary>明細の消費税を再計算し、ヘッダの合計を更新する。</summary>
    public void Recalculate(ExpenseRequest req)
    {
        var taxes = _master.ListTaxClasses(activeOnly: false).ToDictionary(t => t.TaxCode, StringComparer.OrdinalIgnoreCase);
        var transitions = _master.ListInvoiceTransitions();
        var mode = TaxCalculator.ParseRounding(_master.GetConfig(Codes.CfgTaxRounding, "FLOOR"));

        foreach (var line in req.Lines)
        {
            if (!taxes.TryGetValue(line.TaxCode, out var tax))
                throw new BusinessException($"税区分 '{line.TaxCode}' が存在しません。");

            var rate = TaxCalculator.FindTransitionRate(transitions, line.ExpenseDate);
            TaxCalculator.Apply(line, tax, line.HasInvoiceReg, rate, mode);
        }

        req.TotalAmount = req.Lines.Sum(l => l.Amount);
        req.TotalTax = req.Lines.Sum(l => l.DeductibleTax);
        req.TotalNet = req.Lines.Sum(l => l.ExpenseChargeAmount);
    }

    /*================================================================
     * 入力チェック
     *==============================================================*/

    /// <summary>申請内容を検証する。エラーが1件でもあれば申請できない。</summary>
    public List<ValidationIssue> Validate(ExpenseRequest req)
    {
        var issues = new List<ValidationIssue>();

        if (string.IsNullOrWhiteSpace(req.Title))
            issues.Add(new ValidationIssue(true, "件名", "件名を入力してください。"));

        if (req.Lines.Count == 0)
            issues.Add(new ValidationIssue(true, "明細", "明細を1件以上入力してください。"));

        if (req.PaymentMethod == Codes.PayCard && string.IsNullOrWhiteSpace(req.PartnerCode))
            issues.Add(new ValidationIssue(true, "カード会社", "法人カードの場合はカード会社 (取引先) を指定してください。"));

        if (req.PaymentMethod == Codes.PayAdvance && req.AdvanceAmount <= 0)
            issues.Add(new ValidationIssue(true, "仮払金額", "仮払精算の場合は仮払金額を入力してください。"));

        if (req.PaymentMethod != Codes.PayAdvance && req.AdvanceAmount != 0)
            issues.Add(new ValidationIssue(true, "仮払金額", "仮払精算以外では仮払金額を0にしてください。"));

        var categories = _master.ListCategories(activeOnly: false).ToDictionary(c => c.CategoryCode, StringComparer.OrdinalIgnoreCase);
        var partners = _master.ListPartners(activeOnly: false).ToDictionary(p => p.PartnerCode, StringComparer.OrdinalIgnoreCase);
        var deadlineDays = int.TryParse(_master.GetConfig(Codes.CfgExpenseDeadline, "60"), out var dd) ? dd : 60;

        foreach (var line in req.Lines)
        {
            var target = $"明細{line.LineNo}";

            if (!categories.TryGetValue(line.CategoryCode, out var cat))
            {
                issues.Add(new ValidationIssue(true, target, $"費目 '{line.CategoryCode}' が存在しません。"));
                continue;
            }

            if (!cat.IsActive)
                issues.Add(new ValidationIssue(true, target, $"費目 '{cat.CategoryName}' は現在使用できません。"));

            if (line.Amount <= 0)
                issues.Add(new ValidationIssue(true, target, "金額は1円以上で入力してください。"));

            if (string.IsNullOrWhiteSpace(line.Description))
                issues.Add(new ValidationIssue(true, target, "摘要を入力してください。"));

            if (line.ExpenseDate > DateTime.Today)
                issues.Add(new ValidationIssue(true, target, $"発生日 {line.ExpenseDate:yyyy/MM/dd} が未来日です。"));

            var elapsed = (DateTime.Today - line.ExpenseDate.Date).TotalDays;
            if (elapsed > deadlineDays)
                issues.Add(new ValidationIssue(true, target,
                    $"発生日から{elapsed:0}日経過しています。申請期限は{deadlineDays}日以内です。経理へ相談してください。"));
            else if (elapsed > deadlineDays * 0.75)
                issues.Add(new ValidationIssue(false, target,
                    $"発生日から{elapsed:0}日経過しています (期限{deadlineDays}日)。早めに申請してください。"));

            if (cat.LimitPerLine is { } limit && line.Amount > limit)
                issues.Add(new ValidationIssue(true, target,
                    $"費目 '{cat.CategoryName}' の上限 {limit:N0} 円を超えています (申請額 {line.Amount:N0} 円)。"));

            if (!line.HasReceipt && line.Amount > cat.ReceiptRequiredOver)
                issues.Add(new ValidationIssue(true, target,
                    $"領収書が必要です (費目 '{cat.CategoryName}' は {cat.ReceiptRequiredOver:N0} 円超で領収書必須)。"));

            if (cat.RequiresAttendees && string.IsNullOrWhiteSpace(line.Attendees))
                issues.Add(new ValidationIssue(true, target,
                    $"費目 '{cat.CategoryName}' は参加者・相手先の記載が必要です。"));

            if (cat.RequiresPartner && string.IsNullOrWhiteSpace(line.PartnerCode))
                issues.Add(new ValidationIssue(true, target,
                    $"費目 '{cat.CategoryName}' は取引先の指定が必要です。"));

            if (!string.IsNullOrWhiteSpace(line.PartnerCode) && !partners.ContainsKey(line.PartnerCode))
                issues.Add(new ValidationIssue(true, target, $"取引先 '{line.PartnerCode}' が存在しません。"));

            // インボイス : 登録番号がない課税仕入れは控除額が減るため警告する
            if (line.TaxAmount > 0 && !line.HasInvoiceReg)
                issues.Add(new ValidationIssue(false, target,
                    $"適格請求書 (インボイス) なしとして計上します。控除対象外消費税 {line.NonDeductibleTax:N0} 円を費用に算入します。"));

            if (line.HasInvoiceReg && string.IsNullOrWhiteSpace(line.InvoiceRegNo))
                issues.Add(new ValidationIssue(false, target, "登録番号 (T+13桁) が未入力です。"));

            if (!string.IsNullOrWhiteSpace(line.InvoiceRegNo) && !IsValidInvoiceRegNo(line.InvoiceRegNo))
                issues.Add(new ValidationIssue(false, target,
                    $"登録番号 '{line.InvoiceRegNo}' の形式が正しくありません (T + 数字13桁)。"));
        }

        if (req.PaymentMethod == Codes.PayAdvance && req.AdvanceAmount > 0)
        {
            var diff = req.TotalAmount - req.AdvanceAmount;
            if (diff > 0)
                issues.Add(new ValidationIssue(false, "仮払精算",
                    $"仮払額を {diff:N0} 円超過しています。差額は未払金として追加支給します。"));
            else if (diff < 0)
                issues.Add(new ValidationIssue(false, "仮払精算",
                    $"仮払額が {(-diff):N0} 円余っています。差額は未収入金として返金対象になります。"));
        }

        return issues;
    }

    public static bool IsValidInvoiceRegNo(string? no)
    {
        if (string.IsNullOrWhiteSpace(no)) return false;
        var s = no.Trim();
        return s.Length == 14
            && (s[0] == 'T' || s[0] == 't')
            && s.Skip(1).All(char.IsAsciiDigit);
    }

    /*================================================================
     * 登録・更新・削除
     *==============================================================*/

    /// <summary>下書きの保存 (新規 / 更新)。RequestId を返す。</summary>
    public int Save(User actor, ExpenseRequest req)
    {
        if (req.RequestId != 0 && !req.IsEditable)
            throw new BusinessException($"ステータスが「{req.StatusName}」の申請は編集できません。");

        if (req.RequestId != 0 && req.ApplicantUserId != actor.UserId && !actor.IsAdmin)
            throw new BusinessException("他の利用者の申請は編集できません。");

        Recalculate(req);

        return _db.InTransaction((con, tx) =>
        {
            if (req.RequestId == 0)
            {
                req.RequestNo = NumberGenerator.NextExpenseNo(con, tx, req.RequestDate);
                req.Status = Codes.ReqDraft;

                var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_expense_request
 (RequestNo, ApplicantUserId, DeptCode, RequestDate, Title, PaymentMethod, AdvanceAmount,
  PartnerCode, TotalAmount, TotalTax, TotalNet, Status, CurrentStepNo, Remarks,
  CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.RequestId
VALUES (@No, @Applicant, @Dept, @Date, @Title, @Pm, @Adv, @Partner,
        @Total, @Tax, @Net, @Status, 0, @Remarks, @User, @User);",
                    ("@No", req.RequestNo), ("@Applicant", req.ApplicantUserId), ("@Dept", req.DeptCode),
                    ("@Date", req.RequestDate.Date), ("@Title", req.Title), ("@Pm", req.PaymentMethod),
                    ("@Adv", req.AdvanceAmount), ("@Partner", req.PartnerCode),
                    ("@Total", req.TotalAmount), ("@Tax", req.TotalTax), ("@Net", req.TotalNet),
                    ("@Status", req.Status), ("@Remarks", req.Remarks), ("@User", actor.UserId));

                req.RequestId = Convert.ToInt32(id);
                AuditService.Log(con, tx, actor, "EXPENSE_CREATED", "EXPENSE", req.RequestId.ToString(), req.RequestNo);
            }
            else
            {
                var cur = Database.QueryFirst(con, tx,
                    "SELECT Status, RowVer FROM dbo.t_expense_request WITH (UPDLOCK) WHERE RequestId = @Id;",
                    r => new { Status = r.GetString(0), RowVer = (byte[])r[1] }, ("@Id", req.RequestId))
                    ?? throw new BusinessException("対象の申請が見つかりません。");

                if (cur.Status is not (Codes.ReqDraft or Codes.ReqReturned))
                    throw new BusinessException($"ステータスが「{Codes.RequestStatusName(cur.Status)}」に変わっています。画面を再表示してください。");

                if (req.RowVer is not null && !cur.RowVer.SequenceEqual(req.RowVer))
                    throw new BusinessException("他の利用者がこの申請を更新しました。画面を再表示してからやり直してください。");

                Database.Execute(con, tx, @"
UPDATE dbo.t_expense_request
SET DeptCode = @Dept, RequestDate = @Date, Title = @Title, PaymentMethod = @Pm,
    AdvanceAmount = @Adv, PartnerCode = @Partner, TotalAmount = @Total, TotalTax = @Tax,
    TotalNet = @Net, Remarks = @Remarks, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Id;",
                    ("@Id", req.RequestId), ("@Dept", req.DeptCode), ("@Date", req.RequestDate.Date),
                    ("@Title", req.Title), ("@Pm", req.PaymentMethod), ("@Adv", req.AdvanceAmount),
                    ("@Partner", req.PartnerCode), ("@Total", req.TotalAmount), ("@Tax", req.TotalTax),
                    ("@Net", req.TotalNet), ("@Remarks", req.Remarks), ("@User", actor.UserId));

                Database.Execute(con, tx, "DELETE FROM dbo.t_expense_line WHERE RequestId = @Id;", ("@Id", req.RequestId));
                AuditService.Log(con, tx, actor, "EXPENSE_UPDATED", "EXPENSE", req.RequestId.ToString(), req.RequestNo);
            }

            var no = 1;
            foreach (var l in req.Lines)
            {
                l.LineNo = no++;
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_expense_line
 (RequestId, [LineNo], ExpenseDate, CategoryCode, AccountCode, DeptCode, PartnerCode,
  Description, Attendees, Amount, TaxCode, TaxAmount, NetAmount, DeductibleTax,
  NonDeductibleTax, HasReceipt, HasInvoiceReg, InvoiceRegNo, ReceiptFileName)
VALUES (@Req, @No, @Date, @Cat, @Acc, @Dept, @Partner, @Desc, @Att, @Amount, @Tax,
        @TaxAmt, @Net, @Ded, @NonDed, @Receipt, @Inv, @InvNo, @File);",
                    ("@Req", req.RequestId), ("@No", l.LineNo), ("@Date", l.ExpenseDate.Date),
                    ("@Cat", l.CategoryCode), ("@Acc", l.AccountCode), ("@Dept", l.DeptCode),
                    ("@Partner", string.IsNullOrWhiteSpace(l.PartnerCode) ? null : l.PartnerCode),
                    ("@Desc", l.Description), ("@Att", l.Attendees), ("@Amount", l.Amount),
                    ("@Tax", l.TaxCode), ("@TaxAmt", l.TaxAmount), ("@Net", l.NetAmount),
                    ("@Ded", l.DeductibleTax), ("@NonDed", l.NonDeductibleTax),
                    ("@Receipt", l.HasReceipt), ("@Inv", l.HasInvoiceReg),
                    ("@InvNo", l.InvoiceRegNo), ("@File", l.ReceiptFileName));
            }

            // C# 版の不具合を修正: 保存後に RowVer を読み直していなかったため、同じ画面で
            // もう一度保存する (申請に失敗して直してから再保存する) と「他の利用者が更新しました」で止まっていた。
            req.RowVer = Database.QueryFirst(con, tx, "SELECT RowVer FROM dbo.t_expense_request WHERE RequestId = @Id;",
                r => (byte[])r[0], ("@Id", req.RequestId));

            return req.RequestId;
        });
    }

    public void Delete(User actor, int requestId)
    {
        _db.InTransaction((con, tx) =>
        {
            var cur = Database.QueryFirst(con, tx,
                "SELECT Status, RequestNo, ApplicantUserId FROM dbo.t_expense_request WITH (UPDLOCK) WHERE RequestId = @Id;",
                r => new { Status = r.GetString(0), No = r.GetString(1), Applicant = r.GetInt32(2) }, ("@Id", requestId))
                ?? throw new BusinessException("対象の申請が見つかりません。");

            if (cur.Applicant != actor.UserId && !actor.IsAdmin)
                throw new BusinessException("他の利用者の申請は削除できません。");

            if (cur.Status != Codes.ReqDraft)
                throw new BusinessException("下書きの申請のみ削除できます。申請済みのものは取下げてください。");

            // C# 版の不具合を修正: 下書きを削除しても証憑の登録 (t_evidence) が残り、どの申請にも属さない証憑になっていた。
            // 登録だけを消す (ファイルの実体は消さない。証憑の「登録解除」と同じ)。フォルダをロックした証憑があれば削除しない。
            var locked = Convert.ToInt32(Database.Scalar(con, tx,
                "SELECT COUNT(*) FROM dbo.t_evidence WHERE SourceType = @T AND SourceId = @Id AND IsFolderLocked = 1;",
                ("@T", EvidenceSource.ExpenseRequest), ("@Id", requestId)));
            if (locked > 0)
                throw new BusinessException("フォルダをロックした証憑があるため削除できません。先にロックを解除してください。");
            Database.Execute(con, tx, "DELETE FROM dbo.t_evidence WHERE SourceType = @T AND SourceId = @Id;",
                ("@T", EvidenceSource.ExpenseRequest), ("@Id", requestId));

            Database.Execute(con, tx, "DELETE FROM dbo.t_expense_request WHERE RequestId = @Id;", ("@Id", requestId));
            AuditService.Log(con, tx, actor, "EXPENSE_DELETED", "EXPENSE", requestId.ToString(), cur.No);
        });
    }

    /*================================================================
     * ワークフロー
     *==============================================================*/

    /// <summary>申請する。承認ルートを構築し、承認待ちにする。</summary>
    public void Submit(User actor, int requestId, string? comment = null)
    {
        _db.InTransaction((con, tx) =>
        {
            var req = Database.QueryFirst(con, tx, RequestSelect + " WHERE r.RequestId = @Id;",
                MapRequest, ("@Id", requestId))
                ?? throw new BusinessException("対象の申請が見つかりません。");

            if (req.ApplicantUserId != actor.UserId && !actor.IsAdmin)
                throw new BusinessException("他の利用者の申請は提出できません。");

            if (!req.IsEditable)
                throw new BusinessException($"ステータスが「{req.StatusName}」の申請は提出できません。");

            req.Lines = Database.Query(con, tx, LineSelect + " WHERE l.RequestId = @Id ORDER BY l.[LineNo];",
                MapLine, ("@Id", requestId));

            var issues = Validate(req);
            var errors = issues.Where(i => i.IsError).ToList();
            if (errors.Count > 0)
                throw new BusinessException("入力内容にエラーがあります。\n\n" +
                    string.Join("\n", errors.Select(e => $"・{e.Target} : {e.Message}")));

            var steps = ApprovalRouteBuilder.Build(
                con, tx, ApprovalRouteBuilder.GroupExpense, req.TotalAmount,
                req.DeptCode, req.DeptName ?? req.DeptCode, req.ApplicantUserId);

            Database.Execute(con, tx, "DELETE FROM dbo.t_approval_task WHERE RequestId = @Id;", ("@Id", requestId));

            foreach (var s in steps)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_approval_task
 (RequestId, StepNo, StepName, ApproverType, ApproverRole, ApproverUserId, Status, ActedByUserId, ActedAt, Comment)
VALUES (@Req, @Step, @Name, @Type, @Role, @User, @Status, @ActedBy, @ActedAt, @Comment);",
                    ("@Req", requestId), ("@Step", s.StepNo), ("@Name", s.StepName),
                    ("@Type", s.ApproverType), ("@Role", s.ApproverRole), ("@User", s.ApproverUserId),
                    ("@Status", s.Status), ("@ActedBy", s.ActedByUserId), ("@ActedAt", s.ActedAt),
                    ("@Comment", s.Comment));
            }

            var firstWaiting = steps.FirstOrDefault(s => s.Status == Codes.TaskWaiting);

            if (firstWaiting is null)
            {
                // すべてスキップされた (申請者自身が全承認者) 場合は即承認済とする
                Database.Execute(con, tx, @"
UPDATE dbo.t_expense_request
SET Status = @Status, CurrentStepNo = 0, SubmittedAt = SYSDATETIME(), CompletedAt = SYSDATETIME(),
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Id;",
                    ("@Status", Codes.ReqApproved), ("@User", actor.UserId), ("@Id", requestId));
            }
            else
            {
                Database.Execute(con, tx, @"
UPDATE dbo.t_expense_request
SET Status = @Status, CurrentStepNo = @Step, SubmittedAt = SYSDATETIME(), CompletedAt = NULL,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Id;",
                    ("@Status", Codes.ReqPending), ("@Step", firstWaiting.StepNo),
                    ("@User", actor.UserId), ("@Id", requestId));
            }

            AddHistory(con, tx, requestId, 0, Codes.ActSubmit, actor.UserId, comment);
            AuditService.Log(con, tx, actor, "EXPENSE_SUBMITTED", "EXPENSE", requestId.ToString(),
                $"{req.RequestNo} {req.TotalAmount:N0}円");
        });
    }

    /// <summary>承認。最終ステップなら申請全体を承認済みにする。</summary>
    public void Approve(User actor, int requestId, string? comment)
        => ActOnTask(actor, requestId, comment, Codes.TaskApproved);

    /// <summary>却下 (ワークフロー終了)。</summary>
    public void Reject(User actor, int requestId, string comment)
    {
        if (string.IsNullOrWhiteSpace(comment))
            throw new BusinessException("却下する場合は理由を入力してください。");
        ActOnTask(actor, requestId, comment, Codes.TaskRejected);
    }

    /// <summary>差戻し (申請者が修正して再申請できる)。</summary>
    public void Return(User actor, int requestId, string comment)
    {
        if (string.IsNullOrWhiteSpace(comment))
            throw new BusinessException("差戻しの場合は理由を入力してください。");
        ActOnTask(actor, requestId, comment, Codes.TaskReturned);
    }

    private void ActOnTask(User actor, int requestId, string? comment, string action)
    {
        _db.InTransaction((con, tx) =>
        {
            var req = Database.QueryFirst(con, tx, @"
SELECT RequestId, RequestNo, ApplicantUserId, Status, CurrentStepNo, TotalAmount
FROM dbo.t_expense_request WITH (UPDLOCK) WHERE RequestId = @Id;",
                r => new
                {
                    Id = r.GetInt32(0),
                    No = r.GetString(1),
                    Applicant = r.GetInt32(2),
                    Status = r.GetString(3),
                    Step = r.GetInt32(4),
                    Total = r.GetDecimal(5),
                }, ("@Id", requestId))
                ?? throw new BusinessException("対象の申請が見つかりません。");

            if (req.Status != Codes.ReqPending)
                throw new BusinessException($"ステータスが「{Codes.RequestStatusName(req.Status)}」のため承認操作はできません。画面を再表示してください。");

            if (req.Applicant == actor.UserId)
                throw new BusinessException("自分自身の申請は承認できません。");

            var task = Database.QueryFirst(con, tx, @"
SELECT TaskId, StepNo, StepName, ApproverType, ApproverRole, ApproverUserId, Status
FROM dbo.t_approval_task WITH (UPDLOCK)
WHERE RequestId = @Id AND StepNo = @Step;",
                r => new
                {
                    TaskId = r.GetInt32(0),
                    StepNo = r.GetInt32(1),
                    StepName = r.GetString(2),
                    Type = r.GetString(3),
                    Role = r.IsDBNull(4) ? null : r.GetString(4),
                    UserId = r.IsDBNull(5) ? (int?)null : r.GetInt32(5),
                    Status = r.GetString(6),
                }, ("@Id", requestId), ("@Step", req.Step))
                ?? throw new BusinessException("承認タスクが見つかりません。");

            if (task.Status != Codes.TaskWaiting)
                throw new BusinessException("このステップは既に処理済みです。画面を再表示してください。");

            // 承認権限の確認 (管理者は代行できる)
            if (!ApprovalRouteBuilder.CanAct(actor, task.Type, task.Role, task.UserId))
                throw new BusinessException($"「{task.StepName}」を承認する権限がありません。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_approval_task
SET Status = @Status, ActedByUserId = @User, ActedAt = SYSDATETIME(), Comment = @Comment
WHERE TaskId = @TaskId;",
                ("@Status", action), ("@User", actor.UserId), ("@Comment", comment), ("@TaskId", task.TaskId));

            switch (action)
            {
                case Codes.TaskApproved:
                    {
                        var next = Database.Scalar(con, tx, @"
SELECT MIN(StepNo) FROM dbo.t_approval_task
WHERE RequestId = @Id AND StepNo > @Step AND Status = @Waiting;",
                            ("@Id", requestId), ("@Step", req.Step), ("@Waiting", Codes.TaskWaiting));

                        if (next is null)
                        {
                            Database.Execute(con, tx, @"
UPDATE dbo.t_expense_request
SET Status = @Status, CurrentStepNo = 0, CompletedAt = SYSDATETIME(),
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Id;",
                                ("@Status", Codes.ReqApproved), ("@User", actor.UserId), ("@Id", requestId));
                        }
                        else
                        {
                            Database.Execute(con, tx, @"
UPDATE dbo.t_expense_request
SET CurrentStepNo = @Next, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Id;",
                                ("@Next", Convert.ToInt32(next)), ("@User", actor.UserId), ("@Id", requestId));
                        }

                        AddHistory(con, tx, requestId, task.StepNo, Codes.ActApprove, actor.UserId, comment);
                        AuditService.Log(con, tx, actor, "EXPENSE_APPROVED", "EXPENSE", requestId.ToString(),
                            $"{req.No} step{task.StepNo} {task.StepName}");
                        break;
                    }

                case Codes.TaskRejected:
                    Database.Execute(con, tx, @"
UPDATE dbo.t_expense_request
SET Status = @Status, CurrentStepNo = 0, CompletedAt = SYSDATETIME(),
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Id;",
                        ("@Status", Codes.ReqRejected), ("@User", actor.UserId), ("@Id", requestId));
                    AddHistory(con, tx, requestId, task.StepNo, Codes.ActReject, actor.UserId, comment);
                    AuditService.Log(con, tx, actor, "EXPENSE_REJECTED", "EXPENSE", requestId.ToString(), req.No);
                    break;

                case Codes.TaskReturned:
                    Database.Execute(con, tx, @"
UPDATE dbo.t_expense_request
SET Status = @Status, CurrentStepNo = 0, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Id;",
                        ("@Status", Codes.ReqReturned), ("@User", actor.UserId), ("@Id", requestId));
                    AddHistory(con, tx, requestId, task.StepNo, Codes.ActReturn, actor.UserId, comment);
                    AuditService.Log(con, tx, actor, "EXPENSE_RETURNED", "EXPENSE", requestId.ToString(), req.No);
                    break;
            }
        });
    }

    /// <summary>申請の取下げ。申請者のみ、承認完了前に限る。</summary>
    public void Cancel(User actor, int requestId, string comment)
    {
        _db.InTransaction((con, tx) =>
        {
            var cur = Database.QueryFirst(con, tx,
                "SELECT Status, RequestNo, ApplicantUserId FROM dbo.t_expense_request WITH (UPDLOCK) WHERE RequestId = @Id;",
                r => new { Status = r.GetString(0), No = r.GetString(1), Applicant = r.GetInt32(2) }, ("@Id", requestId))
                ?? throw new BusinessException("対象の申請が見つかりません。");

            if (cur.Applicant != actor.UserId && !actor.IsAdmin)
                throw new BusinessException("他の利用者の申請は取下げできません。");

            if (cur.Status is not (Codes.ReqDraft or Codes.ReqPending or Codes.ReqReturned))
                throw new BusinessException($"ステータスが「{Codes.RequestStatusName(cur.Status)}」の申請は取下げできません。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_expense_request
SET Status = @Status, CurrentStepNo = 0, CompletedAt = SYSDATETIME(),
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Id;",
                ("@Status", Codes.ReqCanceled), ("@User", actor.UserId), ("@Id", requestId));

            Database.Execute(con, tx, @"
UPDATE dbo.t_approval_task SET Status = @Skipped
WHERE RequestId = @Id AND Status = @Waiting;",
                ("@Skipped", Codes.TaskSkipped), ("@Id", requestId), ("@Waiting", Codes.TaskWaiting));

            AddHistory(con, tx, requestId, 0, Codes.ActCancel, actor.UserId, comment);
            AuditService.Log(con, tx, actor, "EXPENSE_CANCELED", "EXPENSE", requestId.ToString(), cur.No);
        });
    }

    private static void AddHistory(SqlConnection con, SqlTransaction tx, int requestId, int stepNo,
        string action, int actorUserId, string? comment)
    {
        Database.Execute(con, tx, @"
INSERT INTO dbo.t_approval_history (RequestId, StepNo, ActionCode, ActorUserId, Comment)
VALUES (@Req, @Step, @Action, @User, @Comment);",
            ("@Req", requestId), ("@Step", stepNo), ("@Action", action),
            ("@User", actorUserId), ("@Comment", comment));
    }
}
