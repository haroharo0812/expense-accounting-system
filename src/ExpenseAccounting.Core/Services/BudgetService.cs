using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 予算。
///
/// 年度 × 部門で 1 件持ち、明細は勘定科目ごとに 12 か月分を横に並べる。
/// 月を縦に持つと 1 科目 12 行になり、画面もクエリも扱いにくいため、
/// M01〜M12 の列に展開している。
///
/// 確定すると編集できなくなる。組み替えるときは解除してから直す。
/// </summary>
public sealed class BudgetService
{
    private readonly Database _db;
    private readonly AuditService _audit;

    public BudgetService(Database db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    /*================================================================
     * 参照
     *==============================================================*/

    private const string Select = @"
SELECT b.BudgetId, b.FiscalYear, b.DeptCode, d.DeptName, b.Title, b.Status,
       b.TotalAmount, b.Remarks, b.FixedAt, b.FixedByUserId,
       b.CreatedAt, b.UpdatedAt, b.RowVer
FROM dbo.t_budget b
INNER JOIN dbo.m_department d ON d.DeptCode = b.DeptCode";

    private static Budget Map(SqlDataReader r) => new()
    {
        BudgetId = Database.GetInt(r, "BudgetId"),
        FiscalYear = Database.GetInt(r, "FiscalYear"),
        DeptCode = Database.GetString(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        Title = Database.GetString(r, "Title"),
        Status = Database.GetString(r, "Status"),
        TotalAmount = Database.GetDecimal(r, "TotalAmount"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        FixedAt = Database.GetDateOrNull(r, "FixedAt"),
        FixedByUserId = Database.GetIntOrNull(r, "FixedByUserId"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    public List<Budget> ListBudgets(int? fiscalYear = null) => _db.Query(Select + @"
WHERE (@Year IS NULL OR b.FiscalYear = @Year)
ORDER BY b.FiscalYear DESC, d.DisplayOrder, b.DeptCode;",
        Map, ("@Year", fiscalYear));

    public Budget? Get(int budgetId)
    {
        var b = _db.QueryFirst(Select + " WHERE b.BudgetId = @Id;", Map, ("@Id", budgetId));
        if (b is null) return null;

        b.Lines = ListLines(budgetId);
        return b;
    }

    public Budget? Find(int fiscalYear, string deptCode)
    {
        var b = _db.QueryFirst(Select + " WHERE b.FiscalYear = @Y AND b.DeptCode = @D;",
            Map, ("@Y", fiscalYear), ("@D", deptCode));

        if (b is null) return null;

        b.Lines = ListLines(b.BudgetId);
        return b;
    }

    public List<BudgetLine> ListLines(int budgetId) => _db.Query(@"
SELECT l.BudgetLineId, l.BudgetId, l.AccountCode, a.AccountName, a.AccountType, a.CostBehavior,
       l.M01, l.M02, l.M03, l.M04, l.M05, l.M06, l.M07, l.M08, l.M09, l.M10, l.M11, l.M12,
       l.TotalAmount, l.Remarks
FROM dbo.t_budget_line l
INNER JOIN dbo.m_account a ON a.AccountCode = l.AccountCode
WHERE l.BudgetId = @Id
ORDER BY a.DisplayOrder, l.AccountCode;",
        r =>
        {
            var line = new BudgetLine
            {
                BudgetLineId = Database.GetInt(r, "BudgetLineId"),
                BudgetId = Database.GetInt(r, "BudgetId"),
                AccountCode = Database.GetString(r, "AccountCode"),
                AccountName = Database.GetStringOrNull(r, "AccountName"),
                AccountType = Database.GetByte(r, "AccountType"),
                CostBehavior = Database.GetStringOrNull(r, "CostBehavior"),
                TotalAmount = Database.GetDecimal(r, "TotalAmount"),
                Remarks = Database.GetStringOrNull(r, "Remarks"),
            };

            for (var i = 0; i < 12; i++)
                line.Months[i] = Database.GetDecimal(r, $"M{i + 1:00}");

            return line;
        }, ("@Id", budgetId));

    /*================================================================
     * 登録・更新
     *==============================================================*/

    public List<ValidationIssue> Validate(Budget b)
    {
        var issues = new List<ValidationIssue>();

        if (string.IsNullOrWhiteSpace(b.Title))
            issues.Add(new ValidationIssue(true, "名称", "予算の名称を入力してください。"));

        if (string.IsNullOrWhiteSpace(b.DeptCode))
            issues.Add(new ValidationIssue(true, "部門", "部門を選んでください。"));

        var dup = b.Lines.GroupBy(l => l.AccountCode, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToList();

        if (dup.Count > 0)
            issues.Add(new ValidationIssue(true, "明細", $"同じ勘定科目が重複しています : {string.Join(", ", dup)}"));

        if (b.Lines.Any(l => l.Months.Any(m => m < 0m)))
            issues.Add(new ValidationIssue(true, "金額", "予算にマイナスは入力できません。"));

        if (b.Lines.Count == 0)
            issues.Add(new ValidationIssue(false, "明細", "明細が 1 行もありません。"));

        if (b.Lines.Any(l => l.Months.Sum() == 0m))
            issues.Add(new ValidationIssue(false, "明細", "金額がすべて 0 円の行があります。"));

        return issues;
    }

    public int Save(User actor, Budget b)
    {
        RequirePermission(actor);

        var errors = Validate(b).Where(i => i.IsError).ToList();
        if (errors.Count > 0)
            throw new BusinessException(string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}")));

        foreach (var l in b.Lines) l.Recalculate();
        b.TotalAmount = b.Lines.Sum(l => l.TotalAmount);

        return _db.InTransaction((con, tx) =>
        {
            var ps = new (string, object?)[]
            {
                ("@Year", b.FiscalYear), ("@Dept", b.DeptCode), ("@Title", b.Title.Trim()),
                ("@Total", b.TotalAmount),
                ("@Remarks", string.IsNullOrWhiteSpace(b.Remarks) ? null : b.Remarks.Trim()),
                ("@User", actor.UserId),
            };

            if (b.BudgetId == 0)
            {
                var dup = Convert.ToInt32(Database.Scalar(con, tx,
                    "SELECT COUNT(*) FROM dbo.t_budget WHERE FiscalYear = @Year AND DeptCode = @Dept;",
                    ("@Year", b.FiscalYear), ("@Dept", b.DeptCode)));

                if (dup > 0)
                    throw new BusinessException($"{b.FiscalYear}年度のこの部門の予算は既に作られています。");

                var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_budget
 (FiscalYear, DeptCode, Title, Status, TotalAmount, Remarks, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.BudgetId
VALUES (@Year, @Dept, @Title, @Status, @Total, @Remarks, @User, @User);",
                    ps.Concat(new (string, object?)[] { ("@Status", Codes.BudgetDraft) }).ToArray());

                b.BudgetId = Convert.ToInt32(id);
                AuditService.Log(con, tx, actor, "BUDGET_CREATED", "BUDGET", b.BudgetId.ToString(), b.Title);
            }
            else
            {
                var cur = Database.QueryFirst(con, tx,
                    "SELECT Status, RowVer FROM dbo.t_budget WITH (UPDLOCK) WHERE BudgetId = @Id;",
                    r => new { Status = r.GetString(0), RowVer = (byte[])r[1] }, ("@Id", b.BudgetId))
                    ?? throw new BusinessException("対象の予算が見つかりません。");

                if (cur.Status == Codes.BudgetFixed)
                    throw new BusinessException("確定した予算は編集できません。先に確定を解除してください。");

                if (b.RowVer is not null && !cur.RowVer.SequenceEqual(b.RowVer))
                    throw new BusinessException("他の利用者がこの予算を更新しました。画面を再表示してからやり直してください。");

                Database.Execute(con, tx, @"
UPDATE dbo.t_budget
SET FiscalYear = @Year, DeptCode = @Dept, Title = @Title, TotalAmount = @Total, Remarks = @Remarks,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE BudgetId = @Id;",
                    ps.Concat(new (string, object?)[] { ("@Id", b.BudgetId) }).ToArray());

                Database.Execute(con, tx,
                    "DELETE FROM dbo.t_budget_line WHERE BudgetId = @Id;", ("@Id", b.BudgetId));

                AuditService.Log(con, tx, actor, "BUDGET_UPDATED", "BUDGET", b.BudgetId.ToString(), b.Title);
            }

            foreach (var l in b.Lines)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_budget_line
 (BudgetId, AccountCode, M01, M02, M03, M04, M05, M06, M07, M08, M09, M10, M11, M12,
  TotalAmount, Remarks)
VALUES (@Id, @Code, @M01, @M02, @M03, @M04, @M05, @M06, @M07, @M08, @M09, @M10, @M11, @M12,
        @Total, @Remarks);",
                    new (string, object?)[]
                    {
                        ("@Id", b.BudgetId), ("@Code", l.AccountCode),
                        ("@M01", l.Months[0]), ("@M02", l.Months[1]), ("@M03", l.Months[2]),
                        ("@M04", l.Months[3]), ("@M05", l.Months[4]), ("@M06", l.Months[5]),
                        ("@M07", l.Months[6]), ("@M08", l.Months[7]), ("@M09", l.Months[8]),
                        ("@M10", l.Months[9]), ("@M11", l.Months[10]), ("@M12", l.Months[11]),
                        ("@Total", l.TotalAmount),
                        ("@Remarks", string.IsNullOrWhiteSpace(l.Remarks) ? null : l.Remarks.Trim()),
                    });
            }

            return b.BudgetId;
        });
    }

    /// <summary>予算を確定する。以後は編集できない。</summary>
    public void Fix(User actor, int budgetId)
    {
        RequirePermission(actor);

        _db.InTransaction((con, tx) =>
        {
            var cur = LoadForUpdate(con, tx, budgetId);

            if (cur.IsFixed)
                throw new BusinessException("この予算は既に確定しています。");

            var lines = Convert.ToInt32(Database.Scalar(con, tx,
                "SELECT COUNT(*) FROM dbo.t_budget_line WHERE BudgetId = @Id;", ("@Id", budgetId)));

            if (lines == 0)
                throw new BusinessException("明細のない予算は確定できません。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_budget
SET Status = @Status, FixedAt = SYSDATETIME(), FixedByUserId = @User,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE BudgetId = @Id;",
                ("@Id", budgetId), ("@Status", Codes.BudgetFixed), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "BUDGET_FIXED", "BUDGET", budgetId.ToString(), cur.Title);
        });
    }

    /// <summary>確定を解除する。組み替えの記録が残るよう理由を必須にする。</summary>
    public void Unfix(User actor, int budgetId, string reason)
    {
        RequirePermission(actor);

        if (string.IsNullOrWhiteSpace(reason))
            throw new BusinessException("確定を解除する理由を入力してください。");

        _db.InTransaction((con, tx) =>
        {
            var cur = LoadForUpdate(con, tx, budgetId);

            if (!cur.IsFixed)
                throw new BusinessException("この予算は確定していません。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_budget
SET Status = @Status, FixedAt = NULL, FixedByUserId = NULL,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE BudgetId = @Id;",
                ("@Id", budgetId), ("@Status", Codes.BudgetDraft), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "BUDGET_UNFIXED", "BUDGET", budgetId.ToString(),
                $"{cur.Title} 理由: {reason.Trim()}");
        });
    }

    public void Delete(User actor, int budgetId)
    {
        RequirePermission(actor);

        _db.InTransaction((con, tx) =>
        {
            var cur = LoadForUpdate(con, tx, budgetId);

            if (cur.IsFixed)
                throw new BusinessException("確定した予算は削除できません。先に確定を解除してください。");

            Database.Execute(con, tx, "DELETE FROM dbo.t_budget WHERE BudgetId = @Id;", ("@Id", budgetId));
            AuditService.Log(con, tx, actor, "BUDGET_DELETED", "BUDGET", budgetId.ToString(), cur.Title);
        });
    }

    /// <summary>
    /// 前年度の予算を複製して、指定した年度の予算を作る。
    /// 増減率 (%) を渡すと、その分だけ金額を増減させる。
    /// </summary>
    public int CopyFrom(User actor, int sourceBudgetId, int newFiscalYear, decimal changeRate)
    {
        RequirePermission(actor);

        var source = Get(sourceBudgetId)
            ?? throw new BusinessException("複製元の予算が見つかりません。");

        var factor = 1m + changeRate / 100m;
        if (factor < 0m)
            throw new BusinessException("増減率が小さすぎます (金額がマイナスになります)。");

        var copy = new Budget
        {
            FiscalYear = newFiscalYear,
            DeptCode = source.DeptCode,
            Title = $"{newFiscalYear}年度 {source.DeptName}予算",
            Remarks = $"{source.FiscalYear}年度の予算から複製 (増減 {changeRate:+0.#;-0.#;0}%)",
        };

        foreach (var l in source.Lines)
        {
            var line = new BudgetLine
            {
                AccountCode = l.AccountCode,
                AccountName = l.AccountName,
                AccountType = l.AccountType,
                CostBehavior = l.CostBehavior,
                Remarks = l.Remarks,
            };

            // 月ごとの形 (季節性) はそのまま残し、金額だけを増減させる
            for (var i = 0; i < 12; i++)
                line.Months[i] = Math.Floor(l.Months[i] * factor);

            line.Recalculate();
            copy.Lines.Add(line);
        }

        return Save(actor, copy);
    }

    private static Budget LoadForUpdate(SqlConnection con, SqlTransaction tx, int budgetId) =>
        Database.QueryFirst(con, tx,
            "SELECT Title, Status FROM dbo.t_budget WITH (UPDLOCK) WHERE BudgetId = @Id;",
            r => new Budget { Title = r.GetString(0), Status = r.GetString(1) }, ("@Id", budgetId))
        ?? throw new BusinessException("対象の予算が見つかりません。");

    /// <summary>予算は部門長・経理・役員・管理者が扱える。</summary>
    public static void RequirePermission(User actor)
    {
        if (actor.RoleCode is Codes.RoleManager or Codes.RoleAccounting
                           or Codes.RoleExecutive or Codes.RoleAdmin) return;

        throw new BusinessException("予算の登録・変更は部門長・経理・役員・システム管理者だけが行えます。");
    }

    public static bool CanEdit(User actor) =>
        actor.RoleCode is Codes.RoleManager or Codes.RoleAccounting
                       or Codes.RoleExecutive or Codes.RoleAdmin;
}
