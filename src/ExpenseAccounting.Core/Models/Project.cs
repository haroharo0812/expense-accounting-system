namespace ExpenseAccounting.Core.Models;

/// <summary>
/// 工事マスタ。
///
/// 工事ごとに原価を集め、完成したら未成工事支出金から完成工事原価へ振り替える。
/// 工事進行基準を選んだ工事は、出来高査定の進捗率に応じて期ごとに収益と原価を計上する。
/// </summary>
public sealed class Project
{
    public int ProjectId { get; set; }
    public string ProjectCode { get; set; } = "";
    public string ProjectName { get; set; } = "";
    public string? ProjectKana { get; set; }
    public string PartnerCode { get; set; } = "";
    public string? PartnerName { get; set; }
    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }
    public int? ManagerUserId { get; set; }
    public string? ManagerName { get; set; }
    public string? SiteAddress { get; set; }

    /// <summary>請負金額 (税込)。</summary>
    public decimal ContractAmount { get; set; }

    public DateTime? ContractDate { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public DateTime? ActualEndDate { get; set; }

    public string RecognitionMethod { get; set; } = Codes.RecogCompleted;
    public bool IsJv { get; set; }

    /// <summary>JV における自社の出資比率 (%)。</summary>
    public decimal JvShareRate { get; set; } = 100m;

    public bool IsSponsor { get; set; } = true;
    public string Status { get; set; } = Codes.PjPlanned;
    public int? TransferJournalId { get; set; }
    public string? TransferJournalNo { get; set; }
    public string? Remarks { get; set; }
    public bool IsActive { get; set; } = true;
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    public List<ProjectJvMember> JvMembers { get; set; } = new();

    public string StatusName => Codes.ProjectStatusName(Status);
    public string RecognitionName => Codes.RecognitionName(RecognitionMethod);

    /// <summary>工事進行基準か。</summary>
    public bool IsPercentage => RecognitionMethod == Codes.RecogPercentage;

    /// <summary>原価を計上できる状態か。</summary>
    public bool AcceptsCost => Status is Codes.PjOrdered or Codes.PjActive;

    /// <summary>編集できる状態か。</summary>
    public bool IsEditable => Status is not (Codes.PjClosed or Codes.PjCanceled);

    /// <summary>JV の場合、自社の取り分に按分した請負金額。</summary>
    public decimal SelfContractAmount =>
        IsJv ? decimal.Round(ContractAmount * JvShareRate / 100m, 0, MidpointRounding.AwayFromZero)
             : ContractAmount;

    public string DisplayName => $"{ProjectCode} {ProjectName}";

    public override string ToString() => DisplayName;
}

/// <summary>JV (共同企業体) の構成員と出資比率。</summary>
public sealed class ProjectJvMember
{
    public int ProjectJvId { get; set; }
    public int ProjectId { get; set; }
    public string? PartnerCode { get; set; }
    public string MemberName { get; set; } = "";
    public decimal ShareRate { get; set; }
    public bool IsSelf { get; set; }
    public bool IsSponsor { get; set; }
    public string? Remarks { get; set; }

    public string RoleName => IsSponsor ? "幹事会社" : "構成員";

    public override string ToString() => $"{MemberName} {ShareRate:0.##}%";
}

/// <summary>実行予算 (版管理)。着工前に組み、変更のたびに版を上げる。</summary>
public sealed class ProjectBudget
{
    public int BudgetId { get; set; }
    public int ProjectId { get; set; }
    public string? ProjectCode { get; set; }
    public string? ProjectName { get; set; }
    public int Version { get; set; } = 1;
    public string Title { get; set; } = "当初予算";
    public DateTime BudgetDate { get; set; } = DateTime.Today;
    public decimal TotalAmount { get; set; }
    public decimal NetAmount { get; set; }
    public string Status { get; set; } = Codes.BudgetDraft;
    public bool IsCurrent { get; set; }
    public DateTime? FixedAt { get; set; }
    public int? FixedByUserId { get; set; }
    public string? FixedByName { get; set; }
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    public List<ProjectBudgetLine> Lines { get; set; } = new();

