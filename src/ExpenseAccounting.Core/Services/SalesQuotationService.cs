using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 販売見積の管理 (物販)。
///
/// 得意先に出す見積を作り、明細ごとに「いくらで売るか」と「どこからいくらで仕入れるか」を
/// 並べて持たせる。これにより見積の段階で粗利が分かる。
///
///   販売見積 → 受注 ─┬─→ 発注 (仕入先ごとに分割して作成) → 検収で原価が確定
///                    └─→ 請求 (売上)                      → 入金で売上が確定
///
/// 金額は本システム共通の扱いに合わせて税込で保持し、粗利は税抜どうしで比較する。
/// </summary>
public sealed class SalesQuotationService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;
    private readonly ProductService _product;

    public SalesQuotationService(Database db, AuditService audit, MasterService master, ProductService product)
    {
        _db = db;
        _audit = audit;
        _master = master;
        _product = product;
    }

    /*================================================================
     * 参照
     *==============================================================*/

    private const string Select = @"
SELECT q.SalesQuotationId, q.QuoteNo, q.PartnerCode, p.PartnerName, q.DeptCode, d.DeptName,
       q.Title, q.QuoteDate, q.ExpiryDate, q.DeliveryDate, q.DeliveryPlace, q.PaymentTerms,
       q.Amount, q.TaxAmount, q.NetAmount, q.CostAmount, q.CostNetAmount, q.GrossProfit,
       q.Status, q.DecidedAt, q.DecidedByUserId, du.UserName AS DecidedByName,
       q.ResultReason, q.Remarks,
       q.CreatedAt, q.CreatedByUserId, cu.UserName AS CreatedByName,
       q.UpdatedAt, q.UpdatedByUserId, q.RowVer
