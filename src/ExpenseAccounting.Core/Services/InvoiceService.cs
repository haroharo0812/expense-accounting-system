using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 請求業務。得意先への請求書を作成し、発行した時点で売上と売掛金を計上する。
///
///   未発行 (DRAFT) → 発行 (ISSUED) → 一部入金 (PARTIAL) → 入金済 (PAID)
///
/// 発行の仕訳 :
///   借) 売掛金        税込合計
///       貸) 売上高    税抜額 (売上科目 × 部門で集約)
///       貸) 仮受消費税等  消費税
///
/// 金額は税込で保持し、消費税は明細単位で計算する (経費・購買と同じ規則)。
/// </summary>
public sealed class InvoiceService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;

    public InvoiceService(Database db, AuditService audit, MasterService master)
    {
        _db = db;
        _audit = audit;
        _master = master;
    }

    /*================================================================
     * 参照
     *==============================================================*/

    private const string Select = @"
SELECT i.InvoiceId, i.InvoiceNo, i.PartnerCode, p.PartnerName, i.DeptCode, d.DeptName,
       i.Title, i.InvoiceDate, i.DueDate, i.PeriodFrom, i.PeriodTo,
       i.Amount, i.TaxAmount, i.NetAmount, i.ReceivedAmount,
       i.CostAmount, i.CostNetAmount, i.GrossProfit, i.SalesQuotationId, sq.QuoteNo AS SalesQuoteNo,
       i.Status,
       i.IssuedAt, i.IssuedByUserId, iu.UserName AS IssuedByName,
       i.JournalId, j.JournalNo, i.Remarks,
       i.CreatedAt, i.CreatedByUserId, i.UpdatedAt, i.UpdatedByUserId, i.RowVer
