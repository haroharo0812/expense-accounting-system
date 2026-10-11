using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 配賦。現場共通費や間接労務費など、特定の工事に直課できない費用を
/// 一定の基準で各工事へ配る。
///
///   配賦元の科目の当月発生額 × (工事の基準値 ÷ 基準値の合計) = その工事への配賦額
///
/// 端数は最も基準値の大きい工事に寄せ、配賦額の合計が発生額と必ず一致するようにする。
/// </summary>
public sealed class AllocationService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;

    public AllocationService(Database db, AuditService audit, MasterService master)
    {
        _db = db;
        _audit = audit;
        _master = master;
    }

    /*================================================================
     * 配賦基準
     *==============================================================*/

    private static AllocationRule MapRule(SqlDataReader r) => new()
    {
        RuleCode = Database.GetString(r, "RuleCode"),
        RuleName = Database.GetString(r, "RuleName"),
        SourceAccount = Database.GetString(r, "SourceAccount"),
        SourceAccountName = Database.GetStringOrNull(r, "SourceAccountName"),
        TargetAccount = Database.GetString(r, "TargetAccount"),
        TargetAccountName = Database.GetStringOrNull(r, "TargetAccountName"),
        BasisType = Database.GetString(r, "BasisType"),
        TargetStatus = Database.GetStringOrNull(r, "TargetStatus"),
        Description = Database.GetStringOrNull(r, "Description"),
        DisplayOrder = Database.GetInt(r, "DisplayOrder"),
        IsActive = Database.GetBool(r, "IsActive"),
    };

    public List<AllocationRule> ListRules(bool activeOnly = true) => _db.Query(@"
SELECT r.RuleCode, r.RuleName, r.SourceAccount, sa.AccountName AS SourceAccountName,
       r.TargetAccount, ta.AccountName AS TargetAccountName, r.BasisType, r.TargetStatus,
       r.Description, r.DisplayOrder, r.IsActive
FROM dbo.m_allocation_rule r
INNER JOIN dbo.m_account sa ON sa.AccountCode = r.SourceAccount
INNER JOIN dbo.m_account ta ON ta.AccountCode = r.TargetAccount
WHERE (@ActiveOnly = 0 OR r.IsActive = 1)
ORDER BY r.DisplayOrder, r.RuleCode;", MapRule, ("@ActiveOnly", activeOnly));

    public AllocationRule? GetRule(string ruleCode) =>
        ListRules(activeOnly: false).FirstOrDefault(r =>
            string.Equals(r.RuleCode, ruleCode, StringComparison.OrdinalIgnoreCase));

    /*================================================================
     * 配賦の計算
     *==============================================================*/

    /// <summary>
    /// 指定した年月の配賦を計算する (登録はしない)。
    /// 配賦元の発生額と、対象工事ごとの基準値・配賦額を返す。
    /// </summary>
    public Allocation Calculate(string ruleCode, string periodYm)
    {
        var rule = GetRule(ruleCode)
            ?? throw new BusinessException($"配賦基準 '{ruleCode}' が見つかりません。");

        var (from, to) = MonthRange(periodYm);

        // 配賦元 : その月に発生した共通費 (工事が付いていないもの)
        var source = _db.QueryFirst(@"
SELECT ISNULL(SUM(CASE WHEN l.DrCr = N'D' THEN l.Amount ELSE -l.Amount END), 0)
FROM dbo.t_journal_line l
INNER JOIN dbo.t_journal j ON j.JournalId = l.JournalId
WHERE l.AccountCode = @Account AND l.ProjectId IS NULL
  AND j.Status = N'POSTED' AND j.JournalDate BETWEEN @From AND @To;",
            r => (decimal?)r.GetDecimal(0),
            ("@Account", rule.SourceAccount), ("@From", from), ("@To", to)) ?? 0m;

        var result = new Allocation
        {
            RuleCode = rule.RuleCode,
            RuleName = rule.RuleName,
            PeriodYm = periodYm,
            SourceAmount = source,
            Status = Codes.AllocDraft,
        };

        var targets = LoadBasis(rule, from, to);
        result.ProjectCount = targets.Count;

        if (source <= 0m || targets.Count == 0) return result;

        var totalBasis = targets.Sum(t => t.Basis);

        // 基準値がすべて 0 のときは均等に配る
        if (totalBasis <= 0m)
        {
            totalBasis = targets.Count;
            targets = targets.Select(t => (t.ProjectId, t.Code, t.Name, Basis: 1m)).ToList();
        }

        decimal assigned = 0m;
        foreach (var t in targets)
        {
            var ratio = t.Basis / totalBasis;
            var amount = decimal.Round(source * ratio, 0, MidpointRounding.AwayFromZero);

            result.Lines.Add(new AllocationLine
            {
                ProjectId = t.ProjectId,
                ProjectCode = t.Code,
                ProjectName = t.Name,
                BasisValue = t.Basis,
                Ratio = ratio,
                Amount = amount,
            });
            assigned += amount;
        }

        // 端数は基準値が最大の工事に寄せて、合計を発生額に一致させる
        var diff = source - assigned;
        if (diff != 0m && result.Lines.Count > 0)
        {
            var target = result.Lines.OrderByDescending(l => l.BasisValue).ThenBy(l => l.ProjectId).First();
            target.Amount += diff;
        }

        return result;
    }

    /// <summary>配賦基準ごとの、工事別の基準値。</summary>
    private List<(int ProjectId, string Code, string Name, decimal Basis)> LoadBasis(
        AllocationRule rule, DateTime from, DateTime to)
    {
        var status = string.IsNullOrWhiteSpace(rule.TargetStatus) ? Codes.PjActive : rule.TargetStatus;

        return rule.BasisType switch
        {
            Codes.BasisLabor => _db.Query(@"
SELECT p.ProjectId, p.ProjectCode, p.ProjectName, ISNULL(SUM(l.Hours), 0) AS Basis
FROM dbo.m_project p
LEFT JOIN dbo.t_project_labor l ON l.ProjectId = p.ProjectId AND l.WorkDate BETWEEN @From AND @To
WHERE p.Status = @Status AND p.IsActive = 1
GROUP BY p.ProjectId, p.ProjectCode, p.ProjectName
ORDER BY p.ProjectCode;",
                r => (r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetDecimal(3)),
                ("@From", from), ("@To", to), ("@Status", status)),

            Codes.BasisBudget => _db.Query(@"
SELECT p.ProjectId, p.ProjectCode, p.ProjectName, ISNULL(b.NetAmount, 0) AS Basis
FROM dbo.m_project p
LEFT JOIN dbo.t_project_budget b ON b.ProjectId = p.ProjectId AND b.IsCurrent = 1
WHERE p.Status = @Status AND p.IsActive = 1
ORDER BY p.ProjectCode;",
                r => (r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetDecimal(3)),
                ("@Status", status)),

            Codes.BasisEqual => _db.Query(@"
SELECT p.ProjectId, p.ProjectCode, p.ProjectName, CAST(1 AS DECIMAL(18,2)) AS Basis
FROM dbo.m_project p
WHERE p.Status = @Status AND p.IsActive = 1
ORDER BY p.ProjectCode;",
                r => (r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetDecimal(3)),
                ("@Status", status)),

            // 既定 : 直接原価の比
            _ => _db.Query(@"
SELECT p.ProjectId, p.ProjectCode, p.ProjectName,
       ISNULL(SUM(CASE WHEN l.DrCr = N'D' THEN l.Amount ELSE -l.Amount END), 0) AS Basis
FROM dbo.m_project p
LEFT JOIN dbo.t_journal_line l ON l.ProjectId = p.ProjectId
LEFT JOIN dbo.t_journal j ON j.JournalId = l.JournalId AND j.Status = N'POSTED'
    AND j.JournalDate BETWEEN @From AND @To
LEFT JOIN dbo.m_account a ON a.AccountCode = l.AccountCode AND a.IsProjectCost = 1
WHERE p.Status = @Status AND p.IsActive = 1
GROUP BY p.ProjectId, p.ProjectCode, p.ProjectName
ORDER BY p.ProjectCode;",
                r => (r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetDecimal(3)),
                ("@From", from), ("@To", to), ("@Status", status)),
        };
    }

    /*================================================================
     * 配賦の実行
     *==============================================================*/

    /// <summary>
    /// 配賦を確定して仕訳を起こす。
    ///   借) 未成工事支出金 (工事別) / 貸) 配賦元の共通費
    /// </summary>
    public int Execute(User actor, Allocation allocation, DateTime journalDate, bool postJournal)
    {
        if (!actor.IsAccountingStaff)
            throw new BusinessException("配賦の実行は経理・システム管理者だけが実行できます。");

        if (allocation.Lines.Count == 0)
            throw new BusinessException("配賦先の工事がありません。");
        if (allocation.SourceAmount <= 0m)
            throw new BusinessException("配賦する金額がありません。");

        var rule = GetRule(allocation.RuleCode)
            ?? throw new BusinessException($"配賦基準 '{allocation.RuleCode}' が見つかりません。");

        return _db.InTransaction((con, tx) =>
        {
            var duplicated = Database.Scalar(con, tx, @"
SELECT 1 FROM dbo.t_allocation WHERE RuleCode = @Rule AND PeriodYm = @Period AND Status <> @Canceled;",
                ("@Rule", allocation.RuleCode), ("@Period", allocation.PeriodYm),
                ("@Canceled", Codes.AllocCanceled));

            if (duplicated is not null)
                throw new BusinessException(
                    $"{allocation.PeriodText} の「{rule.RuleName}」は既に配賦済みです。取り消してからやり直してください。");

            var journal = new Journal
            {
                JournalDate = journalDate.Date,
                JournalType = Codes.JnlTransfer,
                Description = $"配賦 {rule.RuleName} ({allocation.PeriodText})",
                Status = Codes.JnlDraft,
            };

            var no = 1;
            foreach (var line in allocation.Lines.Where(l => l.Amount != 0m))
            {
                var dept = Database.QueryFirst(con, tx,
                    "SELECT DeptCode FROM dbo.m_project WHERE ProjectId = @Id;",
                    r => r.GetString(0), ("@Id", line.ProjectId)) ?? Codes.DeptCommon;

                journal.Lines.Add(new JournalLine
                {
                    LineNo = no++, DrCr = Codes.Debit, AccountCode = rule.TargetAccount,
                    DeptCode = dept, ProjectId = line.ProjectId, Amount = line.Amount,
                    Description = $"{line.ProjectCode} へ配賦 ({line.RatioPercent:0.##}%)",
                });
            }

            journal.Lines.Add(new JournalLine
            {
                LineNo = no, DrCr = Codes.Credit, AccountCode = rule.SourceAccount,
                DeptCode = Codes.DeptCommon, Amount = allocation.SourceAmount,
                Description = rule.RuleName,
            });

            journal.Recalculate();

            var journalId = JournalService.CreateInternal(con, tx, actor, journal);
            if (postJournal) JournalService.PostInternal(con, tx, actor, journalId);

            // C# 版の不具合を修正: t_allocation には (RuleCode, PeriodYm) の一意制約 UQ_t_allocation があるため、
            // 取り消した月に同じ配賦基準で再実行すると INSERT が一意制約違反で失敗していた。
            // スキーマは変えずに、取り消し済みの行があればその行を新しい内容で使い直す
            // (取り消した仕訳と赤伝は t_journal に残り、監査ログにも記録する)。
            var canceledId = Database.QueryFirst(con, tx, @"
SELECT AllocationId FROM dbo.t_allocation WITH (UPDLOCK)
WHERE RuleCode = @Rule AND PeriodYm = @Period AND Status = @Canceled;",
                r => (int?)r.GetInt32(0),
                ("@Rule", allocation.RuleCode), ("@Period", allocation.PeriodYm),
                ("@Canceled", Codes.AllocCanceled));

            object? id;
            if (canceledId is { } reuseId)
            {
                Database.Execute(con, tx, "DELETE FROM dbo.t_allocation_line WHERE AllocationId = @Id;", ("@Id", reuseId));
                Database.Execute(con, tx, @"
UPDATE dbo.t_allocation
SET SourceAmount = @Amount, ProjectCount = @Count, JournalId = @Journal, Status = @Status,
    CreatedAt = SYSDATETIME(), CreatedByUserId = @User
WHERE AllocationId = @Id;",
                    ("@Id", reuseId), ("@Amount", allocation.SourceAmount), ("@Count", allocation.Lines.Count),
                    ("@Journal", journalId), ("@Status", Codes.AllocPosted), ("@User", actor.UserId));
                AuditService.Log(con, tx, actor, "ALLOCATION_REEXECUTED", "ALLOCATION", reuseId.ToString(),
                    $"{rule.RuleName} {allocation.PeriodText} : 取消済みの配賦を使い直して再実行");
                id = reuseId;
            }
            else
            {
                id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_allocation (RuleCode, PeriodYm, SourceAmount, ProjectCount, JournalId, Status, CreatedByUserId)
OUTPUT INSERTED.AllocationId
VALUES (@Rule, @Period, @Amount, @Count, @Journal, @Status, @User);",
                    ("@Rule", allocation.RuleCode), ("@Period", allocation.PeriodYm),
                    ("@Amount", allocation.SourceAmount), ("@Count", allocation.Lines.Count),
                    ("@Journal", journalId), ("@Status", Codes.AllocPosted), ("@User", actor.UserId));
            }

            allocation.AllocationId = Convert.ToInt32(id);
            allocation.JournalId = journalId;
            allocation.Status = Codes.AllocPosted;

            foreach (var line in allocation.Lines)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_allocation_line (AllocationId, ProjectId, BasisValue, Ratio, Amount)
VALUES (@Id, @Project, @Basis, @Ratio, @Amount);",
                    ("@Id", allocation.AllocationId), ("@Project", line.ProjectId),
                    ("@Basis", line.BasisValue), ("@Ratio", line.Ratio), ("@Amount", line.Amount));
            }

            AuditService.Log(con, tx, actor, "ALLOCATION_EXECUTED", "ALLOCATION",
                allocation.AllocationId.ToString(),
                $"{rule.RuleName} {allocation.PeriodText} {allocation.SourceAmount:N0}円 → {allocation.Lines.Count}件");

            return allocation.AllocationId;
        });
    }

    /// <summary>配賦を取り消す (赤伝を起こす)。</summary>
    public void Cancel(User actor, int allocationId, string reason)
    {
        if (!actor.IsAccountingStaff)
            throw new BusinessException("配賦の取消は経理・システム管理者だけが実行できます。");
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("取り消す理由を入力してください。");

        _db.InTransaction((con, tx) =>
        {
            var a = Database.QueryFirst(con, tx,
                "SELECT RuleCode, PeriodYm, Status, JournalId FROM dbo.t_allocation WITH (UPDLOCK) WHERE AllocationId = @Id;",
                r => new
                {
                    Rule = r.GetString(0),
                    Period = r.GetString(1),
                    Status = r.GetString(2),
                    JournalId = r.IsDBNull(3) ? (int?)null : r.GetInt32(3),
                }, ("@Id", allocationId))
                ?? throw new BusinessException("対象の配賦が見つかりません。");

            if (a.Status == Codes.AllocCanceled)
                throw new BusinessException("この配賦は既に取り消されています。");

            if (a.JournalId is { } journalId)
            {
                JournalService.ReverseInternal(con, tx, actor, journalId, DateTime.Today,
                    $"配賦の取消 : {reason.Trim()}");
            }

            Database.Execute(con, tx,
                "UPDATE dbo.t_allocation SET Status = @Status WHERE AllocationId = @Id;",
                ("@Id", allocationId), ("@Status", Codes.AllocCanceled));

            AuditService.Log(con, tx, actor, "ALLOCATION_CANCELED", "ALLOCATION", allocationId.ToString(),
                $"{a.Rule} {a.Period} : {reason.Trim()}");
        });
    }

    /// <summary>配賦の実行履歴。</summary>
    public List<Allocation> ListHistory(string? periodYm) => _db.Query(@"
SELECT a.AllocationId, a.RuleCode, r.RuleName, a.PeriodYm, a.SourceAmount, a.ProjectCount,
       a.JournalId, j.JournalNo, a.Status, a.CreatedAt, a.CreatedByUserId
FROM dbo.t_allocation a
INNER JOIN dbo.m_allocation_rule r ON r.RuleCode = a.RuleCode
LEFT JOIN dbo.t_journal j ON j.JournalId = a.JournalId
WHERE (@Period IS NULL OR a.PeriodYm = @Period)
ORDER BY a.PeriodYm DESC, r.DisplayOrder;",
        r => new Allocation
        {
            AllocationId = Database.GetInt(r, "AllocationId"),
            RuleCode = Database.GetString(r, "RuleCode"),
            RuleName = Database.GetStringOrNull(r, "RuleName"),
            PeriodYm = Database.GetString(r, "PeriodYm"),
            SourceAmount = Database.GetDecimal(r, "SourceAmount"),
            ProjectCount = Database.GetInt(r, "ProjectCount"),
            JournalId = Database.GetIntOrNull(r, "JournalId"),
            JournalNo = Database.GetStringOrNull(r, "JournalNo"),
            Status = Database.GetString(r, "Status"),
            CreatedAt = Database.GetDate(r, "CreatedAt"),
            CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        }, ("@Period", periodYm));

    public List<AllocationLine> ListLines(int allocationId) => _db.Query(@"
SELECT l.AllocationLineId, l.AllocationId, l.ProjectId, p.ProjectCode, p.ProjectName,
       l.BasisValue, l.Ratio, l.Amount
FROM dbo.t_allocation_line l
INNER JOIN dbo.m_project p ON p.ProjectId = l.ProjectId
WHERE l.AllocationId = @Id
ORDER BY l.Amount DESC;",
        r => new AllocationLine
        {
            AllocationLineId = Database.GetInt(r, "AllocationLineId"),
            AllocationId = Database.GetInt(r, "AllocationId"),
            ProjectId = Database.GetInt(r, "ProjectId"),
            ProjectCode = Database.GetStringOrNull(r, "ProjectCode"),
            ProjectName = Database.GetStringOrNull(r, "ProjectName"),
            BasisValue = Database.GetDecimal(r, "BasisValue"),
            Ratio = Database.GetDecimal(r, "Ratio"),
            Amount = Database.GetDecimal(r, "Amount"),
        }, ("@Id", allocationId));

    private static (DateTime From, DateTime To) MonthRange(string periodYm)
    {
        if (periodYm.Length != 6 ||
            !int.TryParse(periodYm[..4], out var year) ||
            !int.TryParse(periodYm[4..], out var month))
        {
            throw new BusinessException($"年月の指定が正しくありません : {periodYm}");
        }

        var from = new DateTime(year, month, 1);
        return (from, from.AddMonths(1).AddDays(-1));
    }
}
