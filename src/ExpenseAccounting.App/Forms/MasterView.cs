using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>マスタ保守 (システム管理者)。</summary>
public sealed class MasterView : ViewBase
{
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Font = Ui.FontBase };

    private readonly DataGridView _users = Ui.Grid();
    private readonly DataGridView _depts = Ui.Grid();
    private readonly DataGridView _accounts = Ui.Grid();
    private readonly DataGridView _categories = Ui.Grid();
    private readonly DataGridView _partners = Ui.Grid();
    private readonly DataGridView _taxes = Ui.Grid();
    private readonly DataGridView _rules = Ui.Grid();
    private readonly DataGridView _config = new();

    /*--- 機能表示設定 ---*/
    private readonly ListBox _featureUsers = new()
    {
        Dock = DockStyle.Fill, Font = Ui.FontBase, BorderStyle = BorderStyle.FixedSingle, IntegralHeight = false,
    };
    private readonly DataGridView _features = new();
    private readonly Label _featureInfo = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };

    /*--- 申請種別 ---*/
    private readonly DataGridView _requestTypes = Ui.Grid();
    private readonly DataGridView _requestFields = Ui.Grid();

    public MasterView(Session session) : base(session)
    {
        var header = Ui.PageHeader("マスタ保守", "利用者・部門・勘定科目・経費費目・取引先などの基礎情報を管理します。");

        _tabs.TabPages.Add(BuildUserTab());
        _tabs.TabPages.Add(BuildDeptTab());
        _tabs.TabPages.Add(BuildAccountTab());
        _tabs.TabPages.Add(BuildCategoryTab());
        _tabs.TabPages.Add(BuildPartnerTab());
        _tabs.TabPages.Add(BuildTaxTab());
        _tabs.TabPages.Add(BuildRuleTab());
        _tabs.TabPages.Add(BuildRequestTypeTab());
        _tabs.TabPages.Add(BuildFeatureTab());
        _tabs.TabPages.Add(BuildConfigTab());

        Controls.Add(_tabs);
        Controls.Add(header);
    }

    /// <summary>指定したタブを表示する。</summary>
    public bool SelectTab(string title)
    {
        foreach (TabPage page in _tabs.TabPages)
        {
            if (page.Text != title) continue;
            _tabs.SelectedTab = page;
            return true;
        }
        return false;
    }

    private static TabPage Page(string title, DataGridView grid, params Control[] buttons)
    {
        var page = new TabPage(title) { BackColor = Ui.Surface, Padding = new Padding(10) };

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        card.Controls.Add(grid);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(buttons);
        bottom.Controls.Add(flow);

        page.Controls.Add(card);
        page.Controls.Add(bottom);
        return page;
    }

    /*================================================================
     * 利用者
     *==============================================================*/

    private TabPage BuildUserTab()
    {
        _users.Columns.AddRange(
            Ui.Col("UserId", "ID", 50, rightAlign: true),
            Ui.Col("LoginId", "ログインID", 110),
            Ui.Col("UserName", "氏名", 140),
            Ui.Col("Role", "ロール", 120),
            Ui.Col("Dept", "部門", 120),
            Ui.Col("Email", "メール", 200),
            Ui.Col("Bank", "振込先", 240),
            Ui.Col("Active", "有効", 60));
        _users.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) EditUser(false); };

        var add = Ui.PrimaryButton("新規登録", 110);
        add.Click += (_, _) => EditUser(true);
        var edit = Ui.NormalButton("編集", 80);
        edit.Click += (_, _) => EditUser(false);
        var reset = Ui.NormalButton("パスワード初期化", 140);
        reset.Click += (_, _) => ResetPassword();
        var unlock = Ui.NormalButton("ロック解除", 110);
        unlock.Click += (_, _) => Unlock();

        return Page("利用者", _users, add, edit, reset, unlock);
    }

    private void LoadUsers()
    {
        var users = Session.Master.ListUsers(activeOnly: false);
        _users.Rows.Clear();
        foreach (var u in users)
        {
            var bank = string.IsNullOrWhiteSpace(u.BankAccountNo)
                ? "(未登録)"
                : $"{u.BankCode}-{u.BranchCode} {u.BankAccountNo} {u.BankAccountKana}";

            var i = _users.Rows.Add(u.UserId, u.LoginId, u.UserName, u.RoleName, u.DeptName ?? "",
                u.Email ?? "", bank, u.IsActive ? "○" : "×");
            _users.Rows[i].Tag = u;
            if (!u.IsActive) _users.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
        }
    }

    private void EditUser(bool isNew)
    {
        User? target = null;
        if (!isNew)
        {
            target = _users.CurrentRow?.Tag as User;
            if (target is null) { Ui.Warn(this, "対象の利用者を選択してください。"); return; }
        }

        using var f = new UserEditForm(Session, target);
        if (f.ShowDialog(this) == DialogResult.OK) LoadUsers();
    }

    private void ResetPassword()
    {
        if (_users.CurrentRow?.Tag is not User u) { Ui.Warn(this, "対象の利用者を選択してください。"); return; }

        using var dlg = new PasswordInputForm($"{u.UserName} ({u.LoginId}) のパスワードを初期化します。");
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        string? error = null;
        if (!TryRun(() => error = Session.Auth.ResetPassword(Session.CurrentUser, u.UserId, dlg.Password))) return;

        if (error is not null) Ui.Warn(this, error);
        else Ui.Info(this, "パスワードを初期化しました。本人に通知してください。");
    }

    private void Unlock()
    {
        if (_users.CurrentRow?.Tag is not User u) { Ui.Warn(this, "対象の利用者を選択してください。"); return; }
        if (!Ui.Confirm(this, $"{u.UserName} ({u.LoginId}) のロックを解除しますか?")) return;

        if (TryRun(() => Session.Auth.Unlock(Session.CurrentUser, u.UserId)))
            Ui.Info(this, "ロックを解除しました。");
    }

    /*================================================================
     * 部門
     *==============================================================*/

    private TabPage BuildDeptTab()
    {
        _depts.Columns.AddRange(
            Ui.Col("DeptCode", "コード", 90),
            Ui.Col("DeptName", "部門名", 200),
            Ui.Col("Parent", "上位部門", 140),
            Ui.Col("Manager", "部門長", 140),
            Ui.Col("Order", "表示順", 70, rightAlign: true),
            Ui.Col("Active", "有効", 60));
        _depts.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) EditDept(false); };

        var add = Ui.PrimaryButton("新規登録", 110);
        add.Click += (_, _) => EditDept(true);
        var edit = Ui.NormalButton("編集", 80);
        edit.Click += (_, _) => EditDept(false);

        return Page("部門", _depts, add, edit);
    }

    private void LoadDepts()
    {
        var depts = Session.Master.ListDepartments(activeOnly: false, includeCommon: true);
        var users = Session.Master.ListUsers(activeOnly: false).ToDictionary(u => u.UserId);

        _depts.Rows.Clear();
        foreach (var d in depts)
        {
            var parent = depts.FirstOrDefault(x => x.DeptCode == d.ParentDeptCode)?.DeptName ?? "";
            var manager = d.ManagerUserId is { } mid && users.TryGetValue(mid, out var m) ? m.UserName : "(未設定)";
            var i = _depts.Rows.Add(d.DeptCode, d.DeptName, parent, manager, d.DisplayOrder, d.IsActive ? "○" : "×");
            _depts.Rows[i].Tag = d;
        }
    }

    private void EditDept(bool isNew)
    {
        Department? target = null;
        if (!isNew)
        {
            target = _depts.CurrentRow?.Tag as Department;
            if (target is null) { Ui.Warn(this, "対象の部門を選択してください。"); return; }
        }

        using var f = new DeptEditForm(Session, target);
        if (f.ShowDialog(this) == DialogResult.OK) { LoadDepts(); LoadUsers(); }
    }

    /*================================================================
     * 勘定科目
     *==============================================================*/

    private TabPage BuildAccountTab()
    {
        _accounts.Columns.AddRange(
            Ui.Col("AccountCode", "コード", 80),
            Ui.Col("AccountName", "勘定科目", 200),
            Ui.Col("Type", "区分", 70),
            Ui.Col("NormalBalance", "正常残高", 80),
            Ui.Col("Statement", "帳票", 60),
            Ui.Col("Category", "表示区分", 180),
            Ui.Col("Order", "表示順", 70, rightAlign: true),
            Ui.Col("Flags", "属性", 200),
            Ui.Col("Active", "有効", 60));
        _accounts.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) EditAccount(false); };

        var add = Ui.PrimaryButton("新規登録", 110);
        add.Click += (_, _) => EditAccount(true);
        var edit = Ui.NormalButton("編集", 80);
        edit.Click += (_, _) => EditAccount(false);

        return Page("勘定科目", _accounts, add, edit);
    }

    private void LoadAccounts()
    {
        var accounts = Session.Master.ListAccounts(activeOnly: false, includeSummary: true);
        _accounts.Rows.Clear();
        foreach (var a in accounts)
        {
            var flags = new List<string>();
            if (a.RequiresDept) flags.Add("部門必須");
            if (a.RequiresPartner) flags.Add("取引先必須");
            if (a.IsTaxAccount) flags.Add("消費税");
            if (a.IsControl) flags.Add("集計専用");

            var category = a.StatementType == Codes.StBs
                ? Codes.BsCategoryName(a.BsCategory)
                : Codes.PlCategoryName(a.PlCategory);

            var i = _accounts.Rows.Add(a.AccountCode, a.AccountName, a.AccountTypeName,
                a.NormalBalance == Codes.Debit ? "借方" : "貸方", a.StatementType, category,
                a.DisplayOrder, string.Join(" / ", flags), a.IsActive ? "○" : "×");
            _accounts.Rows[i].Tag = a;
            if (!a.IsActive) _accounts.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
        }
    }

    private void EditAccount(bool isNew)
    {
        Account? target = null;
        if (!isNew)
        {
            target = _accounts.CurrentRow?.Tag as Account;
            if (target is null) { Ui.Warn(this, "対象の勘定科目を選択してください。"); return; }
        }

        using var f = new AccountEditForm(Session, target);
        if (f.ShowDialog(this) == DialogResult.OK) LoadAccounts();
    }

    /*================================================================
     * 経費費目
     *==============================================================*/

    private TabPage BuildCategoryTab()
    {
        _categories.Columns.AddRange(
            Ui.Col("Code", "コード", 80),
            Ui.Col("Name", "費目", 160),
            Ui.Col("Account", "勘定科目", 180),
            Ui.Col("Tax", "既定税区分", 110),
            Ui.MoneyCol("Limit", "1件上限", 110),
            Ui.MoneyCol("Receipt", "領収書必須超過額", 140),
            Ui.Col("Requires", "必須項目", 160),
            Ui.Col("Description", "運用ルール", 300),
            Ui.Col("Active", "有効", 60));
        _categories.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) EditCategory(false); };

        var add = Ui.PrimaryButton("新規登録", 110);
        add.Click += (_, _) => EditCategory(true);
        var edit = Ui.NormalButton("編集", 80);
        edit.Click += (_, _) => EditCategory(false);

        return Page("経費費目", _categories, add, edit);
    }

    private void LoadCategories()
    {
        var categories = Session.Master.ListCategories(activeOnly: false);
        _categories.Rows.Clear();
        foreach (var c in categories)
        {
            var requires = new List<string>();
            if (c.RequiresPartner) requires.Add("取引先");
            if (c.RequiresAttendees) requires.Add("参加者");

            var i = _categories.Rows.Add(c.CategoryCode, c.CategoryName,
                $"{c.AccountCode} {c.AccountName}", c.DefaultTaxCode,
                c.LimitPerLine.HasValue ? c.LimitPerLine.Value : (object)"", c.ReceiptRequiredOver, string.Join(" / ", requires),
                c.Description ?? "", c.IsActive ? "○" : "×");
            _categories.Rows[i].Tag = c;
            if (!c.IsActive) _categories.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
        }
    }

    private void EditCategory(bool isNew)
    {
        ExpenseCategory? target = null;
        if (!isNew)
        {
            target = _categories.CurrentRow?.Tag as ExpenseCategory;
            if (target is null) { Ui.Warn(this, "対象の費目を選択してください。"); return; }
        }

        using var f = new CategoryEditForm(Session, target);
        if (f.ShowDialog(this) == DialogResult.OK) LoadCategories();
    }

    /*================================================================
     * 取引先
     *==============================================================*/

    private TabPage BuildPartnerTab()
    {
        _partners.Columns.AddRange(
            Ui.Col("Code", "コード", 80),
            Ui.Col("Name", "取引先名", 220),
            Ui.Col("Kana", "カナ", 180),
            Ui.Col("Invoice", "登録番号", 140),
            Ui.Col("Bank", "振込先", 260),
            Ui.Col("Terms", "支払条件", 160),
            Ui.Col("Active", "有効", 60));
        _partners.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) EditPartner(false); };

        var add = Ui.PrimaryButton("新規登録", 110);
        add.Click += (_, _) => EditPartner(true);
        var edit = Ui.NormalButton("編集", 80);
        edit.Click += (_, _) => EditPartner(false);

        return Page("取引先", _partners, add, edit);
    }

    private void LoadPartners()
    {
        var partners = Session.Master.ListPartners(activeOnly: false);
        _partners.Rows.Clear();
        foreach (var p in partners)
        {
            var bank = string.IsNullOrWhiteSpace(p.BankAccountNo)
                ? "(未登録)"
                : $"{p.BankCode}-{p.BranchCode} {p.BankAccountNo} {p.BankAccountKana}";

            var terms = p.ClosingDay is null
                ? ""
                : $"{(p.ClosingDay == 31 ? "末日" : p.ClosingDay + "日")}締 {p.PaymentMonthOffset}ヶ月後 {(p.PaymentDay == 31 ? "末日" : p.PaymentDay + "日")}払";

            var i = _partners.Rows.Add(p.PartnerCode, p.PartnerName, p.PartnerKana ?? "",
                p.InvoiceRegNo ?? "(なし)", bank, terms, p.IsActive ? "○" : "×");
            _partners.Rows[i].Tag = p;

            if (!p.HasInvoiceReg) _partners.Rows[i].Cells["Invoice"].Style.ForeColor = Ui.Warning;
            if (!p.IsActive) _partners.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
        }
    }

    private void EditPartner(bool isNew)
    {
        Partner? target = null;
        if (!isNew)
        {
            target = _partners.CurrentRow?.Tag as Partner;
            if (target is null) { Ui.Warn(this, "対象の取引先を選択してください。"); return; }
        }

        using var f = new PartnerEditForm(Session, target);
        if (f.ShowDialog(this) == DialogResult.OK) LoadPartners();
    }

    /*================================================================
     * 税区分 (参照のみ)
     *==============================================================*/

    private TabPage BuildTaxTab()
    {
        _taxes.Columns.AddRange(
            Ui.Col("Code", "コード", 90),
            Ui.Col("Name", "税区分", 200),
            Ui.Col("Type", "種別", 120),
            Ui.Col("Rate", "税率", 80, rightAlign: true),
            Ui.Col("Deductible", "仕入税額控除", 120),
            Ui.Col("Active", "有効", 60));

        var page = Page("税区分", _taxes);
        return page;
    }

    private void LoadTaxes()
    {
        var taxes = Session.Master.ListTaxClasses(activeOnly: false);
        _taxes.Rows.Clear();
        foreach (var t in taxes)
        {
            _taxes.Rows.Add(t.TaxCode, t.TaxName,
                t.TaxType switch { 0 => "対象外", 1 => "課税仕入", 2 => "課税売上", 3 => "非課税", _ => "免税" },
                $"{t.TaxRate:P1}", t.IsDeductible ? "対象" : "対象外", t.IsActive ? "○" : "×");
        }
    }

    /*================================================================
     * 承認ルート (参照のみ)
     *==============================================================*/

    private TabPage BuildRuleTab()
    {
        _rules.Columns.AddRange(
            Ui.Col("RuleGroup", "系統", 110),
            Ui.Col("RuleName", "ルール", 200),
            Ui.MoneyCol("Min", "下限金額", 130),
            Ui.MoneyCol("Max", "上限金額", 130),
            Ui.Col("StepNo", "段階", 60, rightAlign: true),
            Ui.Col("StepName", "ステップ名", 160),
            Ui.Col("Approver", "承認者", 220),
            Ui.Col("Active", "有効", 60));

        return Page("承認ルート", _rules);
    }

    private void LoadRules()
    {
        var rules = Session.Master.ListApprovalRules(activeOnly: false);
        var users = Session.Master.ListUsers(activeOnly: false).ToDictionary(u => u.UserId);

        _rules.Rows.Clear();
        foreach (var r in rules)
        {
            var approver = r.ApproverType switch
            {
                Codes.ApproverDeptManager => "申請者の部門長",
                Codes.ApproverRole => $"{Codes.RoleName(r.ApproverRole ?? "")} ロールの担当者",
                Codes.ApproverUser => r.ApproverUserId is { } uid && users.TryGetValue(uid, out var u)
                    ? $"{u.UserName} ({u.LoginId})" : "(未設定)",
                _ => r.ApproverType,
            };

            _rules.Rows.Add(r.RuleGroup, r.RuleName, r.MinAmount, r.MaxAmount, r.StepNo, r.StepName, approver,
                r.IsActive ? "○" : "×");
        }
    }

    /*================================================================
     * 申請種別 (参照のみ)
     *==============================================================*/

    private TabPage BuildRequestTypeTab()
    {
        var page = new TabPage("申請種別") { BackColor = Ui.Surface, Padding = new Padding(10) };

        _requestTypes.Columns.AddRange(
            Ui.Col("Code", "コード", 100),
            Ui.Col("Name", "申請種別", 150),
            Ui.Col("Prefix", "番号接頭辞", 90),
            Ui.Col("Amount", "金額欄", 140),
            Ui.Col("RuleGroup", "承認ルート系統", 130),
            Ui.Col("Body", "本文の見出し", 110),
            Ui.Col("Description", "説明", 420),
            Ui.Col("Active", "有効", 60));
        _requestTypes.SelectionChanged += (_, _) => LoadRequestFields();

        _requestFields.Columns.AddRange(
            Ui.Col("FieldNo", "No", 44, rightAlign: true),
            Ui.Col("FieldName", "項目名", 160),
            Ui.Col("FieldType", "種類", 110),
            Ui.Col("Required", "必須", 60),
            Ui.Col("Choices", "選択肢", 300),
            Ui.Col("Hint", "入力の案内", 380));

        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterDistance = 240,
            SplitterWidth = 8,
            BackColor = Ui.Surface,
        };

        var typeCard = Ui.Card("申請種別");
        typeCard.Dock = DockStyle.Fill;
        typeCard.Controls.Add(_requestTypes);

        var fieldCard = Ui.Card("入力項目");
        fieldCard.Dock = DockStyle.Fill;
        fieldCard.Controls.Add(_requestFields);

        split.Panel1.Controls.Add(typeCard);
        split.Panel2.Controls.Add(fieldCard);

        var note = new Label
        {
            Text = "申請種別と入力項目は m_request_type / m_request_field で定義します。承認ルートは「承認ルート」タブの系統と対応します。",
            Dock = DockStyle.Bottom,
            Height = 34,
            Font = Ui.FontSub,
            ForeColor = Ui.TextSub,
            Padding = new Padding(2, 10, 0, 0),
        };

        page.Controls.Add(split);
        page.Controls.Add(note);
        return page;
    }

    private void LoadRequestTypes()
    {
        var types = Session.General.ListTypes(activeOnly: false);

        _requestTypes.Rows.Clear();
        foreach (var t in types)
        {
            var i = _requestTypes.Rows.Add(
                t.RequestTypeCode, t.TypeName, t.NumberPrefix,
                t.HasAmount ? t.AmountCaption : "(なし)",
                t.RuleGroup, t.BodyCaption, t.Description ?? "", t.IsActive ? "○" : "×");
            _requestTypes.Rows[i].Tag = t;
            if (!t.IsActive) _requestTypes.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
        }

        LoadRequestFields();
    }

    private void LoadRequestFields()
    {
        _requestFields.Rows.Clear();
        if (_requestTypes.CurrentRow?.Tag is not RequestType t) return;

        foreach (var f in Session.General.ListFields(t.RequestTypeCode))
        {
            _requestFields.Rows.Add(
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

    private const string ColOverride = "Override";

    private TabPage BuildFeatureTab()
    {
        var page = new TabPage("機能表示設定") { BackColor = Ui.Surface, Padding = new Padding(10) };

        var note = new Label
        {
            Text = "利用者ごとにメニューの表示・非表示を設定します。「(既定)」はロールに応じた標準の表示です。\n"
                 + "表示を有効にしても、実際に操作できるかどうかは各機能の権限判定に従います。",
            Dock = DockStyle.Top,
            Height = 40,
            Font = Ui.FontSub,
            ForeColor = Ui.TextSub,
            Padding = new Padding(2, 2, 0, 0),
        };

        _featureUsers.DisplayMember = nameof(User.UserName);
        _featureUsers.SelectedIndexChanged += (_, _) => LoadFeatureVisibility();

        BuildFeatureGrid();

        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Ui.Surface,
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 260));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));

        var userCard = Ui.Card("利用者");
        userCard.Dock = DockStyle.Fill;
        userCard.Margin = new Padding(0, 0, 10, 0);
        userCard.Controls.Add(_featureUsers);

        var featureCard = Ui.Card("表示する機能");
        featureCard.Dock = DockStyle.Fill;
        featureCard.Controls.Add(_features);

        split.Controls.Add(userCard, 0, 0);
        split.Controls.Add(featureCard, 1, 0);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var save = Ui.PrimaryButton("設定を保存", 120);
        save.Click += (_, _) => SaveFeatureVisibility();

        var reset = Ui.NormalButton("ロール既定に戻す", 140);
        reset.Click += (_, _) => ResetFeatureVisibility();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { save, reset });

        _featureInfo.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 420, BackColor = Ui.Surface };
        right.Controls.Add(_featureInfo);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);

        page.Controls.Add(split);
        page.Controls.Add(bottom);
        page.Controls.Add(note);
        return page;
    }

    private void BuildFeatureGrid()
    {
        _features.Dock = DockStyle.Fill;
        _features.Font = Ui.FontBase;
        _features.BackgroundColor = Color.White;
        _features.BorderStyle = BorderStyle.None;
        _features.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        _features.GridColor = Ui.Border;
        _features.RowHeadersVisible = false;
        _features.AllowUserToAddRows = false;
        _features.AllowUserToDeleteRows = false;
        _features.AllowUserToResizeRows = false;
        _features.SelectionMode = DataGridViewSelectionMode.CellSelect;
        _features.ColumnHeadersHeight = 32;
        _features.EnableHeadersVisualStyles = false;
        _features.ColumnHeadersDefaultCellStyle.BackColor = Ui.PrimaryLight;
        _features.ColumnHeadersDefaultCellStyle.ForeColor = Ui.PrimaryDark;
        _features.ColumnHeadersDefaultCellStyle.Font = Ui.FontBold;
        _features.AlternatingRowsDefaultCellStyle.BackColor = Ui.GridAlt;
        _features.RowTemplate.Height = 26;
        _features.EditMode = DataGridViewEditMode.EditOnEnter;

        var category = Ui.Col("Category", "分類", 90);
        category.ReadOnly = true;
        var name = Ui.Col("Name", "機能", 200);
        name.ReadOnly = true;
        var def = Ui.Col("Default", "ロール既定", 90);
        def.ReadOnly = true;

        var over = new DataGridViewComboBoxColumn
        {
            Name = ColOverride,
            HeaderText = "個別設定",
            Width = 100,
            FlatStyle = FlatStyle.Flat,
            DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        over.Items.AddRange("(既定)", "表示", "非表示");

        var effective = Ui.Col("Effective", "実際の表示", 90);
        effective.ReadOnly = true;
        var desc = Ui.Col("Description", "説明", 420);
        desc.ReadOnly = true;

        _features.Columns.AddRange(category, name, def, over, effective, desc);

        _features.DataError += (_, e) => { e.ThrowException = false; e.Cancel = true; };
        _features.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_features.IsCurrentCellDirty) _features.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _features.CellValueChanged += (_, e) => { if (e.RowIndex >= 0) UpdateEffective(e.RowIndex); };
    }

    private User? SelectedFeatureUser => _featureUsers.SelectedItem as User;

    private void LoadFeatureUsers()
    {
        var selected = SelectedFeatureUser?.UserId;

        _featureUsers.Items.Clear();
        foreach (var u in Session.Master.ListUsers(activeOnly: false)) _featureUsers.Items.Add(u);

        if (_featureUsers.Items.Count == 0) return;

        var idx = selected is null
            ? 0
            : _featureUsers.Items.Cast<User>().ToList().FindIndex(u => u.UserId == selected);
        _featureUsers.SelectedIndex = idx >= 0 ? idx : 0;
    }

    private void LoadFeatureVisibility()
    {
        _features.Rows.Clear();
        if (SelectedFeatureUser is not { } user) { _featureInfo.Text = ""; return; }

        List<FeatureVisibility> list;
        try
        {
            list = Session.Features.GetVisibilityList(user);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        foreach (var v in list)
        {
            var i = _features.Rows.Add(
                v.Feature.CategoryName, v.Feature.FeatureName,
                v.DefaultVisible ? "表示" : "非表示",
                v.OverrideName,
                v.Effective ? "表示" : "非表示",
                v.Feature.Description ?? "");
            _features.Rows[i].Tag = v.Feature.FeatureKey;
            UpdateEffective(i);
        }

        var overrides = list.Count(v => v.Override is not null);
        _featureInfo.Text = $"{user.UserName} ({user.RoleName})   個別設定 {overrides} 件 / 全 {list.Count} 機能";
    }

    private void UpdateEffective(int rowIndex)
    {
        var row = _features.Rows[rowIndex];
        var def = Equals(row.Cells["Default"].Value, "表示");
        var over = row.Cells[ColOverride].Value?.ToString();

        var effective = over switch
        {
            "表示" => true,
            "非表示" => false,
            _ => def,
        };

        row.Cells["Effective"].Value = effective ? "表示" : "非表示";
        row.Cells["Effective"].Style.ForeColor = effective ? Ui.Accent : Ui.TextSub;
        row.Cells["Effective"].Style.Font = over is null or "(既定)" ? Ui.FontBase : Ui.FontBold;

        // ロールが許可していない機能を表示する設定は注意喚起する
        row.Cells[ColOverride].Style.ForeColor = (over == "表示" && !def) ? Ui.Warning : Ui.TextMain;
    }

    private void SaveFeatureVisibility()
    {
        if (SelectedFeatureUser is not { } user)
        {
            Ui.Warn(this, "対象の利用者を選択してください。");
            return;
        }

        _features.EndEdit();

        var settings = new List<(string, bool?)>();
        var beyondRole = new List<string>();

        foreach (DataGridViewRow row in _features.Rows)
        {
            if (row.Tag is not string key) continue;

            var over = row.Cells[ColOverride].Value?.ToString();
            bool? value = over switch
            {
                "表示" => true,
                "非表示" => false,
                _ => null,
            };
            settings.Add((key, value));

            if (value == true && !Equals(row.Cells["Default"].Value, "表示"))
                beyondRole.Add(row.Cells["Name"].Value?.ToString() ?? key);
        }

        if (beyondRole.Count > 0)
        {
            if (!Ui.Confirm(this,
                $"{user.UserName} のロール ({user.RoleName}) では標準で表示されない機能を表示する設定になっています。\n\n"
                + string.Join("\n", beyondRole.Select(x => "・" + x))
                + "\n\nメニューには表示されますが、実際の操作は各機能の権限判定で拒否されます。\nこの内容で保存しますか?",
                "権限の確認")) return;
        }

        if (!TryRun(() => Session.Features.SaveOverrides(Session.CurrentUser, user.UserId, settings))) return;

        if (user.UserId == Session.CurrentUser.UserId)
        {
            Session.ReloadFeatures();
            Ui.Info(this, "設定を保存しました。自分自身の設定を変更したため、メニューは次回ログイン時に反映されます。");
        }
        else
        {
            Ui.Info(this, "設定を保存しました。対象の利用者が次回ログインしたときに反映されます。");
        }

        LoadFeatureVisibility();
    }

    private void ResetFeatureVisibility()
    {
        if (SelectedFeatureUser is not { } user)
        {
            Ui.Warn(this, "対象の利用者を選択してください。");
            return;
        }

        if (!Ui.Confirm(this, $"{user.UserName} の個別設定をすべて削除し、ロール既定に戻しますか?")) return;

        if (TryRun(() => Session.Features.ResetToDefault(Session.CurrentUser, user.UserId)))
        {
            if (user.UserId == Session.CurrentUser.UserId) Session.ReloadFeatures();
            LoadFeatureVisibility();
        }
    }

    /*================================================================
     * システム設定
     *==============================================================*/

    private TabPage BuildConfigTab()
    {
        _config.Dock = DockStyle.Fill;
        _config.Font = Ui.FontBase;
        _config.BackgroundColor = Color.White;
        _config.BorderStyle = BorderStyle.None;
        _config.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        _config.GridColor = Ui.Border;
        _config.RowHeadersVisible = false;
        _config.AllowUserToAddRows = false;
        _config.AllowUserToDeleteRows = false;
        _config.AllowUserToResizeRows = false;
        _config.SelectionMode = DataGridViewSelectionMode.CellSelect;
        _config.ColumnHeadersHeight = 32;
        _config.EnableHeadersVisualStyles = false;
        _config.ColumnHeadersDefaultCellStyle.BackColor = Ui.PrimaryLight;
        _config.ColumnHeadersDefaultCellStyle.ForeColor = Ui.PrimaryDark;
        _config.ColumnHeadersDefaultCellStyle.Font = Ui.FontBold;
        _config.AlternatingRowsDefaultCellStyle.BackColor = Ui.GridAlt;
        _config.RowTemplate.Height = 26;

        var key = Ui.Col("Key", "設定キー", 220);
        key.ReadOnly = true;
        var value = Ui.Col("Value", "設定値", 260);
        var desc = Ui.Col("Description", "説明", 480);
        desc.ReadOnly = true;

        _config.Columns.AddRange(key, value, desc);

        var save = Ui.PrimaryButton("変更を保存", 120);
        save.Click += (_, _) => SaveConfig();

        return Page("システム設定", _config, save);
    }

    private void LoadConfig()
    {
        var rows = Session.Db.Query(
            "SELECT ConfigKey, ConfigValue, Description FROM dbo.m_system_config ORDER BY ConfigKey;",
            r => (Key: r.GetString(0), Value: r.GetString(1), Desc: r.IsDBNull(2) ? "" : r.GetString(2)));

        _config.Rows.Clear();
        foreach (var (k, v, d) in rows) _config.Rows.Add(k, v, d);
    }

    private void SaveConfig()
    {
        _config.EndEdit();

        var changes = new List<(string Key, string Value)>();
        var current = Session.Master.LoadConfig();

        foreach (DataGridViewRow row in _config.Rows)
        {
            var key = row.Cells["Key"].Value?.ToString();
            var value = row.Cells["Value"].Value?.ToString() ?? "";
            if (key is null) continue;
            if (current.TryGetValue(key, out var old) && old == value) continue;
            changes.Add((key, value));
        }

        if (changes.Count == 0)
        {
            Ui.Info(this, "変更はありません。");
            return;
        }

        if (!Ui.Confirm(this, $"{changes.Count} 件の設定を変更します。\n\n" +
            string.Join("\n", changes.Select(c => $"・{c.Key} = {c.Value}")))) return;

        if (!TryRun(() =>
        {
            foreach (var (k, v) in changes) Session.Master.SetConfig(Session.CurrentUser, k, v);
        })) return;

        Session.ReloadConfig();
        Ui.Info(this, "設定を保存しました。");
        LoadConfig();
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    public override void ReloadData()
    {
        LoadUsers();
        LoadDepts();
        LoadAccounts();
        LoadCategories();
        LoadPartners();
        LoadTaxes();
        LoadRules();
        LoadRequestTypes();
        LoadFeatureUsers();
        LoadConfig();
    }
}

/*====================================================================
 * パスワード入力ダイアログ
 *==================================================================*/
public sealed class PasswordInputForm : Form
{
    private readonly TextBox _pw1 = Ui.Text(240);
    private readonly TextBox _pw2 = Ui.Text(240);

    public string Password => _pw1.Text;

    public PasswordInputForm(string message)
    {
        Text = "パスワードの設定";
        Font = Ui.FontBase;
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(440, 260);

        _pw1.UseSystemPasswordChar = true;
        _pw2.UseSystemPasswordChar = true;

        var y = 18;
        var head = Ui.Heading("パスワードの設定");
        head.Location = new Point(20, y);
        Controls.Add(head);
        y += 40;

        var msg = new Label
        {
            Text = message + "\n8文字以上・英大小文字/数字/記号のうち3種類以上。",
            Font = Ui.FontSub, ForeColor = Ui.TextSub,
            AutoSize = false, Width = 400, Height = 40, Location = new Point(20, y),
        };
        Controls.Add(msg);
        y += 50;

        var l1 = Ui.Caption("新しいパスワード");
        l1.Location = new Point(20, y + 4);
        Controls.Add(l1);
        _pw1.Location = new Point(170, y);
        Controls.Add(_pw1);
        y += 34;

        var l2 = Ui.Caption("確認のため再入力");
        l2.Location = new Point(20, y + 4);
        Controls.Add(l2);
        _pw2.Location = new Point(170, y);
        Controls.Add(_pw2);
        y += 48;

        var ok = Ui.PrimaryButton("設定する", 110);
        ok.Location = new Point(200, y);
        ok.Click += (_, _) =>
        {
            if (_pw1.Text != _pw2.Text) { Ui.Warn(this, "パスワードが一致しません。"); return; }
            var err = Core.Services.PasswordHasher.ValidateStrength(_pw1.Text);
            if (err is not null) { Ui.Warn(this, err); return; }
            DialogResult = DialogResult.OK;
            Close();
        };
        Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 100);
        cancel.Location = new Point(320, y);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;
    }
}
