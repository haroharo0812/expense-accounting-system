using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>マスタの参照と保守。</summary>
public sealed class MasterService
{
    private readonly Database _db;
    private readonly AuditService _audit;

    public MasterService(Database db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    /*================================================================
     * システム設定
     *==============================================================*/

    public Dictionary<string, string> LoadConfig()
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in _db.Query(
            "SELECT ConfigKey, ConfigValue FROM dbo.m_system_config;",
            r => (r.GetString(0), r.GetString(1))))
        {
            dict[k] = v;
        }
        return dict;
    }

    public string GetConfig(string key, string fallback = "")
    {
        var v = _db.Scalar(
            "SELECT ConfigValue FROM dbo.m_system_config WHERE ConfigKey = @K;", ("@K", key));
        return v as string ?? fallback;
    }

    public void SetConfig(User actor, string key, string value)
    {
        _db.Execute(@"
UPDATE dbo.m_system_config SET ConfigValue = @V, UpdatedAt = SYSDATETIME() WHERE ConfigKey = @K;
IF @@ROWCOUNT = 0
    INSERT INTO dbo.m_system_config (ConfigKey, ConfigValue) VALUES (@K, @V);",
            ("@K", key), ("@V", value));
        _audit.Log(actor, "CONFIG_UPDATED", "CONFIG", key, value);
    }

    public static string GetConfig(SqlConnection con, SqlTransaction? tx, string key, string fallback = "")
    {
        var v = Database.Scalar(con, tx,
            "SELECT ConfigValue FROM dbo.m_system_config WHERE ConfigKey = @K;", ("@K", key));
        return v as string ?? fallback;
    }

    /*================================================================
     * 部門
     *==============================================================*/

    private static Department MapDept(SqlDataReader r) => new()
    {
        DeptCode = Database.GetString(r, "DeptCode"),
        DeptName = Database.GetString(r, "DeptName"),
        ParentDeptCode = Database.GetStringOrNull(r, "ParentDeptCode"),
        ManagerUserId = Database.GetIntOrNull(r, "ManagerUserId"),
        DisplayOrder = Database.GetInt(r, "DisplayOrder"),
        IsActive = Database.GetBool(r, "IsActive"),
    };

    public List<Department> ListDepartments(bool activeOnly = true, bool includeCommon = false)
    {
        var sql = @"
SELECT DeptCode, DeptName, ParentDeptCode, ManagerUserId, DisplayOrder, IsActive
FROM dbo.m_department
WHERE (@ActiveOnly = 0 OR IsActive = 1)
  AND (@IncludeCommon = 1 OR DeptCode <> N'*')
ORDER BY DisplayOrder, DeptCode;";
        return _db.Query(sql, MapDept, ("@ActiveOnly", activeOnly), ("@IncludeCommon", includeCommon));
    }

    public void SaveDepartment(User actor, Department d, bool isNew)
    {
        if (isNew)
        {
            _db.Execute(@"
INSERT INTO dbo.m_department (DeptCode, DeptName, ParentDeptCode, ManagerUserId, DisplayOrder, IsActive)
VALUES (@Code, @Name, @Parent, @Mgr, @Order, @Active);",
                ("@Code", d.DeptCode), ("@Name", d.DeptName), ("@Parent", d.ParentDeptCode),
                ("@Mgr", d.ManagerUserId), ("@Order", d.DisplayOrder), ("@Active", d.IsActive));
        }
        else
        {
            _db.Execute(@"
UPDATE dbo.m_department
SET DeptName = @Name, ParentDeptCode = @Parent, ManagerUserId = @Mgr,
    DisplayOrder = @Order, IsActive = @Active
WHERE DeptCode = @Code;",
                ("@Code", d.DeptCode), ("@Name", d.DeptName), ("@Parent", d.ParentDeptCode),
                ("@Mgr", d.ManagerUserId), ("@Order", d.DisplayOrder), ("@Active", d.IsActive));
        }
        _audit.Log(actor, isNew ? "DEPT_CREATED" : "DEPT_UPDATED", "DEPARTMENT", d.DeptCode, d.DeptName);
    }

    /*================================================================
     * 利用者
     *==============================================================*/

    private static User MapUser(SqlDataReader r) => new()
    {
        UserId = Database.GetInt(r, "UserId"),
        LoginId = Database.GetString(r, "LoginId"),
        UserName = Database.GetString(r, "UserName"),
        RoleCode = Database.GetString(r, "RoleCode"),
        DeptCode = Database.GetString(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        Email = Database.GetStringOrNull(r, "Email"),
        EntraObjectId = Database.GetStringOrNull(r, "EntraObjectId"),
        BankCode = Database.GetStringOrNull(r, "BankCode"),
        BranchCode = Database.GetStringOrNull(r, "BranchCode"),
        BankAccountType = Database.GetStringOrNull(r, "BankAccountType"),
        BankAccountNo = Database.GetStringOrNull(r, "BankAccountNo"),
        BankAccountKana = Database.GetStringOrNull(r, "BankAccountKana"),
        IsActive = Database.GetBool(r, "IsActive"),
    };

    private const string UserSelect = @"
SELECT u.UserId, u.LoginId, u.UserName, u.RoleCode, u.DeptCode, d.DeptName, u.Email, u.EntraObjectId,
       u.BankCode, u.BranchCode, u.BankAccountType, u.BankAccountNo, u.BankAccountKana, u.IsActive
FROM dbo.m_user u
INNER JOIN dbo.m_department d ON d.DeptCode = u.DeptCode";

    public List<User> ListUsers(bool activeOnly = true)
    {
        return _db.Query(
            UserSelect + " WHERE (@ActiveOnly = 0 OR u.IsActive = 1) ORDER BY u.UserId;",
            MapUser, ("@ActiveOnly", activeOnly));
    }

    public User? GetUser(int userId)
    {
        return _db.QueryFirst(UserSelect + " WHERE u.UserId = @Id;", MapUser, ("@Id", userId));
    }

    public List<User> ListUsersByRole(string roleCode)
    {
        return _db.Query(
            UserSelect + " WHERE u.RoleCode = @Role AND u.IsActive = 1 ORDER BY u.UserId;",
            MapUser, ("@Role", roleCode));
    }

    /// <summary>新規登録。ログインIDの重複時はエラーメッセージを返す。</summary>
    public string? CreateUser(User actor, User u, string initialPassword)
    {
        if (!actor.IsAdmin) return "権限がありません。";

        var strength = PasswordHasher.ValidateStrength(initialPassword);
        if (strength is not null) return strength;

        var dup = _db.Scalar("SELECT 1 FROM dbo.m_user WHERE LoginId = @L;", ("@L", u.LoginId));
        if (dup is not null) return $"ログインID '{u.LoginId}' は既に使用されています。";

        var (hash, salt) = PasswordHasher.Create(initialPassword);
        var id = _db.Scalar(@"
INSERT INTO dbo.m_user
 (LoginId, UserName, PasswordHash, PasswordSalt, RoleCode, DeptCode, Email,
  BankCode, BranchCode, BankAccountType, BankAccountNo, BankAccountKana, IsActive)
OUTPUT INSERTED.UserId
VALUES (@LoginId, @Name, @Hash, @Salt, @Role, @Dept, @Email,
        @BankCode, @BranchCode, @AccType, @AccNo, @AccKana, @Active);",
            ("@LoginId", u.LoginId), ("@Name", u.UserName), ("@Hash", hash), ("@Salt", salt),
            ("@Role", u.RoleCode), ("@Dept", u.DeptCode), ("@Email", u.Email),
            ("@BankCode", u.BankCode), ("@BranchCode", u.BranchCode), ("@AccType", u.BankAccountType),
            ("@AccNo", u.BankAccountNo), ("@AccKana", u.BankAccountKana), ("@Active", u.IsActive));

        u.UserId = Convert.ToInt32(id);
        _audit.Log(actor, "USER_CREATED", "USER", u.UserId.ToString(), $"{u.LoginId} / {u.UserName}");
        return null;
    }

    public string? UpdateUser(User actor, User u)
    {
        if (!actor.IsAdmin) return "権限がありません。";

        _db.Execute(@"
UPDATE dbo.m_user
SET UserName = @Name, RoleCode = @Role, DeptCode = @Dept, Email = @Email,
    BankCode = @BankCode, BranchCode = @BranchCode, BankAccountType = @AccType,
    BankAccountNo = @AccNo, BankAccountKana = @AccKana, IsActive = @Active
WHERE UserId = @Id;",
            ("@Id", u.UserId), ("@Name", u.UserName), ("@Role", u.RoleCode), ("@Dept", u.DeptCode),
            ("@Email", u.Email), ("@BankCode", u.BankCode), ("@BranchCode", u.BranchCode),
            ("@AccType", u.BankAccountType), ("@AccNo", u.BankAccountNo),
            ("@AccKana", u.BankAccountKana), ("@Active", u.IsActive));

        _audit.Log(actor, "USER_UPDATED", "USER", u.UserId.ToString(), $"{u.LoginId} / {u.UserName}");
        return null;
    }

    /*================================================================
     * 勘定科目
     *==============================================================*/

    private static Account MapAccount(SqlDataReader r) => new()
    {
        AccountCode = Database.GetString(r, "AccountCode"),
        AccountName = Database.GetString(r, "AccountName"),
        AccountKana = Database.GetStringOrNull(r, "AccountKana"),
        AccountType = Database.GetByte(r, "AccountType"),
        NormalBalance = Database.GetChar(r, "NormalBalance"),
        StatementType = Database.GetString(r, "StatementType"),
        BsCategory = Database.GetStringOrNull(r, "BsCategory"),
        PlCategory = Database.GetStringOrNull(r, "PlCategory"),
        DisplayOrder = Database.GetInt(r, "DisplayOrder"),
        RequiresDept = Database.GetBool(r, "RequiresDept"),
        RequiresPartner = Database.GetBool(r, "RequiresPartner"),
        IsTaxAccount = Database.GetBool(r, "IsTaxAccount"),
        IsControl = Database.GetBool(r, "IsControl"),
        IsActive = Database.GetBool(r, "IsActive"),
        CostBehavior = Database.GetString(r, "CostBehavior"),
    };

    private const string AccountSelect = @"
SELECT AccountCode, AccountName, AccountKana, AccountType, NormalBalance, StatementType,
       BsCategory, PlCategory, DisplayOrder, RequiresDept, RequiresPartner,
       IsTaxAccount, IsControl, IsActive, CostBehavior
FROM dbo.m_account";

    public List<Account> ListAccounts(bool activeOnly = true, bool includeSummary = false)
    {
        return _db.Query(AccountSelect + @"
WHERE (@ActiveOnly = 0 OR IsActive = 1)
  AND (@IncludeSummary = 1 OR PlCategory IS NULL OR PlCategory <> N'SUMM')
ORDER BY DisplayOrder, AccountCode;",
            MapAccount, ("@ActiveOnly", activeOnly), ("@IncludeSummary", includeSummary));
    }

    public Account? GetAccount(string accountCode)
    {
        return _db.QueryFirst(AccountSelect + " WHERE AccountCode = @C;", MapAccount, ("@C", accountCode));
    }

    public void SaveAccount(User actor, Account a, bool isNew)
    {
        if (isNew)
        {
            _db.Execute(@"
INSERT INTO dbo.m_account
 (AccountCode, AccountName, AccountKana, AccountType, NormalBalance, StatementType,
  BsCategory, PlCategory, DisplayOrder, RequiresDept, RequiresPartner, IsTaxAccount, IsControl,
  IsActive, CostBehavior)
VALUES (@Code, @Name, @Kana, @Type, @NB, @St, @Bs, @Pl, @Order, @RDept, @RPart, @Tax, @Ctl,
        @Active, @Behavior);",
                AccountParams(a));
        }
        else
        {
            _db.Execute(@"
UPDATE dbo.m_account
SET AccountName = @Name, AccountKana = @Kana, AccountType = @Type, NormalBalance = @NB,
    StatementType = @St, BsCategory = @Bs, PlCategory = @Pl, DisplayOrder = @Order,
    RequiresDept = @RDept, RequiresPartner = @RPart, IsTaxAccount = @Tax,
    IsControl = @Ctl, IsActive = @Active, CostBehavior = @Behavior
WHERE AccountCode = @Code;",
                AccountParams(a));
        }
        _audit.Log(actor, isNew ? "ACCOUNT_CREATED" : "ACCOUNT_UPDATED", "ACCOUNT", a.AccountCode, a.AccountName);
    }

    private static (string, object?)[] AccountParams(Account a) => new (string, object?)[]
    {
        ("@Code", a.AccountCode), ("@Name", a.AccountName), ("@Kana", a.AccountKana),
        ("@Type", a.AccountType), ("@NB", a.NormalBalance.ToString()), ("@St", a.StatementType),
        ("@Bs", a.BsCategory), ("@Pl", a.PlCategory), ("@Order", a.DisplayOrder),
        ("@RDept", a.RequiresDept), ("@RPart", a.RequiresPartner),
        ("@Tax", a.IsTaxAccount), ("@Ctl", a.IsControl), ("@Active", a.IsActive),
        ("@Behavior", string.IsNullOrWhiteSpace(a.CostBehavior) ? Codes.CostNone : a.CostBehavior),
    };

    /*================================================================
     * 税区分
     *==============================================================*/

    private static TaxClass MapTax(SqlDataReader r) => new()
    {
        TaxCode = Database.GetString(r, "TaxCode"),
        TaxName = Database.GetString(r, "TaxName"),
        TaxType = Database.GetByte(r, "TaxType"),
        TaxRate = Database.GetDecimal(r, "TaxRate"),
        NationalRate = Database.GetDecimal(r, "NationalRate"),
        IsIncluded = Database.GetBool(r, "IsIncluded"),
        IsDeductible = Database.GetBool(r, "IsDeductible"),
        DisplayOrder = Database.GetInt(r, "DisplayOrder"),
        IsActive = Database.GetBool(r, "IsActive"),
    };

    public List<TaxClass> ListTaxClasses(bool activeOnly = true)
    {
        return _db.Query(@"
SELECT TaxCode, TaxName, TaxType, TaxRate, NationalRate, IsIncluded, IsDeductible, DisplayOrder, IsActive
FROM dbo.m_tax_class
WHERE (@ActiveOnly = 0 OR IsActive = 1)
ORDER BY DisplayOrder, TaxCode;", MapTax, ("@ActiveOnly", activeOnly));
    }

    /*================================================================
     * 取引先
     *==============================================================*/

    private static Partner MapPartner(SqlDataReader r) => new()
    {
        PartnerCode = Database.GetString(r, "PartnerCode"),
        PartnerName = Database.GetString(r, "PartnerName"),
        PartnerKana = Database.GetStringOrNull(r, "PartnerKana"),
        InvoiceRegNo = Database.GetStringOrNull(r, "InvoiceRegNo"),
        BankCode = Database.GetStringOrNull(r, "BankCode"),
        BranchCode = Database.GetStringOrNull(r, "BranchCode"),
        BankAccountType = Database.GetStringOrNull(r, "BankAccountType"),
        BankAccountNo = Database.GetStringOrNull(r, "BankAccountNo"),
        BankAccountKana = Database.GetStringOrNull(r, "BankAccountKana"),
        ClosingDay = Database.GetIntOrNull(r, "ClosingDay"),
        PaymentMonthOffset = Database.GetIntOrNull(r, "PaymentMonthOffset"),
        PaymentDay = Database.GetIntOrNull(r, "PaymentDay"),
        GroupCompanyCode = Database.GetStringOrNull(r, "GroupCompanyCode"),
        IsActive = Database.GetBool(r, "IsActive"),
    };

    private const string PartnerSelect = @"
SELECT PartnerCode, PartnerName, PartnerKana, InvoiceRegNo, BankCode, BranchCode,
       BankAccountType, BankAccountNo, BankAccountKana, ClosingDay,
       PaymentMonthOffset, PaymentDay, GroupCompanyCode, IsActive
FROM dbo.m_partner";

    public List<Partner> ListPartners(bool activeOnly = true)
    {
        return _db.Query(PartnerSelect + @"
WHERE (@ActiveOnly = 0 OR IsActive = 1)
ORDER BY PartnerCode;", MapPartner, ("@ActiveOnly", activeOnly));
    }

    public Partner? GetPartner(string code)
    {
        return _db.QueryFirst(PartnerSelect + " WHERE PartnerCode = @C;", MapPartner, ("@C", code));
    }

    public void SavePartner(User actor, Partner p, bool isNew)
    {
        var ps = new (string, object?)[]
        {
            ("@Code", p.PartnerCode), ("@Name", p.PartnerName), ("@Kana", p.PartnerKana),
            ("@Inv", p.InvoiceRegNo), ("@BankCode", p.BankCode), ("@BranchCode", p.BranchCode),
            ("@AccType", p.BankAccountType), ("@AccNo", p.BankAccountNo), ("@AccKana", p.BankAccountKana),
            ("@Closing", p.ClosingDay), ("@Offset", p.PaymentMonthOffset), ("@PayDay", p.PaymentDay),
            ("@Group", string.IsNullOrWhiteSpace(p.GroupCompanyCode) ? null : p.GroupCompanyCode),
            ("@Active", p.IsActive),
        };

        if (isNew)
        {
            _db.Execute(@"
INSERT INTO dbo.m_partner
 (PartnerCode, PartnerName, PartnerKana, InvoiceRegNo, BankCode, BranchCode,
  BankAccountType, BankAccountNo, BankAccountKana, ClosingDay, PaymentMonthOffset, PaymentDay,
  GroupCompanyCode, IsActive)
VALUES (@Code, @Name, @Kana, @Inv, @BankCode, @BranchCode,
        @AccType, @AccNo, @AccKana, @Closing, @Offset, @PayDay, @Group, @Active);", ps);
        }
        else
        {
            _db.Execute(@"
UPDATE dbo.m_partner
SET PartnerName = @Name, PartnerKana = @Kana, InvoiceRegNo = @Inv,
    BankCode = @BankCode, BranchCode = @BranchCode, BankAccountType = @AccType,
    BankAccountNo = @AccNo, BankAccountKana = @AccKana, ClosingDay = @Closing,
    PaymentMonthOffset = @Offset, PaymentDay = @PayDay,
    GroupCompanyCode = @Group, IsActive = @Active
WHERE PartnerCode = @Code;", ps);
        }
        _audit.Log(actor, isNew ? "PARTNER_CREATED" : "PARTNER_UPDATED", "PARTNER", p.PartnerCode, p.PartnerName);
    }

    /*================================================================
     * 経費費目
     *==============================================================*/

    private static ExpenseCategory MapCategory(SqlDataReader r) => new()
    {
        CategoryCode = Database.GetString(r, "CategoryCode"),
        CategoryName = Database.GetString(r, "CategoryName"),
        AccountCode = Database.GetString(r, "AccountCode"),
        AccountName = Database.GetStringOrNull(r, "AccountName"),
        DefaultTaxCode = Database.GetString(r, "DefaultTaxCode"),
        LimitPerLine = Database.GetDecimalOrNull(r, "LimitPerLine"),
        ReceiptRequiredOver = Database.GetDecimal(r, "ReceiptRequiredOver"),
        RequiresPartner = Database.GetBool(r, "RequiresPartner"),
        RequiresAttendees = Database.GetBool(r, "RequiresAttendees"),
        Description = Database.GetStringOrNull(r, "Description"),
        DisplayOrder = Database.GetInt(r, "DisplayOrder"),
        IsActive = Database.GetBool(r, "IsActive"),
    };

    private const string CategorySelect = @"
SELECT c.CategoryCode, c.CategoryName, c.AccountCode, a.AccountName, c.DefaultTaxCode,
       c.LimitPerLine, c.ReceiptRequiredOver, c.RequiresPartner, c.RequiresAttendees,
       c.Description, c.DisplayOrder, c.IsActive
FROM dbo.m_expense_category c
INNER JOIN dbo.m_account a ON a.AccountCode = c.AccountCode";

    public List<ExpenseCategory> ListCategories(bool activeOnly = true)
    {
        return _db.Query(CategorySelect + @"
WHERE (@ActiveOnly = 0 OR c.IsActive = 1)
ORDER BY c.DisplayOrder, c.CategoryCode;", MapCategory, ("@ActiveOnly", activeOnly));
    }

    public ExpenseCategory? GetCategory(string code)
    {
        return _db.QueryFirst(CategorySelect + " WHERE c.CategoryCode = @C;", MapCategory, ("@C", code));
    }

    public void SaveCategory(User actor, ExpenseCategory c, bool isNew)
    {
        var ps = new (string, object?)[]
        {
            ("@Code", c.CategoryCode), ("@Name", c.CategoryName), ("@Acc", c.AccountCode),
            ("@Tax", c.DefaultTaxCode), ("@Limit", c.LimitPerLine), ("@Receipt", c.ReceiptRequiredOver),
            ("@RPart", c.RequiresPartner), ("@RAtt", c.RequiresAttendees),
            ("@Desc", c.Description), ("@Order", c.DisplayOrder), ("@Active", c.IsActive),
        };

        if (isNew)
        {
            _db.Execute(@"
INSERT INTO dbo.m_expense_category
 (CategoryCode, CategoryName, AccountCode, DefaultTaxCode, LimitPerLine, ReceiptRequiredOver,
  RequiresPartner, RequiresAttendees, Description, DisplayOrder, IsActive)
VALUES (@Code, @Name, @Acc, @Tax, @Limit, @Receipt, @RPart, @RAtt, @Desc, @Order, @Active);", ps);
        }
        else
        {
            _db.Execute(@"
UPDATE dbo.m_expense_category
SET CategoryName = @Name, AccountCode = @Acc, DefaultTaxCode = @Tax, LimitPerLine = @Limit,
    ReceiptRequiredOver = @Receipt, RequiresPartner = @RPart, RequiresAttendees = @RAtt,
    Description = @Desc, DisplayOrder = @Order, IsActive = @Active
WHERE CategoryCode = @Code;", ps);
        }
        _audit.Log(actor, isNew ? "CATEGORY_CREATED" : "CATEGORY_UPDATED", "CATEGORY", c.CategoryCode, c.CategoryName);
    }

    /*================================================================
     * 会計年度・会計期間
     *==============================================================*/

    private static FiscalYear MapYear(SqlDataReader r) => new()
    {
        Year = Database.GetInt(r, "FiscalYear"),
        StartDate = Database.GetDate(r, "StartDate"),
        EndDate = Database.GetDate(r, "EndDate"),
        Status = Database.GetString(r, "Status"),
        ClosedAt = Database.GetDateOrNull(r, "ClosedAt"),
        ClosedByUserId = Database.GetIntOrNull(r, "ClosedByUserId"),
    };

    public List<FiscalYear> ListFiscalYears()
    {
        return _db.Query(
            "SELECT FiscalYear, StartDate, EndDate, Status, ClosedAt, ClosedByUserId FROM dbo.m_fiscal_year ORDER BY FiscalYear;",
            MapYear);
    }

    public FiscalYear? GetFiscalYear(int year)
    {
        return _db.QueryFirst(
            "SELECT FiscalYear, StartDate, EndDate, Status, ClosedAt, ClosedByUserId FROM dbo.m_fiscal_year WHERE FiscalYear = @Y;",
            MapYear, ("@Y", year));
    }

    private static FiscalPeriod MapPeriod(SqlDataReader r) => new()
    {
        FiscalYear = Database.GetInt(r, "FiscalYear"),
        PeriodNo = Database.GetInt(r, "PeriodNo"),
        StartDate = Database.GetDate(r, "StartDate"),
        EndDate = Database.GetDate(r, "EndDate"),
        Status = Database.GetString(r, "Status"),
        ClosedAt = Database.GetDateOrNull(r, "ClosedAt"),
        ClosedByUserId = Database.GetIntOrNull(r, "ClosedByUserId"),
    };

    private const string PeriodSelect = @"
SELECT FiscalYear, PeriodNo, StartDate, EndDate, Status, ClosedAt, ClosedByUserId
FROM dbo.m_fiscal_period";

    public List<FiscalPeriod> ListPeriods(int fiscalYear)
    {
        return _db.Query(PeriodSelect + " WHERE FiscalYear = @Y ORDER BY PeriodNo;",
            MapPeriod, ("@Y", fiscalYear));
    }

    /// <summary>指定日が属する会計期間。存在しなければ null。</summary>
    public FiscalPeriod? FindPeriodByDate(DateTime date)
    {
        return _db.QueryFirst(PeriodSelect + @"
WHERE PeriodNo <= 12 AND @D BETWEEN StartDate AND EndDate;",
            MapPeriod, ("@D", date.Date));
    }

    public static FiscalPeriod? FindPeriodByDate(SqlConnection con, SqlTransaction? tx, DateTime date)
    {
        return Database.QueryFirst(con, tx, PeriodSelect + @"
WHERE PeriodNo <= 12 AND @D BETWEEN StartDate AND EndDate;",
            MapPeriod, ("@D", date.Date));
    }

    public FiscalPeriod? GetPeriod(int fiscalYear, int periodNo)
    {
        return _db.QueryFirst(PeriodSelect + " WHERE FiscalYear = @Y AND PeriodNo = @P;",
            MapPeriod, ("@Y", fiscalYear), ("@P", periodNo));
    }

    /*================================================================
     * 承認ルート
     *==============================================================*/

    public List<ApprovalRule> ListApprovalRules(bool activeOnly = true, string? ruleGroup = null)
    {
        return _db.Query(@"
SELECT RuleId, RuleGroup, RuleName, MinAmount, MaxAmount, StepNo, StepName,
       ApproverType, ApproverRole, ApproverUserId, IsActive
FROM dbo.m_approval_rule
WHERE (@ActiveOnly = 0 OR IsActive = 1)
  AND (@Group IS NULL OR RuleGroup = @Group)
ORDER BY RuleGroup, MinAmount, StepNo;", r => new ApprovalRule
        {
            RuleId = Database.GetInt(r, "RuleId"),
            RuleGroup = Database.GetString(r, "RuleGroup"),
            RuleName = Database.GetString(r, "RuleName"),
            MinAmount = Database.GetDecimal(r, "MinAmount"),
            MaxAmount = Database.GetDecimal(r, "MaxAmount"),
            StepNo = Database.GetInt(r, "StepNo"),
            StepName = Database.GetString(r, "StepName"),
            ApproverType = Database.GetString(r, "ApproverType"),
            ApproverRole = Database.GetStringOrNull(r, "ApproverRole"),
            ApproverUserId = Database.GetIntOrNull(r, "ApproverUserId"),
            IsActive = Database.GetBool(r, "IsActive"),
        }, ("@ActiveOnly", activeOnly), ("@Group", string.IsNullOrWhiteSpace(ruleGroup) ? null : ruleGroup));
    }

    /*================================================================
     * インボイス経過措置
     *==============================================================*/

    public List<InvoiceTransition> ListInvoiceTransitions()
    {
        return _db.Query(@"
SELECT TransitionId, StartDate, EndDate, DeductionRate, Description
FROM dbo.m_invoice_transition
ORDER BY StartDate;", r => new InvoiceTransition
        {
            TransitionId = Database.GetInt(r, "TransitionId"),
            StartDate = Database.GetDate(r, "StartDate"),
            EndDate = Database.GetDate(r, "EndDate"),
            DeductionRate = Database.GetDecimal(r, "DeductionRate"),
            Description = Database.GetStringOrNull(r, "Description"),
        });
    }
}
