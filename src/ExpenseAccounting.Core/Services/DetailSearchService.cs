using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 明細の横断検索。
///
/// 伝票の「明細行」を、種類をまたいで 1 つの形に揃えて探す。
///   仕訳明細 / 経費明細 / 請求明細 / 発注明細 / 入金充当 / 支払充当 / 証書
///
/// 集計画面からのドリルダウン先にもなる。
/// 「試算表の交際費 120,000 円」を押したら、その 120,000 円を作っている
/// 仕訳明細がそのまま出る、という使い方をする。
///
/// ---------------------------------------------------------------
/// 作りの方針
///
///   ・種類ごとに SELECT を 1 本ずつ書き、UNION ALL でつなぐ
///   ・列は全部そろえる (足りないものは NULL)
///   ・絞り込みは、つないだあとに 1 回だけ掛ける
///
/// 種類ごとに WHERE を書き分けると、条件を 1 つ足すたびに
/// 7 か所直すことになり、必ず食い違う。
/// ---------------------------------------------------------------
/// </summary>
public sealed class DetailSearchService
{
    private readonly Database _db;

    public DetailSearchService(Database db)
    {
        _db = db;
    }

    /*================================================================
     * 種類ごとの SELECT
     *
     * 返す列は必ずこの 16 列。順番も同じにする (UNION ALL のため)。
     *   SourceType SourceId LineId LineNo SlipNo SlipDate
     *   AccountCode DeptCode PartnerCode ProjectId
     *   Amount TaxAmount Quantity UnitPrice Status Description
     *==============================================================*/

    private static readonly Dictionary<string, string> Parts = new()
    {
        [Codes.SrcJournal] = @"
SELECT N'JOURNAL' AS SourceType, j.JournalId AS SourceId, l.JournalLineId AS LineId,
       l.[LineNo], j.JournalNo AS SlipNo, j.JournalDate AS SlipDate,
       l.AccountCode, l.DeptCode, l.PartnerCode, l.ProjectId,
       CASE WHEN l.DrCr = N'D' THEN l.Amount ELSE -l.Amount END AS Amount,
       l.TaxAmount, NULL AS Quantity, NULL AS UnitPrice,
       j.Status,
       ISNULL(l.Description, j.Description) AS Description
FROM dbo.t_journal_line l
JOIN dbo.t_journal j ON j.JournalId = l.JournalId
WHERE (@JnlFilter = 0
       OR (j.JournalType <> @Carry AND (@IncludeTransfer = 1 OR j.JournalType <> @Transfer)))
  AND (@Fy IS NULL OR (j.FiscalYear = @Fy AND j.PeriodNo BETWEEN @FromP AND @ToP))",

        [Codes.SrcExpense] = @"
SELECT N'EXPENSE', r.RequestId, l.LineId,
       NULL, r.RequestNo, l.ExpenseDate,
       l.AccountCode, l.DeptCode, l.PartnerCode, l.ProjectId,
       l.Amount, l.TaxAmount, NULL, NULL,
       r.Status,
       ISNULL(l.Description, r.Title)
FROM dbo.t_expense_line l
JOIN dbo.t_expense_request r ON r.RequestId = l.RequestId",

        [Codes.SrcInvoice] = @"
SELECT N'INVOICE', i.InvoiceId, l.InvoiceLineId,
       NULL, i.InvoiceNo, i.InvoiceDate,
       l.AccountCode, ISNULL(l.DeptCode, i.DeptCode), i.PartnerCode, i.ProjectId,
       l.Amount, l.TaxAmount, l.Quantity, l.UnitPrice,
       i.Status,
       ISNULL(NULLIF(l.ItemName, N''), i.Title)
FROM dbo.t_invoice_line l
JOIN dbo.t_invoice i ON i.InvoiceId = l.InvoiceId",

        [Codes.SrcOrder] = @"
SELECT N'ORDER', o.PurchaseOrderId, l.OrderLineId,
       NULL, o.OrderNo, o.OrderDate,
       l.AccountCode, ISNULL(l.DeptCode, o.DeptCode), o.PartnerCode, o.ProjectId,
       l.Amount, l.TaxAmount, l.Quantity, l.UnitPrice,
       o.Status,
       ISNULL(NULLIF(l.ItemName, N''), o.Title)
FROM dbo.t_purchase_order_line l
JOIN dbo.t_purchase_order o ON o.PurchaseOrderId = l.PurchaseOrderId",

        [Codes.SrcReceipt] = @"
SELECT N'RECEIPT', rc.ReceiptId, d.ReceiptDetailId,
       NULL, rc.ReceiptNo, rc.ReceiptDate,
       rc.DepositAccountCode, NULL, rc.PartnerCode, NULL,
       d.AppliedAmount, 0, NULL, NULL,
       rc.Status,
       i.InvoiceNo
FROM dbo.t_receipt_detail d
JOIN dbo.t_receipt rc ON rc.ReceiptId = d.ReceiptId
LEFT JOIN dbo.t_invoice i ON i.InvoiceId = d.InvoiceId",

        [Codes.SrcPayment] = @"
SELECT N'PAYMENT', pm.PaymentId, d.PaymentDetailId,
       NULL, pm.PaymentNo, pm.PaymentDate,
       pm.PayFromAccount, NULL, pa.PayeePartnerCode, NULL,
       d.Amount, 0, NULL, NULL,
       pm.Status,
       pa.PayableNo
FROM dbo.t_payment_detail d
JOIN dbo.t_payment pm ON pm.PaymentId = d.PaymentId
LEFT JOIN dbo.t_payable pa ON pa.PayableId = d.PayableId",

        [Codes.SrcNote] = @"
SELECT N'NOTE', n.NoteId, n.NoteId,
       NULL, n.NoteNo, n.IssueDate,
       n.CustodyAccountCode, NULL, n.PartnerCode, NULL,
       CASE WHEN n.NoteKind = N'RECEIVABLE' THEN n.Amount ELSE -n.Amount END,
       0, NULL, NULL,
       n.Status,
       ISNULL(n.Remarks, n.DraftNo)
FROM dbo.t_note n",
    };