FROM dbo.t_sales_quotation q
INNER JOIN dbo.m_partner p ON p.PartnerCode = q.PartnerCode
INNER JOIN dbo.m_department d ON d.DeptCode = q.DeptCode
LEFT JOIN dbo.m_user du ON du.UserId = q.DecidedByUserId
LEFT JOIN dbo.m_user cu ON cu.UserId = q.CreatedByUserId";

    private static SalesQuotation Map(SqlDataReader r) => new()
    {
        SalesQuotationId = Database.GetInt(r, "SalesQuotationId"),
        QuoteNo = Database.GetString(r, "QuoteNo"),
        PartnerCode = Database.GetString(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        DeptCode = Database.GetString(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        Title = Database.GetString(r, "Title"),
        QuoteDate = Database.GetDate(r, "QuoteDate"),
        ExpiryDate = Database.GetDateOrNull(r, "ExpiryDate"),
        DeliveryDate = Database.GetDateOrNull(r, "DeliveryDate"),
        DeliveryPlace = Database.GetStringOrNull(r, "DeliveryPlace"),
        PaymentTerms = Database.GetStringOrNull(r, "PaymentTerms"),
        Amount = Database.GetDecimal(r, "Amount"),
        TaxAmount = Database.GetDecimal(r, "TaxAmount"),
        NetAmount = Database.GetDecimal(r, "NetAmount"),
        CostAmount = Database.GetDecimal(r, "CostAmount"),
        CostNetAmount = Database.GetDecimal(r, "CostNetAmount"),
        GrossProfit = Database.GetDecimal(r, "GrossProfit"),
        Status = Database.GetString(r, "Status"),
        DecidedAt = Database.GetDateOrNull(r, "DecidedAt"),
        DecidedByUserId = Database.GetIntOrNull(r, "DecidedByUserId"),
        DecidedByName = Database.GetStringOrNull(r, "DecidedByName"),
        ResultReason = Database.GetStringOrNull(r, "ResultReason"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        CreatedByName = Database.GetStringOrNull(r, "CreatedByName"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    private const string LineSelect = @"
SELECT l.SalesQuotationLineId, l.SalesQuotationId, l.[LineNo], l.ProductCode, l.ItemName, l.Spec,
       l.Quantity, l.UnitName, l.UnitPrice, l.Amount, l.TaxCode, l.TaxAmount, l.NetAmount,
       l.SupplierPartnerCode, sp.PartnerName AS SupplierName,
       l.CostUnitPrice, l.CostAmount, l.CostTaxAmount, l.CostNetAmount,
       l.AccountCode, l.DeptCode, l.Remarks
FROM dbo.t_sales_quotation_line l
LEFT JOIN dbo.m_partner sp ON sp.PartnerCode = l.SupplierPartnerCode";

    private static SalesQuotationLine MapLine(SqlDataReader r) => new()
    {
        SalesQuotationLineId = Database.GetInt(r, "SalesQuotationLineId"),
        SalesQuotationId = Database.GetInt(r, "SalesQuotationId"),
        LineNo = Database.GetInt(r, "LineNo"),
        ProductCode = Database.GetStringOrNull(r, "ProductCode"),
        ItemName = Database.GetString(r, "ItemName"),
        Spec = Database.GetStringOrNull(r, "Spec"),
        Quantity = Database.GetDecimal(r, "Quantity"),
        UnitName = Database.GetStringOrNull(r, "UnitName"),
        UnitPrice = Database.GetDecimal(r, "UnitPrice"),
        Amount = Database.GetDecimal(r, "Amount"),
        TaxCode = Database.GetString(r, "TaxCode"),
        TaxAmount = Database.GetDecimal(r, "TaxAmount"),
        NetAmount = Database.GetDecimal(r, "NetAmount"),
        SupplierPartnerCode = Database.GetStringOrNull(r, "SupplierPartnerCode"),
        SupplierName = Database.GetStringOrNull(r, "SupplierName"),
        CostUnitPrice = Database.GetDecimal(r, "CostUnitPrice"),
        CostAmount = Database.GetDecimal(r, "CostAmount"),
        CostTaxAmount = Database.GetDecimal(r, "CostTaxAmount"),
        CostNetAmount = Database.GetDecimal(r, "CostNetAmount"),
        AccountCode = Database.GetString(r, "AccountCode"),
        DeptCode = Database.GetString(r, "DeptCode"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
    };

    public SalesQuotation? Get(int id, bool withLines = true)
    {
        var q = _db.QueryFirst(Select + " WHERE q.SalesQuotationId = @Id;", Map, ("@Id", id));
        if (q is null) return null;
        if (withLines) q.Lines = ListLines(id);
        return q;
    }

    public List<SalesQuotationLine> ListLines(int id) =>
        _db.Query(LineSelect + " WHERE l.SalesQuotationId = @Id ORDER BY l.[LineNo];", MapLine, ("@Id", id));

    public List<SalesQuotation> Search(SalesFilter f)
    {
        // C# 版の不具合を修正: 「期限切れ」(EXPIRED) の状態はどこでも書き込まれないため、この条件では常に 0 件だった。
        // 期限切れは「有効期限を過ぎた作成中・提出済」(SalesQuotation.IsExpired) として絞り込む。
        if (f.Status == Codes.SqExpired)
        {
            var all = SearchCore(new SalesFilter
            {
                From = f.From, To = f.To, Status = null, PartnerCode = f.PartnerCode,
                DeptCode = f.DeptCode, CreatedByUserId = f.CreatedByUserId, Keyword = f.Keyword,
            });
            return all.Where(q => q.IsExpired || q.Status == Codes.SqExpired).ToList();
        }
        return SearchCore(f);
    }

    private List<SalesQuotation> SearchCore(SalesFilter f) => _db.Query(Select + @"
WHERE (@From IS NULL OR q.QuoteDate >= @From)
  AND (@To IS NULL OR q.QuoteDate <= @To)
  AND (@Status IS NULL OR q.Status = @Status)
  AND (@Partner IS NULL OR q.PartnerCode = @Partner)
  AND (@Dept IS NULL OR q.DeptCode = @Dept)
  AND (@CreatedBy IS NULL OR q.CreatedByUserId = @CreatedBy)
  AND (@Keyword IS NULL OR q.Title LIKE @Keyword OR q.QuoteNo LIKE @Keyword OR p.PartnerName LIKE @Keyword)
ORDER BY q.QuoteDate DESC, q.QuoteNo DESC;",
        Map,
        ("@From", f.From?.Date), ("@To", f.To?.Date), ("@Status", f.Status),
        ("@Partner", f.PartnerCode), ("@Dept", f.DeptCode), ("@CreatedBy", f.CreatedByUserId),
        ("@Keyword", string.IsNullOrWhiteSpace(f.Keyword) ? null : $"%{f.Keyword.Trim()}%"));

    /// <summary>予定粗利と実績粗利の対比 (粗利管理画面)。</summary>
    public List<SalesProfitRow> ListProfit(SalesFilter f) => _db.Query(@"
SELECT SalesQuotationId, QuoteNo, PartnerCode, PartnerName, DeptCode, Title, QuoteDate, Status,
       PlanSalesNet, PlanCostNet, PlanGrossProfit,
       ActualSalesNet, ActualCostNet, ActualGrossProfit, InvoiceCount, OrderCount
FROM dbo.v_sales_profit
WHERE (@From IS NULL OR QuoteDate >= @From)
  AND (@To IS NULL OR QuoteDate <= @To)
  AND (@Status IS NULL OR Status = @Status)
  AND (@Partner IS NULL OR PartnerCode = @Partner)
  AND (@Dept IS NULL OR DeptCode = @Dept)
  AND (@Keyword IS NULL OR Title LIKE @Keyword OR QuoteNo LIKE @Keyword OR PartnerName LIKE @Keyword)
ORDER BY QuoteDate DESC, QuoteNo DESC;",
        r => new SalesProfitRow
        {
            SalesQuotationId = Database.GetInt(r, "SalesQuotationId"),
            QuoteNo = Database.GetString(r, "QuoteNo"),
            PartnerCode = Database.GetString(r, "PartnerCode"),
            PartnerName = Database.GetString(r, "PartnerName"),
            DeptCode = Database.GetString(r, "DeptCode"),
            Title = Database.GetString(r, "Title"),
            QuoteDate = Database.GetDate(r, "QuoteDate"),
            Status = Database.GetString(r, "Status"),
            PlanSalesNet = Database.GetDecimal(r, "PlanSalesNet"),
            PlanCostNet = Database.GetDecimal(r, "PlanCostNet"),
            PlanGrossProfit = Database.GetDecimal(r, "PlanGrossProfit"),
            ActualSalesNet = Database.GetDecimal(r, "ActualSalesNet"),
            ActualCostNet = Database.GetDecimal(r, "ActualCostNet"),
            ActualGrossProfit = Database.GetDecimal(r, "ActualGrossProfit"),
            InvoiceCount = Database.GetInt(r, "InvoiceCount"),
            OrderCount = Database.GetInt(r, "OrderCount"),
        },
        ("@From", f.From?.Date), ("@To", f.To?.Date), ("@Status", f.Status),
        ("@Partner", f.PartnerCode), ("@Dept", f.DeptCode),
        ("@Keyword", string.IsNullOrWhiteSpace(f.Keyword) ? null : $"%{f.Keyword.Trim()}%"));

    /*================================================================
     * 商品からの明細作成
     *==============================================================*/

    /// <summary>
    /// 商品マスタの内容を明細に写す。
    /// 売価・原価・仕入先は、指定がなければ商品マスタの標準値と既定の仕入先を使う。
    /// </summary>
    public SalesQuotationLine BuildLine(string productCode, decimal quantity, string deptCode,
        string? supplierPartnerCode = null)
    {
        var p = _product.Get(productCode)
            ?? throw new BusinessException($"商品 '{productCode}' が見つかりません。");

        var supplier = supplierPartnerCode is null
            ? p.PrimarySupplier
            : p.Suppliers.FirstOrDefault(s =>
                string.Equals(s.PartnerCode, supplierPartnerCode, StringComparison.OrdinalIgnoreCase));

        // 単品は仕入先の単価、セット品・加工品は構成品の積み上げを原価にする
        var cost = p.IsComposite
            ? _product.CalculateCost(productCode).TotalCost
            : supplier?.PurchasePrice ?? p.StandardCost;

        return new SalesQuotationLine
        {
            ProductCode = p.ProductCode,
            ItemName = p.ProductName,
            Spec = p.Spec,
            Quantity = quantity <= 0m ? 1m : quantity,
            UnitName = p.UnitName,
            UnitPrice = p.StandardPrice,
            TaxCode = p.TaxCode,
            SupplierPartnerCode = p.IsComposite ? null : supplier?.PartnerCode,
            SupplierName = p.IsComposite ? null : supplier?.PartnerName,
            CostUnitPrice = cost,
            AccountCode = p.SalesAccountCode,
            DeptCode = deptCode,
        };
    }

    /*================================================================
     * 金額と粗利の再計算
     *==============================================================*/

    /// <summary>
    /// 明細の売価・原価から税額と税抜額を求め、ヘッダの合計と粗利に反映する。
    ///
    /// 売上の消費税は仕入税額控除の対象ではないので経過措置を考えない。
    /// 原価側は仕入先が適格請求書発行事業者でない場合、控除できない消費税が原価に乗るため、
    /// 経費精算・発注と同じ規則で税抜額 (= 原価) を求める。
    /// </summary>
    public void Recalculate(SalesQuotation q)
    {
        var taxes = _master.ListTaxClasses(activeOnly: false)
            .ToDictionary(t => t.TaxCode, StringComparer.OrdinalIgnoreCase);
        var mode = TaxCalculator.ParseRounding(_master.GetConfig(Codes.CfgTaxRounding, "FLOOR"));
        var transitions = _master.ListInvoiceTransitions();
        var transitionRate = TaxCalculator.FindTransitionRate(transitions, q.QuoteDate);

        var no = 1;
        foreach (var line in q.Lines)
        {
            line.LineNo = no++;
            line.Amount = decimal.Round(line.Quantity * line.UnitPrice, 0, MidpointRounding.AwayFromZero);
            line.CostAmount = decimal.Round(line.Quantity * line.CostUnitPrice, 0, MidpointRounding.AwayFromZero);

            if (!taxes.TryGetValue(line.TaxCode, out var tax))
                throw new BusinessException($"税区分 '{line.TaxCode}' が存在しません。");

            var sales = TaxCalculator.Calculate(line.Amount, tax, hasInvoiceReg: true, transitionRate: 1m, mode);
            line.TaxAmount = sales.TaxAmount;
            line.NetAmount = sales.NetAmount;

            if (line.CostAmount == 0m)
            {
                line.CostTaxAmount = 0m;
                line.CostNetAmount = 0m;
                continue;
            }

            var supplierHasReg = line.SupplierPartnerCode is { } sc
                ? _master.GetPartner(sc)?.HasInvoiceReg ?? true
                : true;

            var purchaseTax = PurchaseTaxFor(taxes, line.TaxCode);
            var cost = TaxCalculator.Calculate(line.CostAmount, purchaseTax, supplierHasReg, transitionRate, mode);

            line.CostTaxAmount = cost.DeductibleTax;
            // 控除できない消費税は原価に含める (経費精算・発注と同じ扱い)
            line.CostNetAmount = cost.ExpenseCharge;
        }

        q.Amount = q.Lines.Sum(l => l.Amount);
        q.TaxAmount = q.Lines.Sum(l => l.TaxAmount);
        q.NetAmount = q.Lines.Sum(l => l.NetAmount);
        q.CostAmount = q.Lines.Sum(l => l.CostAmount);
        q.CostNetAmount = q.Lines.Sum(l => l.CostNetAmount);
        q.GrossProfit = q.NetAmount - q.CostNetAmount;
    }

    /// <summary>売上の税区分と同じ税率の課税仕入区分。原価の税抜額を求めるのに使う。</summary>
    private static TaxClass PurchaseTaxFor(IReadOnlyDictionary<string, TaxClass> taxes, string salesTaxCode)
    {
        if (!taxes.TryGetValue(salesTaxCode, out var sales)) return new TaxClass();

        return taxes.Values
            .Where(t => t.TaxType == TaxCodes.TypePurchase && t.TaxRate == sales.TaxRate)
            .OrderBy(t => t.TaxCode)
            .FirstOrDefault() ?? sales;
    }

    /*================================================================
     * 入力チェック
     *==============================================================*/

    public List<ValidationIssue> Validate(SalesQuotation q)
    {
        var issues = new List<ValidationIssue>();

        if (string.IsNullOrWhiteSpace(q.Title))
            issues.Add(new ValidationIssue(true, "件名", "件名を入力してください。"));

        if (string.IsNullOrWhiteSpace(q.PartnerCode))
            issues.Add(new ValidationIssue(true, "得意先", "得意先を選択してください。"));

        if (string.IsNullOrWhiteSpace(q.DeptCode))
            issues.Add(new ValidationIssue(true, "部門", "部門を選択してください。"));

        if (q.Lines.Count == 0)
            issues.Add(new ValidationIssue(true, "明細", "明細を1件以上入力してください。"));

        if (q.ExpiryDate is { } e && e.Date < q.QuoteDate.Date)
            issues.Add(new ValidationIssue(true, "有効期限", "有効期限は見積日以降の日付にしてください。"));

        if (q.DeliveryDate is { } d && d.Date < q.QuoteDate.Date)
            issues.Add(new ValidationIssue(false, "納品予定日", "納品予定日が見積日より前になっています。"));

        foreach (var l in q.Lines)
        {
            if (string.IsNullOrWhiteSpace(l.ItemName))
                issues.Add(new ValidationIssue(true, $"明細{l.LineNo}", "品名を入力してください。"));
            if (l.Quantity <= 0)
                issues.Add(new ValidationIssue(true, $"明細{l.LineNo}", "数量は 0 より大きい値にしてください。"));
            if (l.UnitPrice < 0 || l.CostUnitPrice < 0)
                issues.Add(new ValidationIssue(true, $"明細{l.LineNo}", "単価に負の値は入力できません。"));

            if (l.CostUnitPrice > 0 && string.IsNullOrWhiteSpace(l.SupplierPartnerCode))
                issues.Add(new ValidationIssue(false, $"明細{l.LineNo}",
                    "仕入先が未指定です。発注へ展開するときはこの明細が対象外になります。"));

            if (l.NetAmount > 0 && l.GrossProfit < 0)
                issues.Add(new ValidationIssue(false, $"明細{l.LineNo}",
                    $"{l.ItemName} が逆ざやです (粗利 {l.GrossProfit:N0} 円)。"));
        }

        if (q.Amount <= 0)
            issues.Add(new ValidationIssue(false, "金額", "見積金額が 0 円です。内容を確認してください。"));

        var target = ParseDecimal(_master.GetConfig(Codes.CfgTargetMarginRate, "0"));
        if (target > 0 && q.NetAmount > 0 && q.MarginRate < target)
        {
            issues.Add(new ValidationIssue(false, "粗利",
                $"粗利率 {q.MarginRate:0.#}% が目標の {target:0.#}% を下回っています。"));
        }

        return issues;
    }

    private static decimal ParseDecimal(string? s) =>
        decimal.TryParse(s, System.Globalization.NumberStyles.Any,
            System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0m;

    /*================================================================
     * 登録・更新・削除
     *==============================================================*/

    public int Save(User actor, SalesQuotation q)
    {
        if (q.SalesQuotationId != 0 && !q.IsEditable)
            throw new BusinessException($"ステータスが「{q.StatusName}」の見積は編集できません。");

        Recalculate(q);

        var errors = Validate(q).Where(i => i.IsError).ToList();
        if (errors.Count > 0)
            throw new BusinessException(string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}")));

        return _db.InTransaction((con, tx) =>
        {
            var ps = new (string, object?)[]
            {
                ("@Partner", q.PartnerCode), ("@Dept", q.DeptCode), ("@Title", q.Title),
                ("@Date", q.QuoteDate.Date), ("@Expiry", q.ExpiryDate?.Date),
                ("@Delivery", q.DeliveryDate?.Date), ("@Place", q.DeliveryPlace), ("@Terms", q.PaymentTerms),
                ("@Amount", q.Amount), ("@Tax", q.TaxAmount), ("@Net", q.NetAmount),
                ("@Cost", q.CostAmount), ("@CostNet", q.CostNetAmount), ("@Gp", q.GrossProfit),
                ("@Remarks", q.Remarks), ("@User", actor.UserId),
            };

            if (q.SalesQuotationId == 0)
            {
                q.QuoteNo = NumberGenerator.NextSalesQuoteNo(con, tx, q.QuoteDate);
                if (string.IsNullOrWhiteSpace(q.Status)) q.Status = Codes.SqDraft;

                var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_sales_quotation
 (QuoteNo, PartnerCode, DeptCode, Title, QuoteDate, ExpiryDate, DeliveryDate, DeliveryPlace,
  PaymentTerms, Amount, TaxAmount, NetAmount, CostAmount, CostNetAmount, GrossProfit,
  Status, Remarks, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.SalesQuotationId
VALUES (@No, @Partner, @Dept, @Title, @Date, @Expiry, @Delivery, @Place, @Terms,
        @Amount, @Tax, @Net, @Cost, @CostNet, @Gp, @Status, @Remarks, @User, @User);",
                    ps.Concat(new (string, object?)[] { ("@No", q.QuoteNo), ("@Status", q.Status) }).ToArray());

                q.SalesQuotationId = Convert.ToInt32(id);
                AuditService.Log(con, tx, actor, "SALES_QUOTE_CREATED", "SALES_QUOTE",
                    q.SalesQuotationId.ToString(),
                    $"{q.QuoteNo} {q.PartnerName} 売価 {q.Amount:N0}円 / 粗利 {q.GrossProfit:N0}円");
            }
            else
            {
                var cur = Database.QueryFirst(con, tx,
                    "SELECT Status, RowVer FROM dbo.t_sales_quotation WITH (UPDLOCK) WHERE SalesQuotationId = @Id;",
                    r => new { Status = r.GetString(0), RowVer = (byte[])r[1] }, ("@Id", q.SalesQuotationId))
                    ?? throw new BusinessException("対象の見積が見つかりません。");

                if (cur.Status is not (Codes.SqDraft or Codes.SqSubmitted))
                    throw new BusinessException(
                        $"ステータスが「{Codes.SalesQuoteStatusName(cur.Status)}」に変わっています。画面を再表示してください。");

                if (q.RowVer is not null && !cur.RowVer.SequenceEqual(q.RowVer))
                    throw new BusinessException("他の利用者がこの見積を更新しました。画面を再表示してからやり直してください。");

                Database.Execute(con, tx, @"
UPDATE dbo.t_sales_quotation
SET PartnerCode = @Partner, DeptCode = @Dept, Title = @Title, QuoteDate = @Date,
    ExpiryDate = @Expiry, DeliveryDate = @Delivery, DeliveryPlace = @Place, PaymentTerms = @Terms,
    Amount = @Amount, TaxAmount = @Tax, NetAmount = @Net,
    CostAmount = @Cost, CostNetAmount = @CostNet, GrossProfit = @Gp,
    Remarks = @Remarks, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE SalesQuotationId = @Id;",
                    ps.Concat(new (string, object?)[] { ("@Id", q.SalesQuotationId) }).ToArray());

                Database.Execute(con, tx,
                    "DELETE FROM dbo.t_sales_quotation_line WHERE SalesQuotationId = @Id;",
                    ("@Id", q.SalesQuotationId));

                AuditService.Log(con, tx, actor, "SALES_QUOTE_UPDATED", "SALES_QUOTE",
                    q.SalesQuotationId.ToString(), q.QuoteNo);
            }

            foreach (var l in q.Lines)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_sales_quotation_line
 (SalesQuotationId, [LineNo], ProductCode, ItemName, Spec, Quantity, UnitName, UnitPrice, Amount,
  TaxCode, TaxAmount, NetAmount, SupplierPartnerCode, CostUnitPrice, CostAmount, CostTaxAmount,
  CostNetAmount, AccountCode, DeptCode, Remarks)
VALUES (@Id, @No, @Product, @Item, @Spec, @Qty, @Unit, @Price, @Amount,
        @Tax, @TaxAmt, @Net, @Supplier, @CPrice, @CAmount, @CTax, @CNet, @Acc, @Dept, @Remarks);",
                    ("@Id", q.SalesQuotationId), ("@No", l.LineNo), ("@Product", NullIfBlank(l.ProductCode)),
                    ("@Item", l.ItemName), ("@Spec", l.Spec), ("@Qty", l.Quantity), ("@Unit", l.UnitName),
                    ("@Price", l.UnitPrice), ("@Amount", l.Amount), ("@Tax", l.TaxCode),
                    ("@TaxAmt", l.TaxAmount), ("@Net", l.NetAmount),
                    ("@Supplier", NullIfBlank(l.SupplierPartnerCode)), ("@CPrice", l.CostUnitPrice),
                    ("@CAmount", l.CostAmount), ("@CTax", l.CostTaxAmount), ("@CNet", l.CostNetAmount),
                    ("@Acc", l.AccountCode),
                    ("@Dept", string.IsNullOrWhiteSpace(l.DeptCode) ? q.DeptCode : l.DeptCode),
                    ("@Remarks", l.Remarks));
            }

            return q.SalesQuotationId;
        });
    }

    public void Delete(User actor, int id)
    {
        _db.InTransaction((con, tx) =>
        {
            var q = LoadForUpdate(con, tx, id);

            if (q.Status is Codes.SqAccepted)
                throw new BusinessException("受注済みの見積は削除できません。先に受注を取り消してください。");

            var used = Convert.ToInt32(Database.Scalar(con, tx, @"
SELECT (SELECT COUNT(*) FROM dbo.t_purchase_order WHERE SalesQuotationId = @Id AND Status <> N'CANCELED')
     + (SELECT COUNT(*) FROM dbo.t_invoice WHERE SalesQuotationId = @Id AND Status <> N'CANCELED');",
                ("@Id", id)));

            if (used > 0)
                throw new BusinessException($"この見積から発注・請求が {used} 件作られています。先にそちらを取り消してください。");

            Database.Execute(con, tx, "DELETE FROM dbo.t_sales_quotation WHERE SalesQuotationId = @Id;", ("@Id", id));
            AuditService.Log(con, tx, actor, "SALES_QUOTE_DELETED", "SALES_QUOTE", id.ToString(), q.QuoteNo);
        });
    }

    /*================================================================
     * 状態遷移
     *==============================================================*/

    /// <summary>得意先へ提出したことを記録する。</summary>
    public void Submit(User actor, int id)
    {
        _db.InTransaction((con, tx) =>
        {
            var q = LoadForUpdate(con, tx, id);

            if (q.Status != Codes.SqDraft)
                throw new BusinessException($"ステータスが「{q.StatusName}」の見積は提出できません。");

            SetStatus(con, tx, actor, id, Codes.SqSubmitted, null, decided: false);
            AuditService.Log(con, tx, actor, "SALES_QUOTE_SUBMITTED", "SALES_QUOTE", id.ToString(), q.QuoteNo);
        });
    }

    /// <summary>受注する。以後は発注・請求へ展開できる。</summary>
    public void Accept(User actor, int id, string? note)
    {
        _db.InTransaction((con, tx) =>
        {
            var q = LoadForUpdate(con, tx, id);

            if (q.Status is Codes.SqAccepted)
                throw new BusinessException("この見積は既に受注済みです。");
            if (q.Status is Codes.SqCanceled)
                throw new BusinessException("取消済みの見積は受注できません。");

            if (q.ExpiryDate is { } e && e.Date < DateTime.Today && string.IsNullOrWhiteSpace(note))
                throw new BusinessException("有効期限が切れています。受注する場合は理由を入力してください。");

            SetStatus(con, tx, actor, id, Codes.SqAccepted, note, decided: true);
            AuditService.Log(con, tx, actor, "SALES_QUOTE_ACCEPTED", "SALES_QUOTE", id.ToString(),
                $"{q.QuoteNo} を受注 (粗利 {q.GrossProfit:N0}円)");
        });
    }

    /// <summary>失注にする。理由を必ず残す (次の見積の材料にするため)。</summary>
    public void Lose(User actor, int id, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("失注の理由を入力してください。");

        _db.InTransaction((con, tx) =>
        {
            var q = LoadForUpdate(con, tx, id);

            if (q.Status is Codes.SqAccepted)
                throw new BusinessException("受注済みの見積は失注にできません。先に受注を取り消してください。");

            SetStatus(con, tx, actor, id, Codes.SqLost, reason.Trim(), decided: true);
            AuditService.Log(con, tx, actor, "SALES_QUOTE_LOST", "SALES_QUOTE", id.ToString(),
                $"{q.QuoteNo} を失注 : {reason.Trim()}");
        });
    }

    /// <summary>受注・失注の判断を取り消し、提出済みに戻す。</summary>
    public void ResetDecision(User actor, int id)
    {
        _db.InTransaction((con, tx) =>
        {
            var q = LoadForUpdate(con, tx, id);

            if (q.Status is Codes.SqDraft or Codes.SqSubmitted)
                throw new BusinessException("この見積はまだ受注・失注が決まっていません。");

            var used = Convert.ToInt32(Database.Scalar(con, tx, @"
SELECT (SELECT COUNT(*) FROM dbo.t_purchase_order WHERE SalesQuotationId = @Id AND Status <> N'CANCELED')
     + (SELECT COUNT(*) FROM dbo.t_invoice WHERE SalesQuotationId = @Id AND Status <> N'CANCELED');",
                ("@Id", id)));

            if (used > 0)
                throw new BusinessException($"この見積から発注・請求が {used} 件作られています。先にそちらを取り消してください。");

            SetStatus(con, tx, actor, id, Codes.SqSubmitted, null, decided: false);
            AuditService.Log(con, tx, actor, "SALES_QUOTE_DECISION_RESET", "SALES_QUOTE", id.ToString(), q.QuoteNo);
        });
    }

    public void Cancel(User actor, int id, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("取消の理由を入力してください。");

        _db.InTransaction((con, tx) =>
        {
            var q = LoadForUpdate(con, tx, id);

            if (q.Status == Codes.SqCanceled)
                throw new BusinessException("この見積は既に取り消されています。");

            SetStatus(con, tx, actor, id, Codes.SqCanceled, reason.Trim(), decided: true);
            AuditService.Log(con, tx, actor, "SALES_QUOTE_CANCELED", "SALES_QUOTE", id.ToString(),
                $"{q.QuoteNo} : {reason.Trim()}");
        });
    }

    private static void SetStatus(SqlConnection con, SqlTransaction tx, User actor,
        int id, string status, string? reason, bool decided)
    {
        Database.Execute(con, tx, @"
UPDATE dbo.t_sales_quotation
SET Status = @Status,
    DecidedAt = CASE WHEN @Decided = 1 THEN SYSDATETIME() ELSE NULL END,
    DecidedByUserId = CASE WHEN @Decided = 1 THEN @User ELSE NULL END,
    ResultReason = @Reason,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE SalesQuotationId = @Id;",
            ("@Id", id), ("@Status", status), ("@Reason", reason),
            ("@Decided", decided), ("@User", actor.UserId));
    }

    /*================================================================
     * 発注・請求への展開
     *==============================================================*/

    /// <summary>
    /// 受注した見積から発注 (下書き) を作る。
    /// 仕入先ごとに 1 件ずつ作るため、複数の仕入先から引く見積は複数の発注になる。
    /// 仕入先が未指定の明細と、原価が 0 の明細は対象外。
    /// </summary>
    public List<PurchaseOrder> BuildOrders(int id)
    {
        var q = Get(id) ?? throw new BusinessException("対象の見積が見つかりません。");

        if (q.Status != Codes.SqAccepted)
            throw new BusinessException($"ステータスが「{q.StatusName}」の見積からは発注を作れません。受注してから作成してください。");

        var targets = ExpandForPurchase(q);

        if (targets.Count == 0)
            throw new BusinessException("仕入先と仕入単価が入力された明細がありません。");

        var purchaseTax = _master.GetConfig(Codes.CfgProductPurchaseTax, "T10");
        var cogs = _master.GetConfig(Codes.CfgAccCogs, "5120");

        var orders = new List<PurchaseOrder>();

        foreach (var group in targets.GroupBy(l => l.SupplierPartnerCode!, StringComparer.OrdinalIgnoreCase))
        {
            var partner = _master.GetPartner(group.Key);
            var order = new PurchaseOrder
            {
                SalesQuotationId = q.SalesQuotationId,
                SalesQuoteNo = q.QuoteNo,
                PartnerCode = group.Key,
                PartnerName = partner?.PartnerName,
                DeptCode = q.DeptCode,
                Title = $"{q.QuoteNo} {q.Title}",
                OrderDate = DateTime.Today,
                // 見積の希望納期が既に過ぎている場合は引き継がない。
                // 発注日より前の納期は指定できないため (未定として発注者が入れ直す)。
                DeliveryDate = q.DeliveryDate is { } wish && wish.Date >= DateTime.Today
                    ? wish
                    : null,
                DeliveryPlace = q.DeliveryPlace,
                Status = Codes.PoDraft,
                Remarks = $"販売見積 {q.QuoteNo} ({q.PartnerName}) から作成",
            };

            var no = 1;
            foreach (var l in group)
            {
                order.Lines.Add(new PurchaseOrderLine
                {
                    LineNo = no++,
                    ProductCode = l.ProductCode,
                    ItemName = l.ItemName,
                    Spec = l.Spec,
                    Quantity = l.Quantity,
                    UnitName = l.UnitName,
                    UnitPrice = l.CostUnitPrice,
                    AccountCode = cogs,
                    DeptCode = string.IsNullOrWhiteSpace(l.DeptCode) ? q.DeptCode : l.DeptCode,
                    TaxCode = purchaseTax,
                    Remarks = l.Remarks ?? $"見積明細 {l.LineNo}",
                });
            }

            orders.Add(order);
        }

        return orders;
    }

    /// <summary>
    /// 発注に展開できる形に明細をならす。
    ///
    /// セット品・加工品はそのままでは買えないため、構成品に分解して仕入先を割り当てる
    /// (加工費は自社の手間なので発注には含めない)。
    /// 仕入先も仕入単価も決まらない明細は対象外として落とす。
    /// </summary>
    private List<SalesQuotationLine> ExpandForPurchase(SalesQuotation q)
    {
        var result = new List<SalesQuotationLine>();

        foreach (var line in q.Lines)
        {
            var product = line.ProductCode is null ? null : _product.Get(line.ProductCode);

            if (product is null || !product.IsComposite)
            {
                if (!string.IsNullOrWhiteSpace(line.SupplierPartnerCode) && line.CostAmount > 0m)
                    result.Add(line);
                continue;
            }

            // セット品・加工品 : 構成品ごとに、その商品の既定の仕入先へ発注する
            foreach (var c in product.Components)
            {
                var child = _product.Get(c.ChildProductCode);
                var supplier = child?.PrimarySupplier;
                if (child is null || supplier is null) continue;

                result.Add(new SalesQuotationLine
                {
                    LineNo = line.LineNo,
                    ProductCode = child.ProductCode,
                    ItemName = child.ProductName,
                    Spec = child.Spec,
                    Quantity = line.Quantity * c.Quantity,
                    UnitName = child.UnitName,
                    SupplierPartnerCode = supplier.PartnerCode,
                    CostUnitPrice = supplier.PurchasePrice,
                    CostAmount = line.Quantity * c.Quantity * supplier.PurchasePrice,
                    DeptCode = line.DeptCode,
                    Remarks = $"{product.ProductName} の構成品",
                });
            }
        }

        return result;
    }

    /// <summary>
    /// 受注した見積から請求書 (未発行) を作る。
    /// 売価をそのまま請求明細にし、原価も一緒に持たせて請求単位でも粗利が分かるようにする。
    /// </summary>
    public Invoice BuildInvoice(int id)
    {
        var q = Get(id) ?? throw new BusinessException("対象の見積が見つかりません。");

        if (q.Status != Codes.SqAccepted)
            throw new BusinessException($"ステータスが「{q.StatusName}」の見積からは請求書を作れません。受注してから作成してください。");

        if (q.Lines.Count == 0)
            throw new BusinessException("明細がありません。");

        var partner = _master.GetPartner(q.PartnerCode);
        var invoiceDate = DateTime.Today;

        var inv = new Invoice
        {
            SalesQuotationId = q.SalesQuotationId,
            SalesQuoteNo = q.QuoteNo,
            PartnerCode = q.PartnerCode,
            PartnerName = q.PartnerName,
            DeptCode = q.DeptCode,
            DeptName = q.DeptName,
            Title = q.Title,
            InvoiceDate = invoiceDate,
            DueDate = partner?.CalculateDueDate(invoiceDate) ?? invoiceDate.AddMonths(1),
            Status = Codes.InvDraft,
            Remarks = $"販売見積 {q.QuoteNo} から作成",
        };

        var no = 1;
        foreach (var l in q.Lines)
        {
            inv.Lines.Add(new InvoiceLine
            {
                LineNo = no++,
                ProductCode = l.ProductCode,
                ItemName = l.ItemName,
                Spec = l.Spec,
                Quantity = l.Quantity,
                UnitName = l.UnitName,
                UnitPrice = l.UnitPrice,
                CostUnitPrice = l.CostUnitPrice,
                AccountCode = l.AccountCode,
                DeptCode = string.IsNullOrWhiteSpace(l.DeptCode) ? q.DeptCode : l.DeptCode,
                TaxCode = l.TaxCode,
                Remarks = l.Remarks,
            });
        }

        return inv;
    }

    /// <summary>この見積から作られた発注と請求 (画面で一覧表示するため)。</summary>
    public (List<(int Id, string No, string Status, decimal Amount)> Orders,
            List<(int Id, string No, string Status, decimal Amount)> Invoices) ListLinked(int id)
    {
        var orders = _db.Query(@"
SELECT PurchaseOrderId, OrderNo, Status, Amount
FROM dbo.t_purchase_order WHERE SalesQuotationId = @Id ORDER BY OrderNo;",
            r => (r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetDecimal(3)), ("@Id", id));

        var invoices = _db.Query(@"
SELECT InvoiceId, InvoiceNo, Status, Amount
FROM dbo.t_invoice WHERE SalesQuotationId = @Id ORDER BY InvoiceNo;",
            r => (r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetDecimal(3)), ("@Id", id));

        return (orders, invoices);
    }

    /*================================================================
     * 補助
     *==============================================================*/

    private static SalesQuotation LoadForUpdate(SqlConnection con, SqlTransaction tx, int id) =>
        Database.QueryFirst(con, tx, @"
SELECT SalesQuotationId, QuoteNo, Status, GrossProfit, ExpiryDate
FROM dbo.t_sales_quotation WITH (UPDLOCK) WHERE SalesQuotationId = @Id;",
            r => new SalesQuotation
            {
                SalesQuotationId = r.GetInt32(0),
                QuoteNo = r.GetString(1),
                Status = r.GetString(2),
                GrossProfit = r.GetDecimal(3),
                ExpiryDate = r.IsDBNull(4) ? null : r.GetDateTime(4),
            }, ("@Id", id))
        ?? throw new BusinessException("対象の見積が見つかりません。");

    private static object? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    /// <summary>新規作成用の見積 (既定値入り)。</summary>
    public SalesQuotation CreateNew(User actor) => new()
    {
        QuoteDate = DateTime.Today,
        ExpiryDate = DateTime.Today.AddDays(30),
        DeptCode = actor.DeptCode,
        Status = Codes.SqDraft,
    };
}
