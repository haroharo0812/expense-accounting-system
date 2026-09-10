using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 承認ルートの組み立て。経費精算と汎用申請 (稟議など) で共通に使う。
///
/// m_approval_rule を RuleGroup と金額で絞り込み、StepNo 順に承認ステップを展開する。
/// 申請者自身が承認者になるステップは自動的にスキップする。
/// </summary>
public static class ApprovalRouteBuilder
{
    /// <summary>経費精算の承認ルート系統。</summary>
    public const string GroupExpense = "EXPENSE";

    public static List<ApprovalTask> Build(
        SqlConnection con, SqlTransaction tx,
        string ruleGroup, decimal amount, string deptCode, string deptName, int applicantUserId)
    {
        var rules = Database.Query(con, tx, @"
SELECT StepNo, StepName, ApproverType, ApproverRole, ApproverUserId
FROM dbo.m_approval_rule
WHERE IsActive = 1
  AND RuleGroup = @Group
  AND @Amount >= MinAmount
  AND @Amount <= MaxAmount
ORDER BY StepNo;", r => new
        {
            StepNo = r.GetInt32(0),
            StepName = r.GetString(1),
            Type = r.GetString(2),
            Role = r.IsDBNull(3) ? null : r.GetString(3),
            UserId = r.IsDBNull(4) ? (int?)null : r.GetInt32(4),
        }, ("@Group", ruleGroup), ("@Amount", amount));

        if (rules.Count == 0)
            throw new BusinessException(
                $"承認ルートが定義されていません。(系統 {ruleGroup} / 金額 {amount:N0} 円)\n承認ルートマスタを確認してください。");

        var managerId = Database.Scalar(con, tx,
            "SELECT ManagerUserId FROM dbo.m_department WHERE DeptCode = @D;", ("@D", deptCode)) as int?;

        var tasks = new List<ApprovalTask>();

        foreach (var rule in rules)
        {
            var task = new ApprovalTask
            {
                StepNo = rule.StepNo,
                StepName = rule.StepName,
                ApproverType = rule.Type,
                ApproverRole = rule.Role,
                Status = Codes.TaskWaiting,
            };

            switch (rule.Type)
            {
                case Codes.ApproverDeptManager:
                    if (managerId is null)
                        throw new BusinessException($"部門 '{deptName}' に部門長が設定されていません。管理者に連絡してください。");
                    task.ApproverUserId = managerId;
                    break;

                case Codes.ApproverUser:
                    if (rule.UserId is null)
                        throw new BusinessException($"承認ルート「{rule.StepName}」の承認者が設定されていません。");
                    task.ApproverUserId = rule.UserId;
                    break;

                case Codes.ApproverRole:
                    if (string.IsNullOrWhiteSpace(rule.Role))
                        throw new BusinessException($"承認ルート「{rule.StepName}」のロールが設定されていません。");
                    var count = Convert.ToInt32(Database.Scalar(con, tx,
                        "SELECT COUNT(*) FROM dbo.m_user WHERE RoleCode = @R AND IsActive = 1 AND UserId <> @Me;",
                        ("@R", rule.Role), ("@Me", applicantUserId)));
                    if (count == 0)
                        throw new BusinessException($"承認ルート「{rule.StepName}」を担当できる利用者がいません。管理者に連絡してください。");
                    task.ApproverUserId = null;
                    break;
            }

            // 申請者自身が承認者になるステップは自動的にスキップする
            if (task.ApproverUserId == applicantUserId)
            {
                task.Status = Codes.TaskSkipped;
                task.ActedByUserId = applicantUserId;
                task.ActedAt = DateTime.Now;
                task.Comment = "申請者本人のため自動スキップ";
            }

            tasks.Add(task);
        }

        return tasks;
    }

    /// <summary>指定の利用者がこのステップを承認できるか。</summary>
    public static bool CanAct(User actor, string approverType, string? approverRole, int? approverUserId)
        => actor.IsAdmin
           || (approverUserId is { } uid && uid == actor.UserId)
           || (approverType == Codes.ApproverRole && approverRole == actor.RoleCode);
}