    public bool IsFixed => Status == Codes.BudgetFixed;
    public string StatusName => IsFixed ? "確定" : "作成中";

    /// <summary>原価区分ごとの合計 (税込)。</summary>
    public decimal AmountOf(string costCategory) =>
        Lines.Where(l => l.CostCategory == costCategory).Sum(l => l.Amount);
}

/// <summary>実行予算の明細。</summary>
public sealed class ProjectBudgetLine
{
    public int BudgetLineId { get; set; }
    public int BudgetId { get; set; }
    public int LineNo { get; set; }
    public string CostCategory { get; set; } = Codes.CostMaterial;
    public string ItemName { get; set; } = "";
    public string? Spec { get; set; }
    public decimal Quantity { get; set; } = 1m;
    public string? UnitName { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
    public string? Remarks { get; set; }

    public string CostCategoryName => Codes.CostCategoryName(CostCategory);
}

/// <summary>出来高査定。月次で累計の進捗率と出来高金額を確定する。</summary>
public sealed class ProjectProgress
{
    public int ProgressId { get; set; }
    public int ProjectId { get; set; }
    public string? ProjectCode { get; set; }
    public string? ProjectName { get; set; }
    public string PeriodYm { get; set; } = DateTime.Today.ToString("yyyyMM");
    public DateTime AssessmentDate { get; set; } = DateTime.Today;

    /// <summary>累計の出来高率 (%)。</summary>
    public decimal ProgressRate { get; set; }

    /// <summary>累計の出来高金額 (税抜)。</summary>
    public decimal AssessedAmount { get; set; }

    /// <summary>前回までの累計出来高。当月の増加分を出すために持つ。</summary>
    public decimal PreviousAmount { get; set; }

    public string Status { get; set; } = Codes.BudgetDraft;
    public int? AssessedByUserId { get; set; }
    public string? AssessedByName { get; set; }
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    public bool IsFixed => Status == Codes.BudgetFixed;
    public string StatusName => IsFixed ? "確定" : "査定中";

    /// <summary>当月の出来高 (累計 − 前回累計)。</summary>
    public decimal MonthlyAmount => AssessedAmount - PreviousAmount;

    public string PeriodText => PeriodYm.Length == 6
        ? $"{PeriodYm[..4]}年{PeriodYm[4..]}月"
        : PeriodYm;
}

/// <summary>工数。誰がどの工事に何時間かかったか。</summary>
public sealed class ProjectLabor
{
    public int LaborId { get; set; }
    public int ProjectId { get; set; }
    public string? ProjectCode { get; set; }
    public string? ProjectName { get; set; }
    public int UserId { get; set; }
    public string? UserName { get; set; }
    public DateTime WorkDate { get; set; } = DateTime.Today;
    public decimal Hours { get; set; }
    public decimal HourlyRate { get; set; }
    public decimal Amount { get; set; }
    public string? WorkType { get; set; }
    public string? Description { get; set; }
    public int? JournalId { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }

    /// <summary>労務費として振替済みか。</summary>
    public bool IsTransferred => JournalId is not null;
}

/// <summary>工事進行基準による収益・原価の計上。</summary>
public sealed class ProjectRevenue
{
    public int ProjectRevenueId { get; set; }
    public int ProjectId { get; set; }
    public string? ProjectCode { get; set; }
    public string? ProjectName { get; set; }
    public int FiscalYear { get; set; }
    public int PeriodNo { get; set; }
    public decimal RecognizedRate { get; set; }
    public decimal RevenueAmount { get; set; }
    public decimal CostAmount { get; set; }
    public int? JournalId { get; set; }
    public string? JournalNo { get; set; }
    public string Status { get; set; } = Codes.BudgetDraft;
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }

    public bool IsPosted => Status == Codes.AllocPosted;
    public string StatusName => IsPosted ? "計上済" : "未計上";
    public decimal GrossProfit => RevenueAmount - CostAmount;
}