    /*================================================================
     * 絞り込み
     *
     * つないだ結果に対して 1 回だけ掛ける。
     * 使わない条件は NULL を渡せば素通しになる。
     *==============================================================*/

    private const string Filter = @"
WHERE (@From IS NULL OR x.SlipDate >= @From OR (@Fy IS NOT NULL AND x.SourceType = N'JOURNAL'))
  AND (@To   IS NULL OR x.SlipDate <= @To   OR (@Fy IS NOT NULL AND x.SourceType = N'JOURNAL'))
  AND (@Account IS NULL OR x.AccountCode = @Account)
  AND (@AccountFrom IS NULL OR x.AccountCode >= @AccountFrom)
  AND (@AccountTo   IS NULL OR x.AccountCode <= @AccountTo)
  AND (@Dept IS NULL OR x.DeptCode = @Dept)
  AND (@Partner IS NULL OR x.PartnerCode = @Partner)
  AND (@Project IS NULL OR x.ProjectId = @Project)
  AND (@MinAmount IS NULL OR ABS(x.Amount) >= @MinAmount)
  AND (@MaxAmount IS NULL OR ABS(x.Amount) <= @MaxAmount)
  AND (@Status IS NULL OR x.Status = @Status)
  AND (@Kw IS NULL OR x.Description LIKE @Kw OR x.SlipNo LIKE @Kw)";

    /// <summary>
    /// 仕訳の種類の絞り込み。集計 (試算表など) からのドリルダウンで、集計と同じ仕訳だけを出すために使う。
    /// null なら絞らない (明細検索の画面はすべての仕訳を探す)。
    /// IncludeTransfer は損益振替 (TRANSFER) を含めるか。次期繰越 (CARRY) は集計と同じく常に除く。
    /// </summary>
    private sealed record JournalTypes(bool IncludeTransfer);

    private static (string, object?)[] BuildParams(DetailFilter f, JournalTypes? types = null) => new (string, object?)[]
    {
        ("@JnlFilter", types is null ? 0 : 1),
        ("@Carry", Codes.JnlCarry),
        ("@Transfer", Codes.JnlTransfer),
        ("@IncludeTransfer", types is { IncludeTransfer: true } ? 1 : 0),

        // C# 版の不具合を修正: 会計期間で探すときは、仕訳を日付でなく期間番号 (FiscalYear / PeriodNo) で絞る (試算表と同じ決め方)。
        // 第 13 期間 (決算整理) の仕訳は日付が期中のこともあり (期末日と同じ日付のことも)、日付の範囲で探すと
        // 「第 1〜12 期間」に第 13 期間の決算振替まで入り、「第 13 期間」だけでは拾えず、試算表と合わなかった。
        // 仕訳以外の伝票は、これまでどおり日付の範囲で探す。
        ("@Fy", f.FiscalYear),
        ("@FromP", f.FiscalYear is null ? null : f.FromPeriod ?? 1),
        ("@ToP", f.FiscalYear is null ? null : f.ToPeriod ?? f.FromPeriod ?? 12),
        ("@From", f.From),
        ("@To", f.To),
        ("@Account", f.AccountCode),
        ("@AccountFrom", f.AccountFrom),
        ("@AccountTo", f.AccountTo),
        ("@Dept", f.DeptCode),
        ("@Partner", f.PartnerCode),
        ("@Project", f.ProjectId),
        ("@MinAmount", f.MinAmount),
        ("@MaxAmount", f.MaxAmount),
        ("@Status", f.Status),
        ("@Kw", string.IsNullOrWhiteSpace(f.Keyword) ? null : $"%{f.Keyword}%"),
    };

