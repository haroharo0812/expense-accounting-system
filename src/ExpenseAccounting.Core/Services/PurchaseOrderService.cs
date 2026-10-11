using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 発注の管理。
///
/// 承認済みの申請 (と採用した見積) を根拠に発注を確定し、検収した時点で
/// 費用計上の仕訳と債務を自動生成する。債務はそのまま既存の支払管理に流れる。
///
///   未発注 (DRAFT) → 発注済 (ORDERED) → 検収済 (RECEIVED) → [仕訳・債務] → 支払
///
/// 金額は税込で保持し、消費税は明細単位で計算する。取引先が適格請求書発行事業者で
/// ない場合は経費精算と同じ経過措置の控除割合を適用し、控除できない分は費用に算入する。
/// </summary>
public sealed class PurchaseOrderService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;
    private readonly QuotationService _quotation;

    public PurchaseOrderService(Database db, AuditService audit, MasterService master, QuotationService quotation)
    {
        _db = db;
        _audit = audit;
        _master = master;
        _quotation = quotation;
    }

    /*================================================================
     * 参照
     *==============================================================*/

    private const string Select = @"
SELECT o.PurchaseOrderId, o.OrderNo, o.RequestId, gr.RequestNo, gr.Status AS RequestStatus,
       o.QuotationId, q.QuotationNo, o.SalesQuotationId, sq.QuoteNo AS SalesQuoteNo,
       o.PartnerCode, p.PartnerName, o.DeptCode, d.DeptName,
       o.Title, o.OrderDate, o.DeliveryDate, o.DeliveryPlace, o.PaymentTerms,
       o.Amount, o.TaxAmount, o.NetAmount, o.DeductibleTax, o.NonDeductibleTax, o.Status,
       o.OrderedAt, o.OrderedByUserId, ou.UserName AS OrderedByName,
       o.ReceivedDate, o.ReceivedByUserId, ru.UserName AS ReceivedByName, o.ReceiptNote,
       o.JournalId, j.JournalNo, o.PayableId, pa.PayableNo, o.Remarks,
       o.CreatedAt, o.CreatedByUserId, o.UpdatedAt, o.UpdatedByUserId, o.RowVer