/// <summary>配賦基準。共通費をどの規則で工事へ配るか。</summary>
public sealed class AllocationRule
{
    public string RuleCode { get; set; } = "";
    public string RuleName { get; set; } = "";
    public string SourceAccount { get; set; } = "";
    public string? SourceAccountName { get; set; }
    public string TargetAccount { get; set; } = "";
    public string? TargetAccountName { get; set; }
    public string BasisType { get; set; } = Codes.BasisCost;
    public string? TargetStatus { get; set; }
    public string? Description { get; set; }
    public int DisplayOrder { get; set; } = 100;
    public bool IsActive { get; set; } = true;

    public string BasisName => Codes.BasisTypeName(BasisType);

    public override string ToString() => $"{RuleCode} {RuleName}";
}

/// <summary>配賦の実行結果。</summary>
public sealed class Allocation
{
    public int AllocationId { get; set; }
    public string RuleCode { get; set; } = "";
    public string? RuleName { get; set; }
    public string PeriodYm { get; set; } = "";
    public decimal SourceAmount { get; set; }
    public int ProjectCount { get; set; }
    public int? JournalId { get; set; }
    public string? JournalNo { get; set; }
    public string Status { get; set; } = Codes.AllocDraft;
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }

    public List<AllocationLine> Lines { get; set; } = new();

    public bool IsPosted => Status == Codes.AllocPosted;

    public string StatusName => Status switch
    {
        Codes.AllocPosted => "計上済",
        Codes.AllocCanceled => "取消",
        _ => "未計上",
    };

    public string PeriodText => PeriodYm.Length == 6
        ? $"{PeriodYm[..4]}年{PeriodYm[4..]}月"
        : PeriodYm;
}

/// <summary>配賦の明細 (工事ごとの配賦額)。</summary>
public sealed class AllocationLine
{
    public int AllocationLineId { get; set; }
    public int AllocationId { get; set; }
    public int ProjectId { get; set; }
    public string? ProjectCode { get; set; }
    public string? ProjectName { get; set; }
    public decimal BasisValue { get; set; }
    public decimal Ratio { get; set; }
    public decimal Amount { get; set; }

    public decimal RatioPercent => decimal.Round(Ratio * 100m, 2, MidpointRounding.AwayFromZero);
}

/// <summary>工事の予算・実績・進捗をまとめた行 (v_project_cost)。</summary>
public sealed class ProjectCostRow
{
    public int ProjectId { get; set; }
    public string ProjectCode { get; set; } = "";
    public string ProjectName { get; set; } = "";
    public string PartnerCode { get; set; } = "";
    public string PartnerName { get; set; } = "";
    public string DeptCode { get; set; } = "";
    public string Status { get; set; } = "";
    public string RecognitionMethod { get; set; } = "";
    public decimal ContractAmount { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }
    public DateTime? ActualEndDate { get; set; }
    public decimal BudgetAmount { get; set; }
    public decimal ActualCost { get; set; }
    public decimal LaborCost { get; set; }
    public decimal LaborHours { get; set; }
    public decimal ProgressRate { get; set; }
    public decimal AssessedAmount { get; set; }
    public decimal RecognizedRevenue { get; set; }
    public decimal RecognizedCost { get; set; }

    public string StatusName => Codes.ProjectStatusName(Status);
    public string RecognitionName => Codes.RecognitionName(RecognitionMethod);

    /// <summary>実行予算に対する消化率 (%)。</summary>
    public decimal CostRate =>
        BudgetAmount == 0m ? 0m : Math.Round(ActualCost * 100m / BudgetAmount, 1, MidpointRounding.AwayFromZero);

    /// <summary>予算の残り。マイナスなら予算超過。</summary>
    public decimal BudgetRemaining => BudgetAmount - ActualCost;

    public bool IsOverBudget => BudgetAmount > 0m && ActualCost > BudgetAmount;

    /// <summary>完成時の見込み利益 (請負金額 − 実行予算)。</summary>
    public decimal PlannedProfit => ContractAmount - BudgetAmount;
}

/// <summary>工事の検索条件。</summary>
public sealed class ProjectFilter
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Status { get; set; }
    public string? PartnerCode { get; set; }
    public string? DeptCode { get; set; }
    public int? ManagerUserId { get; set; }
    public string? Keyword { get; set; }
    public bool ActiveOnly { get; set; }
}
