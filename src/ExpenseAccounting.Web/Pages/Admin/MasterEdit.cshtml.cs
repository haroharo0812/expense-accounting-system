using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Admin;

/// <summary>
/// マスタの編集 (WinForms 版 MasterEditForms.cs の UserEditForm / DeptEditForm / AccountEditForm /
/// CategoryEditForm / PartnerEditForm と、MasterView.cs の PasswordInputForm)。
///
/// ?kind= で種類を選ぶ。?key= が無ければ新規登録。
///   user      利用者       (key = 利用者 ID)
///   dept      部門         (key = 部門コード)
///   account   勘定科目     (key = 科目コード)
///   category  経費費目     (key = 費目コード)
///   partner   取引先       (key = 取引先コード)
///   password  パスワード初期化 (key = 利用者 ID)
///
/// 項目・既定値・入力チェックの文言・保存するサービスは WinForms 版と同じ。
/// 保存できたら呼び出し元 (マスタ保守の同じタブ) へ戻る。
/// </summary>
[Feature(Codes.Features.Master)]
public sealed class MasterEditModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public string? Kind { get; set; }
    [BindProperty(SupportsGet = true)] public string? Key { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    /*================================================================
     * 入力
     *==============================================================*/

    public sealed class UserInput
    {
        public string? LoginId { get; set; }
        public string? UserName { get; set; }
        public int Role { get; set; }
        public string? DeptCode { get; set; }
        public string? Email { get; set; }
        public string? EntraObjectId { get; set; }
        public string? BankCode { get; set; }
        public string? BranchCode { get; set; }

        /// <summary>0=(なし) / 1=普通 / 2=当座</summary>
        public int AccType { get; set; }
        public string? AccNo { get; set; }
        public string? AccKana { get; set; }
        public string? Password { get; set; }
        public bool Active { get; set; } = true;
    }

    public sealed class DeptInput
    {
        public string? Code { get; set; }
        public string? Name { get; set; }
        public string? Parent { get; set; }
        public int? Manager { get; set; }
        public int Order { get; set; }
        public bool Active { get; set; } = true;
    }

    public sealed class AccountInput
    {
        public string? Code { get; set; }
        public string? Name { get; set; }
        public string? Kana { get; set; }

        /// <summary>Types の添字</summary>
        public int Type { get; set; }

        /// <summary>0=借方 / 1=貸方</summary>
        public int NormalBalance { get; set; }

        /// <summary>0=貸借対照表 / 1=損益計算書</summary>
        public int Statement { get; set; }
        public string? Category { get; set; }
        public int Order { get; set; }
        public bool RequiresDept { get; set; }
        public bool RequiresPartner { get; set; }
        public bool IsTax { get; set; }
        public bool IsControl { get; set; }
        public bool Active { get; set; } = true;
    }

    public sealed class CategoryInput
    {
        public string? Code { get; set; }
        public string? Name { get; set; }
        public string? Account { get; set; }
        public string? Tax { get; set; }
        public bool HasLimit { get; set; }
        public decimal Limit { get; set; }
        public decimal Receipt { get; set; }
        public bool RequiresPartner { get; set; }
        public bool RequiresAttendees { get; set; }
        public string? Description { get; set; }
        public int Order { get; set; }
        public bool Active { get; set; } = true;
    }

    public sealed class PartnerInput
    {
        public string? Code { get; set; }
        public string? Name { get; set; }
        public string? Kana { get; set; }
        public string? Invoice { get; set; }
        public string? BankCode { get; set; }
        public string? BranchCode { get; set; }
        public int AccType { get; set; }
        public string? AccNo { get; set; }
        public string? AccKana { get; set; }
        public int ClosingDay { get; set; }
        public int PayOffset { get; set; }
        public int PayDay { get; set; }
        public bool Active { get; set; } = true;

        /// <summary>登録番号の形式が正しくないまま保存することを確かめたか。</summary>
        public bool InvoiceConfirmed { get; set; }
    }

    public sealed class PasswordInput
    {
        public string? Pw1 { get; set; }
        public string? Pw2 { get; set; }
    }

    [BindProperty] public UserInput U { get; set; } = new();
    [BindProperty] public DeptInput D { get; set; } = new();
    [BindProperty] public AccountInput A { get; set; } = new();
    [BindProperty] public CategoryInput C { get; set; } = new();
    [BindProperty] public PartnerInput P { get; set; } = new();
    [BindProperty] public PasswordInput Pw { get; set; } = new();

    /*================================================================
     * 選択肢 (WinForms 版と同じ並び)
     *==============================================================*/

    public static readonly (string Code, string Name)[] Roles =
    {
        (Codes.RoleEmployee, "一般"),
        (Codes.RoleManager, "部門長"),
        (Codes.RoleAccounting, "経理"),
        (Codes.RoleExecutive, "役員"),
        (Codes.RoleAdmin, "システム管理者"),
    };

    public static readonly string[] AccTypes = { "(なし)", "普通", "当座" };

    public static readonly (byte Type, string Name)[] AccountTypes =
    {
        (Codes.TypeAsset, "資産"), (Codes.TypeLiability, "負債"), (Codes.TypeEquity, "純資産"),
        (Codes.TypeRevenue, "収益"), (Codes.TypeExpense, "費用"),
    };

    public static readonly (string Code, string Name)[] BsCategories =
    {
        ("CA", "流動資産"), ("FA", "固定資産"), ("CL", "流動負債"), ("FL", "固定負債"), ("NA", "純資産"),
    };

    public static readonly (string Code, string Name)[] PlCategories =
    {
        ("SALES", "売上高"), ("COGS", "売上原価"), ("SGA", "販売費及び一般管理費"),
        ("NOI", "営業外収益"), ("NOE", "営業外費用"), ("EXI", "特別利益"), ("EXE", "特別損失"),
        ("TAX", "法人税、住民税及び事業税"), ("SUMM", "決算振替"),
    };

    public List<Department> Departments { get; private set; } = new();
    public List<User> Users { get; private set; } = new();
    public List<Account> PlAccounts { get; private set; } = new();
    public List<TaxClass> Taxes { get; private set; } = new();

    /// <summary>編集中の元のデータがあるか (新規なら false)。</summary>
    public bool IsEdit { get; private set; }

    /// <summary>パスワード初期化の対象。</summary>
    public User? Target { get; private set; }

    /// <summary>Entra ID のオブジェクト ID 欄を出すか (WinForms 版 session.Entra.IsConfigured)。</summary>
    public bool EntraConfigured => S.Settings.EntraId.IsConfigured;

    /// <summary>取引先の登録番号の形式が正しくないとき、保存前に確かめる文言。</summary>
    public string? InvoiceWarning { get; private set; }

    public string KindKey => Kind is "user" or "dept" or "account" or "category" or "partner" or "password" ? Kind : "user";

    public string Title => KindKey switch
    {
        "user" => IsEdit ? "利用者の編集" : "利用者の新規登録",
        "dept" => IsEdit ? "部門の編集" : "部門の新規登録",
        "account" => IsEdit ? "勘定科目の編集" : "勘定科目の新規登録",
        "category" => IsEdit ? "経費費目の編集" : "経費費目の新規登録",
        "partner" => IsEdit ? "取引先の編集" : "取引先の新規登録",
        _ => "パスワードの設定",
    };

    private string TabOfKind => KindKey switch
    {
        "dept" => "depts",
        "account" => "accounts",
        "category" => "categories",
        "partner" => "partners",
        _ => "users",
    };

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl)
        ? $"/Admin/Master?tab={TabOfKind}"
        : ReturnUrl;

    /*================================================================
     * 表示
     *==============================================================*/

    public IActionResult OnGet()
    {
        LoadLists();

        switch (KindKey)
        {
            case "user":
                if (string.IsNullOrEmpty(Key))
                {
                    U = new UserInput { Role = 0, DeptCode = Departments.FirstOrDefault()?.DeptCode, AccType = 0 };
                    break;
                }
                if (FindUser() is not { } u) return NotFoundBack("対象の利用者を選択してください。");
                IsEdit = true;
                U = new UserInput
                {
                    LoginId = u.LoginId,
                    UserName = u.UserName,
                    Role = Math.Max(0, Array.FindIndex(Roles, r => r.Code == u.RoleCode)),
                    DeptCode = Departments.Any(d => d.DeptCode == u.DeptCode) ? u.DeptCode : Departments.FirstOrDefault()?.DeptCode,
                    Email = u.Email ?? "",
                    EntraObjectId = u.EntraObjectId ?? "",
                    BankCode = u.BankCode ?? "",
                    BranchCode = u.BranchCode ?? "",
                    AccType = u.BankAccountType switch { "1" => 1, "2" => 2, _ => 0 },
                    AccNo = u.BankAccountNo ?? "",
                    AccKana = u.BankAccountKana ?? "",
                    Active = u.IsActive,
                };
                break;

            case "dept":
                if (string.IsNullOrEmpty(Key)) { D = new DeptInput(); break; }
                if (FindDept() is not { } d0) return NotFoundBack("対象の部門を選択してください。");
                IsEdit = true;
                D = new DeptInput
                {
                    Code = d0.DeptCode,
                    Name = d0.DeptName,
                    Parent = d0.ParentDeptCode is { } pc && Departments.Any(x => x.DeptCode == pc && x.DeptCode != d0.DeptCode) ? pc : "",
                    Manager = d0.ManagerUserId is { } mid && Users.Any(x => x.UserId == mid) ? mid : null,
                    Order = Math.Clamp(d0.DisplayOrder, 0, 9999),
                    Active = d0.IsActive,
                };
                break;

            case "account":
                if (string.IsNullOrEmpty(Key))
                {
                    A = new AccountInput { Type = 0, NormalBalance = 0, Statement = 0, Category = BsCategories[0].Code };
                    break;
                }
                if (FindAccount() is not { } a) return NotFoundBack("対象の勘定科目を選択してください。");
                IsEdit = true;
                var isBs = a.StatementType == Codes.StBs;
                var source = isBs ? BsCategories : PlCategories;
                var catCode = isBs ? a.BsCategory : a.PlCategory;
                A = new AccountInput
                {
                    Code = a.AccountCode,
                    Name = a.AccountName,
                    Kana = a.AccountKana ?? "",
                    Type = Math.Max(0, Array.FindIndex(AccountTypes, t => t.Type == a.AccountType)),
                    NormalBalance = a.NormalBalance == Codes.Debit ? 0 : 1,
                    Statement = isBs ? 0 : 1,
                    Category = source.Any(c => c.Code == catCode) ? catCode : source[0].Code,
                    Order = Math.Min(999999, a.DisplayOrder),
                    RequiresDept = a.RequiresDept,
                    RequiresPartner = a.RequiresPartner,
                    IsTax = a.IsTaxAccount,
                    IsControl = a.IsControl,
                    Active = a.IsActive,
                };
                break;

            case "category":
                if (string.IsNullOrEmpty(Key))
                {
                    C = new CategoryInput
                    {
                        Account = PlAccounts.FirstOrDefault()?.AccountCode,
                        Tax = Taxes.FirstOrDefault()?.TaxCode,
                        HasLimit = false,
                    };
                    break;
                }
                if (FindCategory() is not { } c) return NotFoundBack("対象の費目を選択してください。");
                IsEdit = true;
                C = new CategoryInput
                {
                    Code = c.CategoryCode,
                    Name = c.CategoryName,
                    Account = PlAccounts.Any(x => x.AccountCode == c.AccountCode) ? c.AccountCode : PlAccounts.FirstOrDefault()?.AccountCode,
                    Tax = Taxes.Any(x => x.TaxCode == c.DefaultTaxCode) ? c.DefaultTaxCode : Taxes.FirstOrDefault()?.TaxCode,
                    HasLimit = c.LimitPerLine is not null,
                    Limit = c.LimitPerLine ?? 0m,
                    Receipt = c.ReceiptRequiredOver,
                    RequiresPartner = c.RequiresPartner,
                    RequiresAttendees = c.RequiresAttendees,
                    Description = c.Description ?? "",
                    Order = Math.Min(9999, c.DisplayOrder),
                    Active = c.IsActive,
                };
                break;

            case "partner":
                if (string.IsNullOrEmpty(Key)) { P = new PartnerInput(); break; }
                if (FindPartner() is not { } p) return NotFoundBack("対象の取引先を選択してください。");
                IsEdit = true;
                P = new PartnerInput
                {
                    Code = p.PartnerCode,
                    Name = p.PartnerName,
                    Kana = p.PartnerKana ?? "",
                    Invoice = p.InvoiceRegNo ?? "",
                    BankCode = p.BankCode ?? "",
                    BranchCode = p.BranchCode ?? "",
                    AccType = p.BankAccountType switch { "1" => 1, "2" => 2, _ => 0 },
                    AccNo = p.BankAccountNo ?? "",
                    AccKana = p.BankAccountKana ?? "",
                    ClosingDay = p.ClosingDay ?? 0,
                    PayOffset = p.PaymentMonthOffset ?? 0,
                    PayDay = p.PaymentDay ?? 0,
                    Active = p.IsActive,
                };
                break;

            case "password":
                if (FindUser() is not { } t) return NotFoundBack("対象の利用者を選択してください。");
                Target = t;
                IsEdit = true;
                break;
        }

        return Page();
    }

    private IActionResult NotFoundBack(string message)
    {
        FlashWarn = message;
        return Redirect(Back);
    }

    private void LoadLists()
    {
        switch (KindKey)
        {
            case "user":
                Departments = S.Master.ListDepartments(activeOnly: false);
                break;
            case "dept":
                Departments = S.Master.ListDepartments(activeOnly: false, includeCommon: true);
                Users = S.Master.ListUsers(activeOnly: false);
                break;
            case "category":
                PlAccounts = S.Master.ListAccounts().Where(a => a.StatementType == Codes.StPl).ToList();
                Taxes = S.Master.ListTaxClasses();
                break;
        }
    }

    private User? FindUser() => int.TryParse(Key, out var id) ? S.Master.GetUser(id) : null;

    private Department? FindDept() =>
        S.Master.ListDepartments(activeOnly: false, includeCommon: true).FirstOrDefault(d => d.DeptCode == Key);

    private Account? FindAccount() =>
        S.Master.ListAccounts(activeOnly: false, includeSummary: true).FirstOrDefault(a => a.AccountCode == Key);

    private ExpenseCategory? FindCategory() =>
        S.Master.ListCategories(activeOnly: false).FirstOrDefault(c => c.CategoryCode == Key);

    private Partner? FindPartner() =>
        S.Master.ListPartners(activeOnly: false).FirstOrDefault(p => p.PartnerCode == Key);

    /// <summary>入力エラーのとき、入力を残したまま同じ画面を出す。</summary>
    private IActionResult Error(string message)
    {
        ViewData["Error"] = message;
        return Page();
    }

    private static string? Empty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    /*================================================================
     * 保存
     *==============================================================*/

    public IActionResult OnPostSave()
    {
        LoadLists();
        IsEdit = !string.IsNullOrEmpty(Key);

        try
        {
            return KindKey switch
            {
                "dept" => SaveDept(),
                "account" => SaveAccount(),
                "category" => SaveCategory(),
                "partner" => SavePartner(),
                "password" => SavePassword(),
                _ => SaveUser(),
            };
        }
        catch (Exception ex)
        {
            /* WinForms 版の AddButtons と同じく、例外はその場で出して入力を残す */
            if (KindKey == "password") Target = FindUser();
            return Error(Describe(ex));
        }
    }

    private IActionResult Saved()
    {
        FlashInfo = "保存しました。";
        return Redirect(Back);
    }

    /* 利用者 */
    private IActionResult SaveUser()
    {
        User? original = null;
        if (IsEdit)
        {
            original = FindUser();
            if (original is null) return NotFoundBack("対象の利用者を選択してください。");
            U.LoginId = original.LoginId;   // 編集ではログイン ID は変えられない
        }

        if (string.IsNullOrWhiteSpace(U.LoginId)) return Error("ログインIDを入力してください。");
        if (string.IsNullOrWhiteSpace(U.UserName)) return Error("氏名を入力してください。");
        if (Departments.FirstOrDefault(d => d.DeptCode == U.DeptCode) is not { } dept) return Error("部門を選択してください。");

        var user = new User
        {
            UserId = original?.UserId ?? 0,
            LoginId = U.LoginId.Trim(),
            UserName = U.UserName.Trim(),
            RoleCode = Roles[Math.Clamp(U.Role, 0, Roles.Length - 1)].Code,
            DeptCode = dept.DeptCode,
            Email = Empty(U.Email),
            BankCode = Empty(U.BankCode),
            BranchCode = Empty(U.BranchCode),
            BankAccountType = U.AccType switch { 1 => "1", 2 => "2", _ => null },
            BankAccountNo = Empty(U.AccNo),
            BankAccountKana = Empty(U.AccKana),
            IsActive = U.Active,
        };

        var error = original is null
            ? S.Master.CreateUser(Me, user, U.Password ?? "")
            : S.Master.UpdateUser(Me, user);

        if (error is not null) return Error(error);

        /* Entra ID の紐づけ (オブジェクト ID) を変えたときだけ保存する */
        if (original is not null && EntraConfigured && Empty(U.EntraObjectId) != original.EntraObjectId)
            S.Auth.SetEntraObjectId(Me, original.UserId, Empty(U.EntraObjectId));

        return Saved();
    }

    /* 部門 */
    private IActionResult SaveDept()
    {
        if (IsEdit)
        {
            var original = FindDept();
            if (original is null) return NotFoundBack("対象の部門を選択してください。");
            D.Code = original.DeptCode;
        }

        if (string.IsNullOrWhiteSpace(D.Code)) return Error("部門コードを入力してください。");
        if (string.IsNullOrWhiteSpace(D.Name)) return Error("部門名を入力してください。");

        var code = D.Code.Trim();
        var dept = new Department
        {
            DeptCode = code,
            DeptName = D.Name.Trim(),
            ParentDeptCode = Departments.FirstOrDefault(d => d.DeptCode == D.Parent && d.DeptCode != (IsEdit ? code : null))?.DeptCode,
            ManagerUserId = Users.FirstOrDefault(u => u.UserId == D.Manager)?.UserId,
            DisplayOrder = Math.Clamp(D.Order, 0, 9999),
            IsActive = D.Active,
        };

        S.Master.SaveDepartment(Me, dept, !IsEdit);
        return Saved();
    }

    /* 勘定科目 */
    private IActionResult SaveAccount()
    {
        if (IsEdit)
        {
            var original = FindAccount();
            if (original is null) return NotFoundBack("対象の勘定科目を選択してください。");
            A.Code = original.AccountCode;
        }

        if (string.IsNullOrWhiteSpace(A.Code)) return Error("科目コードを入力してください。");
        if (string.IsNullOrWhiteSpace(A.Name)) return Error("科目名を入力してください。");

        var isBs = A.Statement == 0;
        var source = isBs ? BsCategories : PlCategories;
        var categoryCode = source.Any(c => c.Code == A.Category) ? A.Category : source[0].Code;

        var account = new Account
        {
            AccountCode = A.Code.Trim(),
            AccountName = A.Name.Trim(),
            AccountKana = Empty(A.Kana),
            AccountType = AccountTypes[Math.Clamp(A.Type, 0, AccountTypes.Length - 1)].Type,
            NormalBalance = A.NormalBalance == 0 ? Codes.Debit : Codes.Credit,
            StatementType = isBs ? Codes.StBs : Codes.StPl,
            BsCategory = isBs ? categoryCode : null,
            PlCategory = isBs ? null : categoryCode,
            DisplayOrder = Math.Clamp(A.Order, 0, 999999),
            RequiresDept = A.RequiresDept,
            RequiresPartner = A.RequiresPartner,
            IsTaxAccount = A.IsTax,
            IsControl = A.IsControl,
            IsActive = A.Active,
        };

        S.Master.SaveAccount(Me, account, !IsEdit);
        return Saved();
    }

    /* 経費費目 */
    private IActionResult SaveCategory()
    {
        if (IsEdit)
        {
            var original = FindCategory();
            if (original is null) return NotFoundBack("対象の費目を選択してください。");
            C.Code = original.CategoryCode;
        }

        if (string.IsNullOrWhiteSpace(C.Code)) return Error("費目コードを入力してください。");
        if (string.IsNullOrWhiteSpace(C.Name)) return Error("費目名を入力してください。");
        if (PlAccounts.FirstOrDefault(a => a.AccountCode == C.Account) is not { } acc) return Error("勘定科目を選択してください。");
        if (Taxes.FirstOrDefault(t => t.TaxCode == C.Tax) is not { } tax) return Error("税区分を選択してください。");

        var category = new ExpenseCategory
        {
            CategoryCode = C.Code.Trim(),
            CategoryName = C.Name.Trim(),
            AccountCode = acc.AccountCode,
            DefaultTaxCode = tax.TaxCode,
            LimitPerLine = C.HasLimit ? Math.Max(0m, C.Limit) : null,
            ReceiptRequiredOver = Math.Max(0m, C.Receipt),
            RequiresPartner = C.RequiresPartner,
            RequiresAttendees = C.RequiresAttendees,
            Description = Empty(C.Description),
            DisplayOrder = Math.Clamp(C.Order, 0, 9999),
            IsActive = C.Active,
        };

        S.Master.SaveCategory(Me, category, !IsEdit);
        return Saved();
    }

    /* 取引先 */
    private IActionResult SavePartner()
    {
        if (IsEdit)
        {
            var original = FindPartner();
            if (original is null) return NotFoundBack("対象の取引先を選択してください。");
            P.Code = original.PartnerCode;
        }

        if (string.IsNullOrWhiteSpace(P.Code)) return Error("取引先コードを入力してください。");
        if (string.IsNullOrWhiteSpace(P.Name)) return Error("取引先名を入力してください。");

        var invoice = Empty(P.Invoice);
        if (invoice is not null && !ExpenseService.IsValidInvoiceRegNo(invoice) && !P.InvoiceConfirmed)
        {
            /* WinForms 版の確認 (はい / いいえ) : 文言を見せて、[このまま保存] を押したときだけ保存する */
            InvoiceWarning = $"登録番号 '{invoice}' の形式が正しくありません (T + 数字13桁)。\nこのまま保存しますか?";
            return Page();
        }

        var partner = new Partner
        {
            PartnerCode = P.Code.Trim(),
            PartnerName = P.Name.Trim(),
            PartnerKana = Empty(P.Kana),
            InvoiceRegNo = invoice,
            BankCode = Empty(P.BankCode),
            BranchCode = Empty(P.BranchCode),
            BankAccountType = P.AccType switch { 1 => "1", 2 => "2", _ => null },
            BankAccountNo = Empty(P.AccNo),
            BankAccountKana = Empty(P.AccKana),
            ClosingDay = P.ClosingDay <= 0 ? null : Math.Min(31, P.ClosingDay),
            PaymentMonthOffset = P.PayOffset <= 0 ? null : Math.Min(12, P.PayOffset),
            PaymentDay = P.PayDay <= 0 ? null : Math.Min(31, P.PayDay),
            IsActive = P.Active,
        };

        S.Master.SavePartner(Me, partner, !IsEdit);
        return Saved();
    }

    /* パスワード初期化 (PasswordInputForm → AuthService.ResetPassword) */
    private IActionResult SavePassword()
    {
        Target = FindUser();
        if (Target is not { } u) return NotFoundBack("対象の利用者を選択してください。");

        var pw1 = Pw.Pw1 ?? "";
        var pw2 = Pw.Pw2 ?? "";
        if (pw1 != pw2) return Error("パスワードが一致しません。");
        var err = PasswordHasher.ValidateStrength(pw1);
        if (err is not null) return Error(err);

        var error = S.Auth.ResetPassword(Me, u.UserId, pw1);
        if (error is not null) return Error(error);

        FlashInfo = "パスワードを初期化しました。本人に通知してください。";
        return Redirect(Back);
    }
}