FROM dbo.t_purchase_order o
INNER JOIN dbo.m_partner p ON p.PartnerCode = o.PartnerCode
INNER JOIN dbo.m_department d ON d.DeptCode = o.DeptCode
LEFT JOIN dbo.t_general_request gr ON gr.RequestId = o.RequestId
LEFT JOIN dbo.t_quotation q ON q.QuotationId = o.QuotationId
LEFT JOIN dbo.t_sales_quotation sq ON sq.SalesQuotationId = o.SalesQuotationId
LEFT JOIN dbo.m_user ou ON ou.UserId = o.OrderedByUserId
LEFT JOIN dbo.m_user ru ON ru.UserId = o.ReceivedByUserId
LEFT JOIN dbo.t_journal j ON j.JournalId = o.JournalId
LEFT JOIN dbo.t_payable pa ON pa.PayableId = o.PayableId";

    private static PurchaseOrder Map(SqlDataReader r) => new()
    {
        PurchaseOrderId = Database.GetInt(r, "PurchaseOrderId"),
        OrderNo = Database.GetString(r, "OrderNo"),
        RequestId = Database.GetIntOrNull(r, "RequestId"),
        RequestNo = Database.GetStringOrNull(r, "RequestNo"),
        RequestStatus = Database.GetStringOrNull(r, "RequestStatus"),
        QuotationId = Database.GetIntOrNull(r, "QuotationId"),
        QuotationNo = Database.GetStringOrNull(r, "QuotationNo"),
        SalesQuotationId = Database.GetIntOrNull(r, "SalesQuotationId"),
        SalesQuoteNo = Database.GetStringOrNull(r, "SalesQuoteNo"),
        PartnerCode = Database.GetString(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        DeptCode = Database.GetString(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        Title = Database.GetString(r, "Title"),
        OrderDate = Database.GetDate(r, "OrderDate"),
        DeliveryDate = Database.GetDateOrNull(r, "DeliveryDate"),
        DeliveryPlace = Database.GetStringOrNull(r, "DeliveryPlace"),
        PaymentTerms = Database.GetStringOrNull(r, "PaymentTerms"),
        Amount = Database.GetDecimal(r, "Amount"),
        TaxAmount = Database.GetDecimal(r, "TaxAmount"),
        NetAmount = Database.GetDecimal(r, "NetAmount"),
        DeductibleTax = Database.GetDecimal(r, "DeductibleTax"),
        NonDeductibleTax = Database.GetDecimal(r, "NonDeductibleTax"),
        Status = Database.GetString(r, "Status"),
        OrderedAt = Database.GetDateOrNull(r, "OrderedAt"),
        OrderedByUserId = Database.GetIntOrNull(r, "OrderedByUserId"),
        OrderedByName = Database.GetStringOrNull(r, "OrderedByName"),
        ReceivedDate = Database.GetDateOrNull(r, "ReceivedDate"),
        ReceivedByUserId = Database.GetIntOrNull(r, "ReceivedByUserId"),
        ReceivedByName = Database.GetStringOrNull(r, "ReceivedByName"),
        ReceiptNote = Database.GetStringOrNull(r, "ReceiptNote"),
        JournalId = Database.GetIntOrNull(r, "JournalId"),
        JournalNo = Database.GetStringOrNull(r, "JournalNo"),
        PayableId = Database.GetIntOrNull(r, "PayableId"),
        PayableNo = Database.GetStringOrNull(r, "PayableNo"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    private static PurchaseOrderLine MapLine(SqlDataReader r) => new()
    {
        OrderLineId = Database.GetInt(r, "OrderLineId"),
        PurchaseOrderId = Database.GetInt(r, "PurchaseOrderId"),
        LineNo = Database.GetInt(r, "LineNo"),
        ProductCode = Database.GetStringOrNull(r, "ProductCode"),
        ItemName = Database.GetString(r, "ItemName"),
        Spec = Database.GetStringOrNull(r, "Spec"),
        Quantity = Database.GetDecimal(r, "Quantity"),
        UnitName = Database.GetStringOrNull(r, "UnitName"),
        UnitPrice = Database.GetDecimal(r, "UnitPrice"),
        Amount = Database.GetDecimal(r, "Amount"),
        AccountCode = Database.GetString(r, "AccountCode"),
        AccountName = Database.GetStringOrNull(r, "AccountName"),
        DeptCode = Database.GetString(r, "DeptCode"),
        TaxCode = Database.GetString(r, "TaxCode"),
        TaxAmount = Database.GetDecimal(r, "TaxAmount"),
        NetAmount = Database.GetDecimal(r, "NetAmount"),
        DeductibleTax = Database.GetDecimal(r, "DeductibleTax"),
        NonDeductibleTax = Database.GetDecimal(r, "NonDeductibleTax"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
    };

    private const string LineSelect = @"
SELECT l.OrderLineId, l.PurchaseOrderId, l.[LineNo], l.ProductCode, l.ItemName, l.Spec, l.Quantity, l.UnitName,
       l.UnitPrice, l.Amount, l.AccountCode, a.AccountName, l.DeptCode, l.TaxCode,
       l.TaxAmount, l.NetAmount, l.DeductibleTax, l.NonDeductibleTax, l.Remarks
FROM dbo.t_purchase_order_line l
INNER JOIN dbo.m_account a ON a.AccountCode = l.AccountCode";

    public PurchaseOrder? Get(int orderId, bool withLines = true)
    {
        var o = _db.QueryFirst(Select + " WHERE o.PurchaseOrderId = @Id;", Map, ("@Id", orderId));
        if (o is null) return null;
        if (withLines) o.Lines = ListLines(orderId);
        return o;
    }

    public List<PurchaseOrderLine> ListLines(int orderId) =>
        _db.Query(LineSelect + " WHERE l.PurchaseOrderId = @Id ORDER BY l.[LineNo];", MapLine, ("@Id", orderId));

    public List<PurchaseOrder> ListByRequest(int requestId) =>
        _db.Query(Select + " WHERE o.RequestId = @Id ORDER BY o.OrderDate, o.OrderNo;", Map, ("@Id", requestId));

    public List<PurchaseOrder> Search(ProcurementFilter f) => _db.Query(Select + @"
WHERE (@From IS NULL OR o.OrderDate >= @From)
  AND (@To IS NULL OR o.OrderDate <= @To)
  AND (@Status IS NULL OR o.Status = @Status)
  AND (@Partner IS NULL OR o.PartnerCode = @Partner)
  AND (@RequestId IS NULL OR o.RequestId = @RequestId)
  AND (@CreatedBy IS NULL OR o.CreatedByUserId = @CreatedBy)
  AND (@Keyword IS NULL OR o.Title LIKE @Keyword OR o.OrderNo LIKE @Keyword OR p.PartnerName LIKE @Keyword)
ORDER BY o.OrderDate DESC, o.OrderNo DESC;",
        Map,
        ("@From", f.From?.Date), ("@To", f.To?.Date), ("@Status", f.Status),
        ("@Partner", f.PartnerCode), ("@RequestId", f.RequestId),
        ("@CreatedBy", f.CreatedByUserId),
        ("@Keyword", string.IsNullOrWhiteSpace(f.Keyword) ? null : $"%{f.Keyword.Trim()}%"));

    /*================================================================
     * 見積からの発注作成
     *==============================================================*/

    /// <summary>
    /// 採用した見積の内容を引き写した発注 (未保存) を作る。
    /// 計上科目は既定値を入れておき、画面で調整する。
    /// </summary>
    public PurchaseOrder CreateFromQuotation(User actor, int quotationId, string defaultAccountCode)
    {
        var q = _quotation.Get(quotationId)
            ?? throw new BusinessException("対象の見積が見つかりません。");

        if (q.Status != Codes.QuoAdopted)
            throw new BusinessException($"「{q.StatusName}」の見積からは発注できません。先に採用してください。");

        var deptCode = actor.DeptCode;
        if (q.RequestId is { } reqId)
        {
            var d = _db.QueryFirst("SELECT DeptCode FROM dbo.t_general_request WHERE RequestId = @Id;",
                r => r.GetString(0), ("@Id", reqId));
            if (!string.IsNullOrEmpty(d)) deptCode = d;
        }

        var order = new PurchaseOrder
        {
            RequestId = q.RequestId,
            RequestNo = q.RequestNo,
            RequestStatus = q.RequestStatus,
            QuotationId = q.QuotationId,
            QuotationNo = q.QuotationNo,
            PartnerCode = q.PartnerCode,
            PartnerName = q.PartnerName,
            DeptCode = deptCode,
            Title = q.Title,
            OrderDate = DateTime.Today,
            DeliveryDate = q.DeliveryDays is { } days ? DateTime.Today.AddDays(days) : null,
            PaymentTerms = q.PaymentTerms,
            Status = Codes.PoDraft,
            Remarks = $"見積 {q.QuotationNo} より作成",
        };

        foreach (var l in q.Lines)
        {
            order.Lines.Add(new PurchaseOrderLine
            {
                LineNo = l.LineNo,
                ItemName = l.ItemName,
                Spec = l.Spec,
                Quantity = l.Quantity,
                UnitName = l.UnitName,
                UnitPrice = l.UnitPrice,
                Amount = l.Amount,
                AccountCode = defaultAccountCode,
                DeptCode = deptCode,
                TaxCode = l.TaxCode,
                Remarks = l.Remarks,
            });
        }

        Recalculate(order);
        return order;
    }

    /*================================================================
     * 金額の再計算
     *==============================================================*/

    public void Recalculate(PurchaseOrder o)
    {
        var taxes = _master.ListTaxClasses(activeOnly: false)
            .ToDictionary(t => t.TaxCode, StringComparer.OrdinalIgnoreCase);
        var mode = TaxCalculator.ParseRounding(_master.GetConfig(Codes.CfgTaxRounding, "FLOOR"));
        var rate = TaxCalculator.FindTransitionRate(_master.ListInvoiceTransitions(), o.OrderDate);
        var hasInvoiceReg = _master.GetPartner(o.PartnerCode)?.HasInvoiceReg ?? false;

        var no = 1;
        foreach (var line in o.Lines)
        {
            line.LineNo = no++;
            line.Amount = decimal.Round(line.Quantity * line.UnitPrice, 0, MidpointRounding.AwayFromZero);

            if (!taxes.TryGetValue(line.TaxCode, out var tax))
                throw new BusinessException($"税区分 '{line.TaxCode}' が存在しません。");

            var r = TaxCalculator.Calculate(line.Amount, tax, hasInvoiceReg, rate, mode);
            line.TaxAmount = r.TaxAmount;
            line.NetAmount = r.NetAmount;
            line.DeductibleTax = r.DeductibleTax;
            line.NonDeductibleTax = r.NonDeductibleTax;
        }

        o.Amount = o.Lines.Sum(l => l.Amount);
        o.TaxAmount = o.Lines.Sum(l => l.TaxAmount);
        o.NetAmount = o.Lines.Sum(l => l.NetAmount);
        o.DeductibleTax = o.Lines.Sum(l => l.DeductibleTax);
        o.NonDeductibleTax = o.Lines.Sum(l => l.NonDeductibleTax);
    }

    /*================================================================
     * 入力チェック
     *==============================================================*/

    /// <summary>申請への紐づけが必須になる金額 (システム設定)。</summary>
    public decimal RequestRequiredAmount
    {
        get
        {
            var v = _master.GetConfig(Codes.CfgOrderRequestRequired, "100000");
            return decimal.TryParse(v, out var d) ? d : 100_000m;
        }
    }

    public List<ValidationIssue> Validate(PurchaseOrder o)
    {
        var issues = new List<ValidationIssue>();

        if (string.IsNullOrWhiteSpace(o.Title))
            issues.Add(new ValidationIssue(true, "件名", "件名を入力してください。"));

        if (string.IsNullOrWhiteSpace(o.PartnerCode))
            issues.Add(new ValidationIssue(true, "取引先", "発注先を選択してください。"));

        if (o.Lines.Count == 0)
            issues.Add(new ValidationIssue(true, "明細", "明細を1件以上入力してください。"));

        if (o.DeliveryDate is { } dd && dd.Date < o.OrderDate.Date)
            issues.Add(new ValidationIssue(true, "納期", "納期は発注日以降の日付にしてください。"));

        var accounts = _master.ListAccounts(activeOnly: false, includeSummary: true)
            .ToDictionary(a => a.AccountCode, StringComparer.OrdinalIgnoreCase);

        foreach (var l in o.Lines)
        {
            if (string.IsNullOrWhiteSpace(l.ItemName))
                issues.Add(new ValidationIssue(true, $"明細{l.LineNo}", "品名を入力してください。"));
            if (l.Quantity <= 0)
                issues.Add(new ValidationIssue(true, $"明細{l.LineNo}", "数量は 0 より大きい値にしてください。"));
            if (string.IsNullOrWhiteSpace(l.AccountCode))
            {
                issues.Add(new ValidationIssue(true, $"明細{l.LineNo}", "計上科目を選択してください。"));
            }
            else if (accounts.TryGetValue(l.AccountCode, out var acc))
            {
                if (acc.IsControl)
                    issues.Add(new ValidationIssue(true, $"明細{l.LineNo}", $"統制勘定 {acc.AccountName} には直接計上できません。"));
                if (acc.AccountType is Codes.TypeLiability or Codes.TypeEquity or Codes.TypeRevenue)
                    issues.Add(new ValidationIssue(false, $"明細{l.LineNo}", $"{acc.AccountName} は費用・資産科目ではありません。検収仕訳の借方に計上されます。"));
            }
            else
            {
                issues.Add(new ValidationIssue(true, $"明細{l.LineNo}", $"勘定科目 '{l.AccountCode}' が存在しません。"));
            }
        }

        if (o.Amount <= 0)
            issues.Add(new ValidationIssue(true, "金額", "発注金額が 0 円です。"));

        var partner = string.IsNullOrWhiteSpace(o.PartnerCode) ? null : _master.GetPartner(o.PartnerCode);
        if (partner is not null && !partner.HasInvoiceReg && o.NonDeductibleTax > 0)
        {
            issues.Add(new ValidationIssue(false, "インボイス",
                $"{partner.PartnerName} は適格請求書発行事業者ではないため、消費税 {o.NonDeductibleTax:N0} 円は控除できず費用に算入されます。"));
        }

        return issues;
    }

    /*================================================================
     * 登録・更新
     *==============================================================*/

    public int Save(User actor, PurchaseOrder o)
    {
        if (o.PurchaseOrderId != 0 && !o.IsEditable)
            throw new BusinessException($"ステータスが「{o.StatusName}」の発注は編集できません。");

        RequireEditPermission(actor, o);
        Recalculate(o);

        var errors = Validate(o).Where(i => i.IsError).ToList();
        if (errors.Count > 0)
            throw new BusinessException(string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}")));

        return _db.InTransaction((con, tx) =>
        {
            if (o.PurchaseOrderId == 0)
            {
                o.OrderNo = NumberGenerator.NextOrderNo(con, tx, o.OrderDate);
                o.Status = Codes.PoDraft;

                var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_purchase_order
 (OrderNo, RequestId, QuotationId, SalesQuotationId, PartnerCode, DeptCode, Title, OrderDate, DeliveryDate,
  DeliveryPlace, PaymentTerms, Amount, TaxAmount, NetAmount, DeductibleTax, NonDeductibleTax,
  Status, Remarks, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.PurchaseOrderId
VALUES (@No, @Req, @Quo, @SQuo, @Partner, @Dept, @Title, @Date, @Delivery, @Place, @Terms,
        @Amount, @Tax, @Net, @DTax, @NDTax, @Status, @Remarks, @User, @User);",
                    ("@No", o.OrderNo), ("@Req", o.RequestId), ("@Quo", o.QuotationId),
                    ("@SQuo", o.SalesQuotationId),
                    ("@Partner", o.PartnerCode), ("@Dept", o.DeptCode), ("@Title", o.Title),
                    ("@Date", o.OrderDate.Date), ("@Delivery", o.DeliveryDate?.Date),
                    ("@Place", o.DeliveryPlace), ("@Terms", o.PaymentTerms),
                    ("@Amount", o.Amount), ("@Tax", o.TaxAmount), ("@Net", o.NetAmount),
                    ("@DTax", o.DeductibleTax), ("@NDTax", o.NonDeductibleTax),
                    ("@Status", o.Status), ("@Remarks", o.Remarks), ("@User", actor.UserId));

                o.PurchaseOrderId = Convert.ToInt32(id);
                AuditService.Log(con, tx, actor, "ORDER_CREATED", "ORDER", o.PurchaseOrderId.ToString(),
                    $"{o.OrderNo} {o.PartnerName} {o.Amount:N0}円");
            }
            else
            {
                var cur = Database.QueryFirst(con, tx,
                    "SELECT Status, RowVer FROM dbo.t_purchase_order WITH (UPDLOCK) WHERE PurchaseOrderId = @Id;",
                    r => new { Status = r.GetString(0), RowVer = (byte[])r[1] }, ("@Id", o.PurchaseOrderId))
                    ?? throw new BusinessException("対象の発注が見つかりません。");

                if (cur.Status != Codes.PoDraft)
                    throw new BusinessException($"ステータスが「{Codes.OrderStatusName(cur.Status)}」に変わっています。画面を再表示してください。");

                if (o.RowVer is not null && !cur.RowVer.SequenceEqual(o.RowVer))
                    throw new BusinessException("他の利用者がこの発注を更新しました。画面を再表示してからやり直してください。");

                Database.Execute(con, tx, @"
UPDATE dbo.t_purchase_order
SET RequestId = @Req, QuotationId = @Quo, SalesQuotationId = @SQuo,
    PartnerCode = @Partner, DeptCode = @Dept, Title = @Title,
    OrderDate = @Date, DeliveryDate = @Delivery, DeliveryPlace = @Place, PaymentTerms = @Terms,
    Amount = @Amount, TaxAmount = @Tax, NetAmount = @Net, DeductibleTax = @DTax,
    NonDeductibleTax = @NDTax, Remarks = @Remarks,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE PurchaseOrderId = @Id;",
                    ("@Id", o.PurchaseOrderId), ("@Req", o.RequestId), ("@Quo", o.QuotationId),
                    ("@SQuo", o.SalesQuotationId),
                    ("@Partner", o.PartnerCode), ("@Dept", o.DeptCode), ("@Title", o.Title),
                    ("@Date", o.OrderDate.Date), ("@Delivery", o.DeliveryDate?.Date),
                    ("@Place", o.DeliveryPlace), ("@Terms", o.PaymentTerms),
                    ("@Amount", o.Amount), ("@Tax", o.TaxAmount), ("@Net", o.NetAmount),
                    ("@DTax", o.DeductibleTax), ("@NDTax", o.NonDeductibleTax),
                    ("@Remarks", o.Remarks), ("@User", actor.UserId));

                Database.Execute(con, tx,
                    "DELETE FROM dbo.t_purchase_order_line WHERE PurchaseOrderId = @Id;", ("@Id", o.PurchaseOrderId));

                AuditService.Log(con, tx, actor, "ORDER_UPDATED", "ORDER", o.PurchaseOrderId.ToString(), o.OrderNo);
            }

            foreach (var l in o.Lines)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_purchase_order_line
 (PurchaseOrderId, [LineNo], ProductCode, ItemName, Spec, Quantity, UnitName, UnitPrice, Amount,
  AccountCode, DeptCode, TaxCode, TaxAmount, NetAmount, DeductibleTax, NonDeductibleTax, Remarks)
VALUES (@Id, @No, @Product, @Item, @Spec, @Qty, @Unit, @Price, @Amount, @Acc, @Dept, @Tax,
        @TaxAmt, @Net, @DTax, @NDTax, @Remarks);",
                    ("@Id", o.PurchaseOrderId), ("@No", l.LineNo), ("@Product", l.ProductCode),
                    ("@Item", l.ItemName), ("@Spec", l.Spec),
                    ("@Qty", l.Quantity), ("@Unit", l.UnitName), ("@Price", l.UnitPrice), ("@Amount", l.Amount),
                    ("@Acc", l.AccountCode), ("@Dept", string.IsNullOrWhiteSpace(l.DeptCode) ? o.DeptCode : l.DeptCode),
                    ("@Tax", l.TaxCode), ("@TaxAmt", l.TaxAmount), ("@Net", l.NetAmount),
                    ("@DTax", l.DeductibleTax), ("@NDTax", l.NonDeductibleTax), ("@Remarks", l.Remarks));
            }

            return o.PurchaseOrderId;
        });
    }

    /*================================================================
     * 発注確定
     *==============================================================*/

    /// <summary>
    /// 発注を確定する (未発注 → 発注済)。
    /// 一定金額以上の発注は、承認済みの申請に紐づいていることを求める。
    /// </summary>
    public void PlaceOrder(User actor, int orderId)
    {
        RequireBuyer(actor);

        _db.InTransaction((con, tx) =>
        {
            var o = LoadForUpdate(con, tx, orderId);

            if (o.Status != Codes.PoDraft)
                throw new BusinessException($"ステータスが「{o.StatusName}」の発注は確定できません。");

            if (o.Amount <= 0)
                throw new BusinessException("発注金額が 0 円です。明細を確認してください。");

            var threshold = RequestRequiredAmount;

            if (o.RequestId is { } reqId)
            {
                var status = Database.QueryFirst(con, tx,
                    "SELECT Status FROM dbo.t_general_request WHERE RequestId = @Id;",
                    r => r.GetString(0), ("@Id", reqId))
                    ?? throw new BusinessException("紐づけ先の申請が見つかりません。");

                if (status != Codes.ReqApproved)
                    throw new BusinessException(
                        $"根拠となる申請が「{Codes.RequestStatusName(status)}」です。承認済みの申請でなければ発注できません。");
            }
            else if (o.SalesQuotationId is { } sqId)
            {
                // 物販 : 受注した販売見積が発注の根拠になる (仕入は受注に対する手配のため)
                var sqStatus = Database.QueryFirst(con, tx,
                    "SELECT Status FROM dbo.t_sales_quotation WHERE SalesQuotationId = @Id;",
                    r => r.GetString(0), ("@Id", sqId))
                    ?? throw new BusinessException("紐づけ先の販売見積が見つかりません。");

                if (sqStatus != Codes.SqAccepted)
                    throw new BusinessException(
                        $"根拠となる販売見積が「{Codes.SalesQuoteStatusName(sqStatus)}」です。受注した見積からでなければ発注できません。");
            }
            else if (o.Amount >= threshold)
            {
                throw new BusinessException(
                    $"{threshold:N0} 円以上の発注には、承認済みの申請への紐づけが必要です。\n"
                    + "購買申請・稟議申請を作成して承認を得てから、発注に紐づけてください。");
            }

            if (o.QuotationId is { } quoId)
            {
                var qStatus = Database.QueryFirst(con, tx,
                    "SELECT Status FROM dbo.t_quotation WHERE QuotationId = @Id;",
                    r => r.GetString(0), ("@Id", quoId));
                if (qStatus is not null && qStatus != Codes.QuoAdopted)
                    throw new BusinessException($"紐づけた見積が「{Codes.QuotationStatusName(qStatus)}」です。採用した見積から発注してください。");
            }

            Database.Execute(con, tx, @"
UPDATE dbo.t_purchase_order
SET Status = @Status, OrderedAt = SYSDATETIME(), OrderedByUserId = @User,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE PurchaseOrderId = @Id;",
                ("@Id", orderId), ("@Status", Codes.PoOrdered), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "ORDER_PLACED", "ORDER", orderId.ToString(),
                $"{o.OrderNo} を発注確定 ({o.Amount:N0}円)");
        });
    }

    /// <summary>発注確定を取り消し、未発注に戻す。</summary>
    public void WithdrawOrder(User actor, int orderId, string reason)
    {
        RequireBuyer(actor);
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("発注を取り消す理由を入力してください。");

        _db.InTransaction((con, tx) =>
        {
            var o = LoadForUpdate(con, tx, orderId);

            if (o.Status != Codes.PoOrdered)
                throw new BusinessException($"ステータスが「{o.StatusName}」の発注は取り消せません。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_purchase_order
SET Status = @Status, OrderedAt = NULL, OrderedByUserId = NULL,
    Remarks = LEFT(ISNULL(Remarks + N' / ', N'') + @Reason, 500),
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE PurchaseOrderId = @Id;",
                ("@Id", orderId), ("@Status", Codes.PoDraft),
                ("@Reason", $"発注取消 : {reason.Trim()}"), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "ORDER_WITHDRAWN", "ORDER", orderId.ToString(),
                $"{o.OrderNo} の発注確定を取消 : {reason.Trim()}");
        });
    }

    /*================================================================
     * 検収 (費用計上)
     *==============================================================*/

    /// <summary>
    /// 検収する。検収日を計上日として費用の仕訳を起票し、取引先への債務を登録する。
    /// 支払期日は取引先の支払条件から求める。
    /// </summary>
    public int Receive(User actor, int orderId, DateTime receivedDate, string? note, bool postJournal)
    {
        RequireBuyer(actor);

        return _db.InTransaction((con, tx) =>
        {
            var head = LoadForUpdate(con, tx, orderId);

            if (head.Status != Codes.PoOrdered)
                throw new BusinessException($"ステータスが「{head.StatusName}」の発注は検収できません。発注確定してから検収してください。");

            if (head.JournalId is not null)
                throw new BusinessException("この発注は既に検収済みです。");

            var order = Get(orderId) ?? throw new BusinessException("対象の発注が見つかりません。");
            if (order.Lines.Count == 0)
                throw new BusinessException("明細がありません。");

            var date = receivedDate.Date;
            if (date < order.OrderDate.Date)
                throw new BusinessException("検収日は発注日以降の日付にしてください。");

            var accInputTax = MasterService.GetConfig(con, tx, Codes.CfgAccInputTax, "1210");
            var accPayable = MasterService.GetConfig(con, tx, Codes.CfgAccPayableOther, "2120");

            var journal = BuildReceiptJournal(order, date, accInputTax, accPayable);
            var journalId = JournalService.CreateInternal(con, tx, actor, journal);

            if (postJournal) JournalService.PostInternal(con, tx, actor, journalId);

            /*--- 債務 (取引先への未払) ---*/
            var partner = _master.GetPartner(order.PartnerCode);
            var dueDate = partner?.CalculateDueDate(date)
                ?? new DateTime(date.Year, date.Month, 1).AddMonths(2).AddDays(-1);

            var payableNo = NumberGenerator.NextPayableNo(con, tx, date);
            var payableId = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_payable
 (PayableNo, PayeeType, PayeeUserId, PayeePartnerCode, SourceType, SourceId,
  AccountCode, DueDate, Amount, PaidAmount, Status, Description)
OUTPUT INSERTED.PayableId
VALUES (@No, @Type, NULL, @Partner, @SrcType, @SrcId, @Acc, @Due, @Amount, 0, @Status, @Desc);",
                ("@No", payableNo), ("@Type", Codes.PayeePartner), ("@Partner", order.PartnerCode),
                ("@SrcType", "PURCHASE_ORDER"), ("@SrcId", orderId), ("@Acc", accPayable),
                ("@Due", dueDate), ("@Amount", order.Amount), ("@Status", Codes.PayableOpen),
                ("@Desc", $"発注 {order.OrderNo} {order.Title}")));

            Database.Execute(con, tx, @"
UPDATE dbo.t_purchase_order
SET Status = @Status, ReceivedDate = @Date, ReceivedByUserId = @User, ReceiptNote = @Note,
    JournalId = @Jid, PayableId = @Pid, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE PurchaseOrderId = @Id;",
                ("@Id", orderId), ("@Status", Codes.PoReceived), ("@Date", date),
                ("@User", actor.UserId), ("@Note", note), ("@Jid", journalId), ("@Pid", payableId));

            AuditService.Log(con, tx, actor, "ORDER_RECEIVED", "ORDER", orderId.ToString(),
                $"{order.OrderNo} を検収 (計上日 {date:yyyy/MM/dd}) → 仕訳 {journal.JournalNo} / 債務 {payableNo}");

            return journalId;
        });
    }

    /// <summary>検収時に起票する仕訳を組み立てる (画面のプレビューでも使う)。</summary>
    public Journal PreviewReceiptJournal(int orderId, DateTime receivedDate)
    {
        var order = Get(orderId) ?? throw new BusinessException("対象の発注が見つかりません。");
        return BuildReceiptJournal(order, receivedDate.Date,
            _master.GetConfig(Codes.CfgAccInputTax, "1210"),
            _master.GetConfig(Codes.CfgAccPayableOther, "2120"));
    }

    private static Journal BuildReceiptJournal(PurchaseOrder order, DateTime date, string accInputTax, string accPayable)
    {
        var journal = new Journal
        {
            JournalDate = date,
            JournalType = Codes.JnlNormal,
            Description = $"発注検収 {order.OrderNo} {order.Title} ({order.PartnerName})",
            Status = Codes.JnlDraft,
            SourceType = "PURCHASE_ORDER",
            SourceId = order.PurchaseOrderId,
        };

        /*--- 借方 : 費用・資産 (科目 × 部門で集約。控除できない消費税は費用に算入) ---*/
        foreach (var g in order.Lines
            .GroupBy(l => (l.AccountCode, l.DeptCode))
            .OrderBy(g => g.Key.AccountCode).ThenBy(g => g.Key.DeptCode))
        {
            var amount = g.Sum(l => l.ExpenseCharge);
            if (amount == 0m) continue;

            journal.Lines.Add(new JournalLine
            {
                DrCr = Codes.Debit,
                AccountCode = g.Key.AccountCode,
                DeptCode = g.Key.DeptCode,
                PartnerCode = order.PartnerCode,
                Amount = amount,
                TaxCode = g.Select(l => l.TaxCode).Distinct().Count() == 1 ? g.First().TaxCode : null,
                TaxAmount = g.Sum(l => l.DeductibleTax),
                Description = Shorten(string.Join(" / ", g.Select(l => l.ItemName).Distinct()), 200),
            });
        }

        /*--- 借方 : 仮払消費税等 ---*/
        if (order.DeductibleTax > 0m)
        {
            journal.Lines.Add(new JournalLine
            {
                DrCr = Codes.Debit,
                AccountCode = accInputTax,
                DeptCode = Codes.DeptCommon,
                Amount = order.DeductibleTax,
                Description = $"発注 {order.OrderNo} 消費税",
            });
        }

        /*--- 貸方 : 未払金 (取引先) ---*/
        journal.Lines.Add(new JournalLine
        {
            DrCr = Codes.Credit,
            AccountCode = accPayable,
            DeptCode = Codes.DeptCommon,
            PartnerCode = order.PartnerCode,
            Amount = journal.Lines.Sum(l => l.Amount),
            Description = $"{order.PartnerName} 発注 {order.OrderNo}",
        });

        return journal;
    }

    /// <summary>
    /// 検収を取り消す。仕訳が転記済みなら赤伝を作成し、未払のままの債務は取り消す。
    /// 支払済み・一部支払済みの債務がある場合は取り消せない。
    /// </summary>
    public void CancelReceipt(User actor, int orderId, string reason)
    {
        RequireBuyer(actor);
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("検収を取り消す理由を入力してください。");

        _db.InTransaction((con, tx) =>
        {
            var o = LoadForUpdate(con, tx, orderId);

            if (o.Status != Codes.PoReceived)
                throw new BusinessException($"ステータスが「{o.StatusName}」の発注は検収取消できません。");

            if (o.PayableId is { } payableId)
            {
                var paid = Database.QueryFirst(con, tx,
                    "SELECT PaidAmount, Status FROM dbo.t_payable WITH (UPDLOCK) WHERE PayableId = @Id;",
                    r => new { Paid = r.GetDecimal(0), Status = r.GetString(1) }, ("@Id", payableId));

                if (paid is not null)
                {
                    if (paid.Paid > 0m)
                        throw new BusinessException("この発注の債務は既に支払われています。支払を取り消してから検収取消してください。");

                    Database.Execute(con, tx,
                        "UPDATE dbo.t_payable SET Status = @Status WHERE PayableId = @Id;",
                        ("@Status", Codes.PayableCanceled), ("@Id", payableId));
                }
            }

            int? draftJournal = null;
            if (o.JournalId is { } journalId)
            {
                var status = Database.QueryFirst(con, tx,
                    "SELECT Status FROM dbo.t_journal WHERE JournalId = @Id;", r => r.GetString(0), ("@Id", journalId));

                if (status == Codes.JnlPosted)
                {
                    JournalService.ReverseInternal(con, tx, actor, journalId, DateTime.Today,
                        $"発注 {o.OrderNo} の検収取消 : {reason.Trim()}");
                }
                else if (status == Codes.JnlDraft)
                {
                    // C# 版の不具合を修正: 伝票の JournalId が外部キーで参照したまま仕訳を消すと FK 違反になるため、
                    // 参照を外した後 (下の UPDATE の後) に消す。
                    draftJournal = journalId;
                }
            }

            Database.Execute(con, tx, @"
UPDATE dbo.t_purchase_order
SET Status = @Status, ReceivedDate = NULL, ReceivedByUserId = NULL,
    JournalId = NULL, PayableId = NULL,
    ReceiptNote = LEFT(ISNULL(ReceiptNote + N' / ', N'') + @Reason, 300),
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE PurchaseOrderId = @Id;",
                ("@Id", orderId), ("@Status", Codes.PoOrdered),
                ("@Reason", $"検収取消 : {reason.Trim()}"), ("@User", actor.UserId));

            if (draftJournal is { } draftId)
            {
                Database.Execute(con, tx, "DELETE FROM dbo.t_journal_line WHERE JournalId = @Id;", ("@Id", draftId));
                Database.Execute(con, tx, "DELETE FROM dbo.t_journal WHERE JournalId = @Id;", ("@Id", draftId));
            }

            AuditService.Log(con, tx, actor, "ORDER_RECEIPT_CANCELED", "ORDER", orderId.ToString(),
                $"{o.OrderNo} の検収を取消 : {reason.Trim()}");
        });
    }

    /*================================================================
     * 取消・削除
     *==============================================================*/

    /// <summary>発注そのものを取り消す (検収前のみ)。</summary>
    public void Cancel(User actor, int orderId, string reason)
    {
        RequireBuyer(actor);
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("取消理由を入力してください。");

        _db.InTransaction((con, tx) =>
        {
            var o = LoadForUpdate(con, tx, orderId);

            if (o.Status == Codes.PoReceived)
                throw new BusinessException("検収済みの発注は取り消せません。先に検収取消を行ってください。");
            if (o.Status == Codes.PoCanceled)
                throw new BusinessException("この発注は既に取消済みです。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_purchase_order
SET Status = @Status, Remarks = LEFT(ISNULL(Remarks + N' / ', N'') + @Reason, 500),
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE PurchaseOrderId = @Id;",
                ("@Id", orderId), ("@Status", Codes.PoCanceled),
                ("@Reason", $"取消 : {reason.Trim()}"), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "ORDER_CANCELED", "ORDER", orderId.ToString(),
                $"{o.OrderNo} を取消 : {reason.Trim()}");
        });
    }

    public void Delete(User actor, int orderId)
    {
        _db.InTransaction((con, tx) =>
        {
            var o = LoadForUpdate(con, tx, orderId);
            RequireEditPermission(actor, o);

            if (o.Status is not (Codes.PoDraft or Codes.PoCanceled))
                throw new BusinessException($"ステータスが「{o.StatusName}」の発注は削除できません。");

            Database.Execute(con, tx, "DELETE FROM dbo.t_purchase_order_line WHERE PurchaseOrderId = @Id;", ("@Id", orderId));
            Database.Execute(con, tx, "DELETE FROM dbo.t_evidence WHERE SourceType = @T AND SourceId = @Id;",
                ("@T", EvidenceSource.PurchaseOrder), ("@Id", orderId));
            Database.Execute(con, tx, "DELETE FROM dbo.t_purchase_order WHERE PurchaseOrderId = @Id;", ("@Id", orderId));

            AuditService.Log(con, tx, actor, "ORDER_DELETED", "ORDER", orderId.ToString(), o.OrderNo);
        });
    }

    /*================================================================
     * 権限・ヘルパー
     *==============================================================*/

    /// <summary>発注確定・検収・取消は購買を担う経理とシステム管理者のみ。</summary>
    private static void RequireBuyer(User actor)
    {
        if (!actor.IsAccountingStaff)
            throw new BusinessException("発注の確定・検収を行う権限がありません。経理担当者に依頼してください。");
    }

    private static void RequireEditPermission(User actor, PurchaseOrder o)
    {
        if (o.PurchaseOrderId == 0) return;
        if (o.CreatedByUserId == actor.UserId || actor.IsAccountingStaff) return;
        throw new BusinessException("他の利用者が作成した発注は編集できません。");
    }

    private static PurchaseOrder LoadForUpdate(SqlConnection con, SqlTransaction tx, int orderId)
        => Database.QueryFirst(con, tx, @"
SELECT PurchaseOrderId, OrderNo, RequestId, QuotationId, SalesQuotationId, Status, Amount, OrderDate,
       JournalId, PayableId, CreatedByUserId
FROM dbo.t_purchase_order WITH (UPDLOCK) WHERE PurchaseOrderId = @Id;", r => new PurchaseOrder
        {
            PurchaseOrderId = Database.GetInt(r, "PurchaseOrderId"),
            OrderNo = Database.GetString(r, "OrderNo"),
            RequestId = Database.GetIntOrNull(r, "RequestId"),
            QuotationId = Database.GetIntOrNull(r, "QuotationId"),
            SalesQuotationId = Database.GetIntOrNull(r, "SalesQuotationId"),
            Status = Database.GetString(r, "Status"),
            Amount = Database.GetDecimal(r, "Amount"),
            OrderDate = Database.GetDate(r, "OrderDate"),
            JournalId = Database.GetIntOrNull(r, "JournalId"),
            PayableId = Database.GetIntOrNull(r, "PayableId"),
            CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        }, ("@Id", orderId))
            ?? throw new BusinessException("対象の発注が見つかりません。");

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..max];
}