FROM dbo.t_invoice i
INNER JOIN dbo.m_partner p ON p.PartnerCode = i.PartnerCode
INNER JOIN dbo.m_department d ON d.DeptCode = i.DeptCode
LEFT JOIN dbo.m_user iu ON iu.UserId = i.IssuedByUserId
LEFT JOIN dbo.t_journal j ON j.JournalId = i.JournalId
LEFT JOIN dbo.t_sales_quotation sq ON sq.SalesQuotationId = i.SalesQuotationId";

    private static Invoice Map(SqlDataReader r) => new()
    {
        InvoiceId = Database.GetInt(r, "InvoiceId"),
        InvoiceNo = Database.GetString(r, "InvoiceNo"),
        PartnerCode = Database.GetString(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        DeptCode = Database.GetString(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        Title = Database.GetString(r, "Title"),
        InvoiceDate = Database.GetDate(r, "InvoiceDate"),
        DueDate = Database.GetDate(r, "DueDate"),
        PeriodFrom = Database.GetDateOrNull(r, "PeriodFrom"),
        PeriodTo = Database.GetDateOrNull(r, "PeriodTo"),
        Amount = Database.GetDecimal(r, "Amount"),
        TaxAmount = Database.GetDecimal(r, "TaxAmount"),
        NetAmount = Database.GetDecimal(r, "NetAmount"),
        ReceivedAmount = Database.GetDecimal(r, "ReceivedAmount"),
        CostAmount = Database.GetDecimal(r, "CostAmount"),
        CostNetAmount = Database.GetDecimal(r, "CostNetAmount"),
        GrossProfit = Database.GetDecimal(r, "GrossProfit"),
        SalesQuotationId = Database.GetIntOrNull(r, "SalesQuotationId"),
        SalesQuoteNo = Database.GetStringOrNull(r, "SalesQuoteNo"),
        Status = Database.GetString(r, "Status"),
        IssuedAt = Database.GetDateOrNull(r, "IssuedAt"),
        IssuedByUserId = Database.GetIntOrNull(r, "IssuedByUserId"),
        IssuedByName = Database.GetStringOrNull(r, "IssuedByName"),
        JournalId = Database.GetIntOrNull(r, "JournalId"),
        JournalNo = Database.GetStringOrNull(r, "JournalNo"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    private static InvoiceLine MapLine(SqlDataReader r) => new()
    {
        InvoiceLineId = Database.GetInt(r, "InvoiceLineId"),
        InvoiceId = Database.GetInt(r, "InvoiceId"),
        LineNo = Database.GetInt(r, "LineNo"),
        ProductCode = Database.GetStringOrNull(r, "ProductCode"),
        ItemName = Database.GetString(r, "ItemName"),
        Spec = Database.GetStringOrNull(r, "Spec"),
        Quantity = Database.GetDecimal(r, "Quantity"),
        UnitName = Database.GetStringOrNull(r, "UnitName"),
        UnitPrice = Database.GetDecimal(r, "UnitPrice"),
        Amount = Database.GetDecimal(r, "Amount"),
        CostUnitPrice = Database.GetDecimal(r, "CostUnitPrice"),
        CostAmount = Database.GetDecimal(r, "CostAmount"),
        CostNetAmount = Database.GetDecimal(r, "CostNetAmount"),
        AccountCode = Database.GetString(r, "AccountCode"),
        AccountName = Database.GetStringOrNull(r, "AccountName"),
        DeptCode = Database.GetString(r, "DeptCode"),
        TaxCode = Database.GetString(r, "TaxCode"),
        TaxAmount = Database.GetDecimal(r, "TaxAmount"),
        NetAmount = Database.GetDecimal(r, "NetAmount"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
    };

    private const string LineSelect = @"
SELECT l.InvoiceLineId, l.InvoiceId, l.[LineNo], l.ProductCode, l.ItemName, l.Spec,
       l.Quantity, l.UnitName, l.UnitPrice, l.Amount,
       l.CostUnitPrice, l.CostAmount, l.CostNetAmount,
       l.AccountCode, a.AccountName, l.DeptCode, l.TaxCode,
       l.TaxAmount, l.NetAmount, l.Remarks
FROM dbo.t_invoice_line l
INNER JOIN dbo.m_account a ON a.AccountCode = l.AccountCode";

    public Invoice? Get(int invoiceId, bool withLines = true)
    {
        var i = _db.QueryFirst(Select + " WHERE i.InvoiceId = @Id;", Map, ("@Id", invoiceId));
        if (i is null) return null;
        if (withLines) i.Lines = ListLines(invoiceId);
        return i;
    }

    public List<InvoiceLine> ListLines(int invoiceId) =>
        _db.Query(LineSelect + " WHERE l.InvoiceId = @Id ORDER BY l.[LineNo];", MapLine, ("@Id", invoiceId));

    public List<Invoice> Search(BillingFilter f) => _db.Query(Select + @"
WHERE (@From IS NULL OR i.InvoiceDate >= @From)
  AND (@To IS NULL OR i.InvoiceDate <= @To)
  AND (@Status IS NULL OR i.Status = @Status)
  AND (@Partner IS NULL OR i.PartnerCode = @Partner)
  AND (@OpenOnly = 0 OR i.Status IN (N'ISSUED', N'PARTIAL'))
  AND (@OverdueOnly = 0 OR (i.Status IN (N'ISSUED', N'PARTIAL') AND i.DueDate < CAST(SYSDATETIME() AS DATE)))
  AND (@Keyword IS NULL OR i.Title LIKE @Keyword OR i.InvoiceNo LIKE @Keyword OR p.PartnerName LIKE @Keyword)
ORDER BY i.InvoiceDate DESC, i.InvoiceNo DESC;",
        Map,
        ("@From", f.From?.Date), ("@To", f.To?.Date), ("@Status", f.Status),
        ("@Partner", f.PartnerCode), ("@OpenOnly", f.OpenOnly), ("@OverdueOnly", f.OverdueOnly),
        ("@Keyword", string.IsNullOrWhiteSpace(f.Keyword) ? null : $"%{f.Keyword.Trim()}%"));

    /// <summary>指定した得意先の未入金の請求書 (入金の消込対象)。</summary>
    public List<Invoice> ListOpenByPartner(string partnerCode) => _db.Query(Select + @"
WHERE i.PartnerCode = @P AND i.Status IN (N'ISSUED', N'PARTIAL')
ORDER BY i.DueDate, i.InvoiceNo;", Map, ("@P", partnerCode));

    /*================================================================
     * 金額の再計算
     *==============================================================*/

    /// <summary>明細の税込金額 (数量 × 単価) と消費税を計算し、ヘッダの合計に反映する。</summary>
    public void Recalculate(Invoice inv)
    {
        var taxes = _master.ListTaxClasses(activeOnly: false)
            .ToDictionary(t => t.TaxCode, StringComparer.OrdinalIgnoreCase);
        var mode = TaxCalculator.ParseRounding(_master.GetConfig(Codes.CfgTaxRounding, "FLOOR"));

        var no = 1;
        foreach (var line in inv.Lines)
        {
            line.LineNo = no++;
            line.Amount = decimal.Round(line.Quantity * line.UnitPrice, 0, MidpointRounding.AwayFromZero);

            if (!taxes.TryGetValue(line.TaxCode, out var tax))
                throw new BusinessException($"税区分 '{line.TaxCode}' が存在しません。");

            // 売上の消費税は仕入税額控除の対象ではないため、税額と税抜額だけを使う
            var r = TaxCalculator.Calculate(line.Amount, tax, hasInvoiceReg: true, transitionRate: 1m, mode);
            line.TaxAmount = r.TaxAmount;
            line.NetAmount = r.NetAmount;
        }

        inv.Amount = inv.Lines.Sum(l => l.Amount);
        inv.TaxAmount = inv.Lines.Sum(l => l.TaxAmount);
        inv.NetAmount = inv.Lines.Sum(l => l.NetAmount);

        // 物販の請求は原価も持たせて粗利を出す。原価が入っていない明細は 0 のまま
        foreach (var line in inv.Lines)
        {
            line.CostAmount = decimal.Round(line.Quantity * line.CostUnitPrice, 0, MidpointRounding.AwayFromZero);

            if (line.CostAmount == 0m) { line.CostNetAmount = 0m; continue; }

            var purchaseTax = ResolvePurchaseTax(taxes, line.TaxCode);
            var cr = TaxCalculator.Calculate(line.CostAmount, purchaseTax, hasInvoiceReg: true, transitionRate: 1m, mode);
            line.CostNetAmount = cr.NetAmount;
        }

        inv.CostAmount = inv.Lines.Sum(l => l.CostAmount);
        inv.CostNetAmount = inv.Lines.Sum(l => l.CostNetAmount);
        inv.GrossProfit = inv.NetAmount - inv.CostNetAmount;
    }

    /// <summary>
    /// 原価の税抜額を求めるための税区分。売上の税区分と同じ税率の課税仕入区分を使う。
    /// 見つからなければ売上の区分をそのまま使う (税率が同じなら税抜額は変わらない)。
    /// </summary>
    private static TaxClass ResolvePurchaseTax(IReadOnlyDictionary<string, TaxClass> taxes, string salesTaxCode)
    {
        if (!taxes.TryGetValue(salesTaxCode, out var sales)) return new TaxClass();

        return taxes.Values
            .Where(t => t.TaxType == TaxCodes.TypePurchase && t.TaxRate == sales.TaxRate)
            .OrderBy(t => t.TaxCode)
            .FirstOrDefault() ?? sales;
    }

    /// <summary>得意先の支払条件から入金期日を求める。</summary>
    public DateTime CalculateDueDate(string partnerCode, DateTime invoiceDate)
    {
        var partner = string.IsNullOrWhiteSpace(partnerCode) ? null : _master.GetPartner(partnerCode);
        return partner?.CalculateDueDate(invoiceDate)
            ?? new DateTime(invoiceDate.Year, invoiceDate.Month, 1).AddMonths(2).AddDays(-1);
    }

    /*================================================================
     * 入力チェック
     *==============================================================*/

    public List<ValidationIssue> Validate(Invoice inv)
    {
        var issues = new List<ValidationIssue>();

        if (string.IsNullOrWhiteSpace(inv.Title))
            issues.Add(new ValidationIssue(true, "件名", "件名を入力してください。"));

        if (string.IsNullOrWhiteSpace(inv.PartnerCode))
            issues.Add(new ValidationIssue(true, "得意先", "請求先の得意先を選択してください。"));

        if (inv.Lines.Count == 0)
            issues.Add(new ValidationIssue(true, "明細", "明細を1件以上入力してください。"));

        if (inv.DueDate.Date < inv.InvoiceDate.Date)
            issues.Add(new ValidationIssue(true, "入金期日", "入金期日は請求日以降の日付にしてください。"));

        if (inv.PeriodFrom is { } from && inv.PeriodTo is { } to && to.Date < from.Date)
            issues.Add(new ValidationIssue(true, "請求対象期間", "終了日は開始日以降の日付にしてください。"));

        var accounts = _master.ListAccounts(activeOnly: false, includeSummary: true)
            .ToDictionary(a => a.AccountCode, StringComparer.OrdinalIgnoreCase);

        foreach (var l in inv.Lines)
        {
            if (string.IsNullOrWhiteSpace(l.ItemName))
                issues.Add(new ValidationIssue(true, $"明細{l.LineNo}", "品名を入力してください。"));
            if (l.Quantity <= 0)
                issues.Add(new ValidationIssue(true, $"明細{l.LineNo}", "数量は 0 より大きい値にしてください。"));

            if (string.IsNullOrWhiteSpace(l.AccountCode))
            {
                issues.Add(new ValidationIssue(true, $"明細{l.LineNo}", "売上科目を選択してください。"));
            }
            else if (accounts.TryGetValue(l.AccountCode, out var acc))
            {
                if (acc.IsControl)
                    issues.Add(new ValidationIssue(true, $"明細{l.LineNo}", $"統制勘定 {acc.AccountName} には直接計上できません。"));
                if (acc.AccountType != Codes.TypeRevenue)
                    issues.Add(new ValidationIssue(false, $"明細{l.LineNo}", $"{acc.AccountName} は収益科目ではありません。売上仕訳の貸方に計上されます。"));
            }
            else
            {
                issues.Add(new ValidationIssue(true, $"明細{l.LineNo}", $"勘定科目 '{l.AccountCode}' が存在しません。"));
            }
        }

        if (inv.Amount <= 0)
            issues.Add(new ValidationIssue(true, "金額", "請求金額が 0 円です。"));

        return issues;
    }

    /*================================================================
     * 登録・更新
     *==============================================================*/

    public int Save(User actor, Invoice inv)
    {
        if (inv.InvoiceId != 0 && !inv.IsEditable)
            throw new BusinessException($"ステータスが「{inv.StatusName}」の請求書は編集できません。");

        RequireEditPermission(actor, inv);
        Recalculate(inv);

        var errors = Validate(inv).Where(i => i.IsError).ToList();
        if (errors.Count > 0)
            throw new BusinessException(string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}")));

        return _db.InTransaction((con, tx) =>
        {
            if (inv.InvoiceId == 0)
            {
                inv.InvoiceNo = NumberGenerator.NextInvoiceNo(con, tx, inv.InvoiceDate);
                inv.Status = Codes.InvDraft;

                var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_invoice
 (InvoiceNo, SalesQuotationId, PartnerCode, DeptCode, Title, InvoiceDate, DueDate, PeriodFrom, PeriodTo,
  Amount, TaxAmount, NetAmount, ReceivedAmount, CostAmount, CostNetAmount, GrossProfit,
  Status, Remarks, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.InvoiceId
VALUES (@No, @Quote, @Partner, @Dept, @Title, @Date, @Due, @From, @To,
        @Amount, @Tax, @Net, 0, @Cost, @CostNet, @Gp, @Status, @Remarks, @User, @User);",
                    ("@No", inv.InvoiceNo), ("@Quote", inv.SalesQuotationId),
                    ("@Partner", inv.PartnerCode), ("@Dept", inv.DeptCode),
                    ("@Title", inv.Title), ("@Date", inv.InvoiceDate.Date), ("@Due", inv.DueDate.Date),
                    ("@From", inv.PeriodFrom?.Date), ("@To", inv.PeriodTo?.Date),
                    ("@Amount", inv.Amount), ("@Tax", inv.TaxAmount), ("@Net", inv.NetAmount),
                    ("@Cost", inv.CostAmount), ("@CostNet", inv.CostNetAmount), ("@Gp", inv.GrossProfit),
                    ("@Status", inv.Status), ("@Remarks", inv.Remarks), ("@User", actor.UserId));

                inv.InvoiceId = Convert.ToInt32(id);
                AuditService.Log(con, tx, actor, "INVOICE_CREATED", "INVOICE", inv.InvoiceId.ToString(),
                    $"{inv.InvoiceNo} {inv.PartnerName} {inv.Amount:N0}円");
            }
            else
            {
                var cur = Database.QueryFirst(con, tx,
                    "SELECT Status, RowVer FROM dbo.t_invoice WITH (UPDLOCK) WHERE InvoiceId = @Id;",
                    r => new { Status = r.GetString(0), RowVer = (byte[])r[1] }, ("@Id", inv.InvoiceId))
                    ?? throw new BusinessException("対象の請求書が見つかりません。");

                if (cur.Status != Codes.InvDraft)
                    throw new BusinessException($"ステータスが「{Codes.InvoiceStatusName(cur.Status)}」に変わっています。画面を再表示してください。");

                if (inv.RowVer is not null && !cur.RowVer.SequenceEqual(inv.RowVer))
                    throw new BusinessException("他の利用者がこの請求書を更新しました。画面を再表示してからやり直してください。");

                Database.Execute(con, tx, @"
UPDATE dbo.t_invoice
SET SalesQuotationId = @Quote, PartnerCode = @Partner, DeptCode = @Dept, Title = @Title,
    InvoiceDate = @Date, DueDate = @Due,
    PeriodFrom = @From, PeriodTo = @To, Amount = @Amount, TaxAmount = @Tax, NetAmount = @Net,
    CostAmount = @Cost, CostNetAmount = @CostNet, GrossProfit = @Gp,
    Remarks = @Remarks, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE InvoiceId = @Id;",
                    ("@Id", inv.InvoiceId), ("@Quote", inv.SalesQuotationId),
                    ("@Partner", inv.PartnerCode), ("@Dept", inv.DeptCode),
                    ("@Title", inv.Title), ("@Date", inv.InvoiceDate.Date), ("@Due", inv.DueDate.Date),
                    ("@From", inv.PeriodFrom?.Date), ("@To", inv.PeriodTo?.Date),
                    ("@Amount", inv.Amount), ("@Tax", inv.TaxAmount), ("@Net", inv.NetAmount),
                    ("@Cost", inv.CostAmount), ("@CostNet", inv.CostNetAmount), ("@Gp", inv.GrossProfit),
                    ("@Remarks", inv.Remarks), ("@User", actor.UserId));

                Database.Execute(con, tx,
                    "DELETE FROM dbo.t_invoice_line WHERE InvoiceId = @Id;", ("@Id", inv.InvoiceId));

                AuditService.Log(con, tx, actor, "INVOICE_UPDATED", "INVOICE", inv.InvoiceId.ToString(), inv.InvoiceNo);
            }

            foreach (var l in inv.Lines)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_invoice_line
 (InvoiceId, [LineNo], ProductCode, ItemName, Spec, Quantity, UnitName, UnitPrice, Amount,
  CostUnitPrice, CostAmount, CostNetAmount,
  AccountCode, DeptCode, TaxCode, TaxAmount, NetAmount, Remarks)
VALUES (@Id, @No, @Product, @Item, @Spec, @Qty, @Unit, @Price, @Amount,
        @CPrice, @CAmount, @CNet, @Acc, @Dept, @Tax, @TaxAmt, @Net, @Remarks);",
                    ("@Id", inv.InvoiceId), ("@No", l.LineNo), ("@Product", l.ProductCode),
                    ("@Item", l.ItemName), ("@Spec", l.Spec),
                    ("@Qty", l.Quantity), ("@Unit", l.UnitName), ("@Price", l.UnitPrice), ("@Amount", l.Amount),
                    ("@CPrice", l.CostUnitPrice), ("@CAmount", l.CostAmount), ("@CNet", l.CostNetAmount),
                    ("@Acc", l.AccountCode),
                    ("@Dept", string.IsNullOrWhiteSpace(l.DeptCode) ? inv.DeptCode : l.DeptCode),
                    ("@Tax", l.TaxCode), ("@TaxAmt", l.TaxAmount), ("@Net", l.NetAmount), ("@Remarks", l.Remarks));
            }

            return inv.InvoiceId;
        });
    }

    /*================================================================
     * 発行 (売上・売掛金の計上)
     *==============================================================*/

    /// <summary>請求書を発行し、売上と売掛金の仕訳を起票する。</summary>
    public int Issue(User actor, int invoiceId, bool postJournal)
    {
        RequireAccounting(actor);

        return _db.InTransaction((con, tx) =>
        {
            var head = LoadForUpdate(con, tx, invoiceId);

            if (head.Status != Codes.InvDraft)
                throw new BusinessException($"ステータスが「{head.StatusName}」の請求書は発行できません。");
            if (head.JournalId is not null)
                throw new BusinessException("この請求書は既に発行されています。");

            var inv = Get(invoiceId) ?? throw new BusinessException("対象の請求書が見つかりません。");
            if (inv.Lines.Count == 0)
                throw new BusinessException("明細がありません。");

            var accReceivable = MasterService.GetConfig(con, tx, Codes.CfgAccReceivable, "1140");
            var accOutputTax = MasterService.GetConfig(con, tx, Codes.CfgAccOutputTax, "2210");

            var journal = BuildSalesJournal(inv, accReceivable, accOutputTax);
            var journalId = JournalService.CreateInternal(con, tx, actor, journal);

            if (postJournal) JournalService.PostInternal(con, tx, actor, journalId);

            Database.Execute(con, tx, @"
UPDATE dbo.t_invoice
SET Status = @Status, IssuedAt = SYSDATETIME(), IssuedByUserId = @User, JournalId = @Jid,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE InvoiceId = @Id;",
                ("@Id", invoiceId), ("@Status", Codes.InvIssued), ("@User", actor.UserId), ("@Jid", journalId));

            AuditService.Log(con, tx, actor, "INVOICE_ISSUED", "INVOICE", invoiceId.ToString(),
                $"{inv.InvoiceNo} {inv.PartnerName} {inv.Amount:N0}円 → 仕訳 {journal.JournalNo}");

            return journalId;
        });
    }

    /// <summary>発行時に起票する仕訳 (画面のプレビューにも使う)。</summary>
    public Journal PreviewSalesJournal(int invoiceId)
    {
        var inv = Get(invoiceId) ?? throw new BusinessException("対象の請求書が見つかりません。");
        return BuildSalesJournal(inv,
            _master.GetConfig(Codes.CfgAccReceivable, "1140"),
            _master.GetConfig(Codes.CfgAccOutputTax, "2210"));
    }

    private static Journal BuildSalesJournal(Invoice inv, string accReceivable, string accOutputTax)
    {
        var journal = new Journal
        {
            JournalDate = inv.InvoiceDate.Date,
            JournalType = Codes.JnlNormal,
            Description = $"売上計上 {inv.InvoiceNo} {inv.Title} ({inv.PartnerName})",
            Status = Codes.JnlDraft,
            SourceType = "INVOICE",
            SourceId = inv.InvoiceId,
        };

        /*--- 借方 : 売掛金 (税込) ---*/
        journal.Lines.Add(new JournalLine
        {
            DrCr = Codes.Debit,
            AccountCode = accReceivable,
            DeptCode = Codes.DeptCommon,
            PartnerCode = inv.PartnerCode,
            Amount = inv.Amount,
            Description = $"{inv.PartnerName} 請求 {inv.InvoiceNo}",
        });

        /*--- 貸方 : 売上 (売上科目 × 部門で集約) ---*/
        foreach (var g in inv.Lines
            .GroupBy(l => (l.AccountCode, l.DeptCode))
            .OrderBy(g => g.Key.AccountCode).ThenBy(g => g.Key.DeptCode))
        {
            var amount = g.Sum(l => l.NetAmount);
            if (amount == 0m) continue;

            journal.Lines.Add(new JournalLine
            {
                DrCr = Codes.Credit,
                AccountCode = g.Key.AccountCode,
                DeptCode = g.Key.DeptCode,
                PartnerCode = inv.PartnerCode,
                Amount = amount,
                TaxCode = g.Select(l => l.TaxCode).Distinct().Count() == 1 ? g.First().TaxCode : null,
                TaxAmount = g.Sum(l => l.TaxAmount),
                Description = Shorten(string.Join(" / ", g.Select(l => l.ItemName).Distinct()), 200),
            });
        }

        /*--- 貸方 : 仮受消費税等 ---*/
        if (inv.TaxAmount > 0m)
        {
            journal.Lines.Add(new JournalLine
            {
                DrCr = Codes.Credit,
                AccountCode = accOutputTax,
                DeptCode = Codes.DeptCommon,
                Amount = inv.TaxAmount,
                Description = $"請求 {inv.InvoiceNo} 消費税",
            });
        }

        return journal;
    }

    /// <summary>発行を取り消して未発行に戻す。入金がある場合は取り消せない。</summary>
    public void CancelIssue(User actor, int invoiceId, string reason)
    {
        RequireAccounting(actor);
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("発行を取り消す理由を入力してください。");

        _db.InTransaction((con, tx) =>
        {
            var inv = LoadForUpdate(con, tx, invoiceId);

            if (inv.Status is not (Codes.InvIssued or Codes.InvPartial))
                throw new BusinessException($"ステータスが「{inv.StatusName}」の請求書は発行取消できません。");

            if (inv.ReceivedAmount > 0m)
                throw new BusinessException("この請求書には入金があります。先に入金を取り消してください。");

            int? draftJournal = null;
            if (inv.JournalId is { } journalId)
            {
                var status = Database.QueryFirst(con, tx,
                    "SELECT Status FROM dbo.t_journal WHERE JournalId = @Id;", r => r.GetString(0), ("@Id", journalId));

                if (status == Codes.JnlPosted)
                {
                    JournalService.ReverseInternal(con, tx, actor, journalId, DateTime.Today,
                        $"請求 {inv.InvoiceNo} の発行取消 : {reason.Trim()}");
                }
                else if (status == Codes.JnlDraft)
                {
                    // C# 版の不具合を修正: 伝票の JournalId が外部キーで参照したまま仕訳を消すと FK 違反になるため、
                    // 参照を外した後 (下の UPDATE の後) に消す。
                    draftJournal = journalId;
                }
            }

            Database.Execute(con, tx, @"
UPDATE dbo.t_invoice
SET Status = @Status, IssuedAt = NULL, IssuedByUserId = NULL, JournalId = NULL,
    Remarks = LEFT(ISNULL(Remarks + N' / ', N'') + @Reason, 500),
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE InvoiceId = @Id;",
                ("@Id", invoiceId), ("@Status", Codes.InvDraft),
                ("@Reason", $"発行取消 : {reason.Trim()}"), ("@User", actor.UserId));

            if (draftJournal is { } draftId)
            {
                Database.Execute(con, tx, "DELETE FROM dbo.t_journal_line WHERE JournalId = @Id;", ("@Id", draftId));
                Database.Execute(con, tx, "DELETE FROM dbo.t_journal WHERE JournalId = @Id;", ("@Id", draftId));
            }

            AuditService.Log(con, tx, actor, "INVOICE_ISSUE_CANCELED", "INVOICE", invoiceId.ToString(),
                $"{inv.InvoiceNo} の発行を取消 : {reason.Trim()}");
        });
    }

    /// <summary>請求そのものを取り消す (未発行のみ)。</summary>
    public void Cancel(User actor, int invoiceId, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("取消理由を入力してください。");

        _db.InTransaction((con, tx) =>
        {
            var inv = LoadForUpdate(con, tx, invoiceId);
            RequireEditPermission(actor, inv);

            if (inv.Status != Codes.InvDraft)
                throw new BusinessException($"ステータスが「{inv.StatusName}」の請求書は取り消せません。先に発行取消を行ってください。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_invoice
SET Status = @Status, Remarks = LEFT(ISNULL(Remarks + N' / ', N'') + @Reason, 500),
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE InvoiceId = @Id;",
                ("@Id", invoiceId), ("@Status", Codes.InvCanceled),
                ("@Reason", $"取消 : {reason.Trim()}"), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "INVOICE_CANCELED", "INVOICE", invoiceId.ToString(),
                $"{inv.InvoiceNo} を取消 : {reason.Trim()}");
        });
    }

    public void Delete(User actor, int invoiceId)
    {
        _db.InTransaction((con, tx) =>
        {
            var inv = LoadForUpdate(con, tx, invoiceId);
            RequireEditPermission(actor, inv);

            if (inv.Status is not (Codes.InvDraft or Codes.InvCanceled))
                throw new BusinessException($"ステータスが「{inv.StatusName}」の請求書は削除できません。");

            Database.Execute(con, tx, "DELETE FROM dbo.t_invoice_line WHERE InvoiceId = @Id;", ("@Id", invoiceId));
            Database.Execute(con, tx, "DELETE FROM dbo.t_evidence WHERE SourceType = @T AND SourceId = @Id;",
                ("@T", EvidenceSource.Invoice), ("@Id", invoiceId));
            Database.Execute(con, tx, "DELETE FROM dbo.t_invoice WHERE InvoiceId = @Id;", ("@Id", invoiceId));

            AuditService.Log(con, tx, actor, "INVOICE_DELETED", "INVOICE", invoiceId.ToString(), inv.InvoiceNo);
        });
    }

    /*================================================================
     * 権限・ヘルパー
     *==============================================================*/

    /// <summary>発行・発行取消は経理とシステム管理者のみ。</summary>
    private static void RequireAccounting(User actor)
    {
        if (!actor.IsAccountingStaff)
            throw new BusinessException("請求書を発行する権限がありません。経理担当者に依頼してください。");
    }

    /// <summary>作成した本人・経理・システム管理者が編集できる。</summary>
    private static void RequireEditPermission(User actor, Invoice inv)
    {
        if (inv.InvoiceId == 0) return;
        if (inv.CreatedByUserId == actor.UserId || actor.IsAccountingStaff) return;
        throw new BusinessException("他の利用者が作成した請求書は編集できません。");
    }

    private static Invoice LoadForUpdate(SqlConnection con, SqlTransaction tx, int invoiceId)
        => Database.QueryFirst(con, tx, @"
SELECT InvoiceId, InvoiceNo, Status, Amount, ReceivedAmount, JournalId, CreatedByUserId
FROM dbo.t_invoice WITH (UPDLOCK) WHERE InvoiceId = @Id;", r => new Invoice
        {
            InvoiceId = Database.GetInt(r, "InvoiceId"),
            InvoiceNo = Database.GetString(r, "InvoiceNo"),
            Status = Database.GetString(r, "Status"),
            Amount = Database.GetDecimal(r, "Amount"),
            ReceivedAmount = Database.GetDecimal(r, "ReceivedAmount"),
            JournalId = Database.GetIntOrNull(r, "JournalId"),
            CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        }, ("@Id", invoiceId))
            ?? throw new BusinessException("対象の請求書が見つかりません。");

    private static string Shorten(string s, int max) => s.Length <= max ? s : s[..max];
}
