using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 稟議・購買・出張・押印・休暇などの汎用申請ワークフロー。
/// 入力項目は申請種別マスタで定義し、承認ルートは m_approval_rule の RuleGroup で切り替える。
/// </summary>
public sealed class GeneralRequestService
{
    private readonly Database _db;
    private readonly AuditService _audit;

    public GeneralRequestService(Database db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    /*================================================================
     * 申請種別マスタ
     *==============================================================*/

    private static RequestType MapType(SqlDataReader r) => new()
    {
        RequestTypeCode = Database.GetString(r, "RequestTypeCode"),
        TypeName = Database.GetString(r, "TypeName"),
        Description = Database.GetStringOrNull(r, "Description"),
        NumberPrefix = Database.GetString(r, "NumberPrefix"),
        HasAmount = Database.GetBool(r, "HasAmount"),
        AmountLabel = Database.GetStringOrNull(r, "AmountLabel"),
        RuleGroup = Database.GetString(r, "RuleGroup"),
        BodyLabel = Database.GetStringOrNull(r, "BodyLabel"),
        DisplayOrder = Database.GetInt(r, "DisplayOrder"),
        IsActive = Database.GetBool(r, "IsActive"),
    };

    private const string TypeSelect = @"
SELECT RequestTypeCode, TypeName, Description, NumberPrefix, HasAmount, AmountLabel,
       RuleGroup, BodyLabel, DisplayOrder, IsActive
FROM dbo.m_request_type";

    public List<RequestType> ListTypes(bool activeOnly = true, bool withFields = false)
    {
        var types = _db.Query(TypeSelect + @"
WHERE (@ActiveOnly = 0 OR IsActive = 1)
ORDER BY DisplayOrder, RequestTypeCode;", MapType, ("@ActiveOnly", activeOnly));

        if (withFields)
        {
            var fields = ListAllFields();
            foreach (var t in types)
                t.Fields = fields.Where(f => f.RequestTypeCode == t.RequestTypeCode).ToList();
        }
        return types;
    }

    public RequestType? GetType(string code, bool withFields = true)
    {
        var t = _db.QueryFirst(TypeSelect + " WHERE RequestTypeCode = @C;", MapType, ("@C", code));
        if (t is null) return null;
        if (withFields) t.Fields = ListFields(code);
        return t;
    }

    private static RequestField MapField(SqlDataReader r) => new()
    {
        RequestTypeCode = Database.GetString(r, "RequestTypeCode"),
        FieldNo = Database.GetInt(r, "FieldNo"),
        FieldName = Database.GetString(r, "FieldName"),
        FieldType = Database.GetString(r, "FieldType"),
        IsRequired = Database.GetBool(r, "IsRequired"),
        Choices = Database.GetStringOrNull(r, "Choices"),
        HintText = Database.GetStringOrNull(r, "HintText"),
        DisplayOrder = Database.GetInt(r, "DisplayOrder"),
    };

    private const string FieldSelect = @"
SELECT RequestTypeCode, FieldNo, FieldName, FieldType, IsRequired, Choices, HintText, DisplayOrder
FROM dbo.m_request_field";

    public List<RequestField> ListFields(string requestTypeCode)
        => _db.Query(FieldSelect + " WHERE RequestTypeCode = @C ORDER BY DisplayOrder, FieldNo;",
            MapField, ("@C", requestTypeCode));

    public List<RequestField> ListAllFields()
        => _db.Query(FieldSelect + " ORDER BY RequestTypeCode, DisplayOrder, FieldNo;", MapField);

    /*================================================================
     * 申請の参照
     *==============================================================*/

    private const string RequestSelect = @"
SELECT r.RequestId, r.RequestNo, r.RequestTypeCode, t.TypeName, r.ApplicantUserId,
       u.UserName AS ApplicantName, r.DeptCode, d.DeptName, r.RequestDate, r.Title,
       r.Amount, r.Body, r.Status, r.CurrentStepNo, r.SubmittedAt, r.CompletedAt, r.Remarks,
       r.CreatedAt, r.CreatedByUserId, r.UpdatedAt, r.UpdatedByUserId, r.RowVer
FROM dbo.t_general_request r
INNER JOIN dbo.m_request_type t ON t.RequestTypeCode = r.RequestTypeCode
INNER JOIN dbo.m_user u ON u.UserId = r.ApplicantUserId
INNER JOIN dbo.m_department d ON d.DeptCode = r.DeptCode";

    private static GeneralRequest MapRequest(SqlDataReader r) => new()
    {
        RequestId = Database.GetInt(r, "RequestId"),
        RequestNo = Database.GetString(r, "RequestNo"),
        RequestTypeCode = Database.GetString(r, "RequestTypeCode"),
        TypeName = Database.GetStringOrNull(r, "TypeName"),
        ApplicantUserId = Database.GetInt(r, "ApplicantUserId"),
        ApplicantName = Database.GetStringOrNull(r, "ApplicantName"),
        DeptCode = Database.GetString(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        RequestDate = Database.GetDate(r, "RequestDate"),
        Title = Database.GetString(r, "Title"),
        Amount = Database.GetDecimal(r, "Amount"),
        Body = Database.GetStringOrNull(r, "Body"),
        Status = Database.GetString(r, "Status"),
        CurrentStepNo = Database.GetInt(r, "CurrentStepNo"),
        SubmittedAt = Database.GetDateOrNull(r, "SubmittedAt"),
        CompletedAt = Database.GetDateOrNull(r, "CompletedAt"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    private const string TaskSelect = @"
SELECT t.TaskId, t.RequestId, t.StepNo, t.StepName, t.ApproverType, t.ApproverRole,
       t.ApproverUserId, au.UserName AS ApproverName, t.Status, t.ActedByUserId,
       cu.UserName AS ActedByName, t.ActedAt, t.Comment
FROM dbo.t_general_approval_task t
LEFT JOIN dbo.m_user au ON au.UserId = t.ApproverUserId
LEFT JOIN dbo.m_user cu ON cu.UserId = t.ActedByUserId";

    private static ApprovalTask MapTask(SqlDataReader r) => new()
    {
        TaskId = Database.GetInt(r, "TaskId"),
        RequestId = Database.GetInt(r, "RequestId"),
        StepNo = Database.GetInt(r, "StepNo"),
        StepName = Database.GetString(r, "StepName"),
        ApproverType = Database.GetString(r, "ApproverType"),
        ApproverRole = Database.GetStringOrNull(r, "ApproverRole"),
        ApproverUserId = Database.GetIntOrNull(r, "ApproverUserId"),
        ApproverName = Database.GetStringOrNull(r, "ApproverName"),
        Status = Database.GetString(r, "Status"),
        ActedByUserId = Database.GetIntOrNull(r, "ActedByUserId"),
        ActedByName = Database.GetStringOrNull(r, "ActedByName"),
        ActedAt = Database.GetDateOrNull(r, "ActedAt"),
        Comment = Database.GetStringOrNull(r, "Comment"),
    };

    public GeneralRequest? Get(int requestId)
    {
        var req = _db.QueryFirst(RequestSelect + " WHERE r.RequestId = @Id;", MapRequest, ("@Id", requestId));
        if (req is null) return null;

        req.Tasks = _db.Query(TaskSelect + " WHERE t.RequestId = @Id ORDER BY t.StepNo;", MapTask, ("@Id", requestId));

        foreach (var (fieldNo, value) in _db.Query(
            "SELECT FieldNo, FieldValue FROM dbo.t_general_request_value WHERE RequestId = @Id;",
            r => (r.GetInt32(0), r.IsDBNull(1) ? null : r.GetString(1)), ("@Id", requestId)))
        {
            req.Values[fieldNo] = value;
        }

        return req;
    }

    public List<GeneralRequest> Search(GeneralRequestFilter f)
    {
        return _db.Query(RequestSelect + @"
WHERE (@From IS NULL OR r.RequestDate >= @From)
  AND (@To IS NULL OR r.RequestDate <= @To)
  AND (@Status IS NULL OR r.Status = @Status)
  AND (@Type IS NULL OR r.RequestTypeCode = @Type)
  AND (@Applicant IS NULL OR r.ApplicantUserId = @Applicant)
  AND (@Dept IS NULL OR r.DeptCode = @Dept)
  AND (@Kw IS NULL OR r.Title LIKE @Kw OR r.RequestNo LIKE @Kw OR r.Body LIKE @Kw)
ORDER BY r.RequestId DESC;", MapRequest,
            ("@From", f.From?.Date), ("@To", f.To?.Date),
            ("@Status", string.IsNullOrWhiteSpace(f.Status) ? null : f.Status),
            ("@Type", string.IsNullOrWhiteSpace(f.RequestTypeCode) ? null : f.RequestTypeCode),
            ("@Applicant", f.ApplicantUserId),
            ("@Dept", string.IsNullOrWhiteSpace(f.DeptCode) ? null : f.DeptCode),
            ("@Kw", string.IsNullOrWhiteSpace(f.Keyword) ? null : $"%{f.Keyword}%"));
    }

    public List<ApprovalHistory> GetHistory(int requestId)
    {
        return _db.Query(@"
SELECT h.HistoryId, h.RequestId, h.StepNo, h.ActionCode, h.ActorUserId,
       u.UserName AS ActorName, h.Comment, h.ActedAt
FROM dbo.t_general_approval_history h
INNER JOIN dbo.m_user u ON u.UserId = h.ActorUserId
WHERE h.RequestId = @Id
ORDER BY h.HistoryId;", r => new ApprovalHistory
        {
            HistoryId = Database.GetInt(r, "HistoryId"),
            RequestId = Database.GetInt(r, "RequestId"),
            StepNo = Database.GetInt(r, "StepNo"),
            ActionCode = Database.GetString(r, "ActionCode"),
            ActorUserId = Database.GetInt(r, "ActorUserId"),
            ActorName = Database.GetStringOrNull(r, "ActorName"),
            Comment = Database.GetStringOrNull(r, "Comment"),
            ActedAt = Database.GetDate(r, "ActedAt"),
        }, ("@Id", requestId));
    }

    /// <summary>自分が承認すべき汎用申請の一覧。</summary>
    public List<ApprovalInboxItem> GetApprovalInbox(User user)
    {
        return _db.Query(@"
SELECT r.RequestId, r.RequestNo, r.RequestDate, u.UserName AS ApplicantName,
       d.DeptName, t.TypeName + N' : ' + r.Title AS Title, r.Amount, k.StepNo, k.StepName, r.SubmittedAt
FROM dbo.t_general_approval_task k
INNER JOIN dbo.t_general_request r ON r.RequestId = k.RequestId
INNER JOIN dbo.m_request_type t ON t.RequestTypeCode = r.RequestTypeCode
INNER JOIN dbo.m_user u ON u.UserId = r.ApplicantUserId
INNER JOIN dbo.m_department d ON d.DeptCode = r.DeptCode
WHERE k.Status = @Waiting
  AND r.Status = @Pending
  AND k.StepNo = r.CurrentStepNo
  AND r.ApplicantUserId <> @Me
  AND ( k.ApproverUserId = @Me
     OR (k.ApproverType = @RoleType AND k.ApproverRole = @MyRole) )
ORDER BY r.SubmittedAt;", r => new ApprovalInboxItem
        {
            RequestId = Database.GetInt(r, "RequestId"),
            RequestNo = Database.GetString(r, "RequestNo"),
            RequestDate = Database.GetDate(r, "RequestDate"),
            ApplicantName = Database.GetString(r, "ApplicantName"),
            DeptName = Database.GetString(r, "DeptName"),
            Title = Database.GetString(r, "Title"),
            TotalAmount = Database.GetDecimal(r, "Amount"),
            StepNo = Database.GetInt(r, "StepNo"),
            StepName = Database.GetString(r, "StepName"),
            SubmittedAt = Database.GetDateOrNull(r, "SubmittedAt"),
        },
        ("@Waiting", Codes.TaskWaiting), ("@Pending", Codes.ReqPending),
        ("@Me", user.UserId), ("@RoleType", Codes.ApproverRole), ("@MyRole", user.RoleCode));
    }

    /*================================================================
     * 入力チェック
     *==============================================================*/

    public List<ValidationIssue> Validate(GeneralRequest req, RequestType type)
    {
        var issues = new List<ValidationIssue>();

        if (string.IsNullOrWhiteSpace(req.Title))
            issues.Add(new ValidationIssue(true, "件名", "件名を入力してください。"));

        if (type.HasAmount && req.Amount <= 0)
            issues.Add(new ValidationIssue(false, type.AmountCaption, $"{type.AmountCaption}が 0 円です。金額が不要な申請でなければ入力してください。"));

        if (req.RequestDate > DateTime.Today)
            issues.Add(new ValidationIssue(true, "申請日", "申請日が未来日です。"));

        foreach (var field in type.Fields.OrderBy(f => f.DisplayOrder))
        {
            req.Values.TryGetValue(field.FieldNo, out var value);
            var text = value?.Trim() ?? "";

            if (field.IsRequired && text.Length == 0)
            {
                issues.Add(new ValidationIssue(true, field.FieldName, "入力してください。"));
                continue;
            }
            if (text.Length == 0) continue;

            switch (field.FieldType)
            {
                case FieldTypes.Date when !DateTime.TryParse(text, out _):
                    issues.Add(new ValidationIssue(true, field.FieldName, $"日付として認識できません ({text})。"));
                    break;

                case FieldTypes.Number or FieldTypes.Amount when !decimal.TryParse(text.Replace(",", ""), out _):
                    issues.Add(new ValidationIssue(true, field.FieldName, $"数値として認識できません ({text})。"));
                    break;

                case FieldTypes.Choice when field.ChoiceList.Length > 0 && !field.ChoiceList.Contains(text):
                    issues.Add(new ValidationIssue(true, field.FieldName, $"選択肢にない値です ({text})。"));
                    break;
            }
        }

        // 期間の整合 (開始日と終了日を持つ種別)
        var start = FindValue(req, type, "開始日") ?? FindValue(req, type, "出発日");
        var end = FindValue(req, type, "終了日") ?? FindValue(req, type, "帰着日");
        if (DateTime.TryParse(start, out var s) && DateTime.TryParse(end, out var e) && e < s)
            issues.Add(new ValidationIssue(true, "期間", "終了日が開始日より前になっています。"));

        return issues;
    }

    private static string? FindValue(GeneralRequest req, RequestType type, string fieldName)
    {
        var f = type.Fields.FirstOrDefault(x => x.FieldName == fieldName);
        if (f is null) return null;
        return req.Values.TryGetValue(f.FieldNo, out var v) ? v : null;
    }

    /*================================================================
     * 登録・更新・削除
     *==============================================================*/

    public int Save(User actor, GeneralRequest req)
    {
        if (req.RequestId != 0 && !req.IsEditable)
            throw new BusinessException($"ステータスが「{req.StatusName}」の申請は編集できません。");

        if (req.RequestId != 0 && req.ApplicantUserId != actor.UserId && !actor.IsAdmin)
            throw new BusinessException("他の利用者の申請は編集できません。");

        var type = GetType(req.RequestTypeCode)
            ?? throw new BusinessException($"申請種別 '{req.RequestTypeCode}' が存在しません。");

        return _db.InTransaction((con, tx) =>
        {
            if (req.RequestId == 0)
            {
                req.RequestNo = NumberGenerator.NextGeneralNo(con, tx, type.NumberPrefix, req.RequestDate);
                req.Status = Codes.ReqDraft;

                var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_general_request
 (RequestNo, RequestTypeCode, ApplicantUserId, DeptCode, RequestDate, Title, Amount, Body,
  Status, CurrentStepNo, Remarks, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.RequestId
VALUES (@No, @Type, @Applicant, @Dept, @Date, @Title, @Amount, @Body, @Status, 0, @Remarks, @User, @User);",
                    ("@No", req.RequestNo), ("@Type", req.RequestTypeCode), ("@Applicant", req.ApplicantUserId),
                    ("@Dept", req.DeptCode), ("@Date", req.RequestDate.Date), ("@Title", req.Title),
                    ("@Amount", req.Amount), ("@Body", req.Body), ("@Status", req.Status),
                    ("@Remarks", req.Remarks), ("@User", actor.UserId));

                req.RequestId = Convert.ToInt32(id);
                AuditService.Log(con, tx, actor, "GENERAL_CREATED", "GENERAL", req.RequestId.ToString(),
                    $"{req.RequestNo} {type.TypeName}");
            }
            else
            {
                var cur = Database.QueryFirst(con, tx,
                    "SELECT Status, RowVer FROM dbo.t_general_request WITH (UPDLOCK) WHERE RequestId = @Id;",
                    r => new { Status = r.GetString(0), RowVer = (byte[])r[1] }, ("@Id", req.RequestId))
                    ?? throw new BusinessException("対象の申請が見つかりません。");

                if (cur.Status is not (Codes.ReqDraft or Codes.ReqReturned))
                    throw new BusinessException($"ステータスが「{Codes.RequestStatusName(cur.Status)}」に変わっています。画面を再表示してください。");

                if (req.RowVer is not null && !cur.RowVer.SequenceEqual(req.RowVer))
                    throw new BusinessException("他の利用者がこの申請を更新しました。画面を再表示してからやり直してください。");

                Database.Execute(con, tx, @"
UPDATE dbo.t_general_request
SET DeptCode = @Dept, RequestDate = @Date, Title = @Title, Amount = @Amount, Body = @Body,
    Remarks = @Remarks, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Id;",
                    ("@Id", req.RequestId), ("@Dept", req.DeptCode), ("@Date", req.RequestDate.Date),
                    ("@Title", req.Title), ("@Amount", req.Amount), ("@Body", req.Body),
                    ("@Remarks", req.Remarks), ("@User", actor.UserId));

                Database.Execute(con, tx,
                    "DELETE FROM dbo.t_general_request_value WHERE RequestId = @Id;", ("@Id", req.RequestId));

                AuditService.Log(con, tx, actor, "GENERAL_UPDATED", "GENERAL", req.RequestId.ToString(), req.RequestNo);
            }

            foreach (var (fieldNo, value) in req.Values)
            {
                if (string.IsNullOrWhiteSpace(value)) continue;
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_general_request_value (RequestId, FieldNo, FieldValue)
VALUES (@Id, @No, @Value);",
                    ("@Id", req.RequestId), ("@No", fieldNo), ("@Value", value.Trim()));
            }

            // C# 版の不具合を修正: 保存後に RowVer を読み直していなかったため、同じ画面で
            // もう一度保存する (申請に失敗して直してから再保存する) と「他の利用者が更新しました」で止まっていた。
            req.RowVer = Database.QueryFirst(con, tx, "SELECT RowVer FROM dbo.t_general_request WHERE RequestId = @Id;",
                r => (byte[])r[0], ("@Id", req.RequestId));

            return req.RequestId;
        });
    }

    public void Delete(User actor, int requestId)
    {
        _db.InTransaction((con, tx) =>
        {
            var cur = Database.QueryFirst(con, tx,
                "SELECT Status, RequestNo, ApplicantUserId FROM dbo.t_general_request WITH (UPDLOCK) WHERE RequestId = @Id;",
                r => new { Status = r.GetString(0), No = r.GetString(1), Applicant = r.GetInt32(2) }, ("@Id", requestId))
                ?? throw new BusinessException("対象の申請が見つかりません。");

            if (cur.Applicant != actor.UserId && !actor.IsAdmin)
                throw new BusinessException("他の利用者の申請は削除できません。");

            if (cur.Status != Codes.ReqDraft)
                throw new BusinessException("下書きの申請のみ削除できます。申請済みのものは取下げてください。");

            // C# 版の不具合を修正: 下書きを削除しても証憑の登録 (t_evidence) が残り、どの申請にも属さない証憑になっていた。
            // 登録だけを消す (ファイルの実体は消さない。証憑の「登録解除」と同じ)。フォルダをロックした証憑があれば削除しない。
            var locked = Convert.ToInt32(Database.Scalar(con, tx,
                "SELECT COUNT(*) FROM dbo.t_evidence WHERE SourceType = @T AND SourceId = @Id AND IsFolderLocked = 1;",
                ("@T", EvidenceSource.GeneralRequest), ("@Id", requestId)));
            if (locked > 0)
                throw new BusinessException("フォルダをロックした証憑があるため削除できません。先にロックを解除してください。");
            Database.Execute(con, tx, "DELETE FROM dbo.t_evidence WHERE SourceType = @T AND SourceId = @Id;",
                ("@T", EvidenceSource.GeneralRequest), ("@Id", requestId));

            Database.Execute(con, tx, "DELETE FROM dbo.t_general_request WHERE RequestId = @Id;", ("@Id", requestId));
            AuditService.Log(con, tx, actor, "GENERAL_DELETED", "GENERAL", requestId.ToString(), cur.No);
        });
    }

    /*================================================================
     * ワークフロー
     *==============================================================*/

    public void Submit(User actor, int requestId, string? comment = null)
    {
        _db.InTransaction((con, tx) =>
        {
            var req = Database.QueryFirst(con, tx, RequestSelect + " WHERE r.RequestId = @Id;",
                MapRequest, ("@Id", requestId))
                ?? throw new BusinessException("対象の申請が見つかりません。");

            if (req.ApplicantUserId != actor.UserId && !actor.IsAdmin)
                throw new BusinessException("他の利用者の申請は提出できません。");

            if (!req.IsEditable)
                throw new BusinessException($"ステータスが「{req.StatusName}」の申請は提出できません。");

            var type = Database.QueryFirst(con, tx, TypeSelect + " WHERE RequestTypeCode = @C;",
                MapType, ("@C", req.RequestTypeCode))
                ?? throw new BusinessException("申請種別が見つかりません。");

            var steps = ApprovalRouteBuilder.Build(con, tx, type.RuleGroup, req.Amount,
                req.DeptCode, req.DeptName ?? req.DeptCode, req.ApplicantUserId);

            Database.Execute(con, tx, "DELETE FROM dbo.t_general_approval_task WHERE RequestId = @Id;", ("@Id", requestId));

            foreach (var s in steps)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_general_approval_task
 (RequestId, StepNo, StepName, ApproverType, ApproverRole, ApproverUserId, Status, ActedByUserId, ActedAt, Comment)
VALUES (@Req, @Step, @Name, @Type, @Role, @User, @Status, @ActedBy, @ActedAt, @Comment);",
                    ("@Req", requestId), ("@Step", s.StepNo), ("@Name", s.StepName),
                    ("@Type", s.ApproverType), ("@Role", s.ApproverRole), ("@User", s.ApproverUserId),
                    ("@Status", s.Status), ("@ActedBy", s.ActedByUserId), ("@ActedAt", s.ActedAt),
                    ("@Comment", s.Comment));
            }

            var firstWaiting = steps.FirstOrDefault(s => s.Status == Codes.TaskWaiting);

            if (firstWaiting is null)
            {
                Database.Execute(con, tx, @"
UPDATE dbo.t_general_request
SET Status = @Status, CurrentStepNo = 0, SubmittedAt = SYSDATETIME(), CompletedAt = SYSDATETIME(),
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Id;",
                    ("@Status", Codes.ReqApproved), ("@User", actor.UserId), ("@Id", requestId));
            }
            else
            {
                Database.Execute(con, tx, @"
UPDATE dbo.t_general_request
SET Status = @Status, CurrentStepNo = @Step, SubmittedAt = SYSDATETIME(), CompletedAt = NULL,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Id;",
                    ("@Status", Codes.ReqPending), ("@Step", firstWaiting.StepNo),
                    ("@User", actor.UserId), ("@Id", requestId));
            }

            AddHistory(con, tx, requestId, 0, Codes.ActSubmit, actor.UserId, comment);
            AuditService.Log(con, tx, actor, "GENERAL_SUBMITTED", "GENERAL", requestId.ToString(),
                $"{req.RequestNo} {req.Title}");
        });
    }

    public void Approve(User actor, int requestId, string? comment)
        => ActOnTask(actor, requestId, comment, Codes.TaskApproved);

    public void Reject(User actor, int requestId, string comment)
    {
        if (string.IsNullOrWhiteSpace(comment))
            throw new BusinessException("却下する場合は理由を入力してください。");
        ActOnTask(actor, requestId, comment, Codes.TaskRejected);
    }

    public void Return(User actor, int requestId, string comment)
    {
        if (string.IsNullOrWhiteSpace(comment))
            throw new BusinessException("差戻しの場合は理由を入力してください。");
        ActOnTask(actor, requestId, comment, Codes.TaskReturned);
    }

    private void ActOnTask(User actor, int requestId, string? comment, string action)
    {
        _db.InTransaction((con, tx) =>
        {
            var req = Database.QueryFirst(con, tx, @"
SELECT RequestId, RequestNo, ApplicantUserId, Status, CurrentStepNo
FROM dbo.t_general_request WITH (UPDLOCK) WHERE RequestId = @Id;",
                r => new
                {
                    Id = r.GetInt32(0),
                    No = r.GetString(1),
                    Applicant = r.GetInt32(2),
                    Status = r.GetString(3),
                    Step = r.GetInt32(4),
                }, ("@Id", requestId))
                ?? throw new BusinessException("対象の申請が見つかりません。");

            if (req.Status != Codes.ReqPending)
                throw new BusinessException($"ステータスが「{Codes.RequestStatusName(req.Status)}」のため承認操作はできません。画面を再表示してください。");

            if (req.Applicant == actor.UserId)
                throw new BusinessException("自分自身の申請は承認できません。");

            var task = Database.QueryFirst(con, tx, @"
SELECT TaskId, StepNo, StepName, ApproverType, ApproverRole, ApproverUserId, Status
FROM dbo.t_general_approval_task WITH (UPDLOCK)
WHERE RequestId = @Id AND StepNo = @Step;",
                r => new
                {
                    TaskId = r.GetInt32(0),
                    StepNo = r.GetInt32(1),
                    StepName = r.GetString(2),
                    Type = r.GetString(3),
                    Role = r.IsDBNull(4) ? null : r.GetString(4),
                    UserId = r.IsDBNull(5) ? (int?)null : r.GetInt32(5),
                    Status = r.GetString(6),
                }, ("@Id", requestId), ("@Step", req.Step))
                ?? throw new BusinessException("承認タスクが見つかりません。");

            if (task.Status != Codes.TaskWaiting)
                throw new BusinessException("このステップは既に処理済みです。画面を再表示してください。");

            if (!ApprovalRouteBuilder.CanAct(actor, task.Type, task.Role, task.UserId))
                throw new BusinessException($"「{task.StepName}」を承認する権限がありません。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_general_approval_task
SET Status = @Status, ActedByUserId = @User, ActedAt = SYSDATETIME(), Comment = @Comment
WHERE TaskId = @TaskId;",
                ("@Status", action), ("@User", actor.UserId), ("@Comment", comment), ("@TaskId", task.TaskId));

            switch (action)
            {
                case Codes.TaskApproved:
                    {
                        var next = Database.Scalar(con, tx, @"
SELECT MIN(StepNo) FROM dbo.t_general_approval_task
WHERE RequestId = @Id AND StepNo > @Step AND Status = @Waiting;",
                            ("@Id", requestId), ("@Step", req.Step), ("@Waiting", Codes.TaskWaiting));

                        if (next is null)
                        {
                            Database.Execute(con, tx, @"
UPDATE dbo.t_general_request
SET Status = @Status, CurrentStepNo = 0, CompletedAt = SYSDATETIME(),
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Id;",
                                ("@Status", Codes.ReqApproved), ("@User", actor.UserId), ("@Id", requestId));
                        }
                        else
                        {
                            Database.Execute(con, tx, @"
UPDATE dbo.t_general_request
SET CurrentStepNo = @Next, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Id;",
                                ("@Next", Convert.ToInt32(next)), ("@User", actor.UserId), ("@Id", requestId));
                        }

                        AddHistory(con, tx, requestId, task.StepNo, Codes.ActApprove, actor.UserId, comment);
                        AuditService.Log(con, tx, actor, "GENERAL_APPROVED", "GENERAL", requestId.ToString(),
                            $"{req.No} step{task.StepNo} {task.StepName}");
                        break;
                    }

                case Codes.TaskRejected:
                    Database.Execute(con, tx, @"
UPDATE dbo.t_general_request
SET Status = @Status, CurrentStepNo = 0, CompletedAt = SYSDATETIME(),
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Id;",
                        ("@Status", Codes.ReqRejected), ("@User", actor.UserId), ("@Id", requestId));
                    AddHistory(con, tx, requestId, task.StepNo, Codes.ActReject, actor.UserId, comment);
                    AuditService.Log(con, tx, actor, "GENERAL_REJECTED", "GENERAL", requestId.ToString(), req.No);
                    break;

                case Codes.TaskReturned:
                    Database.Execute(con, tx, @"
UPDATE dbo.t_general_request
SET Status = @Status, CurrentStepNo = 0, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Id;",
                        ("@Status", Codes.ReqReturned), ("@User", actor.UserId), ("@Id", requestId));
                    AddHistory(con, tx, requestId, task.StepNo, Codes.ActReturn, actor.UserId, comment);
                    AuditService.Log(con, tx, actor, "GENERAL_RETURNED", "GENERAL", requestId.ToString(), req.No);
                    break;
            }
        });
    }

    public void Cancel(User actor, int requestId, string comment)
    {
        _db.InTransaction((con, tx) =>
        {
            var cur = Database.QueryFirst(con, tx,
                "SELECT Status, RequestNo, ApplicantUserId FROM dbo.t_general_request WITH (UPDLOCK) WHERE RequestId = @Id;",
                r => new { Status = r.GetString(0), No = r.GetString(1), Applicant = r.GetInt32(2) }, ("@Id", requestId))
                ?? throw new BusinessException("対象の申請が見つかりません。");

            if (cur.Applicant != actor.UserId && !actor.IsAdmin)
                throw new BusinessException("他の利用者の申請は取下げできません。");

            if (cur.Status is not (Codes.ReqDraft or Codes.ReqPending or Codes.ReqReturned))
                throw new BusinessException($"ステータスが「{Codes.RequestStatusName(cur.Status)}」の申請は取下げできません。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_general_request
SET Status = @Status, CurrentStepNo = 0, CompletedAt = SYSDATETIME(),
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE RequestId = @Id;",
                ("@Status", Codes.ReqCanceled), ("@User", actor.UserId), ("@Id", requestId));

            Database.Execute(con, tx, @"
UPDATE dbo.t_general_approval_task SET Status = @Skipped
WHERE RequestId = @Id AND Status = @Waiting;",
                ("@Skipped", Codes.TaskSkipped), ("@Id", requestId), ("@Waiting", Codes.TaskWaiting));

            AddHistory(con, tx, requestId, 0, Codes.ActCancel, actor.UserId, comment);
            AuditService.Log(con, tx, actor, "GENERAL_CANCELED", "GENERAL", requestId.ToString(), cur.No);
        });
    }

    private static void AddHistory(SqlConnection con, SqlTransaction tx, int requestId, int stepNo,
        string action, int actorUserId, string? comment)
    {
        Database.Execute(con, tx, @"
INSERT INTO dbo.t_general_approval_history (RequestId, StepNo, ActionCode, ActorUserId, Comment)
VALUES (@Req, @Step, @Action, @User, @Comment);",
            ("@Req", requestId), ("@Step", stepNo), ("@Action", action),
            ("@User", actorUserId), ("@Comment", comment));
    }
}
