namespace ExpenseAccounting.Core.Models;

public sealed class Department
{
    public string DeptCode { get; set; } = "";
    public string DeptName { get; set; } = "";
    public string? ParentDeptCode { get; set; }
    public int? ManagerUserId { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public override string ToString() => $"{DeptCode} {DeptName}";
}

public sealed class User
{
    public int UserId { get; set; }
    public string LoginId { get; set; } = "";
    public string UserName { get; set; } = "";
    public string RoleCode { get; set; } = Codes.RoleEmployee;
    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }
    public string? Email { get; set; }

    /// <summary>Microsoft Entra ID のオブジェクト ID (サインイン時の照合キー)。</summary>
    public string? EntraObjectId { get; set; }

    public string? BankCode { get; set; }
    public string? BranchCode { get; set; }
    public string? BankAccountType { get; set; }
    public string? BankAccountNo { get; set; }
    public string? BankAccountKana { get; set; }
    public bool IsActive { get; set; } = true;

    public string RoleName => Codes.RoleName(RoleCode);

    /// <summary>Entra ID のアカウントと紐づいているか。</summary>
    public bool HasEntraLink => !string.IsNullOrWhiteSpace(EntraObjectId);

    /// <summary>経理系の権限 (仕訳・決算・支払) を持つか。</summary>
    public bool IsAccountingStaff => RoleCode is Codes.RoleAccounting or Codes.RoleAdmin;

    /// <summary>マスタ保守・監査ログ閲覧の権限を持つか。</summary>
    public bool IsAdmin => RoleCode == Codes.RoleAdmin;

    public override string ToString() => $"{UserName} ({LoginId})";
}

public sealed class Account
{
    public string AccountCode { get; set; } = "";
    public string AccountName { get; set; } = "";
    public string? AccountKana { get; set; }
    public byte AccountType { get; set; }
    public char NormalBalance { get; set; } = Codes.Debit;
    public string StatementType { get; set; } = Codes.StBs;
    public string? BsCategory { get; set; }
    public string? PlCategory { get; set; }
    public int DisplayOrder { get; set; }
    public bool RequiresDept { get; set; }
    public bool RequiresPartner { get; set; }
    public bool IsTaxAccount { get; set; }
    public bool IsControl { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// 費用の性質。管理会計で限界利益と損益分岐点を出すのに使う。
    /// VARIABLE = 売上に比例して動く / FIXED = 売上と関係なく発生する / NONE = 対象外。
    /// </summary>
    public string CostBehavior { get; set; } = Codes.CostNone;

    public string AccountTypeName => AccountType switch
    {
        Codes.TypeAsset     => "資産",
        Codes.TypeLiability => "負債",
        Codes.TypeEquity    => "純資産",
        Codes.TypeRevenue   => "収益",
        Codes.TypeExpense   => "費用",
        _                   => "",
    };

    /// <summary>借方に計上したときの残高への符号 (+1 なら借方残高が増える方向)。</summary>
    public int DebitSign => NormalBalance == Codes.Debit ? 1 : -1;

    public string CostBehaviorName => Codes.CostBehaviorName(CostBehavior);
    public bool IsVariableCost => CostBehavior == Codes.CostVariable;
    public bool IsFixedCost => CostBehavior == Codes.CostFixed;

    public override string ToString() => $"{AccountCode} {AccountName}";
}

public sealed class TaxClass
{
    public string TaxCode { get; set; } = "";
    public string TaxName { get; set; } = "";
    public byte TaxType { get; set; }
    public decimal TaxRate { get; set; }

    /// <summary>消費税申告で国税分を求めるための税率 (10% なら 0.078)。</summary>
    public decimal NationalRate { get; set; }

