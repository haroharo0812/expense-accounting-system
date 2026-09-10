using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 作業依頼。
///
/// 「誰に何をいつまでに」を登録し、担当者が状態と進捗を更新していく。
/// 承認をもらう申請 (汎用申請) とは目的が違い、日々の作業を割り当てて追いかけるためのもの。
///
///   新規 → 担当割当 → 対応中 → 確認待ち → 完了 → 終了
///
/// 状態・進捗・担当者を変えるたびに履歴を残すので、後から経緯をたどれる。
/// </summary>
public sealed class TaskService
{
    private readonly Database _db;
    private readonly AuditService _audit;

    public TaskService(Database db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    /*================================================================
     * 参照
     *==============================================================*/

    private const string Select = @"
SELECT t.TaskId, t.TaskNo, t.Title, t.Description, t.TaskType, t.Priority, t.Status, t.ProgressRate,
       t.RequesterUserId, ru.UserName AS RequesterName,
       t.AssigneeUserId, au.UserName AS AssigneeName,
       t.DeptCode, d.DeptName, t.ParentTaskId, pt.TaskNo AS ParentTaskNo,
       t.StartDate, t.DueDate, t.DoneDate, t.EstimatedHours, t.ActualHours,
       t.RelatedType, t.RelatedId,
       t.CreatedAt, t.CreatedByUserId, t.UpdatedAt, t.UpdatedByUserId, t.RowVer
FROM dbo.t_task t
INNER JOIN dbo.m_user ru ON ru.UserId = t.RequesterUserId
LEFT JOIN dbo.m_user au ON au.UserId = t.AssigneeUserId
LEFT JOIN dbo.m_department d ON d.DeptCode = t.DeptCode
LEFT JOIN dbo.t_task pt ON pt.TaskId = t.ParentTaskId";

    private static WorkTask Map(SqlDataReader r) => new()
    {
        TaskId = Database.GetInt(r, "TaskId"),
        TaskNo = Database.GetString(r, "TaskNo"),
        Title = Database.GetString(r, "Title"),
        Description = Database.GetStringOrNull(r, "Description"),
        TaskType = Database.GetString(r, "TaskType"),
        Priority = Database.GetString(r, "Priority"),
        Status = Database.GetString(r, "Status"),
        ProgressRate = Database.GetInt(r, "ProgressRate"),
        RequesterUserId = Database.GetInt(r, "RequesterUserId"),
        RequesterName = Database.GetStringOrNull(r, "RequesterName"),
        AssigneeUserId = Database.GetIntOrNull(r, "AssigneeUserId"),
        AssigneeName = Database.GetStringOrNull(r, "AssigneeName"),
        DeptCode = Database.GetStringOrNull(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        ParentTaskId = Database.GetIntOrNull(r, "ParentTaskId"),
        ParentTaskNo = Database.GetStringOrNull(r, "ParentTaskNo"),
        StartDate = Database.GetDateOrNull(r, "StartDate"),
        DueDate = Database.GetDateOrNull(r, "DueDate"),
        DoneDate = Database.GetDateOrNull(r, "DoneDate"),
        EstimatedHours = Database.GetDecimal(r, "EstimatedHours"),
        ActualHours = Database.GetDecimal(r, "ActualHours"),
        RelatedType = Database.GetStringOrNull(r, "RelatedType"),
        RelatedId = Database.GetIntOrNull(r, "RelatedId"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    public WorkTask? Get(int taskId, bool withDetails = true)
    {
        var t = _db.QueryFirst(Select + " WHERE t.TaskId = @Id;", Map, ("@Id", taskId));
        if (t is null) return null;

        if (withDetails)
        {
            t.Comments = ListComments(taskId);
            t.Watchers = _db.Query("SELECT UserId FROM dbo.t_task_watcher WHERE TaskId = @Id;",
                r => r.GetInt32(0), ("@Id", taskId));
            t.RelatedName = ResolveRelatedName(t.RelatedType, t.RelatedId);
        }

        return t;
    }

    public List<WorkTask> Search(TaskFilter f) => _db.Query(Select + @"
WHERE (@Status IS NULL OR t.Status = @Status)
  AND (@Priority IS NULL OR t.Priority = @Priority)
  AND (@Assignee IS NULL OR t.AssigneeUserId = @Assignee)
  AND (@Requester IS NULL OR t.RequesterUserId = @Requester)
  AND (@Dept IS NULL OR t.DeptCode = @Dept)
  AND (@RelatedType IS NULL OR (t.RelatedType = @RelatedType AND t.RelatedId = @RelatedId))
  AND (@OpenOnly = 0 OR t.Status NOT IN (N'DONE', N'CLOSED', N'CANCELED'))
  AND (@OverdueOnly = 0 OR (t.DueDate < CAST(SYSDATETIME() AS DATE)
                            AND t.Status NOT IN (N'DONE', N'CLOSED', N'CANCELED')))
  AND (@Keyword IS NULL OR t.Title LIKE @Keyword OR t.TaskNo LIKE @Keyword OR t.Description LIKE @Keyword)
ORDER BY CASE t.Priority WHEN N'URGENT' THEN 0 WHEN N'HIGH' THEN 1 WHEN N'NORMAL' THEN 2 ELSE 3 END,
         CASE WHEN t.DueDate IS NULL THEN 1 ELSE 0 END, t.DueDate, t.TaskId DESC;",
        Map,
        ("@Status", f.Status), ("@Priority", f.Priority), ("@Assignee", f.AssigneeUserId),
        ("@Requester", f.RequesterUserId), ("@Dept", f.DeptCode),
        ("@RelatedType", f.RelatedType), ("@RelatedId", f.RelatedId),
        ("@OpenOnly", f.OpenOnly), ("@OverdueOnly", f.OverdueOnly),
        ("@Keyword", string.IsNullOrWhiteSpace(f.Keyword) ? null : $"%{f.Keyword.Trim()}%"));

    public List<TaskComment> ListComments(int taskId) => _db.Query(@"
SELECT c.TaskCommentId, c.TaskId, c.Comment, c.StatusBefore, c.StatusAfter,
       c.ProgressBefore, c.ProgressAfter, c.AssigneeBefore, bu.UserName AS AssigneeBeforeName,
       c.AssigneeAfter, au.UserName AS AssigneeAfterName, c.SpentHours,
       c.CreatedAt, c.CreatedByUserId, u.UserName AS CreatedByName
FROM dbo.t_task_comment c
INNER JOIN dbo.m_user u ON u.UserId = c.CreatedByUserId
LEFT JOIN dbo.m_user bu ON bu.UserId = c.AssigneeBefore
LEFT JOIN dbo.m_user au ON au.UserId = c.AssigneeAfter
WHERE c.TaskId = @Id
ORDER BY c.CreatedAt, c.TaskCommentId;",
        r => new TaskComment
        {
            TaskCommentId = Database.GetInt(r, "TaskCommentId"),
            TaskId = Database.GetInt(r, "TaskId"),
            Comment = Database.GetStringOrNull(r, "Comment"),
            StatusBefore = Database.GetStringOrNull(r, "StatusBefore"),
            StatusAfter = Database.GetStringOrNull(r, "StatusAfter"),
            ProgressBefore = Database.GetIntOrNull(r, "ProgressBefore"),
            ProgressAfter = Database.GetIntOrNull(r, "ProgressAfter"),
            AssigneeBefore = Database.GetIntOrNull(r, "AssigneeBefore"),
            AssigneeBeforeName = Database.GetStringOrNull(r, "AssigneeBeforeName"),
            AssigneeAfter = Database.GetIntOrNull(r, "AssigneeAfter"),
            AssigneeAfterName = Database.GetStringOrNull(r, "AssigneeAfterName"),
            SpentHours = Database.GetDecimal(r, "SpentHours"),
            CreatedAt = Database.GetDate(r, "CreatedAt"),
            CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
            CreatedByName = Database.GetStringOrNull(r, "CreatedByName"),
        }, ("@Id", taskId));

    /// <summary>自分が担当している未完了の作業 (ダッシュボード用)。</summary>
    public List<WorkTask> MyOpenTasks(User user) =>
        Search(new TaskFilter { AssigneeUserId = user.UserId, OpenOnly = true });

    /// <summary>担当者ごとの未完了件数 (負荷の目安)。</summary>
    public List<(string UserName, int Open, int Overdue)> WorkloadSummary() => _db.Query(@"
SELECT u.UserName,
       COUNT(*) AS OpenCount,
       SUM(CASE WHEN t.DueDate < CAST(SYSDATETIME() AS DATE) THEN 1 ELSE 0 END) AS OverdueCount
FROM dbo.t_task t
INNER JOIN dbo.m_user u ON u.UserId = t.AssigneeUserId
WHERE t.Status NOT IN (N'DONE', N'CLOSED', N'CANCELED')
GROUP BY u.UserName
ORDER BY COUNT(*) DESC;",
        r => (r.GetString(0), r.GetInt32(1), r.GetInt32(2)));

    /*================================================================
     * 登録・更新
     *==============================================================*/

    public List<ValidationIssue> Validate(WorkTask t)
    {
        var issues = new List<ValidationIssue>();

        if (string.IsNullOrWhiteSpace(t.Title))
            issues.Add(new ValidationIssue(true, "件名", "件名を入力してください。"));

        if (t.ProgressRate is < 0 or > 100)
            issues.Add(new ValidationIssue(true, "進捗", "進捗は 0〜100% の範囲で入力してください。"));

        if (t.EstimatedHours < 0 || t.ActualHours < 0)
            issues.Add(new ValidationIssue(true, "工数", "工数に負の値は入力できません。"));

        if (t.StartDate is { } sd && t.DueDate is { } dd && dd < sd)
            issues.Add(new ValidationIssue(true, "期限", "期限は開始日以降にしてください。"));

        if (t.Status != Codes.WorkNew && t.AssigneeUserId is null)
            issues.Add(new ValidationIssue(true, "担当者", "担当者を決めてから状態を進めてください。"));

        if (t.Status == Codes.WorkDone && t.ProgressRate != 100)
            issues.Add(new ValidationIssue(false, "進捗", "完了にしますが進捗が 100% ではありません。"));

        if (t.IsOverdue)
            issues.Add(new ValidationIssue(false, "期限", $"期限 {t.DueText} を過ぎています。"));

        if (t.IsOverEstimate)
            issues.Add(new ValidationIssue(false, "工数",
                $"実績 {t.ActualHours:0.##}h が見積 {t.EstimatedHours:0.##}h を超えています。"));

        return issues;
    }

    /// <summary>
    /// 作業依頼を登録・更新する。
    /// 状態・進捗・担当者が変わった場合は、その差分を履歴に残す。
    /// </summary>
    public int Save(User actor, WorkTask t, string? comment = null, decimal spentHours = 0m)
    {
        var errors = Validate(t).Where(i => i.IsError).ToList();
        if (errors.Count > 0)
            throw new BusinessException(string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}")));

        return _db.InTransaction((con, tx) =>
        {
            string? statusBefore = null;
            int? progressBefore = null;
            int? assigneeBefore = null;

            var ps = new (string, object?)[]
            {
                ("@Title", t.Title), ("@Desc", t.Description), ("@Type", t.TaskType),
                ("@Priority", t.Priority), ("@Status", t.Status), ("@Progress", t.ProgressRate),
                ("@Requester", t.RequesterUserId), ("@Assignee", t.AssigneeUserId),
                ("@Dept", NullIfBlank(t.DeptCode)), ("@Parent", t.ParentTaskId),
                ("@Start", t.StartDate?.Date), ("@Due", t.DueDate?.Date), ("@Done", t.DoneDate?.Date),
                ("@Est", t.EstimatedHours), ("@Act", t.ActualHours),
                ("@RelType", NullIfBlank(t.RelatedType)), ("@RelId", t.RelatedId),
                ("@User", actor.UserId),
            };

            if (t.TaskId == 0)
            {
                t.TaskNo = NumberGenerator.NextTaskNo(con, tx, DateTime.Today);

                var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_task
 (TaskNo, Title, Description, TaskType, Priority, Status, ProgressRate,
  RequesterUserId, AssigneeUserId, DeptCode, ParentTaskId, StartDate, DueDate, DoneDate,
  EstimatedHours, ActualHours, RelatedType, RelatedId, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.TaskId
VALUES (@No, @Title, @Desc, @Type, @Priority, @Status, @Progress,
        @Requester, @Assignee, @Dept, @Parent, @Start, @Due, @Done,
        @Est, @Act, @RelType, @RelId, @User, @User);",
                    ps.Concat(new (string, object?)[] { ("@No", t.TaskNo) }).ToArray());

                t.TaskId = Convert.ToInt32(id);

                AuditService.Log(con, tx, actor, "TASK_CREATED", "TASK", t.TaskId.ToString(),
                    $"{t.TaskNo} {t.Title} (担当 {t.AssigneeName ?? "未割当"})");
            }
            else
            {
                var cur = Database.QueryFirst(con, tx, @"
SELECT Status, ProgressRate, AssigneeUserId, RowVer
FROM dbo.t_task WITH (UPDLOCK) WHERE TaskId = @Id;",
                    r => new
                    {
                        Status = r.GetString(0),
                        Progress = r.GetInt32(1),
                        Assignee = r.IsDBNull(2) ? (int?)null : r.GetInt32(2),
                        RowVer = (byte[])r[3],
                    }, ("@Id", t.TaskId))
                    ?? throw new BusinessException("対象の作業依頼が見つかりません。");

                if (t.RowVer is not null && !cur.RowVer.SequenceEqual(t.RowVer))
                    throw new BusinessException("他の利用者がこの作業依頼を更新しました。画面を再表示してからやり直してください。");

                statusBefore = cur.Status;
                progressBefore = cur.Progress;
                assigneeBefore = cur.Assignee;

                Database.Execute(con, tx, @"
UPDATE dbo.t_task
SET Title = @Title, Description = @Desc, TaskType = @Type, Priority = @Priority,
    Status = @Status, ProgressRate = @Progress, AssigneeUserId = @Assignee, DeptCode = @Dept,
    ParentTaskId = @Parent, StartDate = @Start, DueDate = @Due, DoneDate = @Done,
    EstimatedHours = @Est, ActualHours = @Act, RelatedType = @RelType, RelatedId = @RelId,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE TaskId = @Id;",
                    ps.Concat(new (string, object?)[] { ("@Id", t.TaskId) }).ToArray());

                AuditService.Log(con, tx, actor, "TASK_UPDATED", "TASK", t.TaskId.ToString(),
                    $"{t.TaskNo} {t.Title}");
            }

            // 変更かコメントがあれば履歴に残す
            var changed = statusBefore != t.Status || progressBefore != t.ProgressRate
                || assigneeBefore != t.AssigneeUserId;

            if (changed || !string.IsNullOrWhiteSpace(comment) || spentHours > 0m)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_task_comment
 (TaskId, Comment, StatusBefore, StatusAfter, ProgressBefore, ProgressAfter,
  AssigneeBefore, AssigneeAfter, SpentHours, CreatedByUserId)
VALUES (@Id, @Comment, @SB, @SA, @PB, @PA, @AB, @AA, @Hours, @User);",
                    ("@Id", t.TaskId), ("@Comment", NullIfBlank(comment)),
                    ("@SB", statusBefore), ("@SA", t.Status),
                    ("@PB", progressBefore), ("@PA", t.ProgressRate),
                    ("@AB", assigneeBefore), ("@AA", t.AssigneeUserId),
                    ("@Hours", spentHours), ("@User", actor.UserId));
            }

            if (spentHours > 0m)
            {
                Database.Execute(con, tx,
                    "UPDATE dbo.t_task SET ActualHours = ActualHours + @Hours WHERE TaskId = @Id;",
                    ("@Id", t.TaskId), ("@Hours", spentHours));
            }

            // 担当者は自動的にウォッチャーにする (経過が追えるように)
            if (t.AssigneeUserId is { } assignee)
            {
                Database.Execute(con, tx, @"
MERGE dbo.t_task_watcher WITH (HOLDLOCK) AS w
USING (SELECT @Id AS TaskId, @User AS UserId) AS s
    ON w.TaskId = s.TaskId AND w.UserId = s.UserId
WHEN NOT MATCHED THEN INSERT (TaskId, UserId) VALUES (@Id, @User);",
                    ("@Id", t.TaskId), ("@User", assignee));
            }

            return t.TaskId;
        });
    }

    /// <summary>
    /// 担当者を割り当てる。状態が「新規」なら「担当割当」に進める。
    /// </summary>
    public void Assign(User actor, int taskId, int assigneeUserId, string? comment)
    {
        var task = Get(taskId, withDetails: false)
            ?? throw new BusinessException("対象の作業依頼が見つかりません。");

        if (!task.IsEditable)
            throw new BusinessException("取り消した作業依頼は変更できません。");

        task.AssigneeUserId = assigneeUserId;
        if (task.Status == Codes.WorkNew) task.Status = Codes.WorkAssigned;

        Save(actor, task, comment);
    }

    /// <summary>
    /// 進捗と状態を更新する。作業時間を足すこともできる。
    /// 完了にすると進捗を 100% にし、完了日を入れる。
    /// </summary>
    public void UpdateProgress(User actor, int taskId, string status, int progressRate,
        decimal spentHours, string? comment)
    {
        var task = Get(taskId, withDetails: false)
            ?? throw new BusinessException("対象の作業依頼が見つかりません。");

        if (!task.IsEditable)
            throw new BusinessException("取り消した作業依頼は変更できません。");

        task.Status = status;
        task.ProgressRate = progressRate;

        if (status is Codes.WorkDone or Codes.WorkClosed)
        {
            task.ProgressRate = 100;
            task.DoneDate ??= DateTime.Today;
        }
        else if (status == Codes.WorkInProgress && task.StartDate is null)
        {
            task.StartDate = DateTime.Today;
        }

        Save(actor, task, comment, spentHours);
    }

    /// <summary>コメントだけを追加する。</summary>
    public void AddComment(User actor, int taskId, string comment, decimal spentHours)
    {
        if (string.IsNullOrWhiteSpace(comment) && spentHours <= 0m)
            throw new BusinessException("コメントか作業時間を入力してください。");

        _db.InTransaction((con, tx) =>
        {
            var exists = Database.Scalar(con, tx,
                "SELECT 1 FROM dbo.t_task WHERE TaskId = @Id;", ("@Id", taskId));
            if (exists is null) throw new BusinessException("対象の作業依頼が見つかりません。");

            Database.Execute(con, tx, @"
INSERT INTO dbo.t_task_comment (TaskId, Comment, SpentHours, CreatedByUserId)
VALUES (@Id, @Comment, @Hours, @User);",
                ("@Id", taskId), ("@Comment", NullIfBlank(comment)),
                ("@Hours", spentHours), ("@User", actor.UserId));

            if (spentHours > 0m)
            {
                Database.Execute(con, tx,
                    "UPDATE dbo.t_task SET ActualHours = ActualHours + @Hours WHERE TaskId = @Id;",
                    ("@Id", taskId), ("@Hours", spentHours));
            }
        });
    }

    public void Cancel(User actor, int taskId, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("取り消す理由を入力してください。");

        var task = Get(taskId, withDetails: false)
            ?? throw new BusinessException("対象の作業依頼が見つかりません。");

        task.Status = Codes.WorkCanceled;
        Save(actor, task, $"取消 : {reason.Trim()}");
    }

    public void Delete(User actor, int taskId)
    {
        _db.InTransaction((con, tx) =>
        {
            var task = Database.QueryFirst(con, tx,
                "SELECT TaskNo, Status FROM dbo.t_task WITH (UPDLOCK) WHERE TaskId = @Id;",
                r => new { No = r.GetString(0), Status = r.GetString(1) }, ("@Id", taskId))
                ?? throw new BusinessException("対象の作業依頼が見つかりません。");

            var children = Convert.ToInt32(Database.Scalar(con, tx,
                "SELECT COUNT(*) FROM dbo.t_task WHERE ParentTaskId = @Id;", ("@Id", taskId)));

            if (children > 0)
                throw new BusinessException($"子の作業依頼が {children} 件あります。先にそちらを削除してください。");

            Database.Execute(con, tx, "DELETE FROM dbo.t_task WHERE TaskId = @Id;", ("@Id", taskId));
            AuditService.Log(con, tx, actor, "TASK_DELETED", "TASK", taskId.ToString(), task.No);
        });
    }

    /*================================================================
     * 補助
     *==============================================================*/

    /// <summary>関連する伝票の表示名。</summary>
    private string? ResolveRelatedName(string? relatedType, int? relatedId)
    {
        if (relatedType is null || relatedId is null) return null;

        return relatedType.ToUpperInvariant() switch
        {
            "PROJECT" => _db.QueryFirst(
                "SELECT ProjectCode + N' ' + ProjectName FROM dbo.m_project WHERE ProjectId = @Id;",
                r => r.GetString(0), ("@Id", relatedId.Value)),
            "REQUEST" => _db.QueryFirst(
                "SELECT RequestNo + N' ' + Title FROM dbo.t_general_request WHERE RequestId = @Id;",
                r => r.GetString(0), ("@Id", relatedId.Value)),
            "ORDER" => _db.QueryFirst(
                "SELECT OrderNo + N' ' + Title FROM dbo.t_purchase_order WHERE PurchaseOrderId = @Id;",
                r => r.GetString(0), ("@Id", relatedId.Value)),
            "INVOICE" => _db.QueryFirst(
                "SELECT InvoiceNo + N' ' + Title FROM dbo.t_invoice WHERE InvoiceId = @Id;",
                r => r.GetString(0), ("@Id", relatedId.Value)),
            "LOT" => _db.QueryFirst(
                "SELECT LotNo FROM dbo.t_lot WHERE LotId = @Id;",
                r => r.GetString(0), ("@Id", relatedId.Value)),
            _ => null,
        };
    }

    private static object? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /// <summary>新規作成用の作業依頼 (既定値入り)。</summary>
    public static WorkTask CreateNew(User actor) => new()
    {
        RequesterUserId = actor.UserId,
        RequesterName = actor.UserName,
        DeptCode = actor.DeptCode,
        Priority = Codes.PrioNormal,
        Status = Codes.WorkNew,
        StartDate = DateTime.Today,
        DueDate = DateTime.Today.AddDays(7),
        TaskType = "REQUEST",
    };
}