    /// <summary>探す種類を決める。指定がなければ全部。</summary>
    private static List<string> PickSources(IEnumerable<string>? sources)
    {
        var list = (sources ?? Enumerable.Empty<string>())
            .Where(Parts.ContainsKey)
            .Distinct()
            .ToList();

        if (list.Count == 0) list = Parts.Keys.ToList();
        return list;
    }

    private static string Union(IEnumerable<string> sources)
    {
        var list = sources.ToList();
        var parts = new List<string>();

        /* C# 版の不具合を修正: 列の名前は先頭の SELECT (仕訳) にしか付けていないため、仕訳を探さないと
           名前の無い列ができて「'x' の列 1 に列名が指定されませんでした」で止まっていた
           (明細検索で内訳から仕訳以外の種類を選んだときなど)。
           0 行の仕訳を先頭に置いて名前だけを借りる。仕訳の SELECT は WHERE を持つので AND で足す。 */
        if (list.Count > 0 && list[0] != Codes.SrcJournal)
            parts.Add(Parts[Codes.SrcJournal] + "\n  AND 1 = 0");

        parts.AddRange(list.Select(s => Parts[s]));
        return string.Join("\nUNION ALL\n", parts);
    }

    private static DetailRow MapRow(SqlDataReader r) => new()
    {
        SourceType = Database.GetString(r, "SourceType"),
        SourceId = Database.GetInt(r, "SourceId"),
        LineId = Database.GetIntOrNull(r, "LineId"),
        LineNo = Database.GetIntOrNull(r, "LineNo"),
        SlipNo = Database.GetString(r, "SlipNo"),
        SlipDate = Database.GetDate(r, "SlipDate"),
        AccountCode = Database.GetStringOrNull(r, "AccountCode"),
        AccountName = Database.GetStringOrNull(r, "AccountName"),
        DeptCode = Database.GetStringOrNull(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        PartnerCode = Database.GetStringOrNull(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        ProjectId = Database.GetIntOrNull(r, "ProjectId"),
        ProjectName = Database.GetStringOrNull(r, "ProjectName"),
        Amount = Database.GetDecimal(r, "Amount"),
        TaxAmount = Database.GetDecimal(r, "TaxAmount"),
        Quantity = Database.GetDecimalOrNull(r, "Quantity"),
        UnitPrice = Database.GetDecimalOrNull(r, "UnitPrice"),
        Status = Database.GetStringOrNull(r, "Status"),
        Description = Database.GetStringOrNull(r, "Description"),
    };

    /*================================================================
     * 検索
     *==============================================================*/

    /// <summary>
    /// 明細を探す。
    /// 件数が多くなりうるので上限を必ず掛け、「もっとある」ことは HasMore で返す。
    /// </summary>
    public DetailResult Search(DetailFilter f) => Search(f, null);

    private DetailResult Search(DetailFilter f, JournalTypes? types)
    {
        /* 集計から降りてきたときは、会計期間を日付の範囲に直す */
        ResolvePeriod(f);

        var sources = PickSources(f.Sources);
        var limit = Math.Clamp(f.Limit <= 0 ? 500 : f.Limit, 1, 5000);

        var rows = _db.Query($@"
SELECT TOP ({limit + 1})
       x.SourceType, x.SourceId, x.LineId, x.[LineNo], x.SlipNo, x.SlipDate,
       x.AccountCode, x.DeptCode, x.PartnerCode, x.ProjectId,
       x.Amount, x.TaxAmount, x.Quantity, x.UnitPrice, x.Status,
       a.AccountName, d.DeptName, p.PartnerName, pj.ProjectName,
       x.Description
FROM (
{Union(sources)}
) AS x
LEFT JOIN dbo.m_account a ON a.AccountCode = x.AccountCode
LEFT JOIN dbo.m_department d ON d.DeptCode = x.DeptCode
LEFT JOIN dbo.m_partner p ON p.PartnerCode = x.PartnerCode
LEFT JOIN dbo.m_project pj ON pj.ProjectId = x.ProjectId
{Filter}
ORDER BY x.SlipDate DESC, x.SourceType, x.SourceId DESC, x.[LineNo];",
            MapRow, BuildParams(f, types));

        var hasMore = rows.Count > limit;
        if (hasMore) rows = rows.Take(limit).ToList();

        return new DetailResult
        {
            Rows = rows,
            HasMore = hasMore,
            Limit = limit,
            TotalAmount = rows.Sum(r => r.Amount),
            RangeFrom = f.From,
            RangeTo = f.To,
        };
    }

    /// <summary>
    /// 件数と合計だけを先に出す。
    /// 「この条件だと 8 万件あります」と伝えて、絞ってもらうために使う。
    /// </summary>
    public (int Count, decimal TotalAmount) Count(DetailFilter f)
    {
        ResolvePeriod(f);
        var sources = PickSources(f.Sources);

        var r = _db.QueryFirst($@"
SELECT COUNT(*) AS Cnt, ISNULL(SUM(x.Amount), 0) AS Total
FROM (
{Union(sources)}
) AS x
{Filter};",
            reader => (Database.GetInt(reader, "Cnt"), Database.GetDecimal(reader, "Total")),
            BuildParams(f));

        return r;
    }

    /// <summary>種類ごとの件数と金額。絞り込みの目安に出す。</summary>
    public List<DetailBreakdownRow> Breakdown(DetailFilter f)
    {
        ResolvePeriod(f);
        var sources = PickSources(f.Sources);

        return _db.Query($@"
SELECT x.SourceType, COUNT(*) AS Cnt, ISNULL(SUM(x.Amount), 0) AS Total
FROM (
{Union(sources)}
) AS x
{Filter}
GROUP BY x.SourceType
ORDER BY COUNT(*) DESC;", r => new DetailBreakdownRow
        {
            SourceType = Database.GetString(r, "SourceType"),
            Count = Database.GetInt(r, "Cnt"),
            TotalAmount = Database.GetDecimal(r, "Total"),
        }, BuildParams(f));
    }

    /// <summary>
    /// 集計の 1 マスから、その数字を作っている明細へ降りる。
    ///
    ///   試算表・財務諸表   : 科目 (+ 部門) で絞る
    ///   予実対比・管理会計 : 同上
    ///
    /// どれも仕訳明細を見るため、既定の対象は仕訳だけにしてある。
    /// 経費や請求まで含めると、同じ金額が二重に見えてしまうため。
    /// </summary>
    public DetailResult DrillDown(DetailFilter f) => DrillDown(f, includeTransfer: true);

    /// <summary>DetailFilter の上限の既定値。ドリルダウンで「指定なし」と見分けるのに使う。</summary>
    private static readonly int DefaultLimit = new DetailFilter().Limit;

    /// <summary>
    /// 集計の 1 マスから明細へ降りる (仕訳の種類を集計と揃える)。
    ///
    /// C# 版の不具合を修正: 試算表は次期繰越 (CARRY) を常に除き、「決算振替を含む」を外すと
    /// 損益振替 (TRANSFER) も除くのに、ドリルダウンはどちらも除かなかったため、第 13 期間を含む
    /// 損益科目などで「集計との差」が出ていた。仕訳明細は集計と同じ条件で絞る。
    /// </summary>
    /// <param name="includeTransfer">損益振替 (TRANSFER) を含めるか (試算表の「決算振替を含む」と同じ)。</param>
    public DetailResult DrillDown(DetailFilter f, bool includeTransfer)
    {
        if (f.Sources.Count == 0) f.Sources.Add(Codes.SrcJournal);

        // C# 版の不具合を修正: DetailFilter.Limit は最初から 500 なので「0 以下なら 1000」は一度も効かなかった。
        // 上限に手を付けていない (既定の 500 のまま / 0 以下) なら 1000 にする。
        if (f.Limit <= 0 || f.Limit == DefaultLimit) f.Limit = 1000;
        return Search(f, new JournalTypes(includeTransfer));
    }

    /// <summary>
    /// 会計期間 (第 n 期) が指定されていれば、実際の日付の範囲に直す。
    /// 画面側が会計カレンダーを知らなくて済むようにするため、ここで変換する。
    /// </summary>
    private void ResolvePeriod(DetailFilter f)
    {
        if (f.FiscalYear is not int fy) return;

        var from = f.FromPeriod ?? 1;
        var to = f.ToPeriod ?? f.FromPeriod ?? 12;

        var range = _db.QueryFirst(@"
SELECT MIN(StartDate) AS StartDate, MAX(EndDate) AS EndDate
FROM dbo.m_fiscal_period
WHERE FiscalYear = @Fy AND PeriodNo BETWEEN @From AND @To;",
            r => (Start: Database.GetDateOrNull(r, "StartDate"),
                  End: Database.GetDateOrNull(r, "EndDate")),
            ("@Fy", fy), ("@From", from), ("@To", to));

        if (range.Start is null)
            throw new BusinessException($"{fy} 年度の第 {from}〜{to} 期間が登録されていません。");

        f.From = range.Start;
        f.To = range.End;
    }
}
