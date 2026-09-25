using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Admin;

/// <summary>
/// マスタ保守 (システム管理者) (WinForms 版 MasterView)。
///
/// 利用者・部門・勘定科目・経費費目・取引先などの基礎情報を管理する。
/// WinForms 版のタブ (TabControl) は ?tab= で切り替える。
///
///   users      利用者       (新規登録・編集・パスワード初期化・ロック解除)
///   depts      部門         (新規登録・編集)
///   accounts   勘定科目     (新規登録・編集)
///   categories 経費費目     (新規登録・編集)
///   partners   取引先       (新規登録・編集)
///   taxes      税区分       (参照のみ)
///   rules      承認ルート   (参照のみ)
///   types      申請種別     (参照のみ。選んだ種別の入力項目を下に出す)
///   features   機能表示設定 (利用者ごとのメニューの表示・非表示)
///   config     システム設定 (設定値の変更と、業態の切り替え)
///
/// 各マスタの編集ダイアログ (UserEditForm など) と、パスワード入力ダイアログ (PasswordInputForm) は
/// /Admin/MasterEdit?kind=... に置き換えた。
/// </summary>
[Feature(Codes.Features.Master)]
public sealed class MasterModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public string? Tab { get; set; }

    /// <summary>申請種別タブで選んでいる種別。</summary>
    [BindProperty(SupportsGet = true)] public string? Type { get; set; }

    /// <summary>機能表示設定タブで選んでいる利用者。</summary>
    [BindProperty(SupportsGet = true)] public int? UserId { get; set; }

    public static readonly (string Key, string Title)[] Tabs =
    {
        ("users", "利用者"), ("depts", "部門"), ("accounts", "勘定科目"), ("categories", "経費費目"),
        ("partners", "取引先"), ("taxes", "税区分"), ("rules", "承認ルート"), ("types", "申請種別"),
        ("features", "機能表示設定"), ("config", "システム設定"),
    };

    public string ActiveTab => Tabs.Any(t => t.Key == Tab) ? Tab! : "users";

    public GridModel Grid { get; } = new();
    public GridModel Fields { get; } = new("fields") { Selectable = false };

    /* 機能表示設定 */
    public List<User> FeatureUsers { get; private set; } = new();
    public User? FeatureUser { get; private set; }
    public List<FeatureVisibility> Visibility { get; private set; } = new();
    public string FeatureInfo { get; private set; } = "";

    /* システム設定 */
    public List<(string Key, string Value, string Desc)> ConfigRows { get; private set; } = new();
    public List<string> EnabledBusinessTypes { get; private set; } = new();

    public static readonly string[] BusinessTypes = { Codes.BizRetail, Codes.BizConstruction, Codes.BizManufacturing };

    public void OnGet()
    {
        switch (ActiveTab)
        {
            case "depts": LoadDepts(); break;
            case "accounts": LoadAccounts(); break;
            case "categories": LoadCategories(); break;
            case "partners": LoadPartners(); break;
            case "taxes": LoadTaxes(); break;
            case "rules": LoadRules(); break;
            case "types": LoadRequestTypes(); break;
            case "features": LoadFeatureVisibility(); break;
            case "config": LoadConfig(); break;
            default: LoadUsers(); break;
        }
    }

    private string EditUrl(string kind, string key) =>
        $"/Admin/MasterEdit?kind={kind}&key={Uri.EscapeDataString(key)}&returnUrl={Uri.EscapeDataString(CurrentUrl)}";

    /*================================================================
     * 利用者
     *==============================================================*/

    private void LoadUsers()
    {
        Grid.Col("UserId", "ID", 50, rightAlign: true).Col("LoginId", "ログインID", 110).Col("UserName", "氏名", 140)
            .Col("Role", "ロール", 120).Col("Dept", "部門", 120).Col("Email", "メール", 200)
            .Col("Bank", "振込先", 240).Col("Active", "有効", 60);

        foreach (var u in S.Master.ListUsers(activeOnly: false))
        {
            var bank = string.IsNullOrWhiteSpace(u.BankAccountNo)
                ? "(未登録)"
                : $"{u.BankCode}-{u.BranchCode} {u.BankAccountNo} {u.BankAccountKana}";

            var row = Grid.Add(u.UserId, u.UserId, u.LoginId, u.UserName, u.RoleName, u.DeptName ?? "",
                u.Email ?? "", bank, u.IsActive ? "○" : "×");
            row.Label = $"{u.UserName} ({u.LoginId})";
            row.Href = EditUrl("user", u.UserId.ToString());
            if (!u.IsActive) row.RowClass = "muted";
        }
    }

    /// <summary>[ロック解除] (確認は画面側)。</summary>
    public IActionResult OnPostUnlock(int? id)
    {
        if (id is not { } uid || S.Master.GetUser(uid) is null)
        {
            FlashWarn = "対象の利用者を選択してください。";
            return ReturnToSelf();
        }

        if (TryRun(() => S.Auth.Unlock(Me, uid)))
            FlashInfo = "ロックを解除しました。";
        return ReturnToSelf();
    }

    /*================================================================
     * 部門
     *==============================================================*/

    private void LoadDepts()
    {
        Grid.Col("DeptCode", "コード", 90).Col("DeptName", "部門名", 200).Col("Parent", "上位部門", 140)
            .Col("Manager", "部門長", 140).Col("Order", "表示順", 70, rightAlign: true).Col("Active", "有効", 60);

        var depts = S.Master.ListDepartments(activeOnly: false, includeCommon: true);
        var users = S.Master.ListUsers(activeOnly: false).ToDictionary(u => u.UserId);

        foreach (var d in depts)
        {
            var parent = depts.FirstOrDefault(x => x.DeptCode == d.ParentDeptCode)?.DeptName ?? "";
            var manager = d.ManagerUserId is { } mid && users.TryGetValue(mid, out var m) ? m.UserName : "(未設定)";
            var row = Grid.Add(d.DeptCode, d.DeptCode, d.DeptName, parent, manager, d.DisplayOrder, d.IsActive ? "○" : "×");
            row.Label = $"{d.DeptCode} {d.DeptName}";
            row.Href = EditUrl("dept", d.DeptCode);
        }
    }

    /*================================================================
     * 勘定科目
     *==============================================================*/

    private void LoadAccounts()
    {
        Grid.Col("AccountCode", "コード", 80).Col("AccountName", "勘定科目", 200).Col("Type", "区分", 70)
            .Col("NormalBalance", "正常残高", 80).Col("Statement", "帳票", 60).Col("Category", "表示区分", 180)
            .Col("Order", "表示順", 70, rightAlign: true).Col("Flags", "属性", 200).Col("Active", "有効", 60);

        foreach (var a in S.Master.ListAccounts(activeOnly: false, includeSummary: true))
        {
            var flags = new List<string>();
            if (a.RequiresDept) flags.Add("部門必須");
            if (a.RequiresPartner) flags.Add("取引先必須");
            if (a.IsTaxAccount) flags.Add("消費税");
            if (a.IsControl) flags.Add("集計専用");

            var category = a.StatementType == Codes.StBs
                ? Codes.BsCategoryName(a.BsCategory)
                : Codes.PlCategoryName(a.PlCategory);

            var row = Grid.Add(a.AccountCode, a.AccountCode, a.AccountName, a.AccountTypeName,
                a.NormalBalance == Codes.Debit ? "借方" : "貸方", a.StatementType, category,
                a.DisplayOrder, string.Join(" / ", flags), a.IsActive ? "○" : "×");
            row.Label = $"{a.AccountCode} {a.AccountName}";
            row.Href = EditUrl("account", a.AccountCode);
            if (!a.IsActive) row.RowClass = "muted";
        }
    }

    /*================================================================
     * 経費費目
     *==============================================================*/

    private void LoadCategories()
    {
        Grid.Col("Code", "コード", 80).Col("Name", "費目", 160).Col("Account", "勘定科目", 180)
            .Col("Tax", "既定税区分", 110).Money("Limit", "1件上限", 110).Money("Receipt", "領収書必須超過額", 140)
            .Col("Requires", "必須項目", 160).Col("Description", "運用ルール", 300).Col("Active", "有効", 60);

        foreach (var c in S.Master.ListCategories(activeOnly: false))
        {
            var requires = new List<string>();
            if (c.RequiresPartner) requires.Add("取引先");
            if (c.RequiresAttendees) requires.Add("参加者");

            var row = Grid.Add(c.CategoryCode, c.CategoryCode, c.CategoryName,
                $"{c.AccountCode} {c.AccountName}", c.DefaultTaxCode,
                c.LimitPerLine.HasValue ? c.LimitPerLine.Value : (object)"", c.ReceiptRequiredOver, string.Join(" / ", requires),
                c.Description ?? "", c.IsActive ? "○" : "×");
            row.Label = $"{c.CategoryCode} {c.CategoryName}";
            row.Href = EditUrl("category", c.CategoryCode);
            if (!c.IsActive) row.RowClass = "muted";
        }
    }

    /*================================================================
     * 取引先
     *==============================================================*/

    private void LoadPartners()
    {
        Grid.Col("Code", "コード", 80).Col("Name", "取引先名", 220).Col("Kana", "カナ", 180)
            .Col("Invoice", "登録番号", 140).Col("Bank", "振込先", 260).Col("Terms", "支払条件", 160).Col("Active", "有効", 60);

        foreach (var p in S.Master.ListPartners(activeOnly: false))
        {
            var bank = string.IsNullOrWhiteSpace(p.BankAccountNo)
                ? "(未登録)"
                : $"{p.BankCode}-{p.BranchCode} {p.BankAccountNo} {p.BankAccountKana}";

            var terms = p.ClosingDay is null
                ? ""
                : $"{(p.ClosingDay == 31 ? "末日" : p.ClosingDay + "日")}締 {p.PaymentMonthOffset}ヶ月後 {(p.PaymentDay == 31 ? "末日" : p.PaymentDay + "日")}払";

            var row = Grid.Add(p.PartnerCode, p.PartnerCode, p.PartnerName, p.PartnerKana ?? "",
                p.InvoiceRegNo ?? "(なし)", bank, terms, p.IsActive ? "○" : "×");
            row.Label = $"{p.PartnerCode} {p.PartnerName}";
            row.Href = EditUrl("partner", p.PartnerCode);

            if (!p.HasInvoiceReg) row.Css("Invoice", "text-warning");
            if (!p.IsActive) row.RowClass = "muted";
        }
    }

    /*================================================================
     * 税区分 (参照のみ)
     *==============================================================*/

    private void LoadTaxes()
    {
        Grid.Selectable = false;
        Grid.Col("Code", "コード", 90).Col("Name", "税区分", 200).Col("Type", "種別", 120)
            .Col("Rate", "税率", 80, rightAlign: true).Col("Deductible", "仕入税額控除", 120).Col("Active", "有効", 60);

        foreach (var t in S.Master.ListTaxClasses(activeOnly: false))
        {
            Grid.Add(null, t.TaxCode, t.TaxName,
                t.TaxType switch { 0 => "対象外", 1 => "課税仕入", 2 => "課税売上", 3 => "非課税", _ => "免税" },
                $"{t.TaxRate:P1}", t.IsDeductible ? "対象" : "対象外", t.IsActive ? "○" : "×");
        }
    }

    /*================================================================
     * 承認ルート (参照のみ)
     *==============================================================*/

    private void LoadRules()
    {
        Grid.Selectable = false;
        Grid.Col("RuleGroup", "系統", 110).Col("RuleName", "ルール", 200).Money("Min", "下限金額", 130)
            .Money("Max", "上限金額", 130).Col("StepNo", "段階", 60, rightAlign: true).Col("StepName", "ステップ名", 160)
            .Col("Approver", "承認者", 220).Col("Active", "有効", 60);

        var users = S.Master.ListUsers(activeOnly: false).ToDictionary(u => u.UserId);
        foreach (var r in S.Master.ListApprovalRules(activeOnly: false))
        {
            var approver = r.ApproverType switch
            {
                Codes.ApproverDeptManager => "申請者の部門長",
                Codes.ApproverRole => $"{Codes.RoleName(r.ApproverRole ?? "")} ロールの担当者",
                Codes.ApproverUser => r.ApproverUserId is { } uid && users.TryGetValue(uid, out var u)
                    ? $"{u.UserName} ({u.LoginId})" : "(未設定)",
                _ => r.ApproverType,
            };

            Grid.Add(null, r.RuleGroup, r.RuleName, r.MinAmount, r.MaxAmount, r.StepNo, r.StepName, approver,
                r.IsActive ? "○" : "×");
        }
    }

    /*================================================================
     * 申請種別 (参照のみ)
     *==============================================================*/

    private void LoadRequestTypes()
    {
        Grid.Col("Code", "コード", 100).Col("Name", "申請種別", 150).Col("Prefix", "番号接頭辞", 90)
            .Col("Amount", "金額欄", 140).Col("RuleGroup", "承認ルート系統", 130).Col("Body", "本文の見出し", 110)
            .Col("Description", "説明", 420).Col("Active", "有効", 60);

        var types = S.General.ListTypes(activeOnly: false);
        var current = types.FirstOrDefault(t => t.RequestTypeCode == Type) ?? types.FirstOrDefault();
        Type = current?.RequestTypeCode;
        Grid.SelectedKey = current?.RequestTypeCode;
        Grid.MaxHeight = 280;

        foreach (var t in types)
        {
            var row = Grid.Add(t.RequestTypeCode,
                t.RequestTypeCode, t.TypeName, t.NumberPrefix,
                t.HasAmount ? t.AmountCaption : "(なし)",
                t.RuleGroup, t.BodyCaption, t.Description ?? "", t.IsActive ? "○" : "×");
            row.Label = t.TypeName;
            if (!t.IsActive) row.RowClass = "muted";
        }

        Fields.Col("FieldNo", "No", 44, rightAlign: true).Col("FieldName", "項目名", 160).Col("FieldType", "種類", 110)
            .Col("Required", "必須", 60).Col("Choices", "選択肢", 300).Col("Hint", "入力の案内", 380);

        if (current is null) return;
        foreach (var f in S.General.ListFields(current.RequestTypeCode))
        {
            Fields.Add(null,
                f.FieldNo, f.FieldName,
                f.FieldType switch
                {
                    FieldTypes.Text => "1行テキスト",
                    FieldTypes.Multiline => "複数行テキスト",
                    FieldTypes.Number => "数値",
                    FieldTypes.Amount => "金額",
                    FieldTypes.Date => "日付",
                    FieldTypes.Choice => "選択",
                    _ => f.FieldType,
                },
                f.IsRequired ? "必須" : "任意",
                string.Join(" / ", f.ChoiceList),
                f.HintText ?? "");
        }
    }

    /*================================================================
     * 機能表示設定 (アカウントごと)
     *==============================================================*/

    private void LoadFeatureVisibility()
    {
        FeatureUsers = S.Master.ListUsers(activeOnly: false);
        FeatureUser = FeatureUsers.FirstOrDefault(u => u.UserId == UserId) ?? FeatureUsers.FirstOrDefault();
        UserId = FeatureUser?.UserId;
        if (FeatureUser is not { } user) return;

        Visibility = TryGet(() => S.Features.GetVisibilityList(user)) ?? new List<FeatureVisibility>();

        var overrides = Visibility.Count(v => v.Override is not null);
        FeatureInfo = $"{user.UserName} ({user.RoleName})   個別設定 {overrides} 件 / 全 {Visibility.Count} 機能";
    }

    /// <summary>
    /// [設定を保存]。ロールが許可していない機能を表示する設定の確認は、画面側で出す
    /// (WinForms 版の「権限の確認」と同じ文言)。
    /// </summary>
    public IActionResult OnPostSaveFeatures(int? userId, List<string>? featureKeys, List<string>? featureValues)
    {
        var user = userId is { } id ? S.Master.GetUser(id) : null;
        if (user is null)
        {
            FlashWarn = "対象の利用者を選択してください。";
            return ReturnToSelf();
        }

        featureKeys ??= new List<string>();
        featureValues ??= new List<string>();

        var settings = new List<(string, bool?)>();
        for (var i = 0; i < featureKeys.Count; i++)
        {
            var over = i < featureValues.Count ? featureValues[i] : null;
            bool? value = over switch
            {
                "表示" => true,
                "非表示" => false,
                _ => null,
            };
            settings.Add((featureKeys[i], value));
        }

        if (!TryRun(() => S.Features.SaveOverrides(Me, user.UserId, settings)))
            return ReturnToSelf(new { tab = "features", userId = user.UserId });

        if (user.UserId == Me.UserId)
        {
            S.ReloadFeatures();
            FlashInfo = "設定を保存しました。自分自身の設定を変更したため、メニューは次回ログイン時に反映されます。";
        }
        else
        {
            FlashInfo = "設定を保存しました。対象の利用者が次回ログインしたときに反映されます。";
        }

        return ReturnToSelf(new { tab = "features", userId = user.UserId });
    }

    /// <summary>[ロール既定に戻す] (確認は画面側)。</summary>
    public IActionResult OnPostResetFeatures(int? userId)
    {
        var user = userId is { } id ? S.Master.GetUser(id) : null;
        if (user is null)
        {
            FlashWarn = "対象の利用者を選択してください。";
            return ReturnToSelf();
        }

        if (TryRun(() => S.Features.ResetToDefault(Me, user.UserId)))
        {
            if (user.UserId == Me.UserId) S.ReloadFeatures();
        }
        return ReturnToSelf(new { tab = "features", userId = user.UserId });
    }

    /*================================================================
     * システム設定
     *==============================================================*/

    private void LoadConfig()
    {
        /* WinForms 版と同じ読み方 (説明の列も出すため、m_system_config をそのまま読む) */
        ConfigRows = S.Db.Query(
            "SELECT ConfigKey, ConfigValue, Description FROM dbo.m_system_config ORDER BY ConfigKey;",
            r => (Key: r.GetString(0), Value: r.GetString(1), Desc: r.IsDBNull(2) ? "" : r.GetString(2)));

        EnabledBusinessTypes = TryGet(() => S.Features.GetEnabledBusinessTypes()) ?? new List<string>();
    }

    /// <summary>[変更を保存]。変更点の確認は画面側で出す (WinForms 版と同じ文言)。</summary>
    public IActionResult OnPostSaveConfig(List<string>? configKeys, List<string>? configValues)
    {
        configKeys ??= new List<string>();
        configValues ??= new List<string>();

        var changes = new List<(string Key, string Value)>();
        var current = S.Master.LoadConfig();

        for (var i = 0; i < configKeys.Count; i++)
        {
            var key = configKeys[i];
            var value = i < configValues.Count ? configValues[i] ?? "" : "";
            if (string.IsNullOrEmpty(key)) continue;
            if (current.TryGetValue(key, out var old) && old == value) continue;
            changes.Add((key, value));
        }

        if (changes.Count == 0)
        {
            FlashInfo = "変更はありません。";
            return ReturnToSelf(new { tab = "config" });
        }

        if (!TryRun(() =>
        {
            foreach (var (k, v) in changes) S.Master.SetConfig(Me, k, v);
        })) return ReturnToSelf(new { tab = "config" });

        S.ReloadConfig();
        FlashInfo = "設定を保存しました。";
        return ReturnToSelf(new { tab = "config" });
    }

    /// <summary>
    /// [業態を保存] : 有効な業態 (システム設定 BUSINESS_TYPES) を切り替える。
    /// 1 つの会社が物販・工事・製造を兼ねることを前提に、複数を有効にできる。
    /// 有効にした業態の機能だけがメニューに出る。
    /// </summary>
    public IActionResult OnPostSaveBusinessTypes(List<string>? businessTypes)
    {
        var selected = (businessTypes ?? new List<string>()).Where(b => BusinessTypes.Contains(b)).ToList();
        if (TryRun(() => S.Features.SetEnabledBusinessTypes(Me, selected)))
        {
            S.ReloadConfig();
            S.ReloadFeatures();
            FlashInfo = "業態を保存しました。メニューは次の画面から反映されます。";
        }
        return ReturnToSelf(new { tab = "config" });
    }
}
