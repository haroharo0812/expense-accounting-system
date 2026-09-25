using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 導入開始前の残高登録。
///
/// 前のシステムから移ってくるときに、使い始める日の朝の残高を入れる。
///
///   科目 × 部門の残高 ── 補助明細 ┬ 売掛金 (取引先別)
///                                  ├ 買掛金 (取引先別)
///                                  ├ 在庫   (品目別)
///                                  ├ 手形・でんさい (証書別)
///                                  ├ 工事   (実行予算・累計原価・出来高)
///                                  └ 製造ロット (材料費・労務費・経費)
///
/// 確定すると
///   ・科目 × 部門の残高を t_opening_balance へ入れる (試算表がここを読む)
///   ・在庫の明細を t_inventory / t_store_stock へ反映する
/// 確定する前に、補助明細の合計と科目残高が合っているかを検算する。
/// </summary>
public sealed class OpeningService
{
    private readonly Database _db;
    private readonly AuditService _audit;

    public OpeningService(Database db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    /*================================================================
     * 設定
     *==============================================================*/

    private string Config(string key, string fallback) =>
        _db.QueryFirst("SELECT ConfigValue FROM dbo.m_system_config WHERE ConfigKey = @Key;",
            r => r.GetString(0), ("@Key", key)) is { Length: > 0 } v ? v : fallback;

    /// <summary>科目残高と補助明細の差として許す金額。</summary>
    public decimal Tolerance =>
        decimal.TryParse(Config(Codes.CfgOpeningTolerance, "0"), out var v) ? Math.Abs(v) : 0m;

    /// <summary>合わないときに確定を止めるか。</summary>
    public bool Strict => Config(Codes.CfgOpeningStrict, "1") == "1";

    /*================================================================
     * 登録のまとまり
     *==============================================================*/

    private const string BatchSelect = @"
SELECT b.OpeningId, b.OpeningNo, b.Title, b.FiscalYear, b.OpeningDate, b.Status,
       b.FixedAt, uf.UserName AS FixedByName, b.Remarks, b.CreatedAt, uc.UserName AS CreatedByName
FROM dbo.t_opening_batch b
LEFT JOIN dbo.m_user uf ON uf.UserId = b.FixedByUserId
LEFT JOIN dbo.m_user uc ON uc.UserId = b.CreatedByUserId";

    private static OpeningBatch MapBatch(SqlDataReader r) => new()
    {
        OpeningId = Database.GetInt(r, "OpeningId"),
        OpeningNo = Database.GetString(r, "OpeningNo"),
        Title = Database.GetString(r, "Title"),
        FiscalYear = Database.GetInt(r, "FiscalYear"),
        OpeningDate = Database.GetDate(r, "OpeningDate"),
        Status = Database.GetString(r, "Status"),
        FixedAt = Database.GetDateOrNull(r, "FixedAt"),
        FixedByName = Database.GetStringOrNull(r, "FixedByName"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByName = Database.GetStringOrNull(r, "CreatedByName"),
    };

    public List<OpeningBatch> ListBatches() => _db.Query(BatchSelect + @"
ORDER BY b.FiscalYear DESC, b.OpeningId DESC;", MapBatch);

    public OpeningBatch? GetBatch(int openingId) =>
        _db.QueryFirst(BatchSelect + " WHERE b.OpeningId = @Id;", MapBatch, ("@Id", openingId));

    public int CreateBatch(User actor, int fiscalYear, DateTime openingDate, string title, string? remarks)
    {
        if (actor.RoleCode is not (Codes.RoleAccounting or Codes.RoleAdmin))
            throw new BusinessException("導入残高を登録できるのは経理またはシステム管理者です。");
        if (string.IsNullOrWhiteSpace(title)) throw new BusinessException("名称を入力してください。");
        if (fiscalYear is < 1900 or > 2999) throw new BusinessException("年度を正しく入力してください。");

        var fixedCount = Convert.ToInt32(_db.Scalar(@"
SELECT COUNT(*) FROM dbo.t_opening_batch WHERE FiscalYear = @Year AND Status = @Fixed;",
            ("@Year", fiscalYear), ("@Fixed", Codes.OpeningFixed)));

        // 同じ年度で確定したものが 2 つあると、どちらが期首残高か決まらない
        if (fixedCount > 0)
            throw new BusinessException($"{fiscalYear} 年度の導入残高は既に確定しています。");

        return _db.InTransaction((con, tx) =>
        {
            var no = NumberGenerator.NextByPrefix(con, tx, "OPN", openingDate);
            var id = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_opening_batch
 (OpeningNo, Title, FiscalYear, OpeningDate, Status, Remarks, CreatedByUserId)
OUTPUT INSERTED.OpeningId
VALUES (@No, @Title, @Year, @Date, @Status, @Remarks, @User);",
                ("@No", no), ("@Title", title.Trim()), ("@Year", fiscalYear),
                ("@Date", openingDate.Date), ("@Status", Codes.OpeningDraft),
                ("@Remarks", remarks), ("@User", actor.UserId)));

            AuditService.Log(con, tx, actor, "OPENING_CREATED", "OPENING", id.ToString(),
                $"{no} {title} ({fiscalYear} 年度 / 基準日 {openingDate:yyyy-MM-dd})");
            return id;
        });
    }

    public void UpdateBatch(User actor, OpeningBatch b)
    {
        var current = GetBatch(b.OpeningId) ?? throw new BusinessException("導入残高が見つかりません。");
        if (!current.IsEditable) throw new BusinessException("確定した導入残高は変更できません。");

        _db.Execute(@"
UPDATE dbo.t_opening_batch
SET Title = @Title, OpeningDate = @Date, Remarks = @Remarks, UpdatedAt = SYSDATETIME()
WHERE OpeningId = @Id;",
            ("@Id", b.OpeningId), ("@Title", b.Title.Trim()),
            ("@Date", b.OpeningDate.Date), ("@Remarks", b.Remarks));

        _audit.Log(actor, "OPENING_UPDATED", "OPENING", b.OpeningId.ToString(), b.Title);
    }

    public void DeleteBatch(User actor, int openingId)
    {
        var b = GetBatch(openingId) ?? throw new BusinessException("導入残高が見つかりません。");
        if (!b.IsEditable) throw new BusinessException("確定した導入残高は削除できません。");

        // 明細は外部キーの ON DELETE CASCADE で一緒に消える
        _db.Execute("DELETE FROM dbo.t_opening_batch WHERE OpeningId = @Id;", ("@Id", openingId));
        _audit.Log(actor, "OPENING_DELETED", "OPENING", openingId.ToString(), b.OpeningNo);
    }

    private OpeningBatch RequireEditable(int openingId)
    {
        var b = GetBatch(openingId) ?? throw new BusinessException("導入残高が見つかりません。");
        if (!b.IsEditable) throw new BusinessException("確定した導入残高は変更できません。");
        return b;
    }

    /*================================================================
     * 科目 × 部門の残高
     *==============================================================*/

    public List<OpeningAccountLine> ListAccounts(int openingId) => _db.Query(@"
SELECT l.LineId, l.OpeningId, l.[LineNo], l.AccountCode, a.AccountName,
       l.DeptCode, d.DeptName, l.DebitAmount, l.CreditAmount, l.Remarks
FROM dbo.t_opening_account l
LEFT JOIN dbo.m_account a ON a.AccountCode = l.AccountCode
LEFT JOIN dbo.m_department d ON d.DeptCode = l.DeptCode
WHERE l.OpeningId = @Id
ORDER BY l.AccountCode, l.DeptCode;",
        r => new OpeningAccountLine
        {
            LineId = Database.GetInt(r, "LineId"),
            OpeningId = Database.GetInt(r, "OpeningId"),
            LineNo = Database.GetInt(r, "LineNo"),
            AccountCode = Database.GetString(r, "AccountCode"),
            AccountName = Database.GetStringOrNull(r, "AccountName"),
            DeptCode = Database.GetString(r, "DeptCode"),
            DeptName = Database.GetStringOrNull(r, "DeptName"),
            DebitAmount = Database.GetDecimal(r, "DebitAmount"),
            CreditAmount = Database.GetDecimal(r, "CreditAmount"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
        }, ("@Id", openingId));

    /// <summary>科目残高をまとめて置き換える。</summary>
    public void SaveAccounts(User actor, int openingId, IEnumerable<OpeningAccountLine> lines)
    {
        RequireEditable(openingId);
        var list = lines.ToList();

        foreach (var l in list)
        {
            if (string.IsNullOrWhiteSpace(l.AccountCode)) throw new BusinessException("科目を選んでいない行があります。");
            if (string.IsNullOrWhiteSpace(l.DeptCode)) throw new BusinessException("部門を選んでいない行があります。");
            if (l.DebitAmount < 0 || l.CreditAmount < 0) throw new BusinessException("金額に負の値は入力できません。");
            if (l.DebitAmount != 0 && l.CreditAmount != 0)
                throw new BusinessException(
                    $"{l.AccountName ?? l.AccountCode} : 借方と貸方の両方には入力できません。どちらか一方にしてください。");
        }

        // 同じ科目 × 部門が 2 行あると、どちらが正しいか決まらない
        var duplicated = list
            .GroupBy(l => (l.AccountCode, l.DeptCode))
            .Where(g => g.Count() > 1)
            .Select(g => $"{g.Key.AccountCode}/{g.Key.DeptCode}")
            .ToList();
        if (duplicated.Count > 0)
            throw new BusinessException("同じ科目と部門の行が重複しています : " + string.Join(", ", duplicated));

        ReplaceLines(actor, openingId, "dbo.t_opening_account", list.Count, (con, tx) =>
        {
            var no = 0;
            foreach (var l in list)
            {
                no++;
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_opening_account
 (OpeningId, [LineNo], AccountCode, DeptCode, DebitAmount, CreditAmount, Remarks)
VALUES (@Id, @No, @Account, @Dept, @Dr, @Cr, @Remarks);",
                    ("@Id", openingId), ("@No", no), ("@Account", l.AccountCode), ("@Dept", l.DeptCode),
                    ("@Dr", l.DebitAmount), ("@Cr", l.CreditAmount), ("@Remarks", l.Remarks));
            }
        }, "OPENING_ACCOUNTS_SAVED");
    }

    /*================================================================
     * 売掛金 / 買掛金
     *==============================================================*/

    public List<OpeningPartnerLine> ListReceivables(int openingId) => ListPartner(openingId, Codes.OpeningAr);
    public List<OpeningPartnerLine> ListPayables(int openingId) => ListPartner(openingId, Codes.OpeningAp);

    private List<OpeningPartnerLine> ListPartner(int openingId, string section)
    {
        var (table, docNo, docDate) = section == Codes.OpeningAr
            ? ("dbo.t_opening_ar", "InvoiceNo", "InvoiceDate")
            : ("dbo.t_opening_ap", "BillNo", "BillDate");

        return _db.Query($@"
SELECT l.LineId, l.OpeningId, l.[LineNo], l.PartnerCode, p.PartnerName,
       l.{docNo} AS DocumentNo, l.{docDate} AS DocumentDate, l.DueDate,
       l.AccountCode, a.AccountName, l.DeptCode, d.DeptName, l.Amount, l.Remarks
FROM {table} l
LEFT JOIN dbo.m_partner p ON p.PartnerCode = l.PartnerCode
LEFT JOIN dbo.m_account a ON a.AccountCode = l.AccountCode
LEFT JOIN dbo.m_department d ON d.DeptCode = l.DeptCode
WHERE l.OpeningId = @Id
ORDER BY l.[LineNo];",
            r => new OpeningPartnerLine
            {
                LineId = Database.GetInt(r, "LineId"),
                OpeningId = Database.GetInt(r, "OpeningId"),
                LineNo = Database.GetInt(r, "LineNo"),
                Section = section,
                PartnerCode = Database.GetString(r, "PartnerCode"),
                PartnerName = Database.GetStringOrNull(r, "PartnerName"),
                DocumentNo = Database.GetStringOrNull(r, "DocumentNo"),
                DocumentDate = Database.GetDateOrNull(r, "DocumentDate"),
                DueDate = Database.GetDateOrNull(r, "DueDate"),
                AccountCode = Database.GetString(r, "AccountCode"),
                AccountName = Database.GetStringOrNull(r, "AccountName"),
                DeptCode = Database.GetString(r, "DeptCode"),
                DeptName = Database.GetStringOrNull(r, "DeptName"),
                Amount = Database.GetDecimal(r, "Amount"),
                Remarks = Database.GetStringOrNull(r, "Remarks"),
            }, ("@Id", openingId));
    }

    public void SavePartnerLines(User actor, int openingId, string section,
                                 IEnumerable<OpeningPartnerLine> lines)
    {
        RequireEditable(openingId);
        var list = lines.ToList();
        var isAr = section == Codes.OpeningAr;
        var table = isAr ? "dbo.t_opening_ar" : "dbo.t_opening_ap";
        var docNo = isAr ? "InvoiceNo" : "BillNo";
        var docDate = isAr ? "InvoiceDate" : "BillDate";

        foreach (var l in list)
        {
            if (string.IsNullOrWhiteSpace(l.PartnerCode)) throw new BusinessException("取引先を選んでいない行があります。");
            if (string.IsNullOrWhiteSpace(l.AccountCode)) throw new BusinessException("科目を選んでいない行があります。");
            if (string.IsNullOrWhiteSpace(l.DeptCode)) throw new BusinessException("部門を選んでいない行があります。");
            if (l.Amount <= 0) throw new BusinessException($"{l.PartnerName ?? l.PartnerCode} : 金額は 0 より大きい値にしてください。");
        }

        ReplaceLines(actor, openingId, table, list.Count, (con, tx) =>
        {
            var no = 0;
            foreach (var l in list)
            {
                no++;
                Database.Execute(con, tx, $@"
INSERT INTO {table}
 (OpeningId, [LineNo], PartnerCode, {docNo}, {docDate}, DueDate, AccountCode, DeptCode, Amount, Remarks)
VALUES (@Id, @No, @Partner, @DocNo, @DocDate, @Due, @Account, @Dept, @Amount, @Remarks);",
                    ("@Id", openingId), ("@No", no), ("@Partner", l.PartnerCode),
                    ("@DocNo", l.DocumentNo), ("@DocDate", l.DocumentDate?.Date), ("@Due", l.DueDate?.Date),
                    ("@Account", l.AccountCode), ("@Dept", l.DeptCode),
                    ("@Amount", l.Amount), ("@Remarks", l.Remarks));
            }
        }, isAr ? "OPENING_AR_SAVED" : "OPENING_AP_SAVED");
    }

    /*================================================================
     * 在庫
     *==============================================================*/

    public List<OpeningStockLine> ListStocks(int openingId) => _db.Query(@"
SELECT l.LineId, l.OpeningId, l.[LineNo], l.ProductCode, p.ProductName, l.StockState,
       l.StoreCode, s.StoreName, l.Quantity, l.UnitCost, l.Amount,
       l.AccountCode, a.AccountName, l.DeptCode, d.DeptName, l.Remarks
FROM dbo.t_opening_stock l
LEFT JOIN dbo.m_product p ON p.ProductCode = l.ProductCode
LEFT JOIN dbo.m_store s ON s.StoreCode = l.StoreCode
LEFT JOIN dbo.m_account a ON a.AccountCode = l.AccountCode
LEFT JOIN dbo.m_department d ON d.DeptCode = l.DeptCode
WHERE l.OpeningId = @Id
ORDER BY l.[LineNo];",
        r => new OpeningStockLine
        {
            LineId = Database.GetInt(r, "LineId"),
            OpeningId = Database.GetInt(r, "OpeningId"),
            LineNo = Database.GetInt(r, "LineNo"),
            ProductCode = Database.GetString(r, "ProductCode"),
            ProductName = Database.GetStringOrNull(r, "ProductName"),
            StockState = Database.GetString(r, "StockState"),
            StoreCode = Database.GetStringOrNull(r, "StoreCode"),
            StoreName = Database.GetStringOrNull(r, "StoreName"),
            Quantity = Database.GetDecimal(r, "Quantity"),
            UnitCost = Database.GetDecimal(r, "UnitCost"),
            Amount = Database.GetDecimal(r, "Amount"),
            AccountCode = Database.GetString(r, "AccountCode"),
            AccountName = Database.GetStringOrNull(r, "AccountName"),
            DeptCode = Database.GetString(r, "DeptCode"),
            DeptName = Database.GetStringOrNull(r, "DeptName"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
        }, ("@Id", openingId));

    public void SaveStocks(User actor, int openingId, IEnumerable<OpeningStockLine> lines)
    {
        RequireEditable(openingId);
        var list = lines.ToList();

        foreach (var l in list)
        {
            if (string.IsNullOrWhiteSpace(l.ProductCode)) throw new BusinessException("品目を選んでいない行があります。");
            if (string.IsNullOrWhiteSpace(l.DeptCode)) throw new BusinessException("部門を選んでいない行があります。");
            if (l.Quantity <= 0) throw new BusinessException($"{l.ProductName ?? l.ProductCode} : 数量は 0 より大きい値にしてください。");
            if (l.UnitCost < 0) throw new BusinessException($"{l.ProductName ?? l.ProductCode} : 単価に負の値は入力できません。");

            // 金額を入れていなければ数量 × 単価で埋める。
            // 入れてあるなら、そちらを優先する (端数処理が前のシステムと違うことがある)
            if (l.Amount == 0) l.Amount = l.CalculatedAmount;
        }

        ReplaceLines(actor, openingId, "dbo.t_opening_stock", list.Count, (con, tx) =>
        {
            var no = 0;
            foreach (var l in list)
            {
                no++;
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_opening_stock
 (OpeningId, [LineNo], ProductCode, StockState, StoreCode, Quantity, UnitCost, Amount,
  AccountCode, DeptCode, Remarks)
VALUES (@Id, @No, @Product, @State, @Store, @Qty, @Cost, @Amount, @Account, @Dept, @Remarks);",
                    ("@Id", openingId), ("@No", no), ("@Product", l.ProductCode),
                    ("@State", l.StockState),
                    ("@Store", string.IsNullOrWhiteSpace(l.StoreCode) ? null : l.StoreCode),
                    ("@Qty", l.Quantity), ("@Cost", l.UnitCost), ("@Amount", l.Amount),
                    ("@Account", l.AccountCode), ("@Dept", l.DeptCode), ("@Remarks", l.Remarks));
            }
        }, "OPENING_STOCK_SAVED");
    }

    /*================================================================
     * 手形・でんさい
     *==============================================================*/

    public List<OpeningNoteLine> ListNotes(int openingId) => _db.Query(@"
SELECT l.LineId, l.OpeningId, l.[LineNo], l.NoteDirection, l.NoteType, l.NoteNo,
       l.PartnerCode, p.PartnerName, l.IssueDate, l.DueDate, l.BankName,
       l.AccountCode, a.AccountName, l.DeptCode, d.DeptName, l.Amount, l.Remarks
FROM dbo.t_opening_note l
LEFT JOIN dbo.m_partner p ON p.PartnerCode = l.PartnerCode
LEFT JOIN dbo.m_account a ON a.AccountCode = l.AccountCode
LEFT JOIN dbo.m_department d ON d.DeptCode = l.DeptCode
WHERE l.OpeningId = @Id
ORDER BY l.DueDate, l.[LineNo];",
        r => new OpeningNoteLine
        {
            LineId = Database.GetInt(r, "LineId"),
            OpeningId = Database.GetInt(r, "OpeningId"),
            LineNo = Database.GetInt(r, "LineNo"),
            NoteDirection = Database.GetString(r, "NoteDirection"),
            NoteType = Database.GetString(r, "NoteType"),
            NoteNo = Database.GetString(r, "NoteNo"),
            PartnerCode = Database.GetString(r, "PartnerCode"),
            PartnerName = Database.GetStringOrNull(r, "PartnerName"),
            IssueDate = Database.GetDateOrNull(r, "IssueDate"),
            DueDate = Database.GetDate(r, "DueDate"),
            BankName = Database.GetStringOrNull(r, "BankName"),
            AccountCode = Database.GetString(r, "AccountCode"),
            AccountName = Database.GetStringOrNull(r, "AccountName"),
            DeptCode = Database.GetString(r, "DeptCode"),
            DeptName = Database.GetStringOrNull(r, "DeptName"),
            Amount = Database.GetDecimal(r, "Amount"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
        }, ("@Id", openingId));

    public void SaveNotes(User actor, int openingId, IEnumerable<OpeningNoteLine> lines)
    {
        var batch = RequireEditable(openingId);
        var list = lines.ToList();

        foreach (var l in list)
        {
            if (string.IsNullOrWhiteSpace(l.NoteNo)) throw new BusinessException("証書番号を入力していない行があります。");
            if (string.IsNullOrWhiteSpace(l.PartnerCode)) throw new BusinessException("取引先を選んでいない行があります。");
            if (string.IsNullOrWhiteSpace(l.DeptCode)) throw new BusinessException("部門を選んでいない行があります。");
            if (l.Amount <= 0) throw new BusinessException($"{l.NoteNo} : 金額は 0 より大きい値にしてください。");

            // 期日が基準日より前の手形は、もう決済されているはず。
            // 残っているなら不渡りなので、そのまま入れさせず気づかせる
            if (l.DueDate.Date < batch.OpeningDate.Date)
                throw new BusinessException(
                    $"{l.NoteNo} : 期日 {l.DueDate:yyyy-MM-dd} が基準日 {batch.OpeningDate:yyyy-MM-dd} より前です。"
                    + "決済済みなら残高に含めず、不渡りなら不渡手形の科目で登録してください。");
        }

        var duplicated = list.GroupBy(l => (l.NoteDirection, l.NoteNo))
            .Where(g => g.Count() > 1).Select(g => g.Key.NoteNo).ToList();
        if (duplicated.Count > 0)
            throw new BusinessException("同じ証書番号の行が重複しています : " + string.Join(", ", duplicated));

        ReplaceLines(actor, openingId, "dbo.t_opening_note", list.Count, (con, tx) =>
        {
            var no = 0;
            foreach (var l in list)
            {
                no++;
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_opening_note
 (OpeningId, [LineNo], NoteDirection, NoteType, NoteNo, PartnerCode, IssueDate, DueDate,
  BankName, AccountCode, DeptCode, Amount, Remarks)
VALUES (@Id, @No, @Dir, @Type, @NoteNo, @Partner, @Issue, @Due, @Bank, @Account, @Dept, @Amount, @Remarks);",
                    ("@Id", openingId), ("@No", no), ("@Dir", l.NoteDirection), ("@Type", l.NoteType),
                    ("@NoteNo", l.NoteNo.Trim()), ("@Partner", l.PartnerCode),
                    ("@Issue", l.IssueDate?.Date), ("@Due", l.DueDate.Date), ("@Bank", l.BankName),
                    ("@Account", l.AccountCode), ("@Dept", l.DeptCode),
                    ("@Amount", l.Amount), ("@Remarks", l.Remarks));
            }
        }, "OPENING_NOTE_SAVED");
    }

    /*================================================================
     * 進行中の工事
     *==============================================================*/

    public List<OpeningProjectLine> ListProjects(int openingId) => _db.Query(@"
SELECT l.LineId, l.OpeningId, l.[LineNo], l.ProjectCode, l.ProjectName,
       l.PartnerCode, p.PartnerName, l.ConstTypeCode, c.ConstTypeName,
       l.StartDate, l.EndDate, l.ContractAmount, l.BudgetAmount, l.CostToDate,
       l.ProgressAmount, l.BilledAmount, l.AccountCode, l.DeptCode, d.DeptName, l.Remarks
FROM dbo.t_opening_project l
LEFT JOIN dbo.m_partner p ON p.PartnerCode = l.PartnerCode
LEFT JOIN dbo.m_construction_type c ON c.ConstTypeCode = l.ConstTypeCode
LEFT JOIN dbo.m_department d ON d.DeptCode = l.DeptCode
WHERE l.OpeningId = @Id
ORDER BY l.[LineNo];",
        r => new OpeningProjectLine
        {
            LineId = Database.GetInt(r, "LineId"),
            OpeningId = Database.GetInt(r, "OpeningId"),
            LineNo = Database.GetInt(r, "LineNo"),
            ProjectCode = Database.GetString(r, "ProjectCode"),
            ProjectName = Database.GetString(r, "ProjectName"),
            PartnerCode = Database.GetStringOrNull(r, "PartnerCode"),
            PartnerName = Database.GetStringOrNull(r, "PartnerName"),
            ConstTypeCode = Database.GetStringOrNull(r, "ConstTypeCode"),
            ConstTypeName = Database.GetStringOrNull(r, "ConstTypeName"),
            StartDate = Database.GetDateOrNull(r, "StartDate"),
            EndDate = Database.GetDateOrNull(r, "EndDate"),
            ContractAmount = Database.GetDecimal(r, "ContractAmount"),
            BudgetAmount = Database.GetDecimal(r, "BudgetAmount"),
            CostToDate = Database.GetDecimal(r, "CostToDate"),
            ProgressAmount = Database.GetDecimal(r, "ProgressAmount"),
            BilledAmount = Database.GetDecimal(r, "BilledAmount"),
            AccountCode = Database.GetString(r, "AccountCode"),
            DeptCode = Database.GetString(r, "DeptCode"),
            DeptName = Database.GetStringOrNull(r, "DeptName"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
        }, ("@Id", openingId));

    public void SaveProjects(User actor, int openingId, IEnumerable<OpeningProjectLine> lines)
    {
        RequireEditable(openingId);
        var list = lines.ToList();

        foreach (var l in list)
        {
            if (string.IsNullOrWhiteSpace(l.ProjectCode)) throw new BusinessException("工事コードを入力していない行があります。");
            if (string.IsNullOrWhiteSpace(l.ProjectName)) throw new BusinessException($"{l.ProjectCode} : 工事名を入力してください。");
            if (string.IsNullOrWhiteSpace(l.DeptCode)) throw new BusinessException($"{l.ProjectCode} : 部門を選んでください。");
            if (l.ContractAmount < 0 || l.BudgetAmount < 0 || l.CostToDate < 0
                || l.ProgressAmount < 0 || l.BilledAmount < 0)
                throw new BusinessException($"{l.ProjectCode} : 金額に負の値は入力できません。");

            // 請求した額が出来高を超えているのは前受。
            // ここで気づかせないと、移行後の売掛金が過大になる
            if (l.BilledAmount > l.ProgressAmount)
                throw new BusinessException(
                    $"{l.ProjectCode} : 請求済額 {l.BilledAmount:N0} が出来高 {l.ProgressAmount:N0} を超えています。"
                    + "前受金は工事の残高ではなく、科目残高 (未成工事受入金) で登録してください。");

            if (l.ContractAmount > 0 && l.ProgressAmount > l.ContractAmount)
                throw new BusinessException(
                    $"{l.ProjectCode} : 出来高 {l.ProgressAmount:N0} が受注金額 {l.ContractAmount:N0} を超えています。");
        }

        var duplicated = list.GroupBy(l => l.ProjectCode).Where(g => g.Count() > 1)
            .Select(g => g.Key).ToList();
        if (duplicated.Count > 0)
            throw new BusinessException("同じ工事コードの行が重複しています : " + string.Join(", ", duplicated));

        ReplaceLines(actor, openingId, "dbo.t_opening_project", list.Count, (con, tx) =>
        {
            var no = 0;
            foreach (var l in list)
            {
                no++;
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_opening_project
 (OpeningId, [LineNo], ProjectCode, ProjectName, PartnerCode, ConstTypeCode,
  StartDate, EndDate, ContractAmount, BudgetAmount, CostToDate, ProgressAmount, BilledAmount,
  AccountCode, DeptCode, Remarks)
VALUES (@Id, @No, @Code, @Name, @Partner, @Type, @Start, @End,
        @Contract, @Budget, @Cost, @Progress, @Billed, @Account, @Dept, @Remarks);",
                    ("@Id", openingId), ("@No", no), ("@Code", l.ProjectCode.Trim()),
                    ("@Name", l.ProjectName.Trim()),
                    ("@Partner", string.IsNullOrWhiteSpace(l.PartnerCode) ? null : l.PartnerCode),
                    ("@Type", string.IsNullOrWhiteSpace(l.ConstTypeCode) ? null : l.ConstTypeCode),
                    ("@Start", l.StartDate?.Date), ("@End", l.EndDate?.Date),
                    ("@Contract", l.ContractAmount), ("@Budget", l.BudgetAmount),
                    ("@Cost", l.CostToDate), ("@Progress", l.ProgressAmount), ("@Billed", l.BilledAmount),
                    ("@Account", l.AccountCode), ("@Dept", l.DeptCode), ("@Remarks", l.Remarks));
            }
        }, "OPENING_PROJECT_SAVED");
    }

    /*================================================================
     * 仕掛の製造ロット
     *==============================================================*/

    public List<OpeningLotLine> ListLots(int openingId) => _db.Query(@"
SELECT l.LineId, l.OpeningId, l.[LineNo], l.LotNo, l.ProductCode, p.ProductName,
       l.PlannedQty, l.CompletedQty, l.MaterialCost, l.LaborCost, l.OverheadCost,
       l.StartDate, l.PlanDate, l.AccountCode, l.DeptCode, d.DeptName, l.Remarks
FROM dbo.t_opening_lot l
LEFT JOIN dbo.m_product p ON p.ProductCode = l.ProductCode
LEFT JOIN dbo.m_department d ON d.DeptCode = l.DeptCode
WHERE l.OpeningId = @Id
ORDER BY l.[LineNo];",
        r => new OpeningLotLine
        {
            LineId = Database.GetInt(r, "LineId"),
            OpeningId = Database.GetInt(r, "OpeningId"),
            LineNo = Database.GetInt(r, "LineNo"),
            LotNo = Database.GetString(r, "LotNo"),
            ProductCode = Database.GetString(r, "ProductCode"),
            ProductName = Database.GetStringOrNull(r, "ProductName"),
            PlannedQty = Database.GetDecimal(r, "PlannedQty"),
            CompletedQty = Database.GetDecimal(r, "CompletedQty"),
            MaterialCost = Database.GetDecimal(r, "MaterialCost"),
            LaborCost = Database.GetDecimal(r, "LaborCost"),
            OverheadCost = Database.GetDecimal(r, "OverheadCost"),
            StartDate = Database.GetDateOrNull(r, "StartDate"),
            PlanDate = Database.GetDateOrNull(r, "PlanDate"),
            AccountCode = Database.GetString(r, "AccountCode"),
            DeptCode = Database.GetString(r, "DeptCode"),
            DeptName = Database.GetStringOrNull(r, "DeptName"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
        }, ("@Id", openingId));

    public void SaveLots(User actor, int openingId, IEnumerable<OpeningLotLine> lines)
    {
        RequireEditable(openingId);
        var list = lines.ToList();

        foreach (var l in list)
        {
            if (string.IsNullOrWhiteSpace(l.LotNo)) throw new BusinessException("ロット番号を入力していない行があります。");
            if (string.IsNullOrWhiteSpace(l.ProductCode)) throw new BusinessException($"{l.LotNo} : 品目を選んでください。");
            if (string.IsNullOrWhiteSpace(l.DeptCode)) throw new BusinessException($"{l.LotNo} : 部門を選んでください。");
            if (l.PlannedQty <= 0) throw new BusinessException($"{l.LotNo} : 計画数は 0 より大きい値にしてください。");
            if (l.CompletedQty < 0) throw new BusinessException($"{l.LotNo} : 完成数に負の値は入力できません。");
            if (l.CompletedQty > l.PlannedQty)
                throw new BusinessException($"{l.LotNo} : 完成数が計画数を超えています。");
            if (l.MaterialCost < 0 || l.LaborCost < 0 || l.OverheadCost < 0)
                throw new BusinessException($"{l.LotNo} : 原価に負の値は入力できません。");
            if (l.TotalCost == 0)
                throw new BusinessException($"{l.LotNo} : 材料費・労務費・経費のいずれかを入力してください。");
        }

        var duplicated = list.GroupBy(l => l.LotNo).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        if (duplicated.Count > 0)
            throw new BusinessException("同じロット番号の行が重複しています : " + string.Join(", ", duplicated));

        ReplaceLines(actor, openingId, "dbo.t_opening_lot", list.Count, (con, tx) =>
        {
            var no = 0;
            foreach (var l in list)
            {
                no++;
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_opening_lot
 (OpeningId, [LineNo], LotNo, ProductCode, PlannedQty, CompletedQty,
  MaterialCost, LaborCost, OverheadCost, StartDate, PlanDate, AccountCode, DeptCode, Remarks)
VALUES (@Id, @No, @LotNo, @Product, @Planned, @Completed,
        @Material, @Labor, @Overhead, @Start, @Plan, @Account, @Dept, @Remarks);",
                    ("@Id", openingId), ("@No", no), ("@LotNo", l.LotNo.Trim()),
                    ("@Product", l.ProductCode), ("@Planned", l.PlannedQty), ("@Completed", l.CompletedQty),
                    ("@Material", l.MaterialCost), ("@Labor", l.LaborCost), ("@Overhead", l.OverheadCost),
                    ("@Start", l.StartDate?.Date), ("@Plan", l.PlanDate?.Date),
                    ("@Account", l.AccountCode), ("@Dept", l.DeptCode), ("@Remarks", l.Remarks));
            }
        }, "OPENING_LOT_SAVED");
    }

    /*----------------------------------------------------------------
     * 明細をまとめて入れ替える共通処理
     *--------------------------------------------------------------*/

    private void ReplaceLines(User actor, int openingId, string table, int count,
                              Action<SqlConnection, SqlTransaction> insert, string auditAction)
    {
        _db.InTransaction((con, tx) =>
        {
            Database.Execute(con, tx, $"DELETE FROM {table} WHERE OpeningId = @Id;", ("@Id", openingId));
            insert(con, tx);
            AuditService.Log(con, tx, actor, auditAction, "OPENING", openingId.ToString(), $"{count} 行");
        });
    }

    /*================================================================
     * まとめて読む
     *==============================================================*/

    public OpeningDetail GetDetail(int openingId) => new()
    {
        Batch = GetBatch(openingId) ?? throw new BusinessException("導入残高が見つかりません。"),
        Accounts = ListAccounts(openingId),
        Receivables = ListReceivables(openingId),
        Payables = ListPayables(openingId),
        Stocks = ListStocks(openingId),
        Notes = ListNotes(openingId),
        Projects = ListProjects(openingId),
        Lots = ListLots(openingId),
    };

    /*================================================================
     * 検算
     *==============================================================*/

    /// <summary>
    /// 科目残高と補助明細を突き合わせる。
    ///
    /// 科目残高は「借方 − 貸方」で持っている。
    /// 補助明細は残高の額 (プラス) で持っているので、
    /// 負債側の科目 (買掛金・支払手形) は符号を合わせてから比べる。
    /// </summary>
    public OpeningCheckResult Check(int openingId)
    {
        var detail = GetDetail(openingId);
        var result = new OpeningCheckResult
        {
            Tolerance = Tolerance,
            Strict = Strict,
            TotalDebit = detail.Accounts.Sum(a => a.DebitAmount),
            TotalCredit = detail.Accounts.Sum(a => a.CreditAmount),
        };

        /* 科目ごとの残高。借方科目は借方 − 貸方、貸方科目は貸方 − 借方 で
           「残高としてのプラス」になる。どちら側の科目かは m_account.NormalBalance が持つ。
           買掛金や支払手形は貸方科目なので、符号を合わせないと
           補助明細 (いつもプラスで入れる) と比べたときに必ず食い違う */
        var isCredit = _db.Query(
            "SELECT AccountCode, NormalBalance FROM dbo.m_account;",
            r => (Code: Database.GetString(r, "AccountCode"),
                  Credit: Database.GetChar(r, "NormalBalance") == Codes.Credit))
            .ToDictionary(x => x.Code, x => x.Credit, StringComparer.OrdinalIgnoreCase);

        decimal AccountBalance(string accountCode)
        {
            var net = detail.Accounts
                .Where(a => string.Equals(a.AccountCode, accountCode, StringComparison.OrdinalIgnoreCase))
                .Sum(a => a.NetAmount);

            return isCredit.TryGetValue(accountCode, out var credit) && credit ? -net : net;
        }

        void Add(string section, IEnumerable<IGrouping<string, decimal>> groups)
        {
            foreach (var g in groups)
            {
                result.Rows.Add(new OpeningCheckRow
                {
                    Section = section,
                    AccountCode = g.Key,
                    AccountName = AccountName(g.Key),
                    AccountAmount = AccountBalance(g.Key),
                    DetailAmount = g.Sum(),
                    DetailCount = g.Count(),
                });
            }
        }

        Add(Codes.OpeningAr, detail.Receivables.GroupBy(l => l.AccountCode, l => l.Amount));
        Add(Codes.OpeningAp, detail.Payables.GroupBy(l => l.AccountCode, l => l.Amount));
        Add(Codes.OpeningStock, detail.Stocks.GroupBy(l => l.AccountCode, l => l.Amount));
        Add(Codes.OpeningNote, detail.Notes.GroupBy(l => l.AccountCode, l => l.Amount));
        Add(Codes.OpeningProject, detail.Projects.GroupBy(l => l.AccountCode, l => l.CostToDate));
        Add(Codes.OpeningLot, detail.Lots.GroupBy(l => l.AccountCode, l => l.TotalCost));

        return result;
    }

    private string AccountName(string accountCode) =>
        _db.QueryFirst("SELECT AccountName FROM dbo.m_account WHERE AccountCode = @Code;",
            r => r.GetString(0), ("@Code", accountCode)) ?? accountCode;

    /*================================================================
     * 確定
     *==============================================================*/

    /// <summary>
    /// 導入残高を確定する。
    ///   ・科目 × 部門の残高を t_opening_balance へ入れる (試算表がここを読む)
    ///   ・在庫の明細を t_inventory / t_store_stock へ反映する
    ///
    /// 検算に通らないときは止める (設定 OPENING_STRICT が 0 なら注意だけ)。
    /// </summary>
    public OpeningCheckResult Fix(User actor, int openingId)
    {
        if (actor.RoleCode is not (Codes.RoleAccounting or Codes.RoleAdmin))
            throw new BusinessException("導入残高を確定できるのは経理またはシステム管理者です。");

        var batch = RequireEditable(openingId);
        var check = Check(openingId);

        if (!check.IsBalanced)
            throw new BusinessException(
                $"貸借が {Math.Abs(check.BalanceDiff):N0} 円ずれています。借方 {check.TotalDebit:N0} / 貸方 {check.TotalCredit:N0}");

        if (check.Strict && check.Mismatched.Count > 0)
        {
            var detail = string.Join(" / ", check.Mismatched.Select(
                m => $"{m.SectionName} {m.AccountName} 科目 {m.AccountAmount:N0} ≠ 明細 {m.DetailAmount:N0}"));
            throw new BusinessException("科目残高と補助明細が合いません。" + detail);
        }

        var accounts = ListAccounts(openingId);
        if (accounts.Count == 0) throw new BusinessException("科目残高が 1 行もありません。");

        var stocks = ListStocks(openingId);

        _db.InTransaction((con, tx) =>
        {
            /* その年度の期首残高を置き換える。
               前に入れたものが残っていると、足し合わさって倍になる */
            Database.Execute(con, tx,
                "DELETE FROM dbo.t_opening_balance WHERE FiscalYear = @Year;",
                ("@Year", batch.FiscalYear));

            foreach (var a in accounts)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_opening_balance (FiscalYear, AccountCode, DeptCode, DebitAmount, CreditAmount)
VALUES (@Year, @Account, @Dept, @Dr, @Cr);",
                    ("@Year", batch.FiscalYear), ("@Account", a.AccountCode), ("@Dept", a.DeptCode),
                    ("@Dr", a.DebitAmount), ("@Cr", a.CreditAmount));
            }

            /* 在庫は数量が要る。金額だけでは、次の出庫で単価が出ない */
            foreach (var s in stocks)
            {
                if (string.IsNullOrWhiteSpace(s.StoreCode))
                {
                    Database.Execute(con, tx, @"
MERGE dbo.t_inventory WITH (HOLDLOCK) AS t
USING (SELECT @Product AS ProductCode, @State AS StockState) AS s
    ON t.ProductCode = s.ProductCode AND t.StockState = s.StockState
WHEN MATCHED THEN UPDATE SET
    Quantity = @Qty, UnitCost = @Cost, Amount = @Amount, UpdatedAt = SYSDATETIME()
WHEN NOT MATCHED THEN INSERT (ProductCode, StockState, Quantity, UnitCost, Amount)
    VALUES (@Product, @State, @Qty, @Cost, @Amount);",
                        ("@Product", s.ProductCode), ("@State", s.StockState),
                        ("@Qty", s.Quantity), ("@Cost", s.UnitCost), ("@Amount", s.Amount));
                }
                else
                {
                    /* 店舗在庫は消化率の分母 (投入数) も一緒に入れる。
                       入れないと、移行直後の消化率が 0 ÷ 0 で出せない */
                    Database.Execute(con, tx, @"
MERGE dbo.t_store_stock WITH (HOLDLOCK) AS t
USING (SELECT @Store AS StoreCode, @Product AS ProductCode) AS s
    ON t.StoreCode = s.StoreCode AND t.ProductCode = s.ProductCode
WHEN MATCHED THEN UPDATE SET
    Quantity = @Qty, UnitCost = @Cost, Amount = @Amount,
    ReceivedQty = @Qty, FirstReceivedAt = @Date, UpdatedAt = SYSDATETIME()
WHEN NOT MATCHED THEN INSERT
    (StoreCode, ProductCode, Quantity, UnitCost, Amount, ReceivedQty, FirstReceivedAt)
    VALUES (@Store, @Product, @Qty, @Cost, @Amount, @Qty, @Date);",
                        ("@Store", s.StoreCode), ("@Product", s.ProductCode),
                        ("@Qty", s.Quantity), ("@Cost", s.UnitCost), ("@Amount", s.Amount),
                        ("@Date", batch.OpeningDate.Date));
                }
            }

            Database.Execute(con, tx, @"
UPDATE dbo.t_opening_batch
SET Status = @Status, FixedAt = SYSDATETIME(), FixedByUserId = @User, UpdatedAt = SYSDATETIME()
WHERE OpeningId = @Id;",
                ("@Id", openingId), ("@Status", Codes.OpeningFixed), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "OPENING_FIXED", "OPENING", openingId.ToString(),
                $"{batch.OpeningNo} {batch.FiscalYear} 年度 科目 {accounts.Count} 行 / 在庫 {stocks.Count} 行");
        });