    public bool IsIncluded { get; set; } = true;
    public bool IsDeductible { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public override string ToString() => $"{TaxCode} {TaxName}";
}

public sealed class Partner
{
    public string PartnerCode { get; set; } = "";
    public string PartnerName { get; set; } = "";
    public string? PartnerKana { get; set; }
    public string? InvoiceRegNo { get; set; }
    public string? BankCode { get; set; }
    public string? BranchCode { get; set; }
    public string? BankAccountType { get; set; }
    public string? BankAccountNo { get; set; }
    public string? BankAccountKana { get; set; }
    public int? ClosingDay { get; set; }
    public int? PaymentMonthOffset { get; set; }
    public int? PaymentDay { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>
    /// この取引先がグループ会社そのものである場合の会社コード。
    /// 連結決算で内部取引を抜き出すときに使う。自社は入れない。
    /// </summary>
    public string? GroupCompanyCode { get; set; }

    /// <summary>グループ会社との取引か。</summary>
    public bool IsGroupCompany => !string.IsNullOrWhiteSpace(GroupCompanyCode);

    public bool HasInvoiceReg => !string.IsNullOrWhiteSpace(InvoiceRegNo);

    public bool HasPaymentTerms => ClosingDay is not null && PaymentMonthOffset is not null && PaymentDay is not null;

    public string PaymentTermsText => HasPaymentTerms
        ? $"{DayText(ClosingDay!.Value)}締 {PaymentMonthOffset}ヶ月後{DayText(PaymentDay!.Value)}払"
        : "";

    /// <summary>
    /// 支払条件から支払期日を求める。
    /// 締日を過ぎた取引は翌月締めとし、締め月の <c>PaymentMonthOffset</c> ヶ月後の支払日を返す。
    /// 支払条件が未設定の取引先は翌月末とする。
    /// </summary>
    public DateTime CalculateDueDate(DateTime transactionDate)
    {
        var d = transactionDate.Date;

        if (!HasPaymentTerms)
            return EndOfMonth(new DateTime(d.Year, d.Month, 1).AddMonths(1));

        var closing = ClosingDay!.Value;
        var closingMonth = new DateTime(d.Year, d.Month, 1);
        if (d.Day > Math.Min(closing, DateTime.DaysInMonth(d.Year, d.Month)))
            closingMonth = closingMonth.AddMonths(1);

        var payMonth = closingMonth.AddMonths(PaymentMonthOffset!.Value);
        var day = Math.Min(PaymentDay!.Value, DateTime.DaysInMonth(payMonth.Year, payMonth.Month));
        return new DateTime(payMonth.Year, payMonth.Month, day);
    }

    private static DateTime EndOfMonth(DateTime monthStart) =>
        new(monthStart.Year, monthStart.Month, DateTime.DaysInMonth(monthStart.Year, monthStart.Month));

    private static string DayText(int day) => day >= 31 ? "末日" : $"{day}日";

    public override string ToString() => $"{PartnerCode} {PartnerName}";
}

public sealed class ExpenseCategory
{
    public string CategoryCode { get; set; } = "";
    public string CategoryName { get; set; } = "";
    public string AccountCode { get; set; } = "";
    public string? AccountName { get; set; }
    public string DefaultTaxCode { get; set; } = "";
    public decimal? LimitPerLine { get; set; }
    public decimal ReceiptRequiredOver { get; set; }
    public bool RequiresPartner { get; set; }
    public bool RequiresAttendees { get; set; }
    public string? Description { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public override string ToString() => $"{CategoryCode} {CategoryName}";
}

public sealed class FiscalYear
{
    public int Year { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public string Status { get; set; } = Codes.YearOpen;
    public DateTime? ClosedAt { get; set; }
    public int? ClosedByUserId { get; set; }

    public bool IsClosed => Status == Codes.YearClosed;

    public override string ToString() => $"{Year}年度 ({StartDate:yyyy/MM/dd}〜{EndDate:yyyy/MM/dd})";
}

public sealed class FiscalPeriod
{
    public int FiscalYear { get; set; }
    public int PeriodNo { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public string Status { get; set; } = Codes.PeriodOpen;
    public DateTime? ClosedAt { get; set; }
    public int? ClosedByUserId { get; set; }

    public bool IsClosed => Status == Codes.PeriodClosed;

    public string DisplayName => PeriodNo == 13
        ? $"{FiscalYear}年度 決算整理"
        : $"{StartDate:yyyy年MM月} (第{PeriodNo}期間)";

    public override string ToString() => DisplayName;
}

public sealed class ApprovalRule
{
    public int RuleId { get; set; }

    /// <summary>承認ルートの系統 (EXPENSE / RINGI / PURCHASE など)。</summary>
    public string RuleGroup { get; set; } = "EXPENSE";

    public string RuleName { get; set; } = "";
    public decimal MinAmount { get; set; }
    public decimal MaxAmount { get; set; }
    public int StepNo { get; set; }
    public string StepName { get; set; } = "";
    public string ApproverType { get; set; } = Codes.ApproverDeptManager;
    public string? ApproverRole { get; set; }
    public int? ApproverUserId { get; set; }
    public bool IsActive { get; set; } = true;
}

public sealed class InvoiceTransition
{
    public int TransitionId { get; set; }
    public DateTime StartDate { get; set; }
    public DateTime EndDate { get; set; }
    public decimal DeductionRate { get; set; }
    public string? Description { get; set; }
}
