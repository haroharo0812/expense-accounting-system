using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 人員手配。
///
/// 工事・製造ロット・作業依頼に対して「いつ・誰を・どれだけ」割り当てるかを決める。
/// 同じ人が同じ日に重ねて手配されていないかを確かめられるように、
/// 稼働率 (1 日の何割をその手配に充てるか) を持たせている。
///
/// ここで扱うのは予定であり、実際にかかった時間は工数入力 (工事) や
/// 工程実績 (製造) で記録する。
/// </summary>
public sealed class AssignmentService
{
    private readonly Database _db;
    private readonly AuditService _audit;

    public AssignmentService(Database db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    /*================================================================
     * 参照
     *==============================================================*/

    /// <summary>対象の表示名。手配の種別ごとに引く先が違う。</summary>
    private const string TargetNameSql = @"
       CASE a.TargetType
            WHEN N'PROJECT' THEN (SELECT p.ProjectCode + N' ' + p.ProjectName
                                  FROM dbo.m_project p WHERE p.ProjectId = a.TargetId)
            WHEN N'LOT'     THEN (SELECT l.LotNo + N' ' + pr.ProductName
                                  FROM dbo.t_lot l
                                  INNER JOIN dbo.m_product pr ON pr.ProductCode = l.ProductCode
                                  WHERE l.LotId = a.TargetId)
            WHEN N'TASK'    THEN (SELECT t.TaskNo + N' ' + t.Title
                                  FROM dbo.t_task t WHERE t.TaskId = a.TargetId)
            ELSE NULL
       END AS TargetName";

    private const string Select = @"
SELECT a.AssignmentId, a.TargetType, a.TargetId,
" + TargetNameSql + @",
       a.EmployeeId, e.EmployeeNo, e.LastName + N' ' + e.FirstName AS EmployeeName,
       e.DeptCode, d.DeptName,
       a.RoleName, a.StartDate, a.EndDate, a.AllocationRate, a.PlannedHours,
       a.Status, a.Remarks, a.CreatedAt, a.UpdatedAt, a.RowVer
FROM dbo.t_assignment a
INNER JOIN dbo.m_employee e ON e.EmployeeId = a.EmployeeId
INNER JOIN dbo.m_department d ON d.DeptCode = e.DeptCode";

    private static Assignment Map(SqlDataReader r) => new()
    {
        AssignmentId = Database.GetInt(r, "AssignmentId"),
        TargetType = Database.GetString(r, "TargetType"),
        TargetId = Database.GetInt(r, "TargetId"),
        TargetName = Database.GetStringOrNull(r, "TargetName"),
        EmployeeId = Database.GetInt(r, "EmployeeId"),
        EmployeeNo = Database.GetStringOrNull(r, "EmployeeNo"),
        EmployeeName = Database.GetStringOrNull(r, "EmployeeName"),
        DeptCode = Database.GetStringOrNull(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        RoleName = Database.GetStringOrNull(r, "RoleName"),
        StartDate = Database.GetDate(r, "StartDate"),
        EndDate = Database.GetDate(r, "EndDate"),
        AllocationRate = Database.GetInt(r, "AllocationRate"),
        PlannedHours = Database.GetDecimal(r, "PlannedHours"),
        Status = Database.GetString(r, "Status"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    public List<Assignment> Search(AssignmentFilter f)
    {
        var list = _db.Query(Select + @"
WHERE (@Type IS NULL OR a.TargetType = @Type)
  AND (@TargetId IS NULL OR a.TargetId = @TargetId)
  AND (@EmployeeId IS NULL OR a.EmployeeId = @EmployeeId)
  AND (@Dept IS NULL OR e.DeptCode = @Dept)
  AND (@Status IS NULL OR a.Status = @Status)
  AND (@IncludeCanceled = 1 OR a.Status <> N'CANCELED')
  AND (@From IS NULL OR a.EndDate >= @From)
  AND (@To IS NULL OR a.StartDate <= @To)
ORDER BY a.StartDate, e.EmployeeNo, a.AssignmentId;",
            Map,
            ("@Type", f.TargetType), ("@TargetId", f.TargetId), ("@EmployeeId", f.EmployeeId),
            ("@Dept", f.DeptCode), ("@Status", f.Status),
            ("@IncludeCanceled", f.IncludeCanceled),
            ("@From", f.From?.Date), ("@To", f.To?.Date));

        FillOverlap(list);
        return list;
    }

    public Assignment? Get(int assignmentId)
    {
        var a = _db.QueryFirst(Select + " WHERE a.AssignmentId = @Id;", Map, ("@Id", assignmentId));
        if (a is not null) a.OverlapRate = MaxOverlapRate(a.EmployeeId, a.StartDate, a.EndDate, null);
        return a;
    }

    /// <summary>手配ごとに、同じ社員で期間が重なる手配の稼働率の合計 (自分を含む) を入れる。</summary>
    private void FillOverlap(List<Assignment> list)
    {
        if (list.Count == 0) return;

        var employeeIds = list.Select(a => a.EmployeeId).Distinct().ToList();
        var from = list.Min(a => a.StartDate);
        var to = list.Max(a => a.EndDate);

        // 対象の社員の手配をまとめて読み、画面側で日ごとに重ね合わせる
        var all = _db.Query(@"
SELECT EmployeeId, StartDate, EndDate, AllocationRate
FROM dbo.t_assignment
WHERE Status IN (N'PLANNED', N'CONFIRMED') AND EndDate >= @From AND StartDate <= @To;",
            r => new
            {
                EmployeeId = r.GetInt32(0),
                Start = r.GetDateTime(1),
                End = r.GetDateTime(2),
                Rate = r.GetInt32(3),
            }, ("@From", from.Date), ("@To", to.Date))
            .Where(x => employeeIds.Contains(x.EmployeeId))
            .ToList();

        foreach (var a in list)
        {
            var same = all.Where(x => x.EmployeeId == a.EmployeeId
                                   && x.Start <= a.EndDate && x.End >= a.StartDate).ToList();

            // 重なりが最も濃くなる日の合計をとる。手配の開始日は必ず候補に入る
            var days = same.Select(x => x.Start > a.StartDate ? x.Start : a.StartDate).Distinct();
            a.OverlapRate = days.Select(d => same.Where(x => x.Start <= d && x.End >= d).Sum(x => x.Rate))
                                .DefaultIfEmpty(a.AllocationRate).Max();
        }
    }

    /// <summary>
    /// 指定した社員が、その期間に手配されている稼働率の最大値。
    /// 手配を保存する前の重複確認に使う (自分自身は除ける)。
    /// </summary>
    public int MaxOverlapRate(int employeeId, DateTime from, DateTime to, int? excludeAssignmentId)
    {
        var rows = _db.Query(@"
SELECT StartDate, EndDate, AllocationRate
FROM dbo.t_assignment
WHERE EmployeeId = @E AND Status IN (N'PLANNED', N'CONFIRMED')
  AND EndDate >= @From AND StartDate <= @To
  AND (@Exclude IS NULL OR AssignmentId <> @Exclude);",
            r => new { Start = r.GetDateTime(0), End = r.GetDateTime(1), Rate = r.GetInt32(2) },
            ("@E", employeeId), ("@From", from.Date), ("@To", to.Date),
            ("@Exclude", excludeAssignmentId));

        if (rows.Count == 0) return 0;

        // 手配の開始日だけを見れば、重なりが最も濃くなる日を必ず拾える
        var days = rows.Select(x => x.Start < from.Date ? from.Date : x.Start).Distinct();
        return days.Select(d => rows.Where(x => x.Start <= d && x.End >= d).Sum(x => x.Rate)).Max();
    }

    /// <summary>期間内に手配が重なっている社員の一覧 (画面の注意表示に使う)。</summary>
    public List<Assignment> ListOverBooked(DateTime from, DateTime to, int maxRate)
    {
        var list = Search(new AssignmentFilter { From = from, To = to });
        return list.Where(a => a.IsOverBooked(maxRate)).ToList();
    }

    /// <summary>社員ごとの手配の状況。空いている人を探すのに使う。</summary>
    public List<AssignmentWorkload> Workload(DateTime from, DateTime to, string? deptCode, int maxRate)
    {
        var employees = _db.Query(@"
SELECT e.EmployeeId, e.EmployeeNo, e.LastName + N' ' + e.FirstName AS Name, d.DeptName
FROM dbo.m_employee e
INNER JOIN dbo.m_department d ON d.DeptCode = e.DeptCode
WHERE e.Status = @Active AND (@Dept IS NULL OR e.DeptCode = @Dept)
ORDER BY e.EmployeeNo;",
            r => new AssignmentWorkload
            {
                EmployeeId = r.GetInt32(0),
                EmployeeNo = r.GetString(1),
                EmployeeName = r.GetString(2),
                DeptName = r.GetString(3),
            }, ("@Active", Codes.EmpActive), ("@Dept", deptCode));

        var rows = _db.Query(@"
SELECT EmployeeId, StartDate, EndDate, AllocationRate, PlannedHours
FROM dbo.t_assignment
WHERE Status IN (N'PLANNED', N'CONFIRMED') AND EndDate >= @From AND StartDate <= @To;",
            r => new
            {
                EmployeeId = r.GetInt32(0),
                Start = r.GetDateTime(1),
                End = r.GetDateTime(2),
                Rate = r.GetInt32(3),
                Hours = r.GetDecimal(4),
            }, ("@From", from.Date), ("@To", to.Date));

        foreach (var w in employees)
        {
            var mine = rows.Where(x => x.EmployeeId == w.EmployeeId).ToList();
            w.Count = mine.Count;
            w.PlannedHours = mine.Sum(x => x.Hours);

            var over = 0;
            for (var d = from.Date; d <= to.Date; d = d.AddDays(1))
            {
                if (mine.Where(x => x.Start <= d && x.End >= d).Sum(x => x.Rate) > maxRate) over++;
            }
            w.OverBookedDays = over;
        }

        return employees;
    }

    /// <summary>手配の対象として選べるもの (工事・ロット・作業依頼)。</summary>
    public List<(int Id, string Name)> ListTargets(string targetType) => targetType switch
    {
        Codes.AsgProject => _db.Query(@"
SELECT ProjectId, ProjectCode + N' ' + ProjectName
FROM dbo.m_project WHERE Status IN (N'PLANNED', N'ORDERED', N'ACTIVE') ORDER BY ProjectCode;",
            r => (r.GetInt32(0), r.GetString(1))),

        Codes.AsgLot => _db.Query(@"
SELECT l.LotId, l.LotNo + N' ' + p.ProductName
FROM dbo.t_lot l INNER JOIN dbo.m_product p ON p.ProductCode = l.ProductCode
WHERE l.Status <> N'CANCELED' ORDER BY l.LotNo;",
            r => (r.GetInt32(0), r.GetString(1))),

        Codes.AsgTask => _db.Query(@"
SELECT TaskId, TaskNo + N' ' + Title
FROM dbo.t_task WHERE Status NOT IN (N'CLOSED', N'CANCELED') ORDER BY TaskNo;",
            r => (r.GetInt32(0), r.GetString(1))),

        _ => new List<(int, string)>(),
    };

    /*================================================================
     * 登録・更新
     *==============================================================*/

    public List<ValidationIssue> Validate(Assignment a, int maxRate, int overlapRate)
    {
        var issues = new List<ValidationIssue>();

        if (a.TargetId <= 0)
            issues.Add(new ValidationIssue(true, "対象", "手配する工事・ロット・作業依頼を選んでください。"));

        if (a.EmployeeId <= 0)
            issues.Add(new ValidationIssue(true, "社員", "手配する社員を選んでください。"));

        if (a.EndDate.Date < a.StartDate.Date)
            issues.Add(new ValidationIssue(true, "期間", "終了日は開始日以降にしてください。"));

        if (a.AllocationRate is < 1 or > 100)
            issues.Add(new ValidationIssue(true, "稼働率", "稼働率は 1〜100% で指定してください。"));

        if (a.PlannedHours < 0)
            issues.Add(new ValidationIssue(true, "予定工数", "予定工数にマイナスは指定できません。"));

        // 重複は止めない。応援や短時間の掛け持ちは実務で起こるため、注意にとどめる
        if (a.IsActive && overlapRate + a.AllocationRate > maxRate)
        {
            issues.Add(new ValidationIssue(false, "重複",
                $"この期間は他の手配と合わせて {overlapRate + a.AllocationRate}% になります (上限 {maxRate}%)。"));
        }

        if (a.PlannedHours == 0m && a.IsActive)
            issues.Add(new ValidationIssue(false, "予定工数", "予定工数が 0 時間です。"));

        return issues;
    }

    public int Save(User actor, Assignment a)
    {
        var errors = ValidateForSave(a).Where(i => i.IsError).ToList();
        if (errors.Count > 0)
            throw new BusinessException(string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}")));

        return _db.InTransaction((con, tx) =>
        {
            RequireTargetExists(con, tx, a);

            var ps = new (string, object?)[]
            {
                ("@Type", a.TargetType), ("@TargetId", a.TargetId), ("@Employee", a.EmployeeId),
                ("@Role", string.IsNullOrWhiteSpace(a.RoleName) ? null : a.RoleName.Trim()),
                ("@Start", a.StartDate.Date), ("@End", a.EndDate.Date),
                ("@Rate", a.AllocationRate), ("@Hours", a.PlannedHours), ("@Status", a.Status),
                ("@Remarks", string.IsNullOrWhiteSpace(a.Remarks) ? null : a.Remarks.Trim()),
                ("@User", actor.UserId),
            };

            if (a.AssignmentId == 0)
            {
                var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_assignment
 (TargetType, TargetId, EmployeeId, RoleName, StartDate, EndDate, AllocationRate,
  PlannedHours, Status, Remarks, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.AssignmentId
VALUES (@Type, @TargetId, @Employee, @Role, @Start, @End, @Rate,
        @Hours, @Status, @Remarks, @User, @User);", ps);

                a.AssignmentId = Convert.ToInt32(id);
                AuditService.Log(con, tx, actor, "ASSIGNMENT_CREATED", "ASSIGNMENT",
                    a.AssignmentId.ToString(), $"{a.TargetTypeName} {a.PeriodText}");
            }
            else
            {
                var cur = Database.QueryFirst(con, tx,
                    "SELECT Status, RowVer FROM dbo.t_assignment WITH (UPDLOCK) WHERE AssignmentId = @Id;",
                    r => new { Status = r.GetString(0), RowVer = (byte[])r[1] }, ("@Id", a.AssignmentId))
                    ?? throw new BusinessException("対象の手配が見つかりません。");

                if (cur.Status == Codes.AsgDone)
                    throw new BusinessException("完了した手配は変更できません。");

                if (a.RowVer is not null && !cur.RowVer.SequenceEqual(a.RowVer))
                    throw new BusinessException("他の利用者がこの手配を更新しました。画面を再表示してからやり直してください。");

                Database.Execute(con, tx, @"
UPDATE dbo.t_assignment
SET TargetType = @Type, TargetId = @TargetId, EmployeeId = @Employee, RoleName = @Role,
    StartDate = @Start, EndDate = @End, AllocationRate = @Rate, PlannedHours = @Hours,
    Status = @Status, Remarks = @Remarks,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE AssignmentId = @Id;",
                    ps.Concat(new (string, object?)[] { ("@Id", a.AssignmentId) }).ToArray());

                AuditService.Log(con, tx, actor, "ASSIGNMENT_UPDATED", "ASSIGNMENT",
                    a.AssignmentId.ToString(), $"{a.TargetTypeName} {a.PeriodText}");
            }

            return a.AssignmentId;
        });
    }

    /// <summary>保存前の検証。重複の注意は含めるが、保存は止めない。</summary>
    public List<ValidationIssue> ValidateForSave(Assignment a)
    {
        var maxRate = MaxRate();
        var overlap = a.EmployeeId > 0
            ? MaxOverlapRate(a.EmployeeId, a.StartDate, a.EndDate,
                a.AssignmentId == 0 ? null : a.AssignmentId)
            : 0;

        return Validate(a, maxRate, overlap);
    }

    /// <summary>手配を確定する。</summary>
    public void Confirm(User actor, int assignmentId) => ChangeStatus(actor, assignmentId, Codes.AsgConfirmed);

    /// <summary>手配を完了にする。</summary>
    public void Complete(User actor, int assignmentId) => ChangeStatus(actor, assignmentId, Codes.AsgDone);

    /// <summary>手配を取り消す。記録は残す。</summary>
    public void Cancel(User actor, int assignmentId) => ChangeStatus(actor, assignmentId, Codes.AsgCanceled);

    private void ChangeStatus(User actor, int assignmentId, string status)
    {
        _db.InTransaction((con, tx) =>
        {
            var cur = Database.QueryFirst(con, tx,
                "SELECT Status FROM dbo.t_assignment WITH (UPDLOCK) WHERE AssignmentId = @Id;",
                r => r.GetString(0), ("@Id", assignmentId))
                ?? throw new BusinessException("対象の手配が見つかりません。");

            if (cur == status)
                throw new BusinessException($"この手配は既に{Codes.AssignStatusName(status)}です。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_assignment
SET Status = @Status, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE AssignmentId = @Id;",
                ("@Id", assignmentId), ("@Status", status), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "ASSIGNMENT_STATUS", "ASSIGNMENT", assignmentId.ToString(),
                $"{Codes.AssignStatusName(cur)} → {Codes.AssignStatusName(status)}");
        });
    }

    public void Delete(User actor, int assignmentId)
    {
        _db.InTransaction((con, tx) =>
        {
            var cur = Database.QueryFirst(con, tx,
                "SELECT Status FROM dbo.t_assignment WITH (UPDLOCK) WHERE AssignmentId = @Id;",
                r => r.GetString(0), ("@Id", assignmentId))
                ?? throw new BusinessException("対象の手配が見つかりません。");

            if (cur == Codes.AsgDone)
                throw new BusinessException("完了した手配は削除できません。記録として残してください。");

            Database.Execute(con, tx, "DELETE FROM dbo.t_assignment WHERE AssignmentId = @Id;",
                ("@Id", assignmentId));

            AuditService.Log(con, tx, actor, "ASSIGNMENT_DELETED", "ASSIGNMENT", assignmentId.ToString(), "");
        });
    }

    /// <summary>手配先が実在するかを確かめる。存在しない ID を握らせない。</summary>
    private static void RequireTargetExists(SqlConnection con, SqlTransaction tx, Assignment a)
    {
        var sql = a.TargetType switch
        {
            Codes.AsgProject => "SELECT COUNT(*) FROM dbo.m_project WHERE ProjectId = @Id;",
            Codes.AsgLot => "SELECT COUNT(*) FROM dbo.t_lot WHERE LotId = @Id;",
            Codes.AsgTask => "SELECT COUNT(*) FROM dbo.t_task WHERE TaskId = @Id;",
            _ => throw new BusinessException("手配の対象の種別が正しくありません。"),
        };

        if (Convert.ToInt32(Database.Scalar(con, tx, sql, ("@Id", a.TargetId))) == 0)
            throw new BusinessException($"手配の対象の{Codes.AssignTargetName(a.TargetType)}が見つかりません。");
    }

    /// <summary>1 人が同じ日に手配される稼働率の上限(%)。</summary>
    public int MaxRate()
    {
        var v = new MasterService(_db, _audit).GetConfig(Codes.CfgAssignMaxRate, "100");
        return int.TryParse(v, out var i) && i > 0 ? i : 100;
    }
}