        return check;
    }

    /// <summary>確定を取り消す。期首残高と在庫の反映は元に戻せないため、注意を返す。</summary>
    public void Unfix(User actor, int openingId, string reason)
    {
        if (actor.RoleCode is not Codes.RoleAdmin)
            throw new BusinessException("確定の取り消しはシステム管理者だけが行えます。");
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("取り消しの理由を入力してください。");

        var batch = GetBatch(openingId) ?? throw new BusinessException("導入残高が見つかりません。");
        if (batch.IsEditable) throw new BusinessException("まだ確定していません。");

        _db.InTransaction((con, tx) =>
        {
            // 期首残高は消す。在庫は動かさない。
            // 使い始めたあとの入出庫が乗っているので、戻すと帳簿と現物が合わなくなる
            Database.Execute(con, tx,
                "DELETE FROM dbo.t_opening_balance WHERE FiscalYear = @Year;",
                ("@Year", batch.FiscalYear));

            Database.Execute(con, tx, @"
UPDATE dbo.t_opening_batch
SET Status = @Status, FixedAt = NULL, FixedByUserId = NULL, UpdatedAt = SYSDATETIME()
WHERE OpeningId = @Id;", ("@Id", openingId), ("@Status", Codes.OpeningDraft));

            AuditService.Log(con, tx, actor, "OPENING_UNFIXED", "OPENING", openingId.ToString(),
                $"{batch.OpeningNo} : {reason.Trim()} (在庫の反映は戻していません)");
        });
    }
}
