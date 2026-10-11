using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>業務ルール違反。利用者に見せる想定のメッセージを持つ。</summary>
public sealed class BusinessException : Exception
{
    public BusinessException(string message) : base(message) { }
}

/// <summary>仕訳の登録・修正・転記・取消。</summary>
public sealed class JournalService
{
    private readonly Database _db;
    private readonly AuditService _audit;

    public JournalService(Database db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    /*================================================================
     * 参照
     *==============================================================*/

    private const string JournalSelect = @"
SELECT j.JournalId, j.JournalNo, j.FiscalYear, j.PeriodNo, j.JournalDate, j.JournalType,
       j.Description, j.TotalDebit, j.TotalCredit, j.Status, j.TaxCalcMode, j.TaxAdjustment,
       j.SourceType, j.SourceId,
       j.ReversalOfId, j.PostedAt, j.PostedByUserId, j.CreatedAt, j.CreatedByUserId,
       u.UserName AS CreatedByName, j.UpdatedAt, j.UpdatedByUserId, j.RowVer
FROM dbo.t_journal j
LEFT JOIN dbo.m_user u ON u.UserId = j.CreatedByUserId";

    private static Journal MapJournal(SqlDataReader r) => new()
    {
        JournalId = Database.GetInt(r, "JournalId"),
        JournalNo = Database.GetString(r, "JournalNo"),
        FiscalYear = Database.GetInt(r, "FiscalYear"),
        PeriodNo = Database.GetInt(r, "PeriodNo"),
        JournalDate = Database.GetDate(r, "JournalDate"),
        JournalType = Database.GetString(r, "JournalType"),
        Description = Database.GetString(r, "Description"),
        TotalDebit = Database.GetDecimal(r, "TotalDebit"),
        TotalCredit = Database.GetDecimal(r, "TotalCredit"),
        Status = Database.GetString(r, "Status"),
        TaxCalcMode = Database.GetString(r, "TaxCalcMode"),
        TaxAdjustment = Database.GetDecimal(r, "TaxAdjustment"),
        SourceType = Database.GetStringOrNull(r, "SourceType"),
        SourceId = Database.GetIntOrNull(r, "SourceId"),
        ReversalOfId = Database.GetIntOrNull(r, "ReversalOfId"),
        PostedAt = Database.GetDateOrNull(r, "PostedAt"),
        PostedByUserId = Database.GetIntOrNull(r, "PostedByUserId"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        CreatedByName = Database.GetStringOrNull(r, "CreatedByName"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    private static JournalLine MapLine(SqlDataReader r) => new()
    {
        JournalLineId = Database.GetInt(r, "JournalLineId"),
        JournalId = Database.GetInt(r, "JournalId"),
        LineNo = Database.GetInt(r, "LineNo"),
        DrCr = Database.GetChar(r, "DrCr"),
        AccountCode = Database.GetString(r, "AccountCode"),
        AccountName = Database.GetStringOrNull(r, "AccountName"),
        DeptCode = Database.GetString(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        PartnerCode = Database.GetStringOrNull(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        ProjectId = Database.GetIntOrNull(r, "ProjectId"),
        ProjectCode = Database.GetStringOrNull(r, "ProjectCode"),
        ProjectName = Database.GetStringOrNull(r, "ProjectName"),
        Amount = Database.GetDecimal(r, "Amount"),
        TaxCode = Database.GetStringOrNull(r, "TaxCode"),
        TaxAmount = Database.GetDecimal(r, "TaxAmount"),
        Description = Database.GetStringOrNull(r, "Description"),
    };

    private const string LineSelect = @"
SELECT l.JournalLineId, l.JournalId, l.[LineNo], l.DrCr, l.AccountCode, a.AccountName,
       l.DeptCode, d.DeptName, l.PartnerCode, p.PartnerName,
       l.ProjectId, pj.ProjectCode, pj.ProjectName,
       l.Amount, l.TaxCode, l.TaxAmount, l.Description
FROM dbo.t_journal_line l
INNER JOIN dbo.m_account a ON a.AccountCode = l.AccountCode
LEFT JOIN dbo.m_department d ON d.DeptCode = l.DeptCode
LEFT JOIN dbo.m_project pj ON pj.ProjectId = l.ProjectId
LEFT JOIN dbo.m_partner p ON p.PartnerCode = l.PartnerCode";

    public Journal? Get(int journalId)
    {
        var j = _db.QueryFirst(JournalSelect + " WHERE j.JournalId = @Id;", MapJournal, ("@Id", journalId));
        if (j is null) return null;
        j.Lines = _db.Query(LineSelect + " WHERE l.JournalId = @Id ORDER BY l.[LineNo];",
            MapLine, ("@Id", journalId));
        return j;
    }

    public List<Journal> Search(DateTime from, DateTime to, string? status, string? journalType, string? keyword)
    {
        return _db.Query(JournalSelect + @"
WHERE j.JournalDate >= @From AND j.JournalDate <= @To
  AND (@Status IS NULL OR j.Status = @Status)
  AND (@Type IS NULL OR j.JournalType = @Type)
  AND (@Kw IS NULL OR j.Description LIKE @Kw OR j.JournalNo LIKE @Kw)
ORDER BY j.JournalDate DESC, j.JournalId DESC;", MapJournal,
            ("@From", from.Date), ("@To", to.Date),
            ("@Status", string.IsNullOrWhiteSpace(status) ? null : status),
            ("@Type", string.IsNullOrWhiteSpace(journalType) ? null : journalType),
            ("@Kw", string.IsNullOrWhiteSpace(keyword) ? null : $"%{keyword}%"));
    }

    /*================================================================
     * 期間チェック
     *==============================================================*/

    /// <summary>指定日に仕訳を登録できるかを検証し、対象の会計期間を返す。</summary>
    public static FiscalPeriod EnsureOpenPeriod(SqlConnection con, SqlTransaction? tx, DateTime date, bool allowAdjustPeriod = false)
    {
        var period = MasterService.FindPeriodByDate(con, tx, date)
            ?? throw new BusinessException($"{date:yyyy/MM/dd} を含む会計期間が登録されていません。会計期間マスタを確認してください。");

        var yearStatus = Database.Scalar(con, tx,
            "SELECT Status FROM dbo.m_fiscal_year WHERE FiscalYear = @Y;", ("@Y", period.FiscalYear)) as string;

        if (yearStatus == Codes.YearClosed)
            throw new BusinessException($"{period.FiscalYear}年度は決算が確定しているため、仕訳を登録・変更できません。");

        if (period.IsClosed)
        {
            if (!allowAdjustPeriod)
                throw new BusinessException($"{period.DisplayName} は月次締めが完了しているため、仕訳を登録・変更できません。");
        }

        return period;
    }

    /*================================================================
     * 登録・更新
     *==============================================================*/

    /// <summary>新規仕訳を登録する (未転記)。戻り値は JournalId。</summary>
    public int Create(User actor, Journal j)
    {
        RequireAccounting(actor);
        return _db.InTransaction((con, tx) => CreateInternal(con, tx, actor, j));
    }

    /// <summary>既存トランザクション内での仕訳作成。経費精算・支払からの自動起票で使う。</summary>
    public static int CreateInternal(SqlConnection con, SqlTransaction tx, User actor, Journal j)
    {
        Validate(con, tx, j);

        var period = EnsureOpenPeriod(con, tx, j.JournalDate, j.JournalType is Codes.JnlAdjust or Codes.JnlTransfer or Codes.JnlCarry);
        j.FiscalYear = period.FiscalYear;
        j.PeriodNo = j.JournalType is Codes.JnlAdjust or Codes.JnlTransfer or Codes.JnlCarry ? 13 : period.PeriodNo;

        // 決算整理期間 (13) の存在確認
        if (j.PeriodNo == 13)
        {
            var exists = Database.Scalar(con, tx,
                "SELECT 1 FROM dbo.m_fiscal_period WHERE FiscalYear = @Y AND PeriodNo = 13;", ("@Y", j.FiscalYear));
            if (exists is null)
                throw new BusinessException($"{j.FiscalYear}年度の決算整理期間 (第13期間) が登録されていません。");
        }

        j.Recalculate();
        if (string.IsNullOrWhiteSpace(j.JournalNo))
            j.JournalNo = NumberGenerator.NextJournalNo(con, tx, j.JournalDate);

        var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_journal
 (JournalNo, FiscalYear, PeriodNo, JournalDate, JournalType, Description,
  TotalDebit, TotalCredit, Status, TaxCalcMode, TaxAdjustment, SourceType, SourceId, ReversalOfId,
  CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.JournalId
VALUES (@No, @Fy, @Pn, @Date, @Type, @Desc, @Dr, @Cr, @Status, @TaxMode, @TaxAdj,
        @SrcType, @SrcId, @RevOf, @User, @User);",
            ("@No", j.JournalNo), ("@Fy", j.FiscalYear), ("@Pn", j.PeriodNo),
            ("@Date", j.JournalDate.Date), ("@Type", j.JournalType), ("@Desc", j.Description),
            ("@Dr", j.TotalDebit), ("@Cr", j.TotalCredit), ("@Status", j.Status),
            ("@TaxMode", string.IsNullOrWhiteSpace(j.TaxCalcMode) ? TaxCodes.CalcLine : j.TaxCalcMode),
            ("@TaxAdj", j.TaxAdjustment),
            ("@SrcType", j.SourceType), ("@SrcId", j.SourceId), ("@RevOf", j.ReversalOfId),
            ("@User", actor.UserId));

        j.JournalId = Convert.ToInt32(id);
        InsertLines(con, tx, j);

        AuditService.Log(con, tx, actor, "JOURNAL_CREATED", "JOURNAL", j.JournalId.ToString(),
            $"{j.JournalNo} {j.Description} {j.TotalDebit:N0}円");
        return j.JournalId;
    }

    /// <summary>未転記の仕訳を更新する。</summary>
    public void Update(User actor, Journal j)
    {
        RequireAccounting(actor);

        _db.InTransaction((con, tx) =>
        {
            var current = Database.QueryFirst(con, tx,
                "SELECT Status, RowVer FROM dbo.t_journal WITH (UPDLOCK) WHERE JournalId = @Id;",
                r => new { Status = r.GetString(0), RowVer = (byte[])r[1] }, ("@Id", j.JournalId))
                ?? throw new BusinessException("対象の仕訳が見つかりません。");

            if (current.Status != Codes.JnlDraft)
                throw new BusinessException("転記済み、または取消済みの仕訳は変更できません。取消 (赤伝) を作成してください。");

            if (j.RowVer is not null && !current.RowVer.SequenceEqual(j.RowVer))
                throw new BusinessException("他の利用者がこの仕訳を更新しました。画面を再表示してからやり直してください。");

            Validate(con, tx, j);
            var period = EnsureOpenPeriod(con, tx, j.JournalDate, j.JournalType is Codes.JnlAdjust or Codes.JnlTransfer);
            j.FiscalYear = period.FiscalYear;
            j.PeriodNo = j.JournalType is Codes.JnlAdjust or Codes.JnlTransfer ? 13 : period.PeriodNo;
            j.Recalculate();

            Database.Execute(con, tx, @"
UPDATE dbo.t_journal
SET FiscalYear = @Fy, PeriodNo = @Pn, JournalDate = @Date, JournalType = @Type,
    Description = @Desc, TotalDebit = @Dr, TotalCredit = @Cr,
    TaxCalcMode = @TaxMode, TaxAdjustment = @TaxAdj,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE JournalId = @Id;",
                ("@Id", j.JournalId), ("@Fy", j.FiscalYear), ("@Pn", j.PeriodNo),
                ("@Date", j.JournalDate.Date), ("@Type", j.JournalType), ("@Desc", j.Description),
                ("@Dr", j.TotalDebit), ("@Cr", j.TotalCredit),
                ("@TaxMode", string.IsNullOrWhiteSpace(j.TaxCalcMode) ? TaxCodes.CalcLine : j.TaxCalcMode),
                ("@TaxAdj", j.TaxAdjustment),
                ("@User", actor.UserId));

            Database.Execute(con, tx, "DELETE FROM dbo.t_journal_line WHERE JournalId = @Id;", ("@Id", j.JournalId));
            InsertLines(con, tx, j);

            AuditService.Log(con, tx, actor, "JOURNAL_UPDATED", "JOURNAL", j.JournalId.ToString(), j.JournalNo);
        });
    }

    private static void InsertLines(SqlConnection con, SqlTransaction tx, Journal j)
    {
        var no = 1;
        foreach (var l in j.Lines)
        {
            l.LineNo = no++;
            Database.Execute(con, tx, @"
INSERT INTO dbo.t_journal_line
 (JournalId, [LineNo], DrCr, AccountCode, DeptCode, PartnerCode, ProjectId,
  Amount, TaxCode, TaxAmount, Description)
VALUES (@J, @No, @DrCr, @Acc, @Dept, @Partner, @Project, @Amount, @Tax, @TaxAmt, @Desc);",
                ("@J", j.JournalId), ("@No", l.LineNo), ("@DrCr", l.DrCr.ToString()),
                ("@Project", l.ProjectId),
                ("@Acc", l.AccountCode), ("@Dept", string.IsNullOrWhiteSpace(l.DeptCode) ? Codes.DeptCommon : l.DeptCode),
                ("@Partner", string.IsNullOrWhiteSpace(l.PartnerCode) ? null : l.PartnerCode),
                ("@Amount", l.Amount), ("@Tax", string.IsNullOrWhiteSpace(l.TaxCode) ? null : l.TaxCode),
                ("@TaxAmt", l.TaxAmount), ("@Desc", l.Description));
        }
    }

    /*================================================================
     * 検証
     *==============================================================*/

    public static void Validate(SqlConnection con, SqlTransaction? tx, Journal j)
    {
        if (string.IsNullOrWhiteSpace(j.Description))
            throw new BusinessException("摘要を入力してください。");

        var lines = j.Lines.Where(l => l.Amount != 0m).ToList();
        if (lines.Count < 2)
            throw new BusinessException("仕訳明細は借方・貸方あわせて2行以上必要です。");

        if (lines.Any(l => l.Amount < 0m))
            throw new BusinessException("金額にマイナスは入力できません。貸借を入れ替えて入力してください。");

        if (!lines.Any(l => l.DrCr == Codes.Debit) || !lines.Any(l => l.DrCr == Codes.Credit))
            throw new BusinessException("借方・貸方の両方に明細が必要です。");

        var dr = lines.Where(l => l.DrCr == Codes.Debit).Sum(l => l.Amount);
        var cr = lines.Where(l => l.DrCr == Codes.Credit).Sum(l => l.Amount);
        if (dr != cr)
            throw new BusinessException($"借方合計 {dr:N0} 円と貸方合計 {cr:N0} 円が一致していません。(差額 {dr - cr:N0} 円)");

        j.Lines = lines;

        foreach (var l in lines)
        {
            var acc = Database.QueryFirst(con, tx, @"
SELECT AccountCode, AccountName, IsControl, IsActive, RequiresPartner
FROM dbo.m_account WHERE AccountCode = @C;",
                r => new
                {
                    Code = r.GetString(0),
                    Name = r.GetString(1),
                    IsControl = r.GetBoolean(2),
                    IsActive = r.GetBoolean(3),
                    RequiresPartner = r.GetBoolean(4),
                }, ("@C", l.AccountCode));

            if (acc is null)
                throw new BusinessException($"勘定科目 '{l.AccountCode}' が存在しません。");
            if (!acc.IsActive)
                throw new BusinessException($"勘定科目 '{acc.Code} {acc.Name}' は使用停止です。");
            if (acc.IsControl)
                throw new BusinessException($"勘定科目 '{acc.Code} {acc.Name}' は集計専用のため、直接仕訳できません。");
            if (acc.RequiresPartner && string.IsNullOrWhiteSpace(l.PartnerCode))
                throw new BusinessException($"勘定科目 '{acc.Code} {acc.Name}' は取引先の指定が必要です。");
        }
    }

    /*================================================================
     * 転記・取消
     *==============================================================*/

    /// <summary>仕訳を転記する。</summary>
    public void Post(User actor, int journalId)
    {
        RequireAccounting(actor);
        _db.InTransaction((con, tx) => PostInternal(con, tx, actor, journalId));
    }

    public static void PostInternal(SqlConnection con, SqlTransaction tx, User actor, int journalId)
    {
        var j = Database.QueryFirst(con, tx, @"
SELECT JournalId, JournalNo, JournalDate, JournalType, Status, TotalDebit, TotalCredit
FROM dbo.t_journal WITH (UPDLOCK) WHERE JournalId = @Id;",
            r => new
            {
                Id = r.GetInt32(0),
                No = r.GetString(1),
                Date = r.GetDateTime(2),
                Type = r.GetString(3),
                Status = r.GetString(4),
                Dr = r.GetDecimal(5),
                Cr = r.GetDecimal(6),
            }, ("@Id", journalId))
            ?? throw new BusinessException("対象の仕訳が見つかりません。");

        if (j.Status == Codes.JnlPosted) throw new BusinessException($"仕訳 {j.No} は既に転記済みです。");
        if (j.Status == Codes.JnlReversed) throw new BusinessException($"仕訳 {j.No} は取消済みです。");
        if (j.Dr != j.Cr) throw new BusinessException($"仕訳 {j.No} の貸借が一致していません。");

        EnsureOpenPeriod(con, tx, j.Date, j.Type is Codes.JnlAdjust or Codes.JnlTransfer or Codes.JnlCarry);

        Database.Execute(con, tx, @"
UPDATE dbo.t_journal
SET Status = @Posted, PostedAt = SYSDATETIME(), PostedByUserId = @User,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE JournalId = @Id;",
            ("@Posted", Codes.JnlPosted), ("@User", actor.UserId), ("@Id", journalId));

        AuditService.Log(con, tx, actor, "JOURNAL_POSTED", "JOURNAL", journalId.ToString(), j.No);
    }

    /// <summary>複数仕訳の一括転記。転記できたJournalIdの一覧と、失敗理由を返す。</summary>
    public (List<int> Posted, List<string> Errors) PostMany(User actor, IEnumerable<int> journalIds)
    {
        RequireAccounting(actor);
        var posted = new List<int>();
        var errors = new List<string>();

        foreach (var id in journalIds)
        {
            try
            {
                _db.InTransaction((con, tx) => PostInternal(con, tx, actor, id));
                posted.Add(id);
            }
            catch (BusinessException ex)
            {
                errors.Add($"仕訳ID {id}: {ex.Message}");
            }
        }
        return (posted, errors);
    }

    /// <summary>
    /// 転記済み仕訳を取消す。元仕訳の貸借を反転した赤伝を作成して転記し、
    /// 元仕訳のステータスを REVERSED にする。
    /// </summary>
    public int Reverse(User actor, int journalId, DateTime reverseDate, string reason)
    {
        RequireAccounting(actor);
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("取消理由を入力してください。");

        return _db.InTransaction((con, tx) => ReverseInternal(con, tx, actor, journalId, reverseDate, reason));
    }

    /// <summary>
    /// 既存のトランザクションの中で赤伝を作成する。
    /// 元の仕訳と符号を反転した明細を作り、作成と同時に転記して元の仕訳を取消済みにする。
    /// </summary>
    public static int ReverseInternal(SqlConnection con, SqlTransaction tx, User actor,
        int journalId, DateTime reverseDate, string reason)
    {
        {
            var src = Database.QueryFirst(con, tx, JournalSelect + " WHERE j.JournalId = @Id;",
                MapJournal, ("@Id", journalId))
                ?? throw new BusinessException("対象の仕訳が見つかりません。");

            if (src.Status != Codes.JnlPosted)
                throw new BusinessException("転記済みの仕訳のみ取消できます。未転記の仕訳は修正または削除してください。");

            var already = Database.Scalar(con, tx,
                "SELECT 1 FROM dbo.t_journal WHERE ReversalOfId = @Id;", ("@Id", journalId));
            if (already is not null)
                throw new BusinessException("この仕訳は既に取消済みです。");

            src.Lines = Database.Query(con, tx, LineSelect + " WHERE l.JournalId = @Id ORDER BY l.[LineNo];",
                MapLine, ("@Id", journalId));

            var rev = new Journal
            {
                JournalDate = reverseDate.Date,
                JournalType = src.JournalType,
                Description = $"【取消】{src.JournalNo} {src.Description} / 理由: {reason}",
                Status = Codes.JnlPosted,
                SourceType = src.SourceType,
                SourceId = src.SourceId,
                ReversalOfId = src.JournalId,
                Lines = src.Lines.Select(l =>
                {
                    var c = l.Clone();
                    c.JournalLineId = 0;
                    c.DrCr = l.DrCr == Codes.Debit ? Codes.Credit : Codes.Debit;
                    c.TaxAmount = -l.TaxAmount;
                    return c;
                }).ToList(),
            };

            // 反転仕訳は作成と同時に転記する
            rev.Recalculate();
            var newId = CreateInternal(con, tx, actor, rev);
            Database.Execute(con, tx, @"
UPDATE dbo.t_journal
SET Status = @Posted, PostedAt = SYSDATETIME(), PostedByUserId = @User
WHERE JournalId = @Id;",
                ("@Posted", Codes.JnlPosted), ("@User", actor.UserId), ("@Id", newId));

            Database.Execute(con, tx, @"
UPDATE dbo.t_journal
SET Status = @Reversed, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE JournalId = @Id;",
                ("@Reversed", Codes.JnlReversed), ("@User", actor.UserId), ("@Id", journalId));

            AuditService.Log(con, tx, actor, "JOURNAL_REVERSED", "JOURNAL", journalId.ToString(),
                $"{src.JournalNo} → 赤伝ID {newId} / 理由: {reason}");

            return newId;
        }
    }

    /*================================================================
     * 伝票単位の消費税計算
     *==============================================================*/

    /// <summary>
    /// 仕訳の消費税を伝票単位で計算し直す (保存はしない)。
    /// 画面で差額を見せてから適用するために、計算だけを行う版。
    /// </summary>
    public VoucherTaxResult PreviewVoucherTax(Journal journal) =>
        VoucherTaxCalculator.Calculate(journal, LoadTaxClasses(), apply: false);

    /// <summary>仕訳の消費税を伝票単位で計算し直し、明細の税額に反映する。</summary>
    public VoucherTaxResult ApplyVoucherTax(Journal journal) =>
        VoucherTaxCalculator.Calculate(journal, LoadTaxClasses(), apply: true);

    /// <summary>明細単位の計算に戻す。</summary>
    public VoucherTaxResult ResetLineTax(Journal journal) =>
        VoucherTaxCalculator.Reset(journal, LoadTaxClasses());

    /// <summary>
    /// 振替伝票の明細に消費税額を入れる。
    /// C# 版の不具合を修正: 振替伝票 (WinForms・Web) は明細の消費税額を 0 のまま保存していたため、
    /// 伝票単位で計算すると税額全体が「調整額」になっていた。
    ///
    /// ・loaded (開いたときの明細) に、貸借・科目・税区分・金額が同じ明細があれば、その税額をそのまま使う
    ///   (経費精算から起票した仕訳の控除対象税などを変えないため)
    /// ・無ければ明細単位の計算 (金額 × 税率 の切り捨て。VoucherTaxCalculator.Reset と同じ) で求める
    /// ・税区分が無い・税率 0 の明細は 0
    /// </summary>
    public void FillLineTax(Journal journal, IEnumerable<JournalLine>? loaded)
    {
        var taxes = LoadTaxClasses();
        var pool = (loaded ?? Enumerable.Empty<JournalLine>()).ToList();

        foreach (var l in journal.Lines)
        {
            if (string.IsNullOrWhiteSpace(l.TaxCode)) { l.TaxAmount = 0m; continue; }

            var same = pool.FirstOrDefault(o => o.DrCr == l.DrCr
                && string.Equals(o.AccountCode, l.AccountCode, StringComparison.OrdinalIgnoreCase)
                && string.Equals(o.TaxCode, l.TaxCode, StringComparison.OrdinalIgnoreCase)
                && o.Amount == l.Amount);
            if (same is not null)
            {
                pool.Remove(same);
                l.TaxAmount = same.TaxAmount;
                continue;
            }

            l.TaxAmount = taxes.TryGetValue(l.TaxCode, out var t) && t.TaxRate > 0m
                ? Math.Floor(l.Amount * t.TaxRate)
                : 0m;
        }
    }

    /// <summary>
    /// 振替伝票を保存する前の消費税の仕上げ (WinForms・Web 共通)。
    /// 明細の税額を入れ、伝票単位なら明細単位の税額を基準に計算し直して、調整額を端数の差だけにする。
    /// 伝票単位で保存された伝票を明細単位に戻したときは、寄せた調整額を外す。
    /// </summary>
    public void PrepareVoucherTax(Journal journal, IEnumerable<JournalLine>? loaded, string? loadedTaxCalcMode)
    {
        var voucher = journal.TaxCalcMode == TaxCodes.CalcVoucher;
        FillLineTax(journal, loaded);

        if (voucher)
        {
            ResetLineTax(journal);
            var result = ApplyVoucherTax(journal);
            journal.TaxAdjustment = result.Adjustment;
        }
        else
        {
            if (loadedTaxCalcMode == TaxCodes.CalcVoucher) ResetLineTax(journal);
            journal.TaxCalcMode = TaxCodes.CalcLine;
            journal.TaxAdjustment = 0m;
        }
    }

    /// <summary>税区分を読み込む (税計算だけに使うので、マスタ サービスには依存させない)。</summary>
    private Dictionary<string, TaxClass> LoadTaxClasses() => _db.Query(@"
SELECT TaxCode, TaxName, TaxType, TaxRate, NationalRate, IsIncluded, IsDeductible, DisplayOrder, IsActive
FROM dbo.m_tax_class;", r => new TaxClass
    {
        TaxCode = Database.GetString(r, "TaxCode"),
        TaxName = Database.GetString(r, "TaxName"),
        TaxType = Database.GetByte(r, "TaxType"),
        TaxRate = Database.GetDecimal(r, "TaxRate"),
        NationalRate = Database.GetDecimal(r, "NationalRate"),
        IsIncluded = Database.GetBool(r, "IsIncluded"),
        IsDeductible = Database.GetBool(r, "IsDeductible"),
        DisplayOrder = Database.GetInt(r, "DisplayOrder"),
        IsActive = Database.GetBool(r, "IsActive"),
    }).ToDictionary(t => t.TaxCode, StringComparer.OrdinalIgnoreCase);

    /// <summary>未転記の仕訳を削除する。</summary>
    public void Delete(User actor, int journalId)
    {
        RequireAccounting(actor);

        _db.InTransaction((con, tx) =>
        {
            var info = Database.QueryFirst(con, tx,
                "SELECT Status, JournalNo, SourceType FROM dbo.t_journal WITH (UPDLOCK) WHERE JournalId = @Id;",
                r => new { Status = r.GetString(0), No = r.GetString(1) },
                ("@Id", journalId))
                ?? throw new BusinessException("対象の仕訳が見つかりません。");

            if (info.Status != Codes.JnlDraft)
                throw new BusinessException("未転記の仕訳のみ削除できます。");

            var linked = Database.Scalar(con, tx,
                "SELECT 1 FROM dbo.t_expense_request WHERE JournalId = @Id;", ("@Id", journalId));
            if (linked is not null)
                throw new BusinessException("経費精算に紐づく仕訳です。経費精算側で仕訳の取消を行ってください。");

            Database.Execute(con, tx, "DELETE FROM dbo.t_journal WHERE JournalId = @Id;", ("@Id", journalId));
            AuditService.Log(con, tx, actor, "JOURNAL_DELETED", "JOURNAL", journalId.ToString(), info.No);
        });
    }

    private static void RequireAccounting(User actor)
    {
        if (!actor.IsAccountingStaff)
            throw new BusinessException("仕訳を操作する権限がありません。経理担当者に依頼してください。");
    }
}
