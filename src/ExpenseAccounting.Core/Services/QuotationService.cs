using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 見積の管理。
///
/// 購買・稟議などの申請に対して取引先ごとの見積を登録し、比較したうえで 1 件を採用する。
/// 採用した見積は発注の根拠となり、同じ申請の他の見積は自動的に不採用になる。
///
/// 金額は本システム共通の扱いに合わせて税込で保持し、消費税は明細単位で計算する。
/// 取引先が適格請求書発行事業者でない場合は、経費精算と同じ経過措置の控除割合を適用する。
/// </summary>
public sealed class QuotationService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;

    public QuotationService(Database db, AuditService audit, MasterService master)
    {
        _db = db;
        _audit = audit;
        _master = master;
    }

    /*================================================================
     * 参照
     *==============================================================*/

    private const string Select = @"
SELECT q.QuotationId, q.QuotationNo, q.RequestId, gr.RequestNo, gr.Title AS RequestTitle,
       gr.Status AS RequestStatus, q.PartnerCode, p.PartnerName, q.PartnerQuoteNo, q.Title,
       q.QuotationDate, q.ValidUntil, q.DeliveryDays, q.PaymentTerms,
       q.Amount, q.TaxAmount, q.NetAmount, q.Status, q.DecidedAt, q.DecidedByUserId,
       du.UserName AS DecidedByName, q.DecisionReason, q.Remarks,
       q.CreatedAt, q.CreatedByUserId, q.UpdatedAt, q.UpdatedByUserId, q.RowVer
