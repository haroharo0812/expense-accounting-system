using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 工事の管理。
///
///   工事マスタ → 実行予算 (版管理) → 施工 → 出来高査定 → 完成 → 完成工事振替
///
/// 原価は仕訳の ProjectId に集める。発注の検収・経費精算・工数の振替・配賦が
/// すべて未成工事支出金に積み上がり、完成したときに完成工事原価へ振り替える。
/// 工事進行基準の工事は、出来高の進捗率に応じて期ごとに収益と原価を計上する。
/// </summary>
public sealed class ProjectService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;

    public ProjectService(Database db, AuditService audit, MasterService master)
    {
        _db = db;
        _audit = audit;
        _master = master;
    }

    /*================================================================
     * 参照
     *==============================================================*/

    private const string Select = @"
SELECT p.ProjectId, p.ProjectCode, p.ProjectName, p.ProjectKana, p.PartnerCode, pt.PartnerName,
       p.DeptCode, d.DeptName, p.ManagerUserId, mu.UserName AS ManagerName, p.SiteAddress,
       p.ContractAmount, p.ContractDate, p.StartDate, p.EndDate, p.ActualEndDate,
       p.RecognitionMethod, p.IsJv, p.JvShareRate, p.IsSponsor, p.Status,
       p.TransferJournalId, j.JournalNo AS TransferJournalNo, p.Remarks, p.IsActive,
       p.CreatedAt, p.CreatedByUserId, p.UpdatedAt, p.UpdatedByUserId, p.RowVer
