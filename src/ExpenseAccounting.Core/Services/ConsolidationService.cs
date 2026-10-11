using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 連結決算。親会社のデータベースで動く。
///
/// 各社の残高は、会社ごとに接続を開き直して読み出す。
/// データベースをまたぐ SQL は使わないため、会社ごとに
/// SQL Server のインスタンスが違っていても同じように動く。
///
/// 取込は会社ごとに独立しているので、分散処理の 1 シャードに
/// そのまま割り当てられる (ImportOneCompany が 1 シャード分)。
/// </summary>
public sealed class ConsolidationService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;
    private readonly CompanyService _companies;

    /// <summary>関係会社株式の勘定科目。投資と資本の消去でだけ使う。</summary>
    private const string InvestmentAccount = "1650";

    public ConsolidationService(Database db, AuditService audit, MasterService master, CompanyService companies)
    {
        _db = db;
        _audit = audit;
        _master = master;
        _companies = companies;
    }

    /*================================================================
     * 連結科目と対応づけ
     *==============================================================*/

    private static ConsolAccount MapAccount(SqlDataReader r) => new()
    {
        ConsolAccountCode = Database.GetString(r, "ConsolAccountCode"),
        ConsolAccountName = Database.GetString(r, "ConsolAccountName"),
        StatementType = Database.GetString(r, "StatementType"),
        AccountType = Database.GetString(r, "AccountType"),
        SectionName = Database.GetString(r, "SectionName"),
        NormalBalance = Database.GetChar(r, "NormalBalance"),
        IsEliminationOnly = Database.GetBool(r, "IsEliminationOnly"),
        DisplayOrder = Database.GetInt(r, "DisplayOrder"),
        IsActive = Database.GetBool(r, "IsActive"),
    };

    public List<ConsolAccount> ListAccounts(bool activeOnly = true) => _db.Query(@"
SELECT ConsolAccountCode, ConsolAccountName, StatementType, AccountType, SectionName,
       NormalBalance, IsEliminationOnly, DisplayOrder, IsActive
FROM dbo.m_consol_account
WHERE (@ActiveOnly = 0 OR IsActive = 1)
ORDER BY StatementType DESC, DisplayOrder, ConsolAccountCode;", MapAccount, ("@ActiveOnly", activeOnly));

    public List<ConsolMapping> ListMappings(string? companyCode = null) => _db.Query(@"
SELECT m.ConsolMappingId, m.CompanyCode, m.AccountCode, m.ConsolAccountCode,
       c.ConsolAccountName, m.Remarks
FROM dbo.m_consol_mapping m
INNER JOIN dbo.m_consol_account c ON c.ConsolAccountCode = m.ConsolAccountCode
WHERE (@Code IS NULL OR m.CompanyCode = @Code OR m.CompanyCode IS NULL)
ORDER BY m.AccountCode, m.CompanyCode;",
        r => new ConsolMapping
        {
            ConsolMappingId = Database.GetInt(r, "ConsolMappingId"),
            CompanyCode = Database.GetStringOrNull(r, "CompanyCode"),
            AccountCode = Database.GetString(r, "AccountCode"),
            ConsolAccountCode = Database.GetString(r, "ConsolAccountCode"),
            ConsolAccountName = Database.GetStringOrNull(r, "ConsolAccountName"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
        }, ("@Code", companyCode));

    /// <summary>
    /// その会社の「勘定科目 → 連結科目」の対応表を作る。
    /// 会社固有の対応があればそちらを優先し、無ければ既定を使う。
    /// </summary>
    public Dictionary<string, string> BuildMappingFor(string companyCode)
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var m in ListMappings(companyCode).OrderBy(m => m.IsDefault ? 0 : 1))
        {
            // 既定を先に入れ、会社固有で上書きする
            map[m.AccountCode] = m.ConsolAccountCode;
        }
        return map;
    }

    public void SaveMapping(User actor, ConsolMapping m)
    {
        if (string.IsNullOrWhiteSpace(m.AccountCode) || string.IsNullOrWhiteSpace(m.ConsolAccountCode))
            throw new BusinessException("勘定科目と連結科目の両方を指定してください。");

        if (m.ConsolMappingId > 0)
        {
            _db.Execute(@"
UPDATE dbo.m_consol_mapping
SET CompanyCode = @Company, AccountCode = @Acc, ConsolAccountCode = @Consol, Remarks = @Remarks
WHERE ConsolMappingId = @Id;",
                ("@Id", m.ConsolMappingId), ("@Company", m.CompanyCode),
                ("@Acc", m.AccountCode), ("@Consol", m.ConsolAccountCode), ("@Remarks", m.Remarks));
        }
        else
        {
            _db.Execute(@"
INSERT INTO dbo.m_consol_mapping (CompanyCode, AccountCode, ConsolAccountCode, Remarks)
VALUES (@Company, @Acc, @Consol, @Remarks);",
                ("@Company", m.CompanyCode), ("@Acc", m.AccountCode),
                ("@Consol", m.ConsolAccountCode), ("@Remarks", m.Remarks));
        }

        _audit.Log(actor, "CONSOL_MAPPING_SAVE", "CONSOL_MAPPING", m.ConsolMappingId.ToString(), $"{m.CompanyCode ?? "既定"} {m.AccountCode} → {m.ConsolAccountCode}");
    }

    public void DeleteMapping(User actor, int id)
    {
        _db.Execute("DELETE FROM dbo.m_consol_mapping WHERE ConsolMappingId = @Id;", ("@Id", id));
        _audit.Log(actor, "CONSOL_MAPPING_DELETE", "CONSOL_MAPPING", id.ToString(), "対応づけを削除");
    }

    /*================================================================
     * 連結パッケージ
     *==============================================================*/

    private const string ConsolSelect = @"
SELECT ConsolidationId, ConsolNo, FiscalYear, PeriodNo, Title, BaseDate, Status,
       ImportedAt, FixedAt, FixedByUserId, Remarks, CreatedAt, CreatedByUserId,
       UpdatedAt, UpdatedByUserId, RowVer
