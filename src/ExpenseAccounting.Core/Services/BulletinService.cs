using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 掲示板。
///
/// 掲示ごとに宛先 (全社 / 部門 / ロール / 個人) を複数持たせ、
/// そのいずれかに当てはまる利用者にだけ届くようにする。
/// 誰が読んだかを記録し、規程の周知などでは既読率を確認できる。
/// </summary>
public sealed class BulletinService
{
    private readonly Database _db;
    private readonly AuditService _audit;

    public BulletinService(Database db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    /*================================================================
     * 参照
     *==============================================================*/

    /// <summary>
    /// 利用者がこの掲示の宛先に含まれるかを判定する条件。
    /// 全社 / 自分の部門 / 自分のロール / 自分あて のいずれかに当たれば真。
    /// </summary>
    private const string TargetCondition = @"
EXISTS (
    SELECT 1 FROM dbo.t_bulletin_target t
    WHERE t.BulletinId = b.BulletinId
      AND (t.TargetType = N'ALL'
        OR (t.TargetType = N'DEPT' AND t.TargetKey = @Dept)
        OR (t.TargetType = N'ROLE' AND t.TargetKey = @Role)
        OR (t.TargetType = N'USER' AND t.TargetKey = CONVERT(NVARCHAR(20), @UserId)))
)";

    private const string Select = @"
SELECT b.BulletinId, b.Title, b.Body, b.Category, b.Importance, b.PublishFrom, b.PublishTo,
       b.IsPinned, b.RequiresAck, b.Status, b.PublishedAt, b.PublishedByUserId,
       b.CreatedAt, b.CreatedByUserId, cu.UserName AS CreatedByName,
       b.UpdatedAt, b.UpdatedByUserId, b.RowVer,
       CASE WHEN r.UserId IS NULL THEN 0 ELSE 1 END AS IsRead,
       (SELECT COUNT(*) FROM dbo.t_bulletin_read x WHERE x.BulletinId = b.BulletinId) AS ReadCount
FROM dbo.t_bulletin b
INNER JOIN dbo.m_user cu ON cu.UserId = b.CreatedByUserId
LEFT JOIN dbo.t_bulletin_read r ON r.BulletinId = b.BulletinId AND r.UserId = @UserId";

    private static Bulletin Map(SqlDataReader r) => new()
    {
        BulletinId = Database.GetInt(r, "BulletinId"),
        Title = Database.GetString(r, "Title"),
        Body = Database.GetString(r, "Body"),
        Category = Database.GetString(r, "Category"),
        Importance = Database.GetString(r, "Importance"),
        PublishFrom = Database.GetDate(r, "PublishFrom"),
        PublishTo = Database.GetDateOrNull(r, "PublishTo"),
        IsPinned = Database.GetBool(r, "IsPinned"),
        RequiresAck = Database.GetBool(r, "RequiresAck"),
        Status = Database.GetString(r, "Status"),
        PublishedAt = Database.GetDateOrNull(r, "PublishedAt"),
        PublishedByUserId = Database.GetIntOrNull(r, "PublishedByUserId"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        CreatedByName = Database.GetStringOrNull(r, "CreatedByName"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
        IsRead = Database.GetInt(r, "IsRead") == 1,
        ReadCount = Database.GetInt(r, "ReadCount"),
    };

    /// <summary>利用者に見せる掲示の一覧。</summary>
    public List<Bulletin> Search(User user, BulletinFilter f)
    {
        var list = _db.Query(Select + $@"
WHERE (@MineOnly = 0 OR {TargetCondition})
  AND (@Status IS NULL OR b.Status = @Status)
  AND (@Category IS NULL OR b.Category = @Category)
  AND (@Importance IS NULL OR b.Importance = @Importance)
  AND (@UnreadOnly = 0 OR r.UserId IS NULL)
  AND (@IncludeExpired = 1 OR b.PublishTo IS NULL OR b.PublishTo >= CAST(SYSDATETIME() AS DATE))
  AND (@Keyword IS NULL OR b.Title LIKE @Keyword OR b.Body LIKE @Keyword)
ORDER BY b.IsPinned DESC,
         CASE b.Importance WHEN N'URGENT' THEN 0 WHEN N'HIGH' THEN 1 ELSE 2 END,
         b.PublishFrom DESC, b.BulletinId DESC;",
            Map,
            ("@UserId", user.UserId), ("@Dept", user.DeptCode), ("@Role", user.RoleCode),
            ("@MineOnly", f.MineOnly), ("@Status", f.Status), ("@Category", f.Category),
            ("@Importance", f.Importance), ("@UnreadOnly", f.UnreadOnly),
            ("@IncludeExpired", f.IncludeExpired),
            ("@Keyword", string.IsNullOrWhiteSpace(f.Keyword) ? null : $"%{f.Keyword.Trim()}%"));

        foreach (var b in list) b.Targets = ListTargets(b.BulletinId);
        return list;
    }

    public Bulletin? Get(User user, int bulletinId)
    {
        var b = _db.QueryFirst(Select + " WHERE b.BulletinId = @Id;", Map,
            ("@UserId", user.UserId), ("@Id", bulletinId));

        if (b is null) return null;

        b.Targets = ListTargets(bulletinId);
        b.TargetUserCount = CountTargetUsers(b.Targets);
        return b;
    }

    public List<BulletinTarget> ListTargets(int bulletinId) => _db.Query(@"
SELECT t.BulletinTargetId, t.BulletinId, t.TargetType, t.TargetKey,
       CASE t.TargetType
            WHEN N'DEPT' THEN (SELECT DeptName FROM dbo.m_department WHERE DeptCode = t.TargetKey)
            WHEN N'USER' THEN (SELECT UserName FROM dbo.m_user WHERE UserId = TRY_CONVERT(INT, t.TargetKey))
            ELSE NULL
       END AS TargetName
FROM dbo.t_bulletin_target t
WHERE t.BulletinId = @Id
ORDER BY CASE t.TargetType WHEN N'ALL' THEN 0 WHEN N'DEPT' THEN 1 WHEN N'ROLE' THEN 2 ELSE 3 END,
         t.TargetKey;",
        r =>
        {
            var t = new BulletinTarget
            {
                BulletinTargetId = Database.GetInt(r, "BulletinTargetId"),
                BulletinId = Database.GetInt(r, "BulletinId"),
                TargetType = Database.GetString(r, "TargetType"),
                TargetKey = Database.GetStringOrNull(r, "TargetKey"),
                TargetName = Database.GetStringOrNull(r, "TargetName"),
            };

            // ロールはマスタを持たないので、コードから名前を引く
            if (t.TargetType == Codes.TargetRole && t.TargetKey is not null)
                t.TargetName = Codes.RoleName(t.TargetKey);

            return t;
        }, ("@Id", bulletinId));

    /// <summary>未読の件数 (ダッシュボードの表示に使う)。</summary>
    public int CountUnread(User user) => Convert.ToInt32(_db.Scalar($@"
SELECT COUNT(*)
FROM dbo.t_bulletin b
LEFT JOIN dbo.t_bulletin_read r ON r.BulletinId = b.BulletinId AND r.UserId = @UserId
WHERE b.Status = N'PUBLISHED'
  AND b.PublishFrom <= CAST(SYSDATETIME() AS DATE)
  AND (b.PublishTo IS NULL OR b.PublishTo >= CAST(SYSDATETIME() AS DATE))
  AND r.UserId IS NULL
  AND {TargetCondition};",
        ("@UserId", user.UserId), ("@Dept", user.DeptCode), ("@Role", user.RoleCode)));

    /// <summary>宛先に含まれる利用者の数。既読率の分母に使う。</summary>
    public int CountTargetUsers(List<BulletinTarget> targets)
    {
        if (targets.Count == 0) return 0;

        if (targets.Any(t => t.TargetType == Codes.TargetAll))
            return Convert.ToInt32(_db.Scalar("SELECT COUNT(*) FROM dbo.m_user WHERE IsActive = 1;"));

        var depts = targets.Where(t => t.TargetType == Codes.TargetDept).Select(t => t.TargetKey).ToList();
        var roles = targets.Where(t => t.TargetType == Codes.TargetRole).Select(t => t.TargetKey).ToList();
        var users = targets.Where(t => t.TargetType == Codes.TargetUser)
            .Select(t => int.TryParse(t.TargetKey, out var id) ? id : 0)
            .Where(id => id > 0).ToList();

        var all = _db.Query("SELECT UserId, DeptCode, RoleCode FROM dbo.m_user WHERE IsActive = 1;",
            r => new { UserId = r.GetInt32(0), Dept = r.GetString(1), Role = r.GetString(2) });

        return all.Count(u =>
            depts.Contains(u.Dept, StringComparer.OrdinalIgnoreCase) ||
            roles.Contains(u.Role, StringComparer.OrdinalIgnoreCase) ||
            users.Contains(u.UserId));
    }

    /*================================================================
     * 登録・更新
     *==============================================================*/

    public List<ValidationIssue> Validate(Bulletin b)
    {
        var issues = new List<ValidationIssue>();

        if (string.IsNullOrWhiteSpace(b.Title))
            issues.Add(new ValidationIssue(true, "件名", "件名を入力してください。"));

        if (string.IsNullOrWhiteSpace(b.Body))
            issues.Add(new ValidationIssue(true, "本文", "本文を入力してください。"));

        if (b.Targets.Count == 0)
            issues.Add(new ValidationIssue(true, "宛先", "宛先を 1 つ以上指定してください (全社も選べます)。"));

        if (b.PublishTo is { } to && to.Date < b.PublishFrom.Date)
            issues.Add(new ValidationIssue(true, "掲載期間", "掲載終了日は開始日以降にしてください。"));

        if (b.Targets.Any(t => t.TargetType == Codes.TargetAll) && b.Targets.Count > 1)
            issues.Add(new ValidationIssue(false, "宛先", "全社が含まれているため、他の宛先は効果がありません。"));

        if (b.Importance == Codes.ImpUrgent && !b.IsPinned)
            issues.Add(new ValidationIssue(false, "重要度", "緊急の掲示です。先頭に固定することを検討してください。"));

        return issues;
    }

    public int Save(User actor, Bulletin b)
    {
        RequirePermission(actor);

        var errors = Validate(b).Where(i => i.IsError).ToList();
        if (errors.Count > 0)
            throw new BusinessException(string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}")));

        return _db.InTransaction((con, tx) =>
        {
            var ps = new (string, object?)[]
            {
                ("@Title", b.Title), ("@Body", b.Body), ("@Category", b.Category),
                ("@Importance", b.Importance), ("@From", b.PublishFrom.Date), ("@To", b.PublishTo?.Date),
                ("@Pinned", b.IsPinned), ("@Ack", b.RequiresAck), ("@User", actor.UserId),
            };

            if (b.BulletinId == 0)
            {
                var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_bulletin
 (Title, Body, Category, Importance, PublishFrom, PublishTo, IsPinned, RequiresAck,
  Status, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.BulletinId
VALUES (@Title, @Body, @Category, @Importance, @From, @To, @Pinned, @Ack,
        @Status, @User, @User);",
                    ps.Concat(new (string, object?)[] { ("@Status", Codes.BoardDraft) }).ToArray());

                b.BulletinId = Convert.ToInt32(id);
                AuditService.Log(con, tx, actor, "BULLETIN_CREATED", "BULLETIN", b.BulletinId.ToString(), b.Title);
            }
            else
            {
                var cur = Database.QueryFirst(con, tx,
                    "SELECT Status, RowVer FROM dbo.t_bulletin WITH (UPDLOCK) WHERE BulletinId = @Id;",
                    r => new { Status = r.GetString(0), RowVer = (byte[])r[1] }, ("@Id", b.BulletinId))
                    ?? throw new BusinessException("対象の掲示が見つかりません。");

                if (cur.Status == Codes.BoardClosed)
                    throw new BusinessException("掲載を終了した掲示は編集できません。");

                if (b.RowVer is not null && !cur.RowVer.SequenceEqual(b.RowVer))
                    throw new BusinessException("他の利用者がこの掲示を更新しました。画面を再表示してからやり直してください。");

                Database.Execute(con, tx, @"
UPDATE dbo.t_bulletin
SET Title = @Title, Body = @Body, Category = @Category, Importance = @Importance,
    PublishFrom = @From, PublishTo = @To, IsPinned = @Pinned, RequiresAck = @Ack,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE BulletinId = @Id;",
                    ps.Concat(new (string, object?)[] { ("@Id", b.BulletinId) }).ToArray());

                Database.Execute(con, tx,
                    "DELETE FROM dbo.t_bulletin_target WHERE BulletinId = @Id;", ("@Id", b.BulletinId));

                AuditService.Log(con, tx, actor, "BULLETIN_UPDATED", "BULLETIN", b.BulletinId.ToString(), b.Title);
            }

            foreach (var t in b.Targets)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_bulletin_target (BulletinId, TargetType, TargetKey)
VALUES (@Id, @Type, @Key);",
                    ("@Id", b.BulletinId), ("@Type", t.TargetType),
                    ("@Key", t.TargetType == Codes.TargetAll ? null : t.TargetKey));
            }

            return b.BulletinId;
        });
    }

    /// <summary>掲示を公開する。</summary>
    public void Publish(User actor, int bulletinId)
    {
        RequirePermission(actor);

        _db.InTransaction((con, tx) =>
        {
            var b = LoadForUpdate(con, tx, bulletinId);

            if (b.Status == Codes.BoardPublished)
                throw new BusinessException("この掲示は既に掲載中です。");

            var targets = Convert.ToInt32(Database.Scalar(con, tx,
                "SELECT COUNT(*) FROM dbo.t_bulletin_target WHERE BulletinId = @Id;", ("@Id", bulletinId)));

            if (targets == 0)
                throw new BusinessException("宛先のない掲示は公開できません。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_bulletin
SET Status = @Status, PublishedAt = SYSDATETIME(), PublishedByUserId = @User,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE BulletinId = @Id;",
                ("@Id", bulletinId), ("@Status", Codes.BoardPublished), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "BULLETIN_PUBLISHED", "BULLETIN", bulletinId.ToString(), b.Title);
        });
    }

    /// <summary>掲載を終了する (データは残す)。</summary>
    public void Close(User actor, int bulletinId)
    {
        RequirePermission(actor);

        _db.InTransaction((con, tx) =>
        {
            var b = LoadForUpdate(con, tx, bulletinId);

            if (b.Status == Codes.BoardClosed)
                throw new BusinessException("この掲示は既に掲載終了です。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_bulletin SET Status = @Status, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE BulletinId = @Id;",
                ("@Id", bulletinId), ("@Status", Codes.BoardClosed), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "BULLETIN_CLOSED", "BULLETIN", bulletinId.ToString(), b.Title);
        });
    }

    /// <summary>下書きに戻す。</summary>
    public void Unpublish(User actor, int bulletinId)
    {
        RequirePermission(actor);

        _db.Execute(@"
UPDATE dbo.t_bulletin
SET Status = @Status, PublishedAt = NULL, PublishedByUserId = NULL,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE BulletinId = @Id;",
            ("@Id", bulletinId), ("@Status", Codes.BoardDraft), ("@User", actor.UserId));

        _audit.Log(actor, "BULLETIN_UNPUBLISHED", "BULLETIN", bulletinId.ToString(), null);
    }

    public void Delete(User actor, int bulletinId)
    {
        RequirePermission(actor);

        _db.InTransaction((con, tx) =>
        {
            var b = LoadForUpdate(con, tx, bulletinId);

            Database.Execute(con, tx, "DELETE FROM dbo.t_bulletin WHERE BulletinId = @Id;", ("@Id", bulletinId));
            AuditService.Log(con, tx, actor, "BULLETIN_DELETED", "BULLETIN", bulletinId.ToString(), b.Title);
        });
    }

    /*================================================================
     * 既読
     *==============================================================*/

    /// <summary>既読にする。二重に登録しても 1 件のまま。</summary>
    public void MarkRead(User user, int bulletinId)
    {
        _db.Execute(@"
MERGE dbo.t_bulletin_read WITH (HOLDLOCK) AS t
USING (SELECT @Id AS BulletinId, @User AS UserId) AS s
    ON t.BulletinId = s.BulletinId AND t.UserId = s.UserId
WHEN NOT MATCHED THEN
    INSERT (BulletinId, UserId) VALUES (@Id, @User);",
            ("@Id", bulletinId), ("@User", user.UserId));
    }

    /// <summary>既読者の一覧 (既読の確認を求める掲示で使う)。</summary>
    public List<(string UserName, string DeptName, DateTime ReadAt)> ListReaders(int bulletinId) => _db.Query(@"
SELECT u.UserName, d.DeptName, r.ReadAt
FROM dbo.t_bulletin_read r
INNER JOIN dbo.m_user u ON u.UserId = r.UserId
INNER JOIN dbo.m_department d ON d.DeptCode = u.DeptCode
WHERE r.BulletinId = @Id
ORDER BY r.ReadAt DESC;",
        r => (r.GetString(0), r.GetString(1), r.GetDateTime(2)), ("@Id", bulletinId));

    /// <summary>まだ読んでいない人 (宛先に含まれる人のうち)。</summary>
    public List<(string UserName, string DeptName)> ListUnreadUsers(int bulletinId)
    {
        var targets = ListTargets(bulletinId);
        if (targets.Count == 0) return new List<(string, string)>();

        var isAll = targets.Any(t => t.TargetType == Codes.TargetAll);
        var depts = targets.Where(t => t.TargetType == Codes.TargetDept).Select(t => t.TargetKey ?? "").ToList();
        var roles = targets.Where(t => t.TargetType == Codes.TargetRole).Select(t => t.TargetKey ?? "").ToList();
        var users = targets.Where(t => t.TargetType == Codes.TargetUser)
            .Select(t => int.TryParse(t.TargetKey, out var id) ? id : 0).ToList();

        return _db.Query(@"
SELECT u.UserId, u.UserName, d.DeptName, u.DeptCode, u.RoleCode
FROM dbo.m_user u
INNER JOIN dbo.m_department d ON d.DeptCode = u.DeptCode
WHERE u.IsActive = 1
  AND NOT EXISTS (SELECT 1 FROM dbo.t_bulletin_read r
                  WHERE r.BulletinId = @Id AND r.UserId = u.UserId)
ORDER BY d.DisplayOrder, u.UserName;",
            r => new
            {
                UserId = r.GetInt32(0),
                UserName = r.GetString(1),
                DeptName = r.GetString(2),
                DeptCode = r.GetString(3),
                RoleCode = r.GetString(4),
            }, ("@Id", bulletinId))
            .Where(u => isAll
                || depts.Contains(u.DeptCode, StringComparer.OrdinalIgnoreCase)
                || roles.Contains(u.RoleCode, StringComparer.OrdinalIgnoreCase)
                || users.Contains(u.UserId))
            .Select(u => (u.UserName, u.DeptName))
            .ToList();
    }

    /*================================================================
     * 補助
     *==============================================================*/

    private static Bulletin LoadForUpdate(SqlConnection con, SqlTransaction tx, int bulletinId) =>
        Database.QueryFirst(con, tx,
            "SELECT BulletinId, Title, Status FROM dbo.t_bulletin WITH (UPDLOCK) WHERE BulletinId = @Id;",
            r => new Bulletin
            {
                BulletinId = r.GetInt32(0),
                Title = r.GetString(1),
                Status = r.GetString(2),
            }, ("@Id", bulletinId))
        ?? throw new BusinessException("対象の掲示が見つかりません。");

    /// <summary>掲示を作れるのは部門長以上。一般社員は閲覧のみ。</summary>
    private static void RequirePermission(User actor)
    {
        if (!actor.IsAccountingStaff &&
            actor.RoleCode is not (Codes.RoleManager or Codes.RoleExecutive))
        {
            throw new BusinessException("掲示を登録・変更できるのは、部門長・役員・経理・システム管理者だけです。");
        }
    }

    /// <summary>新規作成用の掲示 (既定値入り)。</summary>
    public static Bulletin CreateNew() => new()
    {
        Category = Codes.BoardNotice,
        Importance = Codes.ImpNormal,
        PublishFrom = DateTime.Today,
        Status = Codes.BoardDraft,
        Targets = { new BulletinTarget { TargetType = Codes.TargetAll } },
    };
}