FROM dbo.m_project p
INNER JOIN dbo.m_partner pt ON pt.PartnerCode = p.PartnerCode
INNER JOIN dbo.m_department d ON d.DeptCode = p.DeptCode
LEFT JOIN dbo.m_user mu ON mu.UserId = p.ManagerUserId
LEFT JOIN dbo.t_journal j ON j.JournalId = p.TransferJournalId";

    private static Project Map(SqlDataReader r) => new()
    {
        ProjectId = Database.GetInt(r, "ProjectId"),
        ProjectCode = Database.GetString(r, "ProjectCode"),
        ProjectName = Database.GetString(r, "ProjectName"),
        ProjectKana = Database.GetStringOrNull(r, "ProjectKana"),
        PartnerCode = Database.GetString(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        DeptCode = Database.GetString(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        ManagerUserId = Database.GetIntOrNull(r, "ManagerUserId"),
        ManagerName = Database.GetStringOrNull(r, "ManagerName"),
        SiteAddress = Database.GetStringOrNull(r, "SiteAddress"),
        ContractAmount = Database.GetDecimal(r, "ContractAmount"),
        ContractDate = Database.GetDateOrNull(r, "ContractDate"),
        StartDate = Database.GetDateOrNull(r, "StartDate"),
        EndDate = Database.GetDateOrNull(r, "EndDate"),
        ActualEndDate = Database.GetDateOrNull(r, "ActualEndDate"),
        RecognitionMethod = Database.GetString(r, "RecognitionMethod"),
        IsJv = Database.GetBool(r, "IsJv"),
        JvShareRate = Database.GetDecimal(r, "JvShareRate"),
        IsSponsor = Database.GetBool(r, "IsSponsor"),
        Status = Database.GetString(r, "Status"),
        TransferJournalId = Database.GetIntOrNull(r, "TransferJournalId"),
        TransferJournalNo = Database.GetStringOrNull(r, "TransferJournalNo"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        IsActive = Database.GetBool(r, "IsActive"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    public Project? Get(int projectId, bool withJv = true)
    {
        var p = _db.QueryFirst(Select + " WHERE p.ProjectId = @Id;", Map, ("@Id", projectId));
        if (p is null) return null;
        if (withJv) p.JvMembers = ListJvMembers(projectId);
        return p;
    }

    public Project? GetByCode(string projectCode) =>
        _db.QueryFirst(Select + " WHERE p.ProjectCode = @C;", Map, ("@C", projectCode));

    public List<Project> Search(ProjectFilter f) => _db.Query(Select + @"
WHERE (@From IS NULL OR p.StartDate IS NULL OR p.StartDate >= @From)
  AND (@To IS NULL OR p.StartDate IS NULL OR p.StartDate <= @To)
  AND (@Status IS NULL OR p.Status = @Status)
  AND (@Partner IS NULL OR p.PartnerCode = @Partner)
  AND (@Dept IS NULL OR p.DeptCode = @Dept)
  AND (@Manager IS NULL OR p.ManagerUserId = @Manager)
  AND (@ActiveOnly = 0 OR p.IsActive = 1)
  AND (@Keyword IS NULL OR p.ProjectName LIKE @Keyword OR p.ProjectCode LIKE @Keyword
       OR p.ProjectKana LIKE @Keyword OR pt.PartnerName LIKE @Keyword)
ORDER BY p.Status, p.StartDate DESC, p.ProjectCode;",
        Map,
        ("@From", f.From?.Date), ("@To", f.To?.Date), ("@Status", f.Status),
        ("@Partner", f.PartnerCode), ("@Dept", f.DeptCode), ("@Manager", f.ManagerUserId),
        ("@ActiveOnly", f.ActiveOnly),
        ("@Keyword", string.IsNullOrWhiteSpace(f.Keyword) ? null : $"%{f.Keyword.Trim()}%"));

    /// <summary>原価を計上できる工事 (発注・経費・工数の入力候補)。</summary>
    public List<Project> ListOpenProjects() => _db.Query(Select + @"
WHERE p.IsActive = 1 AND p.Status IN (N'ORDERED', N'ACTIVE')
ORDER BY p.ProjectCode;", Map);

    public List<ProjectJvMember> ListJvMembers(int projectId) => _db.Query(@"
SELECT j.ProjectJvId, j.ProjectId, j.PartnerCode, j.MemberName, j.ShareRate,
       j.IsSelf, j.IsSponsor, j.Remarks
FROM dbo.m_project_jv j
WHERE j.ProjectId = @Id
ORDER BY j.IsSponsor DESC, j.ShareRate DESC, j.ProjectJvId;",
        r => new ProjectJvMember
        {
            ProjectJvId = Database.GetInt(r, "ProjectJvId"),
            ProjectId = Database.GetInt(r, "ProjectId"),
            PartnerCode = Database.GetStringOrNull(r, "PartnerCode"),
            MemberName = Database.GetString(r, "MemberName"),
            ShareRate = Database.GetDecimal(r, "ShareRate"),
            IsSelf = Database.GetBool(r, "IsSelf"),
            IsSponsor = Database.GetBool(r, "IsSponsor"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
        }, ("@Id", projectId));

    /// <summary>工事ごとの予算・実績・進捗 (工事原価管理の一覧)。</summary>
    public List<ProjectCostRow> ListCost(ProjectFilter f) => _db.Query(@"
SELECT * FROM dbo.v_project_cost
WHERE (@Status IS NULL OR Status = @Status)
  AND (@Partner IS NULL OR PartnerCode = @Partner)
  AND (@Dept IS NULL OR DeptCode = @Dept)
  AND (@Keyword IS NULL OR ProjectName LIKE @Keyword OR ProjectCode LIKE @Keyword
       OR PartnerName LIKE @Keyword)
ORDER BY Status, ProjectCode;",
        r => new ProjectCostRow
        {
            ProjectId = Database.GetInt(r, "ProjectId"),
            ProjectCode = Database.GetString(r, "ProjectCode"),
            ProjectName = Database.GetString(r, "ProjectName"),
            PartnerCode = Database.GetString(r, "PartnerCode"),
            PartnerName = Database.GetString(r, "PartnerName"),
            DeptCode = Database.GetString(r, "DeptCode"),
            Status = Database.GetString(r, "Status"),
            RecognitionMethod = Database.GetString(r, "RecognitionMethod"),
            ContractAmount = Database.GetDecimal(r, "ContractAmount"),
            StartDate = Database.GetDateOrNull(r, "StartDate"),
            EndDate = Database.GetDateOrNull(r, "EndDate"),
            ActualEndDate = Database.GetDateOrNull(r, "ActualEndDate"),
            BudgetAmount = Database.GetDecimal(r, "BudgetAmount"),
            ActualCost = Database.GetDecimal(r, "ActualCost"),
            LaborCost = Database.GetDecimal(r, "LaborCost"),
            LaborHours = Database.GetDecimal(r, "LaborHours"),
            ProgressRate = Database.GetDecimal(r, "ProgressRate"),
            AssessedAmount = Database.GetDecimal(r, "AssessedAmount"),
            RecognizedRevenue = Database.GetDecimal(r, "RecognizedRevenue"),
            RecognizedCost = Database.GetDecimal(r, "RecognizedCost"),
        },
        ("@Status", f.Status), ("@Partner", f.PartnerCode), ("@Dept", f.DeptCode),
        ("@Keyword", string.IsNullOrWhiteSpace(f.Keyword) ? null : $"%{f.Keyword.Trim()}%"));

    /// <summary>1 件分の原価と進捗。</summary>
    public ProjectCostRow? GetCost(int projectId) =>
        ListCost(new ProjectFilter()).FirstOrDefault(r => r.ProjectId == projectId);

    /*================================================================
     * 入力チェック
     *==============================================================*/

    public List<ValidationIssue> Validate(Project p, bool isNew)
    {
        var issues = new List<ValidationIssue>();

        if (string.IsNullOrWhiteSpace(p.ProjectCode))
            issues.Add(new ValidationIssue(true, "工事番号", "工事番号を入力してください。"));
        else if (isNew && GetByCode(p.ProjectCode) is not null)
            issues.Add(new ValidationIssue(true, "工事番号", $"工事番号 '{p.ProjectCode}' は既に登録されています。"));

        if (string.IsNullOrWhiteSpace(p.ProjectName))
            issues.Add(new ValidationIssue(true, "工事名", "工事名を入力してください。"));

        if (string.IsNullOrWhiteSpace(p.PartnerCode))
            issues.Add(new ValidationIssue(true, "発注者", "発注者を選択してください。"));

        if (string.IsNullOrWhiteSpace(p.DeptCode))
            issues.Add(new ValidationIssue(true, "施工部門", "施工部門を選択してください。"));

        if (p.ContractAmount < 0)
            issues.Add(new ValidationIssue(true, "請負金額", "請負金額に負の値は入力できません。"));

        if (p.StartDate is { } sd && p.EndDate is { } ed && ed < sd)
            issues.Add(new ValidationIssue(true, "工期", "完成予定日は着工日以降にしてください。"));

        if (p.IsJv)
        {
            if (p.JvMembers.Count == 0)
            {
                issues.Add(new ValidationIssue(false, "JV",
                    "JV ですが構成員が登録されていません。自社の出資比率だけで計算します。"));
            }
            else
            {
                var total = p.JvMembers.Sum(m => m.ShareRate);
                if (Math.Abs(total - 100m) > 0.01m)
                    issues.Add(new ValidationIssue(true, "JV", $"構成員の出資比率の合計が {total:0.##}% です。100% にしてください。"));

                var self = p.JvMembers.Where(m => m.IsSelf).ToList();
                if (self.Count == 0)
                    issues.Add(new ValidationIssue(true, "JV", "自社の行を 1 つ含めてください。"));
                else if (self.Count > 1)
                    issues.Add(new ValidationIssue(true, "JV", "自社の行は 1 つだけにしてください。"));
                else if (Math.Abs(self[0].ShareRate - p.JvShareRate) > 0.01m)
                    issues.Add(new ValidationIssue(false, "JV",
                        $"自社の出資比率 {p.JvShareRate:0.##}% と構成員の行 {self[0].ShareRate:0.##}% が食い違っています。"));

                if (p.JvMembers.Count(m => m.IsSponsor) > 1)
                    issues.Add(new ValidationIssue(true, "JV", "幹事会社は 1 社だけにしてください。"));
            }
        }

        if (p.IsPercentage && p.ContractAmount <= 0)
            issues.Add(new ValidationIssue(false, "収益認識",
                "工事進行基準ですが請負金額が 0 円です。収益を計上できません。"));

        return issues;
    }

    /*================================================================
     * 登録・更新
     *==============================================================*/

    public int Save(User actor, Project p, bool isNew)
    {
        RequirePermission(actor);

        var errors = Validate(p, isNew).Where(i => i.IsError).ToList();
        if (errors.Count > 0)
            throw new BusinessException(string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}")));

        return _db.InTransaction((con, tx) =>
        {
            var ps = new (string, object?)[]
            {
                ("@Code", p.ProjectCode), ("@Name", p.ProjectName), ("@Kana", p.ProjectKana),
                ("@Partner", p.PartnerCode), ("@Dept", p.DeptCode), ("@Manager", p.ManagerUserId),
                ("@Site", p.SiteAddress), ("@Amount", p.ContractAmount),
                ("@ContractDate", p.ContractDate?.Date), ("@Start", p.StartDate?.Date),
                ("@End", p.EndDate?.Date), ("@ActualEnd", p.ActualEndDate?.Date),
                ("@Method", p.RecognitionMethod), ("@IsJv", p.IsJv), ("@JvRate", p.JvShareRate),
                ("@Sponsor", p.IsSponsor), ("@Remarks", p.Remarks), ("@Active", p.IsActive),
                ("@User", actor.UserId),
            };

            if (isNew)
            {
                var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.m_project
 (ProjectCode, ProjectName, ProjectKana, PartnerCode, DeptCode, ManagerUserId, SiteAddress,
  ContractAmount, ContractDate, StartDate, EndDate, ActualEndDate, RecognitionMethod,
  IsJv, JvShareRate, IsSponsor, Status, Remarks, IsActive, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.ProjectId
VALUES (@Code, @Name, @Kana, @Partner, @Dept, @Manager, @Site, @Amount, @ContractDate,
        @Start, @End, @ActualEnd, @Method, @IsJv, @JvRate, @Sponsor, @Status, @Remarks,
        @Active, @User, @User);",
                    ps.Concat(new (string, object?)[] { ("@Status", p.Status) }).ToArray());

                p.ProjectId = Convert.ToInt32(id);
                AuditService.Log(con, tx, actor, "PROJECT_CREATED", "PROJECT", p.ProjectId.ToString(),
                    $"{p.ProjectCode} {p.ProjectName} 請負 {p.ContractAmount:N0}円");
            }
            else
            {
                var cur = Database.QueryFirst(con, tx,
                    "SELECT Status, RowVer FROM dbo.m_project WITH (UPDLOCK) WHERE ProjectId = @Id;",
                    r => new { Status = r.GetString(0), RowVer = (byte[])r[1] }, ("@Id", p.ProjectId))
                    ?? throw new BusinessException("対象の工事が見つかりません。");

                if (p.RowVer is not null && !cur.RowVer.SequenceEqual(p.RowVer))
                    throw new BusinessException("他の利用者がこの工事を更新しました。画面を再表示してからやり直してください。");

                if (cur.Status is Codes.PjClosed or Codes.PjCanceled)
                    throw new BusinessException($"ステータスが「{Codes.ProjectStatusName(cur.Status)}」の工事は編集できません。");

                Database.Execute(con, tx, @"
UPDATE dbo.m_project
SET ProjectName = @Name, ProjectKana = @Kana, PartnerCode = @Partner, DeptCode = @Dept,
    ManagerUserId = @Manager, SiteAddress = @Site, ContractAmount = @Amount,
    ContractDate = @ContractDate, StartDate = @Start, EndDate = @End, ActualEndDate = @ActualEnd,
    RecognitionMethod = @Method, IsJv = @IsJv, JvShareRate = @JvRate, IsSponsor = @Sponsor,
    Remarks = @Remarks, IsActive = @Active, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE ProjectId = @Id;",
                    ps.Concat(new (string, object?)[] { ("@Id", p.ProjectId) }).ToArray());

                Database.Execute(con, tx,
                    "DELETE FROM dbo.m_project_jv WHERE ProjectId = @Id;", ("@Id", p.ProjectId));

                AuditService.Log(con, tx, actor, "PROJECT_UPDATED", "PROJECT", p.ProjectId.ToString(),
                    $"{p.ProjectCode} {p.ProjectName}");
            }

            foreach (var m in p.JvMembers)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.m_project_jv (ProjectId, PartnerCode, MemberName, ShareRate, IsSelf, IsSponsor, Remarks)
VALUES (@Id, @Partner, @Name, @Rate, @Self, @Sponsor, @Remarks);",
                    ("@Id", p.ProjectId), ("@Partner", NullIfBlank(m.PartnerCode)), ("@Name", m.MemberName),
                    ("@Rate", m.ShareRate), ("@Self", m.IsSelf), ("@Sponsor", m.IsSponsor),
                    ("@Remarks", m.Remarks));
            }

            return p.ProjectId;
        });
    }

    /*================================================================
     * 状態遷移
     *==============================================================*/

    /// <summary>状態を進める (受注 → 施工中 など)。</summary>
    public void ChangeStatus(User actor, int projectId, string status, string? note)
    {
        RequirePermission(actor);

        _db.InTransaction((con, tx) =>
        {
            var cur = LoadForUpdate(con, tx, projectId);

            if (cur.Status == status)
                throw new BusinessException($"この工事は既に「{Codes.ProjectStatusName(status)}」です。");

            if (cur.Status == Codes.PjDone && status != Codes.PjClosed)
                throw new BusinessException("完成した工事は「精算済」にしか進められません。");

            if (status == Codes.PjDone)
                throw new BusinessException("完成にするには「完成工事振替」を実行してください。");

            Database.Execute(con, tx, @"
UPDATE dbo.m_project
SET Status = @Status,
    StartDate = CASE WHEN @Status = N'ACTIVE' AND StartDate IS NULL THEN CAST(SYSDATETIME() AS DATE) ELSE StartDate END,
    Remarks = CASE WHEN @Note IS NULL THEN Remarks ELSE @Note END,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE ProjectId = @Id;",
                ("@Id", projectId), ("@Status", status), ("@Note", NullIfBlank(note)), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "PROJECT_STATUS_CHANGED", "PROJECT", projectId.ToString(),
                $"{cur.ProjectCode} : {Codes.ProjectStatusName(cur.Status)} → {Codes.ProjectStatusName(status)}");
        });
    }

    /// <summary>
    /// 完成工事振替。
    /// 未成工事支出金に積み上がった原価を、完成工事原価へ振り替えて工事を完成にする。
    /// 工事進行基準の工事は、既に計上した分を差し引いた残りだけを振り替える。
    /// </summary>
    public int CompleteProject(User actor, int projectId, DateTime completionDate, bool postJournal)
    {
        RequireAccounting(actor);

        return _db.InTransaction((con, tx) =>
        {
            var project = LoadForUpdate(con, tx, projectId);

            if (project.Status == Codes.PjDone || project.Status == Codes.PjClosed)
                throw new BusinessException("この工事は既に完成しています。");
            if (project.Status is Codes.PjCanceled)
                throw new BusinessException("中止した工事は完成にできません。");

            var wip = _master.GetConfig(Codes.CfgAccProjectWip, "1310");
            var cogs = _master.GetConfig(Codes.CfgAccProjectCogs, "5110");

            // 未成工事支出金の残高 (借方 − 貸方) を求める
            var balance = Convert.ToDecimal(Database.Scalar(con, tx, @"
SELECT ISNULL(SUM(CASE WHEN l.DrCr = N'D' THEN l.Amount ELSE -l.Amount END), 0)
FROM dbo.t_journal_line l
INNER JOIN dbo.t_journal j ON j.JournalId = l.JournalId
WHERE l.ProjectId = @Id AND l.AccountCode = @Wip AND j.Status = N'POSTED';",
                ("@Id", projectId), ("@Wip", wip)));

            if (balance <= 0m)
                throw new BusinessException(
                    $"未成工事支出金の残高がありません (現在 {balance:N0} 円)。原価を計上してから振り替えてください。");

            var journal = new Journal
            {
                JournalDate = completionDate.Date,
                JournalType = Codes.JnlNormal,
                Description = $"完成工事振替 {project.ProjectCode} {project.ProjectName}",
                Status = Codes.JnlDraft,
            };

            journal.Lines.Add(new JournalLine
            {
                LineNo = 1, DrCr = Codes.Debit, AccountCode = cogs,
                DeptCode = project.DeptCode, ProjectId = projectId,
                Amount = balance, Description = "完成工事原価へ振替",
            });
            journal.Lines.Add(new JournalLine
            {
                LineNo = 2, DrCr = Codes.Credit, AccountCode = wip,
                DeptCode = project.DeptCode, ProjectId = projectId,
                Amount = balance, Description = "未成工事支出金の取崩",
            });
            journal.Recalculate();

            var journalId = JournalService.CreateInternal(con, tx, actor, journal);
            if (postJournal) JournalService.PostInternal(con, tx, actor, journalId);

            Database.Execute(con, tx, @"
UPDATE dbo.m_project
SET Status = @Status, ActualEndDate = @Date, TransferJournalId = @JournalId,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE ProjectId = @Id;",
                ("@Id", projectId), ("@Status", Codes.PjDone), ("@Date", completionDate.Date),
                ("@JournalId", journalId), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "PROJECT_COMPLETED", "PROJECT", projectId.ToString(),
                $"{project.ProjectCode} 完成工事振替 {balance:N0}円");

            return journalId;
        });
    }

    /// <summary>完成工事振替を取り消す (赤伝を起こして施工中に戻す)。</summary>
    public void CancelCompletion(User actor, int projectId, string reason)
    {
        RequireAccounting(actor);
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("取り消す理由を入力してください。");

        _db.InTransaction((con, tx) =>
        {
            var project = LoadForUpdate(con, tx, projectId);

            if (project.Status != Codes.PjDone)
                throw new BusinessException("完成していない工事は取り消せません。");

            if (project.TransferJournalId is { } journalId)
            {
                JournalService.ReverseInternal(con, tx, actor, journalId, DateTime.Today,
                    $"完成工事振替の取消 : {reason.Trim()}");
            }

            Database.Execute(con, tx, @"
UPDATE dbo.m_project
SET Status = @Status, ActualEndDate = NULL, TransferJournalId = NULL,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE ProjectId = @Id;",
                ("@Id", projectId), ("@Status", Codes.PjActive), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "PROJECT_COMPLETION_CANCELED", "PROJECT", projectId.ToString(),
                $"{project.ProjectCode} : {reason.Trim()}");
        });
    }

    public void Delete(User actor, int projectId)
    {
        RequirePermission(actor);

        _db.InTransaction((con, tx) =>
        {
            var project = LoadForUpdate(con, tx, projectId);

            var used = Convert.ToInt32(Database.Scalar(con, tx, @"
SELECT (SELECT COUNT(*) FROM dbo.t_journal_line WHERE ProjectId = @Id)
     + (SELECT COUNT(*) FROM dbo.t_purchase_order WHERE ProjectId = @Id)
     + (SELECT COUNT(*) FROM dbo.t_invoice WHERE ProjectId = @Id)
     + (SELECT COUNT(*) FROM dbo.t_project_labor WHERE ProjectId = @Id);", ("@Id", projectId)));

            if (used > 0)
                throw new BusinessException(
                    $"この工事は取引 {used} 件で使われているため削除できません。使わない場合は「無効」にしてください。");

            Database.Execute(con, tx, "DELETE FROM dbo.m_project WHERE ProjectId = @Id;", ("@Id", projectId));
            AuditService.Log(con, tx, actor, "PROJECT_DELETED", "PROJECT", projectId.ToString(), project.ProjectCode);
        });
    }

    /// <summary>新規登録用の工事 (既定値入り)。</summary>
    public Project CreateNew(User actor) => new()
    {
        DeptCode = actor.DeptCode,
        ManagerUserId = actor.UserId,
        ContractDate = DateTime.Today,
        StartDate = DateTime.Today,
        EndDate = DateTime.Today.AddMonths(3),
        RecognitionMethod = Codes.RecogCompleted,
        Status = Codes.PjPlanned,
        JvShareRate = 100m,
        IsSponsor = true,
    };

    /*================================================================
     * 補助
     *==============================================================*/

    private static Project LoadForUpdate(SqlConnection con, SqlTransaction tx, int projectId) =>
        Database.QueryFirst(con, tx, @"
SELECT ProjectId, ProjectCode, ProjectName, DeptCode, Status, ContractAmount, TransferJournalId
FROM dbo.m_project WITH (UPDLOCK) WHERE ProjectId = @Id;",
            r => new Project
            {
                ProjectId = r.GetInt32(0),
                ProjectCode = r.GetString(1),
                ProjectName = r.GetString(2),
                DeptCode = r.GetString(3),
                Status = r.GetString(4),
                ContractAmount = r.GetDecimal(5),
                TransferJournalId = r.IsDBNull(6) ? null : r.GetInt32(6),
            }, ("@Id", projectId))
        ?? throw new BusinessException("対象の工事が見つかりません。");

    private static object? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static void RequirePermission(User actor)
    {
        if (!actor.IsAccountingStaff && actor.RoleCode is not (Codes.RoleManager or Codes.RoleExecutive))
            throw new BusinessException("工事マスタを更新できるのは、部門長・役員・経理・システム管理者だけです。");
    }

    private static void RequireAccounting(User actor)
    {
        if (!actor.IsAccountingStaff)
            throw new BusinessException("この操作は経理・システム管理者だけが実行できます。");
    }
}