FROM dbo.t_consolidation";

    private static Consolidation MapConsol(SqlDataReader r) => new()
    {
        ConsolidationId = Database.GetInt(r, "ConsolidationId"),
        ConsolNo = Database.GetString(r, "ConsolNo"),
        FiscalYear = Database.GetInt(r, "FiscalYear"),
        PeriodNo = Database.GetInt(r, "PeriodNo"),
        Title = Database.GetString(r, "Title"),
        BaseDate = Database.GetDate(r, "BaseDate"),
        Status = Database.GetString(r, "Status"),
        ImportedAt = Database.GetDateOrNull(r, "ImportedAt"),
        FixedAt = Database.GetDateOrNull(r, "FixedAt"),
        FixedByUserId = Database.GetIntOrNull(r, "FixedByUserId"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    public List<Consolidation> ListConsolidations() =>
        _db.Query(ConsolSelect + " ORDER BY FiscalYear DESC, PeriodNo DESC;", MapConsol);

    public Consolidation? Get(int id)
    {
        var c = _db.QueryFirst(ConsolSelect + " WHERE ConsolidationId = @Id;", MapConsol, ("@Id", id));
        if (c is null) return null;
        c.Companies = ListConsolCompanies(id);
        return c;
    }

    public List<ConsolCompany> ListConsolCompanies(int consolidationId) => _db.Query(@"
SELECT ConsolCompanyId, ConsolidationId, CompanyCode, CompanyName, IsParent, OwnershipRatio,
       ConsolidationScope, ImportStatus, ImportedAt, AccountCount, TotalDebit, TotalCredit, ErrorMessage
FROM dbo.t_consol_company WHERE ConsolidationId = @Id
ORDER BY IsParent DESC, CompanyCode;",
        r => new ConsolCompany
        {
            ConsolCompanyId = Database.GetInt(r, "ConsolCompanyId"),
            ConsolidationId = Database.GetInt(r, "ConsolidationId"),
            CompanyCode = Database.GetString(r, "CompanyCode"),
            CompanyName = Database.GetString(r, "CompanyName"),
            IsParent = Database.GetBool(r, "IsParent"),
            OwnershipRatio = Database.GetDecimal(r, "OwnershipRatio"),
            ConsolidationScope = Database.GetString(r, "ConsolidationScope"),
            ImportStatus = Database.GetString(r, "ImportStatus"),
            ImportedAt = Database.GetDateOrNull(r, "ImportedAt"),
            AccountCount = Database.GetInt(r, "AccountCount"),
            TotalDebit = Database.GetDecimal(r, "TotalDebit"),
            TotalCredit = Database.GetDecimal(r, "TotalCredit"),
            ErrorMessage = Database.GetStringOrNull(r, "ErrorMessage"),
        }, ("@Id", consolidationId));

    /// <summary>
    /// 連結パッケージを作り、統制データベースの会社一覧を写し取る。
    /// 持株比率はこの時点のものを残す (あとで変わっても過去の連結は動かない)。
    /// </summary>
    public int Create(User actor, int fiscalYear, int periodNo, string title, DateTime baseDate)
    {
        var dup = _db.QueryFirst(
            "SELECT ConsolNo FROM dbo.t_consolidation WHERE FiscalYear = @Y AND PeriodNo = @P;",
            r => r.GetString(0), ("@Y", fiscalYear), ("@P", periodNo));
        if (dup is not null)
            throw new BusinessException($"{fiscalYear}年度 第{periodNo}期の連結は既にあります ({dup})。");

        var companies = _companies.ListCompanies().Where(c => c.IsConsolidated).ToList();
        if (companies.Count == 0)
            throw new BusinessException("連結の対象になる会社がありません。グループ会社の画面で登録してください。");
        if (!companies.Any(c => c.IsParent))
            throw new BusinessException("親会社が決まっていません。グループ会社の画面で 1 社を親会社にしてください。");

        return _db.InTransaction((con, tx) =>
        {
            var no = NumberGenerator.NextConsolidationNo(con, tx, baseDate);

            var id = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_consolidation
 (ConsolNo, FiscalYear, PeriodNo, Title, BaseDate, Status, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.ConsolidationId
VALUES (@No, @Y, @P, @Title, @Date, @Status, @User, @User);",
                ("@No", no), ("@Y", fiscalYear), ("@P", periodNo), ("@Title", title),
                ("@Date", baseDate.Date), ("@Status", Codes.CnsDraft), ("@User", actor.UserId)));

            foreach (var c in companies)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_consol_company
 (ConsolidationId, CompanyCode, CompanyName, IsParent, OwnershipRatio, ConsolidationScope, ImportStatus)
VALUES (@Id, @Code, @Name, @IsParent, @Ratio, @Scope, @Status);",
                    ("@Id", id), ("@Code", c.CompanyCode), ("@Name", c.CompanyName),
                    ("@IsParent", c.IsParent), ("@Ratio", c.OwnershipRatio),
                    ("@Scope", c.ConsolidationScope), ("@Status", Codes.ImpPending));
            }

            AuditService.Log(con, tx, actor, "CONSOLIDATION_CREATE", "CONSOLIDATION", id.ToString(), $"{no} {title} ({companies.Count} 社)");
            return id;
        });
    }

    public void Delete(User actor, int id)
    {
        var c = Get(id) ?? throw new BusinessException("連結が見つかりません。");
        if (c.Status == Codes.CnsFixed)
            throw new BusinessException("確定済みの連結は削除できません。先に確定を取り消してください。");

        _db.Execute("DELETE FROM dbo.t_consolidation WHERE ConsolidationId = @Id;", ("@Id", id));
        _audit.Log(actor, "CONSOLIDATION_DELETE", "CONSOLIDATION", id.ToString(), c.ConsolNo);
    }

    public void Fix(User actor, int id)
    {
        var c = Get(id) ?? throw new BusinessException("連結が見つかりません。");
        if (c.Status == Codes.CnsFixed) throw new BusinessException("既に確定しています。");
        if (c.Status == Codes.CnsDraft) throw new BusinessException("先に各社の残高を取り込んでください。");

        var unbalanced = ListEliminations(id).Where(e => !e.IsBalanced).ToList();
        if (unbalanced.Count > 0)
            throw new BusinessException($"貸借が一致していない消去仕訳が {unbalanced.Count} 件あります。");

        _db.Execute(@"
UPDATE dbo.t_consolidation
SET Status = @Status, FixedAt = SYSDATETIME(), FixedByUserId = @User,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE ConsolidationId = @Id;",
            ("@Id", id), ("@Status", Codes.CnsFixed), ("@User", actor.UserId));

        _audit.Log(actor, "CONSOLIDATION_FIX", "CONSOLIDATION", id.ToString(), c.ConsolNo);
    }

    public void Unfix(User actor, int id)
    {
        _db.Execute(@"
UPDATE dbo.t_consolidation
SET Status = @Status, FixedAt = NULL, FixedByUserId = NULL,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE ConsolidationId = @Id;",
            ("@Id", id), ("@Status", Codes.CnsEliminated), ("@User", actor.UserId));
        _audit.Log(actor, "CONSOLIDATION_UNFIX", "CONSOLIDATION", id.ToString(), "確定を取り消し");
    }

    /*================================================================
     * 各社残高の取込
     *==============================================================*/

    /// <summary>
    /// 1 社分の残高を取り込む。分散処理では、これが 1 シャードになる。
    ///
    /// 取り込むのは「その会計年度の、計上済みの仕訳」を勘定科目ごとに
    /// 借方・貸方で集計したもの。決算振替 (CARRY) と内部振替 (TRANSFER) は
    /// 二重計上になるため除く。
    /// </summary>
    public int ImportOneCompany(int consolidationId, string companyCode)
    {
        var header = Get(consolidationId) ?? throw new BusinessException("連結が見つかりません。");
        var target = header.Companies.FirstOrDefault(c => c.CompanyCode == companyCode)
            ?? throw new BusinessException($"会社 {companyCode} は、この連結の対象ではありません。");

        var company = _companies.Get(companyCode)
            ?? throw new BusinessException($"会社 {companyCode} が統制データベースにありません。");

        SetImportStatus(consolidationId, companyCode, Codes.ImpImporting, null);

        try
        {
            var source = _companies.DatabaseFor(company);
            var map = BuildMappingFor(companyCode);

            // 各社の勘定科目ごとの借方・貸方
            var rows = source.Query(@"
SELECT AccountCode, DeptCode,
       SUM(DebitAmount)  AS Dr,
       SUM(CreditAmount) AS Cr
FROM dbo.v_journal_line_ext
WHERE FiscalYear = @Year
  AND Status = @Posted
  AND JournalType NOT IN (@Carry, @Transfer)
  AND (@Period >= 13 OR PeriodNo <= @Period)
GROUP BY AccountCode, DeptCode
HAVING SUM(DebitAmount) <> 0 OR SUM(CreditAmount) <> 0;",
                r => (Account: Database.GetString(r, "AccountCode"),
                      Dept: Database.GetStringOrNull(r, "DeptCode"),
                      Dr: Database.GetDecimal(r, "Dr"),
                      Cr: Database.GetDecimal(r, "Cr")),
                ("@Year", header.FiscalYear), ("@Posted", Codes.JnlPosted),
                ("@Carry", Codes.JnlCarry), ("@Transfer", Codes.JnlTransfer),
                ("@Period", header.PeriodNo));

            // 期首残高も足す (貸借対照表科目は前期からの繰越がある)
            var opening = source.Query(@"
SELECT AccountCode, DeptCode, SUM(DebitAmount) AS Dr, SUM(CreditAmount) AS Cr
FROM dbo.t_opening_balance
WHERE FiscalYear = @Year
GROUP BY AccountCode, DeptCode;",
                r => (Account: Database.GetString(r, "AccountCode"),
                      Dept: Database.GetStringOrNull(r, "DeptCode"),
                      Dr: Database.GetDecimal(r, "Dr"),
                      Cr: Database.GetDecimal(r, "Cr")),
                ("@Year", header.FiscalYear));

            var accounts = ListAccounts().ToDictionary(a => a.ConsolAccountCode, StringComparer.OrdinalIgnoreCase);

            // 連結科目ごとにまとめる
            var totals = new Dictionary<(string Consol, string? Dept, string Source), (decimal Dr, decimal Cr)>();

            void Add(string accountCode, string? dept, decimal dr, decimal cr)
            {
                if (!map.TryGetValue(accountCode, out var consolCode))
                {
                    // 対応づけが無い科目は、同じコードの連結科目があればそれを使う
                    if (!accounts.ContainsKey(accountCode)) return;
                    consolCode = accountCode;
                }
                var key = (consolCode, dept, accountCode);
                var cur = totals.TryGetValue(key, out var v) ? v : (0m, 0m);
                totals[key] = (cur.Item1 + dr, cur.Item2 + cr);
            }

            foreach (var r in opening) Add(r.Account, r.Dept, r.Dr, r.Cr);
            foreach (var r in rows) Add(r.Account, r.Dept, r.Dr, r.Cr);

            var saved = _db.InTransaction((con, tx) =>
            {
                Database.Execute(con, tx,
                    "DELETE FROM dbo.t_consol_balance WHERE ConsolidationId = @Id AND CompanyCode = @Code;",
                    ("@Id", consolidationId), ("@Code", companyCode));

                var n = 0;
                decimal totalDr = 0, totalCr = 0;

                foreach (var ((consolCode, dept, sourceCode), (dr, cr)) in totals)
                {
                    if (dr == 0m && cr == 0m) continue;
                    var acc = accounts.GetValueOrDefault(consolCode);
                    var balance = acc?.SignedBalance(dr, cr) ?? (dr - cr);

                    Database.Execute(con, tx, @"
INSERT INTO dbo.t_consol_balance
 (ConsolidationId, CompanyCode, ConsolAccountCode, SourceAccountCode, DeptCode,
  DebitAmount, CreditAmount, Balance)
VALUES (@Id, @Code, @Consol, @Source, @Dept, @Dr, @Cr, @Bal);",
                        ("@Id", consolidationId), ("@Code", companyCode), ("@Consol", consolCode),
                        ("@Source", sourceCode), ("@Dept", dept),
                        ("@Dr", dr), ("@Cr", cr), ("@Bal", balance));

                    n++;
                    totalDr += dr;
                    totalCr += cr;
                }

                Database.Execute(con, tx, @"
UPDATE dbo.t_consol_company
SET ImportStatus = @Status, ImportedAt = SYSDATETIME(), AccountCount = @N,
    TotalDebit = @Dr, TotalCredit = @Cr, ErrorMessage = NULL
WHERE ConsolidationId = @Id AND CompanyCode = @Code;",
                    ("@Id", consolidationId), ("@Code", companyCode), ("@Status", Codes.ImpDone),
                    ("@N", n), ("@Dr", totalDr), ("@Cr", totalCr));

                return n;
            });

            return saved;
        }
        catch (Exception ex)
        {
            SetImportStatus(consolidationId, companyCode, Codes.ImpFailed, ex.Message);
            throw;
        }
    }

    private void SetImportStatus(int consolidationId, string companyCode, string status, string? error)
    {
        _db.Execute(@"
UPDATE dbo.t_consol_company SET ImportStatus = @Status, ErrorMessage = @Error
WHERE ConsolidationId = @Id AND CompanyCode = @Code;",
            ("@Id", consolidationId), ("@Code", companyCode), ("@Status", status),
            ("@Error", error is null ? null : (error.Length > 500 ? error[..500] : error)));
    }

    /// <summary>すべての会社の取込が終わったら、パッケージの状態を進める。</summary>
    public void FinishImport(User actor, int consolidationId)
    {
        var companies = ListConsolCompanies(consolidationId);
        var failed = companies.Count(c => c.ImportStatus == Codes.ImpFailed);
        var done = companies.Count(c => c.ImportStatus == Codes.ImpDone);

        if (done == 0) return;

        _db.Execute(@"
UPDATE dbo.t_consolidation
SET Status = CASE WHEN Status = @Draft THEN @Imported ELSE Status END,
    ImportedAt = SYSDATETIME(), UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE ConsolidationId = @Id;",
            ("@Id", consolidationId), ("@Draft", Codes.CnsDraft),
            ("@Imported", Codes.CnsImported), ("@User", actor.UserId));

        _audit.Log(actor, "CONSOLIDATION_IMPORT", "CONSOLIDATION", consolidationId.ToString(), $"取込 {done} 社 / 失敗 {failed} 社");
    }

    /*================================================================
     * 内部取引の照合
     *==============================================================*/

    /// <summary>
    /// 1 社分の内部取引を抽出する。分散処理では、これが 1 シャードになる。
    ///
    /// 取引先マスタの GroupCompanyCode にグループ会社の印が付いている
    /// 取引先との仕訳を集める。相手側の計上額との差は、あとで突き合わせる。
    /// </summary>
    public int ExtractIntercoFor(int consolidationId, string companyCode)
    {
        var header = Get(consolidationId) ?? throw new BusinessException("連結が見つかりません。");
        var company = _companies.Get(companyCode)
            ?? throw new BusinessException($"会社 {companyCode} がありません。");

        var source = _companies.DatabaseFor(company);
        var map = BuildMappingFor(companyCode);

        var rows = source.Query(@"
SELECT p.GroupCompanyCode AS Counter, e.AccountCode, e.AccountType, e.PlCategory,
       SUM(e.DebitAmount) AS Dr, SUM(e.CreditAmount) AS Cr
FROM dbo.v_journal_line_ext e
INNER JOIN dbo.m_partner p ON p.PartnerCode = e.PartnerCode
WHERE e.FiscalYear = @Year
  AND e.Status = @Posted
  AND e.JournalType NOT IN (@Carry, @Transfer)
  AND p.GroupCompanyCode IS NOT NULL
  AND (@Period >= 13 OR e.PeriodNo <= @Period)
GROUP BY p.GroupCompanyCode, e.AccountCode, e.AccountType, e.PlCategory
HAVING SUM(e.DebitAmount) <> 0 OR SUM(e.CreditAmount) <> 0;",
            r => (Counter: Database.GetString(r, "Counter"),
                  Account: Database.GetString(r, "AccountCode"),
                  AccountType: Database.GetByte(r, "AccountType"),
                  PlCategory: Database.GetStringOrNull(r, "PlCategory"),
                  Dr: Database.GetDecimal(r, "Dr"),
                  Cr: Database.GetDecimal(r, "Cr")),
            ("@Year", header.FiscalYear), ("@Posted", Codes.JnlPosted),
            ("@Carry", Codes.JnlCarry), ("@Transfer", Codes.JnlTransfer),
            ("@Period", header.PeriodNo));

        var accounts = ListAccounts().ToDictionary(a => a.ConsolAccountCode, StringComparer.OrdinalIgnoreCase);

        return _db.InTransaction((con, tx) =>
        {
            Database.Execute(con, tx,
                "DELETE FROM dbo.t_consol_interco WHERE ConsolidationId = @Id AND CompanyCode = @Code;",
                ("@Id", consolidationId), ("@Code", companyCode));

            var n = 0;
            foreach (var r in rows)
            {
                var consolCode = map.GetValueOrDefault(r.Account, r.Account);
                if (!accounts.TryGetValue(consolCode, out var acc)) continue;

                // 関係会社株式は「内部債権」ではなく「投資」なので、ここでは拾わない。
                // 投資と資本の消去で別に処理する (両方で消すと二重消去になる)。
                if (consolCode == InvestmentAccount) continue;

                var type = acc.AccountType switch
                {
                    "REVENUE" when r.PlCategory == "NOI" && consolCode == "4830" => Codes.IcDividend,
                    "REVENUE" or "EXPENSE" => Codes.IcSales,
                    _ => Codes.IcReceivable,
                };

                var amount = Math.Abs(acc.SignedBalance(r.Dr, r.Cr));
                if (amount == 0m) continue;

                Database.Execute(con, tx, @"
INSERT INTO dbo.t_consol_interco
 (ConsolidationId, CompanyCode, CounterCompanyCode, IntercoType, ConsolAccountCode, Amount)
VALUES (@Id, @Code, @Counter, @Type, @Consol, @Amount);",
                    ("@Id", consolidationId), ("@Code", companyCode), ("@Counter", r.Counter),
                    ("@Type", type), ("@Consol", consolCode), ("@Amount", amount));
                n++;
            }
            return n;
        });
    }

    /// <summary>
    /// 抽出した内部取引を、相手側の計上額と突き合わせる。
    /// 売上と仕入、売掛金と買掛金のように、対になる科目の金額を比べる。
    /// </summary>
    public void MatchInterco(int consolidationId)
    {
        _db.Execute(@"
/* 自社が計上した金額に対して、相手会社が「自社を相手」として
   同じ種類で計上した金額を突き合わせる。 */
UPDATE a
SET CounterAmount = ISNULL(b.Amount, 0),
    Difference    = a.Amount - ISNULL(b.Amount, 0)
FROM dbo.t_consol_interco a
OUTER APPLY (
    SELECT SUM(x.Amount) AS Amount
    FROM dbo.t_consol_interco x
    WHERE x.ConsolidationId    = a.ConsolidationId
      AND x.CompanyCode        = a.CounterCompanyCode
      AND x.CounterCompanyCode = a.CompanyCode
      AND x.IntercoType        = a.IntercoType
) b
WHERE a.ConsolidationId = @Id;", ("@Id", consolidationId));
    }

    public List<ConsolInterco> ListInterco(int consolidationId) => _db.Query(@"
SELECT i.IntercoId, i.ConsolidationId, i.CompanyCode, i.CounterCompanyCode, i.IntercoType,
       i.ConsolAccountCode, c.ConsolAccountName, i.Amount, i.CounterAmount, i.Difference,
       i.IsEliminated, i.Remarks
FROM dbo.t_consol_interco i
LEFT JOIN dbo.m_consol_account c ON c.ConsolAccountCode = i.ConsolAccountCode
WHERE i.ConsolidationId = @Id
ORDER BY i.IntercoType, i.CompanyCode, i.CounterCompanyCode, i.ConsolAccountCode;",
        r => new ConsolInterco
        {
            IntercoId = Database.GetInt(r, "IntercoId"),
            ConsolidationId = Database.GetInt(r, "ConsolidationId"),
            CompanyCode = Database.GetString(r, "CompanyCode"),
            CounterCompanyCode = Database.GetString(r, "CounterCompanyCode"),
            IntercoType = Database.GetString(r, "IntercoType"),
            ConsolAccountCode = Database.GetString(r, "ConsolAccountCode"),
            ConsolAccountName = Database.GetStringOrNull(r, "ConsolAccountName"),
            Amount = Database.GetDecimal(r, "Amount"),
            CounterAmount = Database.GetDecimal(r, "CounterAmount"),
            Difference = Database.GetDecimal(r, "Difference"),
            IsEliminated = Database.GetBool(r, "IsEliminated"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
        }, ("@Id", consolidationId));

    /*================================================================
     * 消去仕訳
     *==============================================================*/

    public List<ConsolElimination> ListEliminations(int consolidationId)
    {
        var list = _db.Query(@"
SELECT ElimId, ConsolidationId, ElimNo, ElimType, Description, IsAuto,
       CompanyCodeA, CompanyCodeB, TotalDebit, TotalCredit, CreatedAt, CreatedByUserId
FROM dbo.t_consol_elimination WHERE ConsolidationId = @Id ORDER BY ElimNo;",
            r => new ConsolElimination
            {
                ElimId = Database.GetInt(r, "ElimId"),
                ConsolidationId = Database.GetInt(r, "ConsolidationId"),
                ElimNo = Database.GetInt(r, "ElimNo"),
                ElimType = Database.GetString(r, "ElimType"),
                Description = Database.GetString(r, "Description"),
                IsAuto = Database.GetBool(r, "IsAuto"),
                CompanyCodeA = Database.GetStringOrNull(r, "CompanyCodeA"),
                CompanyCodeB = Database.GetStringOrNull(r, "CompanyCodeB"),
                TotalDebit = Database.GetDecimal(r, "TotalDebit"),
                TotalCredit = Database.GetDecimal(r, "TotalCredit"),
                CreatedAt = Database.GetDate(r, "CreatedAt"),
                CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
            }, ("@Id", consolidationId));

        if (list.Count == 0) return list;

        var lines = _db.Query(@"
SELECT l.ElimLineId, l.ElimId, l.[LineNo], l.DrCr, l.ConsolAccountCode,
       c.ConsolAccountName, l.Amount, l.Description
FROM dbo.t_consol_elim_line l
INNER JOIN dbo.t_consol_elimination e ON e.ElimId = l.ElimId
LEFT JOIN dbo.m_consol_account c ON c.ConsolAccountCode = l.ConsolAccountCode
WHERE e.ConsolidationId = @Id
ORDER BY l.ElimId, l.[LineNo];",
            r => new ConsolElimLine
            {
                ElimLineId = Database.GetInt(r, "ElimLineId"),
                ElimId = Database.GetInt(r, "ElimId"),
                LineNo = Database.GetInt(r, "LineNo"),
                DrCr = Database.GetChar(r, "DrCr"),
                ConsolAccountCode = Database.GetString(r, "ConsolAccountCode"),
                ConsolAccountName = Database.GetStringOrNull(r, "ConsolAccountName"),
                Amount = Database.GetDecimal(r, "Amount"),
                Description = Database.GetStringOrNull(r, "Description"),
            }, ("@Id", consolidationId));

        foreach (var e in list)
            e.Lines = lines.Where(l => l.ElimId == e.ElimId).ToList();

        return list;
    }

    public void SaveElimination(User actor, ConsolElimination e)
    {
        var header = Get(e.ConsolidationId) ?? throw new BusinessException("連結が見つかりません。");
        if (!header.IsEditable) throw new BusinessException("確定済みの連結は変更できません。");

        e.Recalculate();
        if (e.Lines.Count == 0) throw new BusinessException("明細を 1 行以上入力してください。");
        if (!e.IsBalanced)
            throw new BusinessException($"貸借が一致していません。借方 {e.TotalDebit:N0} / 貸方 {e.TotalCredit:N0}");

        _db.InTransaction((con, tx) =>
        {
            if (e.ElimId > 0)
            {
                Database.Execute(con, tx, @"
UPDATE dbo.t_consol_elimination
SET ElimType = @Type, Description = @Desc, IsAuto = 0,
    CompanyCodeA = @A, CompanyCodeB = @B, TotalDebit = @Dr, TotalCredit = @Cr
WHERE ElimId = @Id;",
                    ("@Id", e.ElimId), ("@Type", e.ElimType), ("@Desc", e.Description),
                    ("@A", e.CompanyCodeA), ("@B", e.CompanyCodeB),
                    ("@Dr", e.TotalDebit), ("@Cr", e.TotalCredit));

                Database.Execute(con, tx, "DELETE FROM dbo.t_consol_elim_line WHERE ElimId = @Id;",
                    ("@Id", e.ElimId));
            }
            else
            {
                var no = Convert.ToInt32(Database.Scalar(con, tx,
                    "SELECT ISNULL(MAX(ElimNo), 0) + 1 FROM dbo.t_consol_elimination WHERE ConsolidationId = @Id;",
                    ("@Id", e.ConsolidationId)));

                e.ElimId = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_consol_elimination
 (ConsolidationId, ElimNo, ElimType, Description, IsAuto, CompanyCodeA, CompanyCodeB,
  TotalDebit, TotalCredit, CreatedByUserId)
OUTPUT INSERTED.ElimId
VALUES (@Id, @No, @Type, @Desc, @Auto, @A, @B, @Dr, @Cr, @User);",
                    ("@Id", e.ConsolidationId), ("@No", no), ("@Type", e.ElimType),
                    ("@Desc", e.Description), ("@Auto", e.IsAuto),
                    ("@A", e.CompanyCodeA), ("@B", e.CompanyCodeB),
                    ("@Dr", e.TotalDebit), ("@Cr", e.TotalCredit), ("@User", actor.UserId)));
                e.ElimNo = no;
            }

            var lineNo = 0;
            foreach (var l in e.Lines)
            {
                lineNo++;
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_consol_elim_line (ElimId, [LineNo], DrCr, ConsolAccountCode, Amount, Description)
VALUES (@Id, @No, @DrCr, @Acc, @Amount, @Desc);",
                    ("@Id", e.ElimId), ("@No", lineNo), ("@DrCr", l.DrCr.ToString()),
                    ("@Acc", l.ConsolAccountCode), ("@Amount", l.Amount), ("@Desc", l.Description));
            }

            Database.Execute(con, tx, @"
UPDATE dbo.t_consolidation
SET Status = CASE WHEN Status = @Imported THEN @Eliminated ELSE Status END,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE ConsolidationId = @Id;",
                ("@Id", e.ConsolidationId), ("@Imported", Codes.CnsImported),
                ("@Eliminated", Codes.CnsEliminated), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "CONSOL_ELIM_SAVE", "CONSOL_ELIM", e.ElimId.ToString(), $"{e.TypeName} {e.Description} {e.TotalDebit:N0}");
        });
    }

    public void DeleteElimination(User actor, int elimId)
    {
        _db.Execute("DELETE FROM dbo.t_consol_elimination WHERE ElimId = @Id;", ("@Id", elimId));
        _audit.Log(actor, "CONSOL_ELIM_DELETE", "CONSOL_ELIM", elimId.ToString(), "消去仕訳を削除");
    }

    /// <summary>
    /// 自動で作れる消去仕訳を作り直す。
    /// 手で入れたもの (IsAuto = 0) には触らない。
    /// </summary>
    private readonly List<string> _lastWarnings = new();

    /// <summary>
    /// 直前の自動消去で、作れなかったもの。
    /// 画面がそのまま出せる文言にしてある。
    /// </summary>
    public IReadOnlyList<string> LastWarnings => _lastWarnings;

    public int GenerateAutoEliminations(User actor, int consolidationId)
    {
        _lastWarnings.Clear();

        var header = Get(consolidationId) ?? throw new BusinessException("連結が見つかりません。");
        if (!header.IsEditable) throw new BusinessException("確定済みの連結は変更できません。");
        if (header.Status == Codes.CnsDraft) throw new BusinessException("先に各社の残高を取り込んでください。");

        MatchInterco(consolidationId);

        var interco = ListInterco(consolidationId);
        var balances = ListBalances(consolidationId);
        var accounts = ListAccounts().ToDictionary(a => a.ConsolAccountCode, StringComparer.OrdinalIgnoreCase);
        var made = 0;

        _db.Execute(@"
DELETE FROM dbo.t_consol_elimination WHERE ConsolidationId = @Id AND IsAuto = 1;",
            ("@Id", consolidationId));

        /*--- 1. 内部売上高と内部仕入の消去 --------------------------
           A 社の売上 = B 社の仕入。同じ金額を両建てで消す。
           相手側の金額と差があるときは、小さいほうを消して差は残す
           (残った差は調べるべきものなので、勝手に消さない)。        */
        var salesGroups = interco
            .Where(i => i.IntercoType == Codes.IcSales)
            .GroupBy(i => new { i.CompanyCode, i.CounterCompanyCode });

        foreach (var g in salesGroups)
        {
            // 収益側 (売上) だけを起点にする。費用側は相手会社の行で拾われる
            foreach (var i in g.Where(x => accounts.GetValueOrDefault(x.ConsolAccountCode)?.AccountType == "REVENUE"))
            {
                var amount = Math.Min(i.Amount, i.CounterAmount == 0 ? i.Amount : i.CounterAmount);
                if (amount <= 0m) continue;

                // 相手側の費用科目を探す (無ければ売上原価へ寄せる)
                var counterExpense = interco.FirstOrDefault(x =>
                    x.CompanyCode == i.CounterCompanyCode &&
                    x.CounterCompanyCode == i.CompanyCode &&
                    accounts.GetValueOrDefault(x.ConsolAccountCode)?.AccountType == "EXPENSE");

                var expenseCode = counterExpense?.ConsolAccountCode ?? "5120";
                if (!accounts.ContainsKey(expenseCode)) continue;

                made += AddAuto(actor, consolidationId, Codes.ElimInterco,
                    $"内部売上の消去 {i.CompanyCode} → {i.CounterCompanyCode}",
                    i.CompanyCode, i.CounterCompanyCode,
                    new[]
                    {
                        ('D', i.ConsolAccountCode, amount, "内部売上高の消去"),
                        ('C', expenseCode, amount, "内部仕入の消去"),
                    });
            }
        }

        /*--- 2. 内部債権債務の消去 ----------------------------------*/
        var recvGroups = interco
            .Where(i => i.IntercoType == Codes.IcReceivable)
            .GroupBy(i => new { i.CompanyCode, i.CounterCompanyCode });

        foreach (var g in recvGroups)
        {
            foreach (var i in g.Where(x => accounts.GetValueOrDefault(x.ConsolAccountCode)?.AccountType == "ASSET"
                                        && x.ConsolAccountCode != InvestmentAccount))
            {
                var counterLiability = interco.FirstOrDefault(x =>
                    x.CompanyCode == i.CounterCompanyCode &&
                    x.CounterCompanyCode == i.CompanyCode &&
                    accounts.GetValueOrDefault(x.ConsolAccountCode)?.AccountType == "LIABILITY");

                if (counterLiability is null) continue;

                var amount = Math.Min(i.Amount, counterLiability.Amount);
                if (amount <= 0m) continue;

                made += AddAuto(actor, consolidationId, Codes.ElimReceivable,
                    $"内部債権債務の消去 {i.CompanyCode} ⇔ {i.CounterCompanyCode}",
                    i.CompanyCode, i.CounterCompanyCode,
                    new[]
                    {
                        ('D', counterLiability.ConsolAccountCode, amount, "内部債務の消去"),
                        ('C', i.ConsolAccountCode, amount, "内部債権の消去"),
                    });
            }
        }

        /*--- 3. 受取配当金の消去 ------------------------------------*/
        foreach (var i in interco.Where(x => x.IntercoType == Codes.IcDividend && x.Amount > 0))
        {
            made += AddAuto(actor, consolidationId, Codes.ElimDividend,
                $"受取配当金の消去 {i.CompanyCode} ← {i.CounterCompanyCode}",
                i.CompanyCode, i.CounterCompanyCode,
                new[]
                {
                    ('D', i.ConsolAccountCode, i.Amount, "受取配当金の消去"),
                    ('C', "3310", i.Amount, "利益剰余金へ戻す"),
                });
        }

        /*--- 4. 投資と資本の消去 (のれん・非支配株主持分) -------------
           親会社の「関係会社株式」と、子会社の資本 (資本金 + 剰余金) を
           相殺する。持分を超える部分はのれん、持分に満たない部分は
           非支配株主持分として残す。                                 */
        var parentRow = header.Companies.FirstOrDefault(c => c.IsParent);
        var parent = parentRow is null ? null : _companies.Get(parentRow.CompanyCode);

        if (parentRow is not null && parent is not null)
        {
            foreach (var sub in header.Companies.Where(c => !c.IsParent && c.ConsolidationScope == Codes.ConsolFull))
            {
                // 投資額は、親会社の帳簿でその子会社を相手に計上した関係会社株式
                var investment = GetInvestmentIn(parent, sub.CompanyCode, header.FiscalYear);

                var equity = balances
                    .Where(b => b.CompanyCode == sub.CompanyCode)
                    .Where(b => accounts.GetValueOrDefault(b.ConsolAccountCode)?.AccountType == "EQUITY")
                    .Sum(b => b.Balance);

                if (equity == 0m && investment == 0m) continue;

                // 親会社の帳簿に関係会社株式が無いなら、消せる投資が無い。
                // 以前はここで「持分相当額を投資額とみなす」として貸方に立てていたが、
                // 実在しない投資を消すことになり、関係会社株式が実際の残高を
                // 超えて減ってしまう (会社を 1 社足しただけで連結の値が狂った)。
                // 自動では作らず、気づけるように控えておく。
                if (investment <= 0m)
                {
                    _lastWarnings.Add(
                        $"{sub.CompanyCode} {sub.CompanyName} : 親会社の帳簿に関係会社株式の計上が無いため、"
                        + "投資と資本の消去は作れませんでした。取得原価を仕訳に入れるか、消去仕訳を手で足してください。");
                    continue;
                }

                var ratio = sub.OwnershipRatio / 100m;
                var share = Math.Round(equity * ratio, 0, MidpointRounding.AwayFromZero);
                var minority = equity - share;

                var cost = investment;
                var goodwill = cost - share;

                var lines = new List<(char, string, decimal, string)>();

                // 子会社の資本を消す (借方)
                foreach (var b in balances
                             .Where(b => b.CompanyCode == sub.CompanyCode)
                             .Where(b => accounts.GetValueOrDefault(b.ConsolAccountCode)?.AccountType == "EQUITY")
                             .Where(b => b.Balance != 0m))
                {
                    lines.Add(('D', b.ConsolAccountCode, Math.Abs(b.Balance), $"{sub.CompanyName} の資本"));
                }

                if (cost > 0m)
                    lines.Add(('C', InvestmentAccount, cost, $"{sub.CompanyName} への投資"));
                if (minority > 0m)
                    lines.Add(('C', Codes.ConsolMinority, minority, "非支配株主持分"));
                if (goodwill > 0m)
                    lines.Add(('D', Codes.ConsolGoodwill, goodwill, "のれん"));
                else if (goodwill < 0m)
                    lines.Add(('C', Codes.ConsolNegativeGoodwill, -goodwill, "負ののれん発生益"));

                var dr = lines.Where(l => l.Item1 == 'D').Sum(l => l.Item3);
                var cr = lines.Where(l => l.Item1 == 'C').Sum(l => l.Item3);
                if (lines.Count == 0 || dr != cr) continue;

                made += AddAuto(actor, consolidationId, Codes.ElimCapital,
                    $"投資と資本の消去 {sub.CompanyName} (持分 {sub.OwnershipRatio:0.##}%)",
                    parentRow.CompanyCode, sub.CompanyCode, lines.ToArray());
            }
        }

        /*--- 5. 非支配株主に帰属する当期純利益 --------------------------
           子会社の当期純利益のうち、非支配株主の持分に相当する額を
           連結の当期純利益から振り替える。                            */
        foreach (var sub in header.Companies.Where(c => !c.IsParent && c.ConsolidationScope == Codes.ConsolFull))
        {
            if (sub.MinorityRatio <= 0m) continue;

            var subProfit = SubsidiaryProfit(balances, accounts, sub.CompanyCode);
            var minorityShare = Math.Round(subProfit * sub.MinorityRatio / 100m, 0, MidpointRounding.AwayFromZero);
            if (minorityShare == 0m) continue;

            // 利益なら持分を増やし、損失なら持分を減らす
            made += minorityShare > 0
                ? AddAuto(actor, consolidationId, Codes.ElimCapital,
                    $"非支配株主に帰属する当期純利益 {sub.CompanyName} ({sub.MinorityRatio:0.##}%)",
                    null, sub.CompanyCode,
                    new[]
                    {
                        ('D', Codes.ConsolMinorityProfit, minorityShare, "非支配株主に帰属する当期純利益"),
                        ('C', Codes.ConsolMinority, minorityShare, "非支配株主持分の増加"),
                    })
                : AddAuto(actor, consolidationId, Codes.ElimCapital,
                    $"非支配株主に帰属する当期純損失 {sub.CompanyName} ({sub.MinorityRatio:0.##}%)",
                    null, sub.CompanyCode,
                    new[]
                    {
                        ('D', Codes.ConsolMinority, -minorityShare, "非支配株主持分の減少"),
                        ('C', Codes.ConsolMinorityProfit, -minorityShare, "非支配株主に帰属する当期純損失"),
                    });
        }

        /*--- 6. のれんの償却 --------------------------------------------
           投資と資本の消去で出たのれんを、設定した年数で均等に償却する。 */
        var years = int.TryParse(_master.GetConfig("CONSOL_GOODWILL_YEARS", "5"), out var gy) ? gy : 5;
        if (years > 0)
        {
            var goodwill = ListEliminations(consolidationId)
                .Where(e => e.IsAuto && e.ElimType == Codes.ElimCapital)
                .SelectMany(e => e.Lines)
                .Where(l => l.ConsolAccountCode == Codes.ConsolGoodwill && l.IsDebit)
                .Sum(l => l.Amount);

            if (goodwill > 0m)
            {
                var amortization = Math.Round(goodwill / years, 0, MidpointRounding.AwayFromZero);
                if (amortization > 0m)
                {
                    made += AddAuto(actor, consolidationId, Codes.ElimCapital,
                        $"のれんの償却 ({years} 年均等)", null, null,
                        new[]
                        {
                            ('D', Codes.ConsolGoodwillAmort, amortization, "のれん償却額"),
                            ('C', Codes.ConsolGoodwill, amortization, "のれんの減少"),
                        });
                }
            }
        }

        _db.Execute(@"
UPDATE dbo.t_consolidation
SET Status = CASE WHEN Status = @Imported THEN @Eliminated ELSE Status END,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE ConsolidationId = @Id;",
            ("@Id", consolidationId), ("@Imported", Codes.CnsImported),
            ("@Eliminated", Codes.CnsEliminated), ("@User", actor.UserId));

        _db.Execute("UPDATE dbo.t_consol_interco SET IsEliminated = 1 WHERE ConsolidationId = @Id;",
            ("@Id", consolidationId));

        _audit.Log(actor, "CONSOLIDATION_AUTO_ELIM", "CONSOLIDATION", consolidationId.ToString(), $"自動消去 {made} 件");
        return made;
    }

    /// <summary>取り込んだ残高から、その会社の当期純利益 (収益 - 費用) を求める。</summary>
    private static decimal SubsidiaryProfit(List<ConsolBalance> balances,
                                            Dictionary<string, ConsolAccount> accounts,
                                            string companyCode)
    {
        decimal revenue = 0, expense = 0;

        foreach (var b in balances.Where(b => b.CompanyCode == companyCode))
        {
            var acc = accounts.GetValueOrDefault(b.ConsolAccountCode);
            if (acc is null) continue;
            if (acc.AccountType == "REVENUE") revenue += b.Balance;
            else if (acc.AccountType == "EXPENSE") expense += b.Balance;
        }

        return revenue - expense;
    }

    private int AddAuto(User actor, int consolidationId, string type, string description,
                        string? companyA, string? companyB,
                        (char DrCr, string Account, decimal Amount, string Note)[] lines)
    {
        var e = new ConsolElimination
        {
            ConsolidationId = consolidationId,
            ElimType = type,
            Description = description,
            IsAuto = true,
            CompanyCodeA = companyA,
            CompanyCodeB = companyB,
        };

        foreach (var (drcr, account, amount, note) in lines)
        {
            if (amount <= 0m) continue;
            e.Lines.Add(new ConsolElimLine
            {
                DrCr = drcr,
                ConsolAccountCode = account,
                Amount = amount,
                Description = note,
            });
        }

        e.Recalculate();
        if (e.Lines.Count == 0 || !e.IsBalanced) return 0;

        // SaveElimination は IsAuto を 0 にしてしまうので、ここでは直接書く
        _db.InTransaction((con, tx) =>
        {
            var no = Convert.ToInt32(Database.Scalar(con, tx,
                "SELECT ISNULL(MAX(ElimNo), 0) + 1 FROM dbo.t_consol_elimination WHERE ConsolidationId = @Id;",
                ("@Id", consolidationId)));

            var elimId = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_consol_elimination
 (ConsolidationId, ElimNo, ElimType, Description, IsAuto, CompanyCodeA, CompanyCodeB,
  TotalDebit, TotalCredit, CreatedByUserId)
OUTPUT INSERTED.ElimId
VALUES (@Id, @No, @Type, @Desc, 1, @A, @B, @Dr, @Cr, @User);",
                ("@Id", consolidationId), ("@No", no), ("@Type", type), ("@Desc", description),
                ("@A", companyA), ("@B", companyB),
                ("@Dr", e.TotalDebit), ("@Cr", e.TotalCredit), ("@User", actor.UserId)));

            var lineNo = 0;
            foreach (var l in e.Lines)
            {
                lineNo++;
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_consol_elim_line (ElimId, [LineNo], DrCr, ConsolAccountCode, Amount, Description)
VALUES (@Id, @No, @DrCr, @Acc, @Amount, @Desc);",
                    ("@Id", elimId), ("@No", lineNo), ("@DrCr", l.DrCr.ToString()),
                    ("@Acc", l.ConsolAccountCode), ("@Amount", l.Amount), ("@Desc", l.Description));
            }
        });

        return 1;
    }

    /// <summary>
    /// 親会社が持っている、その子会社の株式の取得原価。
    ///
    /// 関係会社株式の残高のうち、取引先がその子会社であるものを集める。
    /// 取引先マスタの GroupCompanyCode で子会社を見分ける。
    /// </summary>
    public decimal GetInvestmentIn(Company parent, string subsidiaryCode, int fiscalYear)
    {
        var db = _companies.DatabaseFor(parent);

        var v = db.Scalar(@"
SELECT SUM(e.DebitAmount - e.CreditAmount)
FROM dbo.v_journal_line_ext e
INNER JOIN dbo.m_partner p ON p.PartnerCode = e.PartnerCode
WHERE e.AccountCode = @Account
  AND e.Status = @Posted
  AND e.JournalType NOT IN (@Carry, @Transfer)
  AND e.FiscalYear <= @Year
  AND p.GroupCompanyCode = @Sub;",
            ("@Account", InvestmentAccount), ("@Posted", Codes.JnlPosted),
            ("@Carry", Codes.JnlCarry), ("@Transfer", Codes.JnlTransfer),
            ("@Year", fiscalYear), ("@Sub", subsidiaryCode));

        return v is null or DBNull ? 0m : Convert.ToDecimal(v);
    }

    /*================================================================
     * 精算表
     *==============================================================*/

    public List<ConsolBalance> ListBalances(int consolidationId) => _db.Query(@"
SELECT ConsolBalanceId, ConsolidationId, CompanyCode, ConsolAccountCode, SourceAccountCode,
       DeptCode, DebitAmount, CreditAmount, Balance
FROM dbo.t_consol_balance WHERE ConsolidationId = @Id;",
        r => new ConsolBalance
        {
            ConsolBalanceId = Database.GetInt(r, "ConsolBalanceId"),
            ConsolidationId = Database.GetInt(r, "ConsolidationId"),
            CompanyCode = Database.GetString(r, "CompanyCode"),
            ConsolAccountCode = Database.GetString(r, "ConsolAccountCode"),
            SourceAccountCode = Database.GetStringOrNull(r, "SourceAccountCode"),
            DeptCode = Database.GetStringOrNull(r, "DeptCode"),
            DebitAmount = Database.GetDecimal(r, "DebitAmount"),
            CreditAmount = Database.GetDecimal(r, "CreditAmount"),
            Balance = Database.GetDecimal(r, "Balance"),
        }, ("@Id", consolidationId));

    /// <summary>
    /// 連結精算表を組む。
    /// 個別合算 → 消去 → 連結 の並びで、連結科目ごとに 1 行。
    /// </summary>
    public List<ConsolWorksheetRow> GetWorksheet(int consolidationId)
    {
        var accounts = ListAccounts();
        var balances = ListBalances(consolidationId);
        var elims = ListEliminations(consolidationId);

        var rows = accounts.ToDictionary(a => a.ConsolAccountCode, a => new ConsolWorksheetRow
        {
            ConsolAccountCode = a.ConsolAccountCode,
            ConsolAccountName = a.ConsolAccountName,
            StatementType = a.StatementType,
            AccountType = a.AccountType,
            SectionName = a.SectionName,
            NormalBalance = a.NormalBalance,
            DisplayOrder = a.DisplayOrder,
        }, StringComparer.OrdinalIgnoreCase);

        foreach (var b in balances)
        {
            if (!rows.TryGetValue(b.ConsolAccountCode, out var row)) continue;
            row.ByCompany[b.CompanyCode] = row.ByCompany.GetValueOrDefault(b.CompanyCode) + b.Balance;
            row.Simple += b.Balance;
        }

        foreach (var line in elims.SelectMany(e => e.Lines))
        {
            if (!rows.TryGetValue(line.ConsolAccountCode, out var row)) continue;
            if (line.IsDebit) row.ElimDebit += line.Amount;
            else row.ElimCredit += line.Amount;
        }

        return rows.Values
            .Where(r => r.HasAnyValue)
            // C# 版の不具合を修正: OrderByDescending(StatementType) では "PL" が "BS" より先に来ていた。
            // コメント (BS を先に) どおり、貸借対照表 → 損益計算書の順に並べる
            .OrderBy(r => r.StatementType == "BS" ? 0 : 1)   // BS を先に
            .ThenBy(r => r.DisplayOrder)
            .ThenBy(r => r.ConsolAccountCode)
            .ToList();
    }

    /// <summary>連結損益計算書の要約。</summary>
    public ConsolProfitSummary GetProfitSummary(int consolidationId)
    {
        var accounts = ListAccounts().ToDictionary(a => a.ConsolAccountCode, StringComparer.OrdinalIgnoreCase);
        var sheet = GetWorksheet(consolidationId);
        var s = new ConsolProfitSummary();

        foreach (var row in sheet.Where(r => r.StatementType == "PL"))
        {
            var amount = row.Consolidated;
            var section = accounts.GetValueOrDefault(row.ConsolAccountCode)?.SectionName ?? row.SectionName;

            switch (section)
            {
                case "売上高": s.Sales += amount; break;
                case "売上原価": s.CostOfSales += amount; break;
                case "販売費及び一般管理費": s.Sga += amount; break;
                case "営業外収益": s.NonOperatingIncome += amount; break;
                case "営業外費用": s.NonOperatingExpense += amount; break;
                case "特別利益": s.ExtraordinaryIncome += amount; break;
                case "特別損失": s.ExtraordinaryExpense += amount; break;
                case "法人税等":
                    if (row.ConsolAccountCode == Codes.ConsolMinorityProfit) s.MinorityProfit += amount;
                    else s.IncomeTax += amount;
                    break;
            }
        }

        return s;
    }

    /// <summary>連結貸借対照表 / 損益計算書を、表示用の行の並びで返す。</summary>
    public List<ConsolStatementRow> GetStatement(int consolidationId, string statementType)
    {
        var sheet = GetWorksheet(consolidationId).Where(r => r.StatementType == statementType).ToList();
        var result = new List<ConsolStatementRow>();

        foreach (var section in sheet.GroupBy(r => r.SectionName))
        {
            result.Add(new ConsolStatementRow { SectionName = section.Key, ConsolAccountName = section.Key, IsSubtotal = true });

            foreach (var row in section.OrderBy(r => r.DisplayOrder))
            {
                if (row.StatementAmount == 0m) continue;
                result.Add(new ConsolStatementRow
                {
                    SectionName = section.Key,
                    ConsolAccountCode = row.ConsolAccountCode,
                    ConsolAccountName = row.ConsolAccountName,
                    Amount = row.StatementAmount,
                    Indent = 1,
                });
            }

            result.Add(new ConsolStatementRow
            {
                SectionName = section.Key,
                ConsolAccountName = $"{section.Key} 合計",
                Amount = section.Sum(r => r.StatementAmount),
                IsSubtotal = true,
            });
        }

        return result;
    }
}