FROM dbo.t_quotation q
INNER JOIN dbo.m_partner p ON p.PartnerCode = q.PartnerCode
LEFT JOIN dbo.t_general_request gr ON gr.RequestId = q.RequestId
LEFT JOIN dbo.m_user du ON du.UserId = q.DecidedByUserId";

    private static Quotation Map(SqlDataReader r) => new()
    {
        QuotationId = Database.GetInt(r, "QuotationId"),
        QuotationNo = Database.GetString(r, "QuotationNo"),
        RequestId = Database.GetIntOrNull(r, "RequestId"),
        RequestNo = Database.GetStringOrNull(r, "RequestNo"),
        RequestTitle = Database.GetStringOrNull(r, "RequestTitle"),
        RequestStatus = Database.GetStringOrNull(r, "RequestStatus"),
        PartnerCode = Database.GetString(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        PartnerQuoteNo = Database.GetStringOrNull(r, "PartnerQuoteNo"),
        Title = Database.GetString(r, "Title"),
        QuotationDate = Database.GetDate(r, "QuotationDate"),
        ValidUntil = Database.GetDateOrNull(r, "ValidUntil"),
        DeliveryDays = Database.GetIntOrNull(r, "DeliveryDays"),
        PaymentTerms = Database.GetStringOrNull(r, "PaymentTerms"),
        Amount = Database.GetDecimal(r, "Amount"),
        TaxAmount = Database.GetDecimal(r, "TaxAmount"),
        NetAmount = Database.GetDecimal(r, "NetAmount"),
        Status = Database.GetString(r, "Status"),
        DecidedAt = Database.GetDateOrNull(r, "DecidedAt"),
        DecidedByUserId = Database.GetIntOrNull(r, "DecidedByUserId"),
        DecidedByName = Database.GetStringOrNull(r, "DecidedByName"),
        DecisionReason = Database.GetStringOrNull(r, "DecisionReason"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    private static QuotationLine MapLine(SqlDataReader r) => new()
    {
        QuotationLineId = Database.GetInt(r, "QuotationLineId"),
        QuotationId = Database.GetInt(r, "QuotationId"),
        LineNo = Database.GetInt(r, "LineNo"),
        ItemName = Database.GetString(r, "ItemName"),
        Spec = Database.GetStringOrNull(r, "Spec"),
        Quantity = Database.GetDecimal(r, "Quantity"),
        UnitName = Database.GetStringOrNull(r, "UnitName"),
        UnitPrice = Database.GetDecimal(r, "UnitPrice"),
        Amount = Database.GetDecimal(r, "Amount"),
        TaxCode = Database.GetString(r, "TaxCode"),
        TaxAmount = Database.GetDecimal(r, "TaxAmount"),
        NetAmount = Database.GetDecimal(r, "NetAmount"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
    };

    public Quotation? Get(int quotationId, bool withLines = true)
    {
        var q = _db.QueryFirst(Select + " WHERE q.QuotationId = @Id;", Map, ("@Id", quotationId));
        if (q is null) return null;
        if (withLines) q.Lines = ListLines(quotationId);
        return q;
    }

    public List<QuotationLine> ListLines(int quotationId) => _db.Query(@"
SELECT QuotationLineId, QuotationId, [LineNo], ItemName, Spec, Quantity, UnitName,
       UnitPrice, Amount, TaxCode, TaxAmount, NetAmount, Remarks
FROM dbo.t_quotation_line WHERE QuotationId = @Id ORDER BY [LineNo];",
        MapLine, ("@Id", quotationId));

    /// <summary>1つの申請に紐づく見積の一覧 (比較表示用)。</summary>
    public List<Quotation> ListByRequest(int requestId) =>
        _db.Query(Select + @"
WHERE q.RequestId = @Id
ORDER BY CASE q.Status WHEN N'ADOPTED' THEN 0 ELSE 1 END, q.Amount, q.QuotationNo;",
            Map, ("@Id", requestId));

    public List<Quotation> Search(ProcurementFilter f) => _db.Query(Select + @"
WHERE (@From IS NULL OR q.QuotationDate >= @From)
  AND (@To IS NULL OR q.QuotationDate <= @To)
  AND (@Status IS NULL OR q.Status = @Status)
  AND (@Partner IS NULL OR q.PartnerCode = @Partner)
  AND (@RequestId IS NULL OR q.RequestId = @RequestId)
  AND (@CreatedBy IS NULL OR q.CreatedByUserId = @CreatedBy)
  AND (@Keyword IS NULL OR q.Title LIKE @Keyword OR q.QuotationNo LIKE @Keyword
       OR q.PartnerQuoteNo LIKE @Keyword OR p.PartnerName LIKE @Keyword)
ORDER BY q.QuotationDate DESC, q.QuotationNo DESC;",
        Map,
        ("@From", f.From?.Date), ("@To", f.To?.Date), ("@Status", f.Status),
        ("@Partner", f.PartnerCode), ("@RequestId", f.RequestId),
        ("@CreatedBy", f.CreatedByUserId),
        ("@Keyword", string.IsNullOrWhiteSpace(f.Keyword) ? null : $"%{f.Keyword.Trim()}%"));

    /*================================================================
     * 金額の再計算
     *==============================================================*/

    /// <summary>
    /// 明細の税込金額 (数量 × 単価) と消費税を計算し、ヘッダの合計に反映する。
    /// 取引先が適格請求書発行事業者でない場合は経過措置の控除割合を適用する。
    /// </summary>
    public void Recalculate(Quotation q)
    {
        var taxes = _master.ListTaxClasses(activeOnly: false)
            .ToDictionary(t => t.TaxCode, StringComparer.OrdinalIgnoreCase);
        var mode = TaxCalculator.ParseRounding(_master.GetConfig(Codes.CfgTaxRounding, "FLOOR"));
        var transitions = _master.ListInvoiceTransitions();
        var rate = TaxCalculator.FindTransitionRate(transitions, q.QuotationDate);
        var hasInvoiceReg = _master.GetPartner(q.PartnerCode)?.HasInvoiceReg ?? false;

        var no = 1;
        foreach (var line in q.Lines)
        {
            line.LineNo = no++;
            line.Amount = decimal.Round(line.Quantity * line.UnitPrice, 0, MidpointRounding.AwayFromZero);

            if (!taxes.TryGetValue(line.TaxCode, out var tax))
                throw new BusinessException($"税区分 '{line.TaxCode}' が存在しません。");

            var r = TaxCalculator.Calculate(line.Amount, tax, hasInvoiceReg, rate, mode);
            line.TaxAmount = r.TaxAmount;
            line.NetAmount = r.NetAmount;
        }

        q.Amount = q.Lines.Sum(l => l.Amount);
        q.TaxAmount = q.Lines.Sum(l => l.TaxAmount);
        q.NetAmount = q.Lines.Sum(l => l.NetAmount);
    }

    /*================================================================
     * 入力チェック
     *==============================================================*/

    public List<ValidationIssue> Validate(Quotation q)
    {
        var issues = new List<ValidationIssue>();

        if (string.IsNullOrWhiteSpace(q.Title))
            issues.Add(new ValidationIssue(true, "件名", "件名を入力してください。"));

        if (string.IsNullOrWhiteSpace(q.PartnerCode))
            issues.Add(new ValidationIssue(true, "取引先", "見積の提出元となる取引先を選択してください。"));

        if (q.Lines.Count == 0)
            issues.Add(new ValidationIssue(true, "明細", "明細を1件以上入力してください。"));

        if (q.ValidUntil is { } v && v.Date < q.QuotationDate.Date)
            issues.Add(new ValidationIssue(true, "有効期限", "有効期限は見積日以降の日付にしてください。"));

        foreach (var l in q.Lines)
        {
            if (string.IsNullOrWhiteSpace(l.ItemName))
                issues.Add(new ValidationIssue(true, $"明細{l.LineNo}", "品名を入力してください。"));
            if (l.Quantity <= 0)
                issues.Add(new ValidationIssue(true, $"明細{l.LineNo}", "数量は 0 より大きい値にしてください。"));
            if (l.UnitPrice < 0)
                issues.Add(new ValidationIssue(true, $"明細{l.LineNo}", "単価に負の値は入力できません。"));
        }

        if (q.Amount <= 0)
            issues.Add(new ValidationIssue(false, "金額", "見積金額が 0 円です。内容を確認してください。"));

        var partner = string.IsNullOrWhiteSpace(q.PartnerCode) ? null : _master.GetPartner(q.PartnerCode);
        if (partner is not null && !partner.HasInvoiceReg)
        {
            issues.Add(new ValidationIssue(false, "インボイス",
                $"{partner.PartnerName} は適格請求書発行事業者として登録されていません。仕入税額控除は経過措置の割合が適用されます。"));
        }

        return issues;
    }

    /*================================================================
     * 登録・更新
     *==============================================================*/

    public int Save(User actor, Quotation q)
    {
        if (q.QuotationId != 0 && !q.IsEditable)
            throw new BusinessException($"ステータスが「{q.StatusName}」の見積は編集できません。");

        RequireEditPermission(actor, q);
        Recalculate(q);

        var errors = Validate(q).Where(i => i.IsError).ToList();
        if (errors.Count > 0)
            throw new BusinessException(string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}")));

        return _db.InTransaction((con, tx) =>
        {
            if (q.RequestId is { } reqId)
            {
                var exists = Database.Scalar(con, tx,
                    "SELECT 1 FROM dbo.t_general_request WHERE RequestId = @Id;", ("@Id", reqId));
                if (exists is null)
                    throw new BusinessException("紐づけ先の申請が見つかりません。");
            }

            if (q.QuotationId == 0)
            {
                q.QuotationNo = NumberGenerator.NextQuotationNo(con, tx, q.QuotationDate);
                if (string.IsNullOrWhiteSpace(q.Status)) q.Status = Codes.QuoDraft;

                var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_quotation
 (QuotationNo, RequestId, PartnerCode, PartnerQuoteNo, Title, QuotationDate, ValidUntil,
  DeliveryDays, PaymentTerms, Amount, TaxAmount, NetAmount, Status, Remarks,
  CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.QuotationId
VALUES (@No, @Req, @Partner, @PQNo, @Title, @Date, @Valid, @Days, @Terms,
        @Amount, @Tax, @Net, @Status, @Remarks, @User, @User);",
                    ("@No", q.QuotationNo), ("@Req", q.RequestId), ("@Partner", q.PartnerCode),
                    ("@PQNo", q.PartnerQuoteNo), ("@Title", q.Title), ("@Date", q.QuotationDate.Date),
                    ("@Valid", q.ValidUntil?.Date), ("@Days", q.DeliveryDays), ("@Terms", q.PaymentTerms),
                    ("@Amount", q.Amount), ("@Tax", q.TaxAmount), ("@Net", q.NetAmount),
                    ("@Status", q.Status), ("@Remarks", q.Remarks), ("@User", actor.UserId));

                q.QuotationId = Convert.ToInt32(id);
                AuditService.Log(con, tx, actor, "QUOTATION_CREATED", "QUOTATION", q.QuotationId.ToString(),
                    $"{q.QuotationNo} {q.PartnerName} {q.Amount:N0}円");
            }
            else
            {
                var cur = Database.QueryFirst(con, tx,
                    "SELECT Status, RowVer FROM dbo.t_quotation WITH (UPDLOCK) WHERE QuotationId = @Id;",
                    r => new { Status = r.GetString(0), RowVer = (byte[])r[1] }, ("@Id", q.QuotationId))
                    ?? throw new BusinessException("対象の見積が見つかりません。");

                if (cur.Status is not (Codes.QuoDraft or Codes.QuoReceived))
                    throw new BusinessException($"ステータスが「{Codes.QuotationStatusName(cur.Status)}」に変わっています。画面を再表示してください。");

                if (q.RowVer is not null && !cur.RowVer.SequenceEqual(q.RowVer))
                    throw new BusinessException("他の利用者がこの見積を更新しました。画面を再表示してからやり直してください。");

                Database.Execute(con, tx, @"
UPDATE dbo.t_quotation
SET RequestId = @Req, PartnerCode = @Partner, PartnerQuoteNo = @PQNo, Title = @Title,
    QuotationDate = @Date, ValidUntil = @Valid, DeliveryDays = @Days, PaymentTerms = @Terms,
    Amount = @Amount, TaxAmount = @Tax, NetAmount = @Net, Status = @Status, Remarks = @Remarks,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE QuotationId = @Id;",
                    ("@Id", q.QuotationId), ("@Req", q.RequestId), ("@Partner", q.PartnerCode),
                    ("@PQNo", q.PartnerQuoteNo), ("@Title", q.Title), ("@Date", q.QuotationDate.Date),
                    ("@Valid", q.ValidUntil?.Date), ("@Days", q.DeliveryDays), ("@Terms", q.PaymentTerms),
                    ("@Amount", q.Amount), ("@Tax", q.TaxAmount), ("@Net", q.NetAmount),
                    ("@Status", q.Status), ("@Remarks", q.Remarks), ("@User", actor.UserId));

                Database.Execute(con, tx,
                    "DELETE FROM dbo.t_quotation_line WHERE QuotationId = @Id;", ("@Id", q.QuotationId));

                AuditService.Log(con, tx, actor, "QUOTATION_UPDATED", "QUOTATION", q.QuotationId.ToString(), q.QuotationNo);
            }

            foreach (var l in q.Lines)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_quotation_line
 (QuotationId, [LineNo], ItemName, Spec, Quantity, UnitName, UnitPrice, Amount,
  TaxCode, TaxAmount, NetAmount, Remarks)
VALUES (@Id, @No, @Item, @Spec, @Qty, @Unit, @Price, @Amount, @Tax, @TaxAmt, @Net, @Remarks);",
                    ("@Id", q.QuotationId), ("@No", l.LineNo), ("@Item", l.ItemName), ("@Spec", l.Spec),
                    ("@Qty", l.Quantity), ("@Unit", l.UnitName), ("@Price", l.UnitPrice),
                    ("@Amount", l.Amount), ("@Tax", l.TaxCode), ("@TaxAmt", l.TaxAmount),
                    ("@Net", l.NetAmount), ("@Remarks", l.Remarks));
            }

            return q.QuotationId;
        });
    }

    /*================================================================
     * 採用 / 不採用
     *==============================================================*/

    /// <summary>
    /// 見積を採用する。同じ申請に紐づく他の見積は自動的に不採用にする。
    /// 申請に紐づかない見積は、単独で採用できる。
    /// </summary>
    public void Adopt(User actor, int quotationId, string reason)
    {
        _db.InTransaction((con, tx) =>
        {
            var q = LoadForUpdate(con, tx, quotationId);
            RequireDecidePermission(actor, q);

            if (q.Status == Codes.QuoAdopted)
                throw new BusinessException("この見積は既に採用済みです。");

            if (q.IsExpired && !Confirmed(reason))
                throw new BusinessException("有効期限が切れています。採用する場合は理由を入力してください。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_quotation
SET Status = @Status, DecidedAt = SYSDATETIME(), DecidedByUserId = @User, DecisionReason = @Reason,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE QuotationId = @Id;",
                ("@Id", quotationId), ("@Status", Codes.QuoAdopted),
                ("@User", actor.UserId), ("@Reason", NullIfBlank(reason)));

            var others = 0;
            if (q.RequestId is { } reqId)
            {
                others = Database.Execute(con, tx, @"
UPDATE dbo.t_quotation
SET Status = @Rejected, DecidedAt = SYSDATETIME(), DecidedByUserId = @User,
    DecisionReason = ISNULL(DecisionReason, @Auto),
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Req AND QuotationId <> @Id AND Status <> @Rejected;",
                    ("@Req", reqId), ("@Id", quotationId), ("@Rejected", Codes.QuoRejected),
                    ("@User", actor.UserId), ("@Auto", $"{q.QuotationNo} を採用したため"));
            }

            AuditService.Log(con, tx, actor, "QUOTATION_ADOPTED", "QUOTATION", quotationId.ToString(),
                $"{q.QuotationNo} を採用 (他 {others} 件を不採用)");
        });
    }

    /// <summary>見積を不採用にする。</summary>
    public void Reject(User actor, int quotationId, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("不採用の理由を入力してください。");

        _db.InTransaction((con, tx) =>
        {
            var q = LoadForUpdate(con, tx, quotationId);
            RequireDecidePermission(actor, q);

            if (q.Status == Codes.QuoRejected)
                throw new BusinessException("この見積は既に不採用です。");

            var used = Database.Scalar(con, tx,
                "SELECT COUNT(*) FROM dbo.t_purchase_order WHERE QuotationId = @Id AND Status <> @Canceled;",
                ("@Id", quotationId), ("@Canceled", Codes.PoCanceled));
            if (Convert.ToInt32(used) > 0)
                throw new BusinessException("この見積から発注が作成されています。先に発注を取り消してください。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_quotation
SET Status = @Status, DecidedAt = SYSDATETIME(), DecidedByUserId = @User, DecisionReason = @Reason,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE QuotationId = @Id;",
                ("@Id", quotationId), ("@Status", Codes.QuoRejected),
                ("@User", actor.UserId), ("@Reason", reason.Trim()));

            AuditService.Log(con, tx, actor, "QUOTATION_REJECTED", "QUOTATION", quotationId.ToString(),
                $"{q.QuotationNo} を不採用 : {reason.Trim()}");
        });
    }

    /// <summary>採用・不採用の判断を取り消し、入手済みに戻す。</summary>
    public void ResetDecision(User actor, int quotationId)
    {
        _db.InTransaction((con, tx) =>
        {
            var q = LoadForUpdate(con, tx, quotationId);
            RequireDecidePermission(actor, q);

            if (q.Status is Codes.QuoDraft or Codes.QuoReceived)
                throw new BusinessException("この見積はまだ採用・不採用が決まっていません。");

            var used = Database.Scalar(con, tx,
                "SELECT COUNT(*) FROM dbo.t_purchase_order WHERE QuotationId = @Id AND Status <> @Canceled;",
                ("@Id", quotationId), ("@Canceled", Codes.PoCanceled));
            if (Convert.ToInt32(used) > 0)
                throw new BusinessException("この見積から発注が作成されています。先に発注を取り消してください。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_quotation
SET Status = @Status, DecidedAt = NULL, DecidedByUserId = NULL, DecisionReason = NULL,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE QuotationId = @Id;",
                ("@Id", quotationId), ("@Status", Codes.QuoReceived), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "QUOTATION_DECISION_RESET", "QUOTATION", quotationId.ToString(), q.QuotationNo);
        });
    }

    public void Delete(User actor, int quotationId)
    {
        _db.InTransaction((con, tx) =>
        {
            var q = LoadForUpdate(con, tx, quotationId);
            RequireEditPermission(actor, q);

            if (!q.IsEditable)
                throw new BusinessException($"ステータスが「{q.StatusName}」の見積は削除できません。先に判断を取り消してください。");

            var used = Database.Scalar(con, tx,
                "SELECT COUNT(*) FROM dbo.t_purchase_order WHERE QuotationId = @Id;", ("@Id", quotationId));
            if (Convert.ToInt32(used) > 0)
                throw new BusinessException("この見積を参照している発注があるため削除できません。");

            Database.Execute(con, tx, "DELETE FROM dbo.t_quotation_line WHERE QuotationId = @Id;", ("@Id", quotationId));
            Database.Execute(con, tx, "DELETE FROM dbo.t_evidence WHERE SourceType = @T AND SourceId = @Id;",
                ("@T", EvidenceSource.Quotation), ("@Id", quotationId));
            Database.Execute(con, tx, "DELETE FROM dbo.t_quotation WHERE QuotationId = @Id;", ("@Id", quotationId));

            AuditService.Log(con, tx, actor, "QUOTATION_DELETED", "QUOTATION", quotationId.ToString(), q.QuotationNo);
        });
    }

    /*================================================================
     * 権限
     *==============================================================*/

    /// <summary>登録した本人、経理、システム管理者が編集できる。</summary>
    private static void RequireEditPermission(User actor, Quotation q)
    {
        if (q.QuotationId == 0) return;
        if (q.CreatedByUserId == actor.UserId || actor.IsAccountingStaff) return;
        throw new BusinessException("他の利用者が登録した見積は編集できません。");
    }

    /// <summary>採用・不採用の判断は、登録者・部門長・経理・役員・管理者が行える。</summary>
    private static void RequireDecidePermission(User actor, Quotation q)
    {
        if (q.CreatedByUserId == actor.UserId) return;
        if (actor.RoleCode is Codes.RoleManager or Codes.RoleAccounting or Codes.RoleExecutive or Codes.RoleAdmin) return;
        throw new BusinessException("見積の採用・不採用を決める権限がありません。");
    }

    private static Quotation LoadForUpdate(SqlConnection con, SqlTransaction tx, int quotationId)
        => Database.QueryFirst(con, tx, @"
SELECT QuotationId, QuotationNo, RequestId, Status, ValidUntil, CreatedByUserId
FROM dbo.t_quotation WITH (UPDLOCK) WHERE QuotationId = @Id;", r => new Quotation
        {
            QuotationId = Database.GetInt(r, "QuotationId"),
            QuotationNo = Database.GetString(r, "QuotationNo"),
            RequestId = Database.GetIntOrNull(r, "RequestId"),
            Status = Database.GetString(r, "Status"),
            ValidUntil = Database.GetDateOrNull(r, "ValidUntil"),
            CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        }, ("@Id", quotationId))
            ?? throw new BusinessException("対象の見積が見つかりません。");

    private static bool Confirmed(string? reason) => !string.IsNullOrWhiteSpace(reason);

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
