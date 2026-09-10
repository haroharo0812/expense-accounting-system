using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 実行予算・出来高査定・工事進行基準の収益計上。
///
/// 実行予算は版で管理し、確定した版が 1 つだけ「有効」になる。
/// 出来高査定は月次で累計の進捗率を確定し、工事進行基準の工事では
/// その進捗率に応じて期ごとの収益と原価を計上する。
/// </summary>
public sealed class ProjectBudgetService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;

    public ProjectBudgetService(Database db, AuditService audit, MasterService master)
    {
        _db = db;
        _audit = audit;
        _master = master;
    }

    /*================================================================
     * 実行予算
     *==============================================================*/

    private const string BudgetSelect = @"
SELECT b.BudgetId, b.ProjectId, p.ProjectCode, p.ProjectName, b.Version, b.Title, b.BudgetDate,
       b.TotalAmount, b.NetAmount, b.Status, b.IsCurrent, b.FixedAt, b.FixedByUserId,
       fu.UserName AS FixedByName, b.Remarks,
       b.CreatedAt, b.CreatedByUserId, b.UpdatedAt, b.UpdatedByUserId, b.RowVer
FROM dbo.t_project_budget b
INNER JOIN dbo.m_project p ON p.ProjectId = b.ProjectId
LEFT JOIN dbo.m_user fu ON fu.UserId = b.FixedByUserId";

    private static ProjectBudget MapBudget(SqlDataReader r) => new()
    {
        BudgetId = Database.GetInt(r, "BudgetId"),
        ProjectId = Database.GetInt(r, "ProjectId"),
        ProjectCode = Database.GetStringOrNull(r, "ProjectCode"),
        ProjectName = Database.GetStringOrNull(r, "ProjectName"),
        Version = Database.GetInt(r, "Version"),
        Title = Database.GetString(r, "Title"),
        BudgetDate = Database.GetDate(r, "BudgetDate"),
        TotalAmount = Database.GetDecimal(r, "TotalAmount"),
        NetAmount = Database.GetDecimal(r, "NetAmount"),
        Status = Database.GetString(r, "Status"),
        IsCurrent = Database.GetBool(r, "IsCurrent"),
        FixedAt = Database.GetDateOrNull(r, "FixedAt"),
        FixedByUserId = Database.GetIntOrNull(r, "FixedByUserId"),
        FixedByName = Database.GetStringOrNull(r, "FixedByName"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    private static ProjectBudgetLine MapBudgetLine(SqlDataReader r) => new()
    {
        BudgetLineId = Database.GetInt(r, "BudgetLineId"),
        BudgetId = Database.GetInt(r, "BudgetId"),
        LineNo = Database.GetInt(r, "LineNo"),
        CostCategory = Database.GetString(r, "CostCategory"),
        ItemName = Database.GetString(r, "ItemName"),
        Spec = Database.GetStringOrNull(r, "Spec"),
        Quantity = Database.GetDecimal(r, "Quantity"),
        UnitName = Database.GetStringOrNull(r, "UnitName"),
        UnitPrice = Database.GetDecimal(r, "UnitPrice"),
        Amount = Database.GetDecimal(r, "Amount"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
    };

    public List<ProjectBudget> ListBudgets(int projectId) =>
        _db.Query(BudgetSelect + " WHERE b.ProjectId = @Id ORDER BY b.Version DESC;",
            MapBudget, ("@Id", projectId));

    public ProjectBudget? GetBudget(int budgetId, bool withLines = true)
    {
        var b = _db.QueryFirst(BudgetSelect + " WHERE b.BudgetId = @Id;", MapBudget, ("@Id", budgetId));
        if (b is null) return null;
        if (withLines) b.Lines = ListBudgetLines(budgetId);
        return b;
    }

    /// <summary>有効な (確定した最新の) 実行予算。</summary>
    public ProjectBudget? GetCurrentBudget(int projectId, bool withLines = true)
    {
        var b = _db.QueryFirst(BudgetSelect + " WHERE b.ProjectId = @Id AND b.IsCurrent = 1;",
            MapBudget, ("@Id", projectId));
        if (b is null) return null;
        if (withLines) b.Lines = ListBudgetLines(b.BudgetId);
        return b;
    }

    public List<ProjectBudgetLine> ListBudgetLines(int budgetId) => _db.Query(@"
SELECT BudgetLineId, BudgetId, [LineNo], CostCategory, ItemName, Spec, Quantity,
       UnitName, UnitPrice, Amount, Remarks
FROM dbo.t_project_budget_line WHERE BudgetId = @Id ORDER BY [LineNo];",
        MapBudgetLine, ("@Id", budgetId));

    /// <summary>明細から合計を計算し直す。</summary>
    public void Recalculate(ProjectBudget b)
    {
        var no = 1;
        foreach (var l in b.Lines)
        {
            l.LineNo = no++;
            l.Amount = decimal.Round(l.Quantity * l.UnitPrice, 0, MidpointRounding.AwayFromZero);
        }

        b.TotalAmount = b.Lines.Sum(l => l.Amount);

        // 実行予算は税込で入力し、原価の比較用に税抜も持つ
        var taxes = _master.ListTaxClasses(activeOnly: false)
            .ToDictionary(t => t.TaxCode, StringComparer.OrdinalIgnoreCase);
        var mode = TaxCalculator.ParseRounding(_master.GetConfig(Codes.CfgTaxRounding, "FLOOR"));
        var purchaseTax = _master.GetConfig(Codes.CfgProductPurchaseTax, "T10");

        if (taxes.TryGetValue(purchaseTax, out var tax))
        {
            var r = TaxCalculator.Calculate(b.TotalAmount, tax, hasInvoiceReg: true, transitionRate: 1m, mode);
            b.NetAmount = r.NetAmount;
        }
        else
        {
            b.NetAmount = b.TotalAmount;
        }
    }

    public List<ValidationIssue> ValidateBudget(ProjectBudget b)
    {
        var issues = new List<ValidationIssue>();

        if (string.IsNullOrWhiteSpace(b.Title))
            issues.Add(new ValidationIssue(true, "件名", "予算の件名を入力してください。"));

        if (b.Lines.Count == 0)
            issues.Add(new ValidationIssue(true, "明細", "予算明細を1件以上入力してください。"));

        foreach (var l in b.Lines)
        {
            if (string.IsNullOrWhiteSpace(l.ItemName))
                issues.Add(new ValidationIssue(true, $"明細{l.LineNo}", "名称を入力してください。"));
            if (l.Quantity <= 0)
                issues.Add(new ValidationIssue(true, $"明細{l.LineNo}", "数量は 0 より大きい値にしてください。"));
            if (l.UnitPrice < 0)
                issues.Add(new ValidationIssue(true, $"明細{l.LineNo}", "単価に負の値は入力できません。"));
        }

        var project = _db.QueryFirst("SELECT ContractAmount FROM dbo.m_project WHERE ProjectId = @Id;",
            r => r.GetDecimal(0), ("@Id", b.ProjectId));

        if (project is decimal contract && contract > 0 && b.TotalAmount > contract)
        {
            issues.Add(new ValidationIssue(false, "予算",
                $"実行予算 {b.TotalAmount:N0} 円が請負金額 {contract:N0} 円を上回っています (赤字の見込み)。"));
        }

        return issues;
    }

    public int SaveBudget(User actor, ProjectBudget b)
    {
        Recalculate(b);

        var errors = ValidateBudget(b).Where(i => i.IsError).ToList();
        if (errors.Count > 0)
            throw new BusinessException(string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}")));

        return _db.InTransaction((con, tx) =>
        {
            if (b.BudgetId == 0)
            {
                // 版番号は既存の最大 + 1
                var next = Convert.ToInt32(Database.Scalar(con, tx,
                    "SELECT ISNULL(MAX(Version), 0) + 1 FROM dbo.t_project_budget WHERE ProjectId = @Id;",
                    ("@Id", b.ProjectId)));
                b.Version = next;

                var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_project_budget
 (ProjectId, Version, Title, BudgetDate, TotalAmount, NetAmount, Status, IsCurrent,
  Remarks, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.BudgetId
VALUES (@Project, @Version, @Title, @Date, @Total, @Net, @Status, 0, @Remarks, @User, @User);",
                    ("@Project", b.ProjectId), ("@Version", b.Version), ("@Title", b.Title),
                    ("@Date", b.BudgetDate.Date), ("@Total", b.TotalAmount), ("@Net", b.NetAmount),
                    ("@Status", Codes.BudgetDraft), ("@Remarks", b.Remarks), ("@User", actor.UserId));

                b.BudgetId = Convert.ToInt32(id);
                AuditService.Log(con, tx, actor, "BUDGET_CREATED", "BUDGET", b.BudgetId.ToString(),
                    $"第{b.Version}版 {b.Title} {b.TotalAmount:N0}円");
            }
            else
            {
                var cur = Database.QueryFirst(con, tx,
                    "SELECT Status, RowVer FROM dbo.t_project_budget WITH (UPDLOCK) WHERE BudgetId = @Id;",
                    r => new { Status = r.GetString(0), RowVer = (byte[])r[1] }, ("@Id", b.BudgetId))
                    ?? throw new BusinessException("対象の実行予算が見つかりません。");

                if (cur.Status == Codes.BudgetFixed)
                    throw new BusinessException("確定した実行予算は編集できません。新しい版を作成してください。");

                if (b.RowVer is not null && !cur.RowVer.SequenceEqual(b.RowVer))
                    throw new BusinessException("他の利用者がこの予算を更新しました。画面を再表示してからやり直してください。");

                Database.Execute(con, tx, @"
UPDATE dbo.t_project_budget
SET Title = @Title, BudgetDate = @Date, TotalAmount = @Total, NetAmount = @Net,
    Remarks = @Remarks, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE BudgetId = @Id;",
                    ("@Id", b.BudgetId), ("@Title", b.Title), ("@Date", b.BudgetDate.Date),
                    ("@Total", b.TotalAmount), ("@Net", b.NetAmount), ("@Remarks", b.Remarks),
                    ("@User", actor.UserId));

                Database.Execute(con, tx,
                    "DELETE FROM dbo.t_project_budget_line WHERE BudgetId = @Id;", ("@Id", b.BudgetId));

                AuditService.Log(con, tx, actor, "BUDGET_UPDATED", "BUDGET", b.BudgetId.ToString(), b.Title);
            }

            foreach (var l in b.Lines)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_project_budget_line
 (BudgetId, [LineNo], CostCategory, ItemName, Spec, Quantity, UnitName, UnitPrice, Amount, Remarks)
VALUES (@Id, @No, @Cat, @Item, @Spec, @Qty, @Unit, @Price, @Amount, @Remarks);",
                    ("@Id", b.BudgetId), ("@No", l.LineNo), ("@Cat", l.CostCategory),
                    ("@Item", l.ItemName), ("@Spec", l.Spec), ("@Qty", l.Quantity),
                    ("@Unit", l.UnitName), ("@Price", l.UnitPrice), ("@Amount", l.Amount),
                    ("@Remarks", l.Remarks));
            }

            return b.BudgetId;
        });
    }

    /// <summary>実行予算を確定し、有効な版にする。前の有効版は自動的に外れる。</summary>
    public void FixBudget(User actor, int budgetId)
    {
        _db.InTransaction((con, tx) =>
        {
            var b = Database.QueryFirst(con, tx,
                "SELECT ProjectId, Version, Title, Status FROM dbo.t_project_budget WITH (UPDLOCK) WHERE BudgetId = @Id;",
                r => new { ProjectId = r.GetInt32(0), Version = r.GetInt32(1), Title = r.GetString(2), Status = r.GetString(3) },
                ("@Id", budgetId))
                ?? throw new BusinessException("対象の実行予算が見つかりません。");

            if (b.Status == Codes.BudgetFixed)
                throw new BusinessException("この実行予算は既に確定しています。");

            var lines = Convert.ToInt32(Database.Scalar(con, tx,
                "SELECT COUNT(*) FROM dbo.t_project_budget_line WHERE BudgetId = @Id;", ("@Id", budgetId)));
            if (lines == 0)
                throw new BusinessException("明細のない実行予算は確定できません。");

            // 有効な版は 1 つだけ
            Database.Execute(con, tx,
                "UPDATE dbo.t_project_budget SET IsCurrent = 0 WHERE ProjectId = @P AND IsCurrent = 1;",
                ("@P", b.ProjectId));

            Database.Execute(con, tx, @"
UPDATE dbo.t_project_budget
SET Status = @Status, IsCurrent = 1, FixedAt = SYSDATETIME(), FixedByUserId = @User,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE BudgetId = @Id;",
                ("@Id", budgetId), ("@Status", Codes.BudgetFixed), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "BUDGET_FIXED", "BUDGET", budgetId.ToString(),
                $"第{b.Version}版 {b.Title} を有効化");
        });
    }

    public void DeleteBudget(User actor, int budgetId)
    {
        _db.InTransaction((con, tx) =>
        {
            var status = Database.QueryFirst(con, tx,
                "SELECT Status FROM dbo.t_project_budget WITH (UPDLOCK) WHERE BudgetId = @Id;",
                r => r.GetString(0), ("@Id", budgetId))
                ?? throw new BusinessException("対象の実行予算が見つかりません。");

            if (status == Codes.BudgetFixed)
                throw new BusinessException("確定した実行予算は削除できません。");

            Database.Execute(con, tx, "DELETE FROM dbo.t_project_budget WHERE BudgetId = @Id;", ("@Id", budgetId));
            AuditService.Log(con, tx, actor, "BUDGET_DELETED", "BUDGET", budgetId.ToString(), null);
        });
    }

    /// <summary>新しい版を、直前の版の内容を引き継いで作る。</summary>
    public ProjectBudget CreateNextVersion(int projectId)
    {
        var latest = ListBudgets(projectId).FirstOrDefault();

        var budget = new ProjectBudget
        {
            ProjectId = projectId,
            Version = (latest?.Version ?? 0) + 1,
            Title = latest is null ? "当初予算" : $"第{latest.Version}回変更",
            BudgetDate = DateTime.Today,
            Status = Codes.BudgetDraft,
        };

        if (latest is not null)
        {
            foreach (var l in ListBudgetLines(latest.BudgetId))
            {
                budget.Lines.Add(new ProjectBudgetLine
                {
                    CostCategory = l.CostCategory,
                    ItemName = l.ItemName,
                    Spec = l.Spec,
                    Quantity = l.Quantity,
                    UnitName = l.UnitName,
                    UnitPrice = l.UnitPrice,
                    Remarks = l.Remarks,
                });
            }
        }

        return budget;
    }

    /*================================================================
     * 出来高査定
     *==============================================================*/

    private const string ProgressSelect = @"
SELECT g.ProgressId, g.ProjectId, p.ProjectCode, p.ProjectName, g.PeriodYm, g.AssessmentDate,
       g.ProgressRate, g.AssessedAmount, g.PreviousAmount, g.Status,
       g.AssessedByUserId, au.UserName AS AssessedByName, g.Remarks,
       g.CreatedAt, g.CreatedByUserId, g.UpdatedAt, g.UpdatedByUserId, g.RowVer
FROM dbo.t_project_progress g
INNER JOIN dbo.m_project p ON p.ProjectId = g.ProjectId
LEFT JOIN dbo.m_user au ON au.UserId = g.AssessedByUserId";

    private static ProjectProgress MapProgress(SqlDataReader r) => new()
    {
        ProgressId = Database.GetInt(r, "ProgressId"),
        ProjectId = Database.GetInt(r, "ProjectId"),
        ProjectCode = Database.GetStringOrNull(r, "ProjectCode"),
        ProjectName = Database.GetStringOrNull(r, "ProjectName"),
        PeriodYm = Database.GetString(r, "PeriodYm"),
        AssessmentDate = Database.GetDate(r, "AssessmentDate"),
        ProgressRate = Database.GetDecimal(r, "ProgressRate"),
        AssessedAmount = Database.GetDecimal(r, "AssessedAmount"),
        PreviousAmount = Database.GetDecimal(r, "PreviousAmount"),
        Status = Database.GetString(r, "Status"),
        AssessedByUserId = Database.GetIntOrNull(r, "AssessedByUserId"),
        AssessedByName = Database.GetStringOrNull(r, "AssessedByName"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    public List<ProjectProgress> ListProgress(int? projectId, string? periodYm) => _db.Query(ProgressSelect + @"
WHERE (@Project IS NULL OR g.ProjectId = @Project)
  AND (@Period IS NULL OR g.PeriodYm = @Period)
ORDER BY g.PeriodYm DESC, p.ProjectCode;",
        MapProgress, ("@Project", projectId), ("@Period", periodYm));

    public ProjectProgress? GetProgress(int progressId) =>
        _db.QueryFirst(ProgressSelect + " WHERE g.ProgressId = @Id;", MapProgress, ("@Id", progressId));

    /// <summary>
    /// 査定を作る。前回までの累計を引き継ぎ、当月分の増加が分かるようにする。
    /// </summary>
    public ProjectProgress CreateProgress(int projectId, string periodYm)
    {
        var previous = _db.QueryFirst(@"
SELECT TOP 1 AssessedAmount, ProgressRate FROM dbo.t_project_progress
WHERE ProjectId = @Id AND PeriodYm < @Period AND Status = @Fixed
ORDER BY PeriodYm DESC;",
            r => new { Amount = r.GetDecimal(0), Rate = r.GetDecimal(1) },
            ("@Id", projectId), ("@Period", periodYm), ("@Fixed", Codes.BudgetFixed));

        return new ProjectProgress
        {
            ProjectId = projectId,
            PeriodYm = periodYm,
            AssessmentDate = DateTime.Today,
            PreviousAmount = previous?.Amount ?? 0m,
            ProgressRate = previous?.Rate ?? 0m,
            AssessedAmount = previous?.Amount ?? 0m,
            Status = Codes.BudgetDraft,
        };
    }

    public int SaveProgress(User actor, ProjectProgress g)
    {
        if (g.ProgressRate < 0 || g.ProgressRate > 100)
            throw new BusinessException("出来高率は 0〜100% の範囲で入力してください。");
        if (g.AssessedAmount < g.PreviousAmount)
            throw new BusinessException(
                $"累計出来高 {g.AssessedAmount:N0} 円が前回の累計 {g.PreviousAmount:N0} 円を下回っています。");

        return _db.InTransaction((con, tx) =>
        {
            if (g.ProgressId == 0)
            {
                var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_project_progress
 (ProjectId, PeriodYm, AssessmentDate, ProgressRate, AssessedAmount, PreviousAmount,
  Status, AssessedByUserId, Remarks, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.ProgressId
VALUES (@Project, @Period, @Date, @Rate, @Amount, @Prev, @Status, @User, @Remarks, @User, @User);",
                    ("@Project", g.ProjectId), ("@Period", g.PeriodYm), ("@Date", g.AssessmentDate.Date),
                    ("@Rate", g.ProgressRate), ("@Amount", g.AssessedAmount), ("@Prev", g.PreviousAmount),
                    ("@Status", Codes.BudgetDraft), ("@User", actor.UserId), ("@Remarks", g.Remarks));

                g.ProgressId = Convert.ToInt32(id);
                AuditService.Log(con, tx, actor, "PROGRESS_CREATED", "PROGRESS", g.ProgressId.ToString(),
                    $"{g.PeriodText} 出来高 {g.ProgressRate:0.##}%");
            }
            else
            {
                var status = Database.QueryFirst(con, tx,
                    "SELECT Status FROM dbo.t_project_progress WITH (UPDLOCK) WHERE ProgressId = @Id;",
                    r => r.GetString(0), ("@Id", g.ProgressId))
                    ?? throw new BusinessException("対象の査定が見つかりません。");

                if (status == Codes.BudgetFixed)
                    throw new BusinessException("確定した査定は編集できません。");

                Database.Execute(con, tx, @"
UPDATE dbo.t_project_progress
SET AssessmentDate = @Date, ProgressRate = @Rate, AssessedAmount = @Amount,
    Remarks = @Remarks, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE ProgressId = @Id;",
                    ("@Id", g.ProgressId), ("@Date", g.AssessmentDate.Date), ("@Rate", g.ProgressRate),
                    ("@Amount", g.AssessedAmount), ("@Remarks", g.Remarks), ("@User", actor.UserId));

                AuditService.Log(con, tx, actor, "PROGRESS_UPDATED", "PROGRESS", g.ProgressId.ToString(),
                    $"{g.PeriodText} {g.ProgressRate:0.##}%");
            }

            return g.ProgressId;
        });
    }

    /// <summary>査定を確定する。以後この月の出来高は変更できない。</summary>
    public void FixProgress(User actor, int progressId)
    {
        _db.InTransaction((con, tx) =>
        {
            var g = Database.QueryFirst(con, tx,
                "SELECT PeriodYm, Status, ProgressRate FROM dbo.t_project_progress WITH (UPDLOCK) WHERE ProgressId = @Id;",
                r => new { Period = r.GetString(0), Status = r.GetString(1), Rate = r.GetDecimal(2) },
                ("@Id", progressId))
                ?? throw new BusinessException("対象の査定が見つかりません。");

            if (g.Status == Codes.BudgetFixed)
                throw new BusinessException("この査定は既に確定しています。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_project_progress
SET Status = @Status, AssessedByUserId = @User, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE ProgressId = @Id;",
                ("@Id", progressId), ("@Status", Codes.BudgetFixed), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "PROGRESS_FIXED", "PROGRESS", progressId.ToString(),
                $"{g.Period} {g.Rate:0.##}% を確定");
        });
    }

    public void DeleteProgress(User actor, int progressId)
    {
        _db.InTransaction((con, tx) =>
        {
            var status = Database.QueryFirst(con, tx,
                "SELECT Status FROM dbo.t_project_progress WITH (UPDLOCK) WHERE ProgressId = @Id;",
                r => r.GetString(0), ("@Id", progressId))
                ?? throw new BusinessException("対象の査定が見つかりません。");

            if (status == Codes.BudgetFixed)
                throw new BusinessException("確定した査定は削除できません。");

            Database.Execute(con, tx, "DELETE FROM dbo.t_project_progress WHERE ProgressId = @Id;",
                ("@Id", progressId));
            AuditService.Log(con, tx, actor, "PROGRESS_DELETED", "PROGRESS", progressId.ToString(), null);
        });
    }

    /*================================================================
     * 工事進行基準の収益計上
     *==============================================================*/

    public List<ProjectRevenue> ListRevenue(int? projectId, int? fiscalYear) => _db.Query(@"
SELECT r.ProjectRevenueId, r.ProjectId, p.ProjectCode, p.ProjectName, r.FiscalYear, r.PeriodNo,
       r.RecognizedRate, r.RevenueAmount, r.CostAmount, r.JournalId, j.JournalNo, r.Status,
       r.Remarks, r.CreatedAt, r.CreatedByUserId
FROM dbo.t_project_revenue r
INNER JOIN dbo.m_project p ON p.ProjectId = r.ProjectId
LEFT JOIN dbo.t_journal j ON j.JournalId = r.JournalId
WHERE (@Project IS NULL OR r.ProjectId = @Project)
  AND (@Year IS NULL OR r.FiscalYear = @Year)
ORDER BY r.FiscalYear DESC, r.PeriodNo DESC, p.ProjectCode;",
        r => new ProjectRevenue
        {
            ProjectRevenueId = Database.GetInt(r, "ProjectRevenueId"),
            ProjectId = Database.GetInt(r, "ProjectId"),
            ProjectCode = Database.GetStringOrNull(r, "ProjectCode"),
            ProjectName = Database.GetStringOrNull(r, "ProjectName"),
            FiscalYear = Database.GetInt(r, "FiscalYear"),
            PeriodNo = Database.GetInt(r, "PeriodNo"),
            RecognizedRate = Database.GetDecimal(r, "RecognizedRate"),
            RevenueAmount = Database.GetDecimal(r, "RevenueAmount"),
            CostAmount = Database.GetDecimal(r, "CostAmount"),
            JournalId = Database.GetIntOrNull(r, "JournalId"),
            JournalNo = Database.GetStringOrNull(r, "JournalNo"),
            Status = Database.GetString(r, "Status"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
            CreatedAt = Database.GetDate(r, "CreatedAt"),
            CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        },
        ("@Project", projectId), ("@Year", fiscalYear));

    /// <summary>
    /// 工事進行基準で当期に計上する収益と原価を計算する。
    ///
    ///   累計収益 = 請負金額 (税抜) × 進捗率
    ///   累計原価 = 実行予算 (税抜) × 進捗率
    ///   当期の計上額 = 累計 − 前期までの計上済み
    /// </summary>
    public ProjectRevenue CalculateRevenue(int projectId, int fiscalYear, int periodNo, decimal progressRate)
    {
        var project = _db.QueryFirst(
            "SELECT ContractAmount, RecognitionMethod FROM dbo.m_project WHERE ProjectId = @Id;",
            r => new { Contract = r.GetDecimal(0), Method = r.GetString(1) }, ("@Id", projectId))
            ?? throw new BusinessException("対象の工事が見つかりません。");

        if (project.Method != Codes.RecogPercentage)
            throw new BusinessException("この工事は工事完成基準です。工事進行基準の工事を選んでください。");

        var budget = GetCurrentBudget(projectId, withLines: false);
        if (budget is null)
            throw new BusinessException("有効な実行予算がありません。先に実行予算を確定してください。");

        // 請負金額は税込で持っているため、収益は税抜に直して計上する
        var taxes = _master.ListTaxClasses(activeOnly: false)
            .ToDictionary(t => t.TaxCode, StringComparer.OrdinalIgnoreCase);
        var mode = TaxCalculator.ParseRounding(_master.GetConfig(Codes.CfgTaxRounding, "FLOOR"));
        var salesTax = _master.GetConfig(Codes.CfgProductSalesTax, "T10S");

        var contractNet = taxes.TryGetValue(salesTax, out var t)
            ? TaxCalculator.Calculate(project.Contract, t, true, 1m, mode).NetAmount
            : project.Contract;

        var already = _db.QueryFirst(@"
SELECT ISNULL(SUM(RevenueAmount), 0), ISNULL(SUM(CostAmount), 0)
FROM dbo.t_project_revenue
WHERE ProjectId = @Id AND Status = @Posted;",
            r => new { Revenue = r.GetDecimal(0), Cost = r.GetDecimal(1) },
            ("@Id", projectId), ("@Posted", Codes.AllocPosted))
            ?? new { Revenue = 0m, Cost = 0m };

        var rate = progressRate / 100m;
        var cumulativeRevenue = decimal.Round(contractNet * rate, 0, MidpointRounding.AwayFromZero);
        var cumulativeCost = decimal.Round(budget.NetAmount * rate, 0, MidpointRounding.AwayFromZero);

        return new ProjectRevenue
        {
            ProjectId = projectId,
            FiscalYear = fiscalYear,
            PeriodNo = periodNo,
            RecognizedRate = progressRate,
            RevenueAmount = cumulativeRevenue - already.Revenue,
            CostAmount = cumulativeCost - already.Cost,
            Status = Codes.BudgetDraft,
        };
    }

    /// <summary>
    /// 工事進行基準の収益・原価を計上する。
    ///   借) 完成工事未収入金 / 貸) 完成工事高
    ///   借) 完成工事原価     / 貸) 未成工事支出金
    /// </summary>
    public int PostRevenue(User actor, ProjectRevenue rev, DateTime journalDate, bool postJournal)
    {
        if (!actor.IsAccountingStaff)
            throw new BusinessException("収益の計上は経理・システム管理者だけが実行できます。");

        if (rev.RevenueAmount <= 0m && rev.CostAmount <= 0m)
            throw new BusinessException("計上する金額がありません。進捗率を確認してください。");

        return _db.InTransaction((con, tx) =>
        {
            var project = Database.QueryFirst(con, tx,
                "SELECT ProjectCode, ProjectName, DeptCode, PartnerCode FROM dbo.m_project WHERE ProjectId = @Id;",
                r => new { Code = r.GetString(0), Name = r.GetString(1), Dept = r.GetString(2), Partner = r.GetString(3) },
                ("@Id", rev.ProjectId))
                ?? throw new BusinessException("対象の工事が見つかりません。");

            var duplicated = Database.Scalar(con, tx, @"
SELECT 1 FROM dbo.t_project_revenue
WHERE ProjectId = @Id AND FiscalYear = @Y AND PeriodNo = @P;",
                ("@Id", rev.ProjectId), ("@Y", rev.FiscalYear), ("@P", rev.PeriodNo));

            if (duplicated is not null)
                throw new BusinessException($"{rev.FiscalYear}年度 第{rev.PeriodNo}期は既に計上されています。");

            var receivable = _master.GetConfig("ACC_RECEIVABLE_PROJECT", "1150");
            var sales = _master.GetConfig(Codes.CfgAccProjectSales, "4110");
            var cogs = _master.GetConfig(Codes.CfgAccProjectCogs, "5110");
            var wip = _master.GetConfig(Codes.CfgAccProjectWip, "1310");

            var journal = new Journal
            {
                JournalDate = journalDate.Date,
                JournalType = Codes.JnlNormal,
                Description = $"工事進行基準 {project.Code} {project.Name} (進捗 {rev.RecognizedRate:0.##}%)",
                Status = Codes.JnlDraft,
            };

            var no = 1;
            if (rev.RevenueAmount > 0m)
            {
                journal.Lines.Add(new JournalLine
                {
                    LineNo = no++, DrCr = Codes.Debit, AccountCode = receivable,
                    DeptCode = project.Dept, PartnerCode = project.Partner, ProjectId = rev.ProjectId,
                    Amount = rev.RevenueAmount, Description = "工事進行基準による売上計上",
                });
                journal.Lines.Add(new JournalLine
                {
                    LineNo = no++, DrCr = Codes.Credit, AccountCode = sales,
                    DeptCode = project.Dept, PartnerCode = project.Partner, ProjectId = rev.ProjectId,
                    Amount = rev.RevenueAmount, Description = "完成工事高",
                });
            }

            if (rev.CostAmount > 0m)
            {
                journal.Lines.Add(new JournalLine
                {
                    LineNo = no++, DrCr = Codes.Debit, AccountCode = cogs,
                    DeptCode = project.Dept, ProjectId = rev.ProjectId,
                    Amount = rev.CostAmount, Description = "工事進行基準による原価計上",
                });
                journal.Lines.Add(new JournalLine
                {
                    LineNo = no++, DrCr = Codes.Credit, AccountCode = wip,
                    DeptCode = project.Dept, ProjectId = rev.ProjectId,
                    Amount = rev.CostAmount, Description = "未成工事支出金の取崩",
                });
            }

            journal.Recalculate();

            var journalId = JournalService.CreateInternal(con, tx, actor, journal);
            if (postJournal) JournalService.PostInternal(con, tx, actor, journalId);

            var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_project_revenue
 (ProjectId, FiscalYear, PeriodNo, RecognizedRate, RevenueAmount, CostAmount,
  JournalId, Status, Remarks, CreatedByUserId)
OUTPUT INSERTED.ProjectRevenueId
VALUES (@Project, @Y, @P, @Rate, @Rev, @Cost, @Journal, @Status, @Remarks, @User);",
                ("@Project", rev.ProjectId), ("@Y", rev.FiscalYear), ("@P", rev.PeriodNo),
                ("@Rate", rev.RecognizedRate), ("@Rev", rev.RevenueAmount), ("@Cost", rev.CostAmount),
                ("@Journal", journalId), ("@Status", Codes.AllocPosted), ("@Remarks", rev.Remarks),
                ("@User", actor.UserId));

            rev.ProjectRevenueId = Convert.ToInt32(id);
            rev.JournalId = journalId;
            rev.Status = Codes.AllocPosted;

            AuditService.Log(con, tx, actor, "PROJECT_REVENUE_POSTED", "PROJECT", rev.ProjectId.ToString(),
                $"{project.Code} {rev.FiscalYear}年度第{rev.PeriodNo}期 収益 {rev.RevenueAmount:N0}円 / 原価 {rev.CostAmount:N0}円");

            return rev.ProjectRevenueId;
        });
    }
}
