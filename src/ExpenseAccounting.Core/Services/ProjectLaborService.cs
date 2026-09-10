using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 工数の登録と労務費の振替。
///
/// 日々「誰がどの工事に何時間かかったか」を入力し、時間単価を掛けて労務費にする。
/// 月末にまとめて仕訳へ振り替えると、給料手当から未成工事支出金へ移り、
/// 工事別の原価に労務費が乗る。
/// </summary>
public sealed class ProjectLaborService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;

    public ProjectLaborService(Database db, AuditService audit, MasterService master)
    {
        _db = db;
        _audit = audit;
        _master = master;
    }

    private const string Select = @"
SELECT l.LaborId, l.ProjectId, p.ProjectCode, p.ProjectName, l.UserId, u.UserName,
       l.WorkDate, l.Hours, l.HourlyRate, l.Amount, l.WorkType, l.Description,
       l.JournalId, l.CreatedAt, l.CreatedByUserId
FROM dbo.t_project_labor l
INNER JOIN dbo.m_project p ON p.ProjectId = l.ProjectId
INNER JOIN dbo.m_user u ON u.UserId = l.UserId";

    private static ProjectLabor Map(SqlDataReader r) => new()
    {
        LaborId = Database.GetInt(r, "LaborId"),
        ProjectId = Database.GetInt(r, "ProjectId"),
        ProjectCode = Database.GetStringOrNull(r, "ProjectCode"),
        ProjectName = Database.GetStringOrNull(r, "ProjectName"),
        UserId = Database.GetInt(r, "UserId"),
        UserName = Database.GetStringOrNull(r, "UserName"),
        WorkDate = Database.GetDate(r, "WorkDate"),
        Hours = Database.GetDecimal(r, "Hours"),
        HourlyRate = Database.GetDecimal(r, "HourlyRate"),
        Amount = Database.GetDecimal(r, "Amount"),
        WorkType = Database.GetStringOrNull(r, "WorkType"),
        Description = Database.GetStringOrNull(r, "Description"),
        JournalId = Database.GetIntOrNull(r, "JournalId"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
    };

    public List<ProjectLabor> Search(DateTime from, DateTime to, int? projectId, int? userId) =>
        _db.Query(Select + @"
WHERE l.WorkDate BETWEEN @From AND @To
  AND (@Project IS NULL OR l.ProjectId = @Project)
  AND (@User IS NULL OR l.UserId = @User)
ORDER BY l.WorkDate DESC, u.UserName, p.ProjectCode;",
            Map, ("@From", from.Date), ("@To", to.Date), ("@Project", projectId), ("@User", userId));

    public ProjectLabor? Get(int laborId) =>
        _db.QueryFirst(Select + " WHERE l.LaborId = @Id;", Map, ("@Id", laborId));

    /// <summary>利用者ごとの既定の時間単価。設定が無ければシステム設定の値を使う。</summary>
    public decimal DefaultHourlyRate() =>
        decimal.TryParse(_master.GetConfig(Codes.CfgProjectDefaultRate, "3500"), out var v) ? v : 3500m;

    public List<ValidationIssue> Validate(ProjectLabor l)
    {
        var issues = new List<ValidationIssue>();

        if (l.ProjectId <= 0)
            issues.Add(new ValidationIssue(true, "工事", "工事を選択してください。"));
        if (l.UserId <= 0)
            issues.Add(new ValidationIssue(true, "作業者", "作業者を選択してください。"));
        if (l.Hours <= 0 || l.Hours > 24)
            issues.Add(new ValidationIssue(true, "作業時間", "作業時間は 0 より大きく 24 時間以内で入力してください。"));
        if (l.HourlyRate < 0)
            issues.Add(new ValidationIssue(true, "時間単価", "時間単価に負の値は入力できません。"));
        if (l.WorkDate > DateTime.Today)
            issues.Add(new ValidationIssue(false, "作業日", "未来の日付が入力されています。"));

        // 同じ人・同じ日で 24 時間を超えていないか
        var sameDay = _db.QueryFirst(@"
SELECT ISNULL(SUM(Hours), 0) FROM dbo.t_project_labor
WHERE UserId = @User AND WorkDate = @Date AND LaborId <> @Id;",
            r => r.GetDecimal(0), ("@User", l.UserId), ("@Date", l.WorkDate.Date), ("@Id", l.LaborId));

        if (sameDay is decimal already && already + l.Hours > 24m)
        {
            issues.Add(new ValidationIssue(false, "作業時間",
                $"同じ日の合計が {already + l.Hours:0.##} 時間になります。入力内容を確認してください。"));
        }

        return issues;
    }

    public int Save(User actor, ProjectLabor l)
    {
        var errors = Validate(l).Where(i => i.IsError).ToList();
        if (errors.Count > 0)
            throw new BusinessException(string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}")));

        l.Amount = decimal.Round(l.Hours * l.HourlyRate, 0, MidpointRounding.AwayFromZero);

        return _db.InTransaction((con, tx) =>
        {
            var status = Database.QueryFirst(con, tx,
                "SELECT Status FROM dbo.m_project WHERE ProjectId = @Id;",
                r => r.GetString(0), ("@Id", l.ProjectId))
                ?? throw new BusinessException("対象の工事が見つかりません。");

            if (status is Codes.PjClosed or Codes.PjCanceled)
                throw new BusinessException($"ステータスが「{Codes.ProjectStatusName(status)}」の工事には工数を入力できません。");

            if (l.LaborId == 0)
            {
                var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_project_labor
 (ProjectId, UserId, WorkDate, Hours, HourlyRate, Amount, WorkType, Description, CreatedByUserId)
OUTPUT INSERTED.LaborId
VALUES (@Project, @User, @Date, @Hours, @Rate, @Amount, @Type, @Desc, @Actor);",
                    ("@Project", l.ProjectId), ("@User", l.UserId), ("@Date", l.WorkDate.Date),
                    ("@Hours", l.Hours), ("@Rate", l.HourlyRate), ("@Amount", l.Amount),
                    ("@Type", l.WorkType), ("@Desc", l.Description), ("@Actor", actor.UserId));

                l.LaborId = Convert.ToInt32(id);
                AuditService.Log(con, tx, actor, "LABOR_CREATED", "LABOR", l.LaborId.ToString(),
                    $"{l.WorkDate:yyyy/MM/dd} {l.Hours:0.##}h {l.Amount:N0}円");
            }
            else
            {
                var journalId = Database.QueryFirst(con, tx,
                    "SELECT JournalId FROM dbo.t_project_labor WITH (UPDLOCK) WHERE LaborId = @Id;",
                    r => r.IsDBNull(0) ? (int?)null : r.GetInt32(0), ("@Id", l.LaborId));

                if (journalId is not null)
                    throw new BusinessException("労務費として振替済みの工数は編集できません。");

                Database.Execute(con, tx, @"
UPDATE dbo.t_project_labor
SET ProjectId = @Project, UserId = @User, WorkDate = @Date, Hours = @Hours,
    HourlyRate = @Rate, Amount = @Amount, WorkType = @Type, Description = @Desc
WHERE LaborId = @Id;",
                    ("@Id", l.LaborId), ("@Project", l.ProjectId), ("@User", l.UserId),
                    ("@Date", l.WorkDate.Date), ("@Hours", l.Hours), ("@Rate", l.HourlyRate),
                    ("@Amount", l.Amount), ("@Type", l.WorkType), ("@Desc", l.Description));

                AuditService.Log(con, tx, actor, "LABOR_UPDATED", "LABOR", l.LaborId.ToString(),
                    $"{l.WorkDate:yyyy/MM/dd} {l.Hours:0.##}h");
            }

            return l.LaborId;
        });
    }

    public void Delete(User actor, int laborId)
    {
        _db.InTransaction((con, tx) =>
        {
            var journalId = Database.QueryFirst(con, tx,
                "SELECT JournalId FROM dbo.t_project_labor WITH (UPDLOCK) WHERE LaborId = @Id;",
                r => r.IsDBNull(0) ? (int?)null : r.GetInt32(0), ("@Id", laborId));

            if (journalId is not null)
                throw new BusinessException("労務費として振替済みの工数は削除できません。");

            Database.Execute(con, tx, "DELETE FROM dbo.t_project_labor WHERE LaborId = @Id;", ("@Id", laborId));
            AuditService.Log(con, tx, actor, "LABOR_DELETED", "LABOR", laborId.ToString(), null);
        });
    }

    /*================================================================
     * 労務費の振替
     *==============================================================*/

    /// <summary>指定した年月で、まだ振り替えていない工数の合計 (工事ごと)。</summary>
    public List<(int ProjectId, string ProjectCode, string ProjectName, decimal Hours, decimal Amount)>
        PendingTransfers(string periodYm) => _db.Query(@"
SELECT l.ProjectId, p.ProjectCode, p.ProjectName, SUM(l.Hours) AS Hours, SUM(l.Amount) AS Amount
FROM dbo.t_project_labor l
INNER JOIN dbo.m_project p ON p.ProjectId = l.ProjectId
WHERE l.JournalId IS NULL AND FORMAT(l.WorkDate, 'yyyyMM') = @Period
GROUP BY l.ProjectId, p.ProjectCode, p.ProjectName
ORDER BY p.ProjectCode;",
        r => (r.GetInt32(0), r.GetString(1), r.GetString(2), r.GetDecimal(3), r.GetDecimal(4)),
        ("@Period", periodYm));

    /// <summary>
    /// 工数を労務費として振り替える。
    ///   借) 未成工事支出金 (工事別) / 貸) 給料手当
    /// 給与そのものは別途計上されている前提で、工事へ配分する振替として起票する。
    /// </summary>
    public int TransferLabor(User actor, string periodYm, DateTime journalDate, bool postJournal)
    {
        if (!actor.IsAccountingStaff)
            throw new BusinessException("労務費の振替は経理・システム管理者だけが実行できます。");

        var pending = PendingTransfers(periodYm);
        if (pending.Count == 0)
            throw new BusinessException($"{periodYm} に振り替える工数がありません。");

        var wip = _master.GetConfig(Codes.CfgAccProjectWip, "1310");
        var source = _master.GetConfig(Codes.CfgAccLaborTransfer, "6120");

        return _db.InTransaction((con, tx) =>
        {
            var journal = new Journal
            {
                JournalDate = journalDate.Date,
                JournalType = Codes.JnlTransfer,
                Description = $"労務費の工事振替 ({periodYm[..4]}年{periodYm[4..]}月)",
                Status = Codes.JnlDraft,
            };

            var no = 1;
            decimal total = 0m;

            foreach (var (projectId, code, name, hours, amount) in pending)
            {
                if (amount <= 0m) continue;

                var dept = Database.QueryFirst(con, tx,
                    "SELECT DeptCode FROM dbo.m_project WHERE ProjectId = @Id;",
                    r => r.GetString(0), ("@Id", projectId)) ?? Codes.DeptCommon;

                journal.Lines.Add(new JournalLine
                {
                    LineNo = no++, DrCr = Codes.Debit, AccountCode = wip,
                    DeptCode = dept, ProjectId = projectId, Amount = amount,
                    Description = $"{code} 労務費 {hours:0.##}h",
                });
                total += amount;
            }

            if (total <= 0m)
                throw new BusinessException("振り替える金額がありません。");

            journal.Lines.Add(new JournalLine
            {
                LineNo = no, DrCr = Codes.Credit, AccountCode = source,
                DeptCode = Codes.DeptCommon, Amount = total, Description = "労務費の振替",
            });

            journal.Recalculate();

            var journalId = JournalService.CreateInternal(con, tx, actor, journal);
            if (postJournal) JournalService.PostInternal(con, tx, actor, journalId);

            var updated = Database.Execute(con, tx, @"
UPDATE dbo.t_project_labor SET JournalId = @Journal
WHERE JournalId IS NULL AND FORMAT(WorkDate, 'yyyyMM') = @Period;",
                ("@Journal", journalId), ("@Period", periodYm));

            AuditService.Log(con, tx, actor, "LABOR_TRANSFERRED", "LABOR", null,
                $"{periodYm} {updated} 件 / {total:N0}円 を振替");

            return journalId;
        });
    }
}
