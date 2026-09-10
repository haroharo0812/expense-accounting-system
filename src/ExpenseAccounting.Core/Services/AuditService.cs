using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>監査ログの記録と参照。</summary>
public sealed class AuditService
{
    private readonly Database _db;

    public AuditService(Database db) => _db = db;

    private const string InsertSql = @"
INSERT INTO dbo.t_audit_log (UserId, LoginId, EventType, TargetType, TargetId, Detail)
VALUES (@UserId, @LoginId, @EventType, @TargetType, @TargetId, @Detail);";

    public void Log(User? user, string eventType, string? targetType = null, string? targetId = null, string? detail = null)
    {
        try
        {
            _db.Execute(InsertSql,
                ("@UserId", user?.UserId),
                ("@LoginId", user?.LoginId),
                ("@EventType", eventType),
                ("@TargetType", targetType),
                ("@TargetId", targetId),
                ("@Detail", Truncate(detail, 1000)));
        }
        catch
        {
            /* 監査ログの失敗で業務処理を止めない */
        }
    }

    /// <summary>トランザクション内で記録する (業務処理と同時にコミット/ロールバックする)。</summary>
    public static void Log(SqlConnection con, SqlTransaction tx, User? user, string eventType,
        string? targetType = null, string? targetId = null, string? detail = null)
    {
        Database.Execute(con, tx, InsertSql,
            ("@UserId", user?.UserId),
            ("@LoginId", user?.LoginId),
            ("@EventType", eventType),
            ("@TargetType", targetType),
            ("@TargetId", targetId),
            ("@Detail", Truncate(detail, 1000)));
    }

    /// <summary>ログイン失敗など、利用者が特定できない場合の記録。</summary>
    public void LogAnonymous(string loginId, string eventType, string? detail = null)
    {
        try
        {
            _db.Execute(InsertSql,
                ("@UserId", null),
                ("@LoginId", loginId),
                ("@EventType", eventType),
                ("@TargetType", null),
                ("@TargetId", null),
                ("@Detail", Truncate(detail, 1000)));
        }
        catch
        {
            /* 記録失敗は無視 */
        }
    }

    public List<AuditLog> Search(DateTime from, DateTime to, string? eventType, string? loginId, int maxRows = 2000)
    {
        var sql = @"
SELECT TOP (@Max) LogId, LoggedAt, UserId, LoginId, EventType, TargetType, TargetId, Detail
FROM dbo.t_audit_log
WHERE LoggedAt >= @From AND LoggedAt < @To
  AND (@EventType IS NULL OR EventType = @EventType)
  AND (@LoginId IS NULL OR LoginId = @LoginId)
ORDER BY LogId DESC;";

        return _db.Query(sql, r => new AuditLog
        {
            LogId = Database.GetLong(r, "LogId"),
            LoggedAt = Database.GetDate(r, "LoggedAt"),
            UserId = Database.GetIntOrNull(r, "UserId"),
            LoginId = Database.GetStringOrNull(r, "LoginId"),
            EventType = Database.GetString(r, "EventType"),
            TargetType = Database.GetStringOrNull(r, "TargetType"),
            TargetId = Database.GetStringOrNull(r, "TargetId"),
            Detail = Database.GetStringOrNull(r, "Detail"),
        },
        ("@Max", maxRows),
        ("@From", from.Date),
        ("@To", to.Date.AddDays(1)),
        ("@EventType", string.IsNullOrWhiteSpace(eventType) ? null : eventType),
        ("@LoginId", string.IsNullOrWhiteSpace(loginId) ? null : loginId));
    }

    public List<string> ListEventTypes()
    {
        return _db.Query(
            "SELECT DISTINCT EventType FROM dbo.t_audit_log ORDER BY EventType;",
            r => r.GetString(0));
    }

    private static string? Truncate(string? s, int max) =>
        s is null || s.Length <= max ? s : s[..max];
}
