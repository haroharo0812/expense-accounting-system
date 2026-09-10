using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>マスタ編集ダイアログの共通土台。</summary>
public abstract class MasterEditFormBase : Form
{
    private int _y = 18;

    protected MasterEditFormBase(string title, int width, int height)
    {
        Text = title;
        Font = Ui.FontBase;
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(width, height);

        var head = Ui.Heading(title);
        head.Location = new Point(20, _y);
        Controls.Add(head);
        _y += 44;
    }

    protected int LabelX { get; init; } = 20;
    protected int InputX { get; init; } = 160;
    protected int RowHeight { get; init; } = 32;

    protected void Row(string caption, Control input)
    {
        var l = Ui.Caption(caption);
        l.Location = new Point(LabelX, _y + 4);
        Controls.Add(l);
        input.Location = new Point(InputX, _y);
        Controls.Add(input);
        _y += RowHeight;
    }

    protected void Row(Control input)
    {
        input.Location = new Point(InputX, _y);
        Controls.Add(input);
        _y += RowHeight - 6;
    }

    protected void Note(string text)
    {
        var l = new Label
        {
            Text = text, Font = Ui.FontSub, ForeColor = Ui.TextSub,
            AutoSize = false, Width = ClientSize.Width - 40, Height = 32,
            Location = new Point(LabelX, _y),
        };
        Controls.Add(l);
        _y += 36;
    }

    protected void AddButtons(Action onSave)
    {
        var y = ClientSize.Height - 48;

        var ok = Ui.PrimaryButton("保存", 100);
        ok.Location = new Point(ClientSize.Width - 230, y);
        ok.Click += (_, _) =>
        {
            try { onSave(); }
            catch (Exception ex) { Ui.ShowException(this, ex); }
        };
        Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 100);
        cancel.Location = new Point(ClientSize.Width - 120, y);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;
    }

    protected void Done()
    {
        DialogResult = DialogResult.OK;
        Close();
    }
}

/*====================================================================
 * 利用者
 *==================================================================*/
public sealed class UserEditForm : MasterEditFormBase
{
    private readonly Session _session;
    private readonly User? _original;

    private readonly TextBox _loginId = Ui.Text(200);
    private readonly TextBox _userName = Ui.Text(240);
    private readonly ComboBox _role = Ui.Combo(200);
    private readonly ComboBox _dept = Ui.Combo(240);
    private readonly TextBox _email = Ui.Text(280);
    private readonly TextBox _entraObjectId = Ui.Text(280);
    private readonly TextBox _bankCode = Ui.Text(80);
    private readonly TextBox _branchCode = Ui.Text(80);
    private readonly ComboBox _accType = Ui.Combo(110);
    private readonly TextBox _accNo = Ui.Text(120);
    private readonly TextBox _accKana = Ui.Text(240);
    private readonly TextBox _password = Ui.Text(200);
    private readonly CheckBox _active = new() { Text = "有効", Font = Ui.FontBase, AutoSize = true, Checked = true };

    private readonly List<Department> _departments;
    private static readonly (string Code, string Name)[] Roles =
    {
        (Codes.RoleEmployee, "一般"),
        (Codes.RoleManager, "部門長"),
        (Codes.RoleAccounting, "経理"),
        (Codes.RoleExecutive, "役員"),
        (Codes.RoleAdmin, "システム管理者"),
    };

    public UserEditForm(Session session, User? original)
        : base(original is null ? "利用者の新規登録" : "利用者の編集", 520, 640)
    {
        _session = session;
        _original = original;
        _departments = session.Master.ListDepartments(activeOnly: false);

        foreach (var (_, name) in Roles) _role.Items.Add(name);
        _dept.DisplayMember = nameof(Department.DeptName);
        foreach (var d in _departments) _dept.Items.Add(d);
        _accType.Items.AddRange(new object[] { "(なし)", "普通", "当座" });

        Row("ログインID", _loginId);
        Row("氏名", _userName);
        Row("ロール", _role);
        Row("所属部門", _dept);
        Row("メールアドレス", _email);

        if (original is null)
        {
            _password.UseSystemPasswordChar = true;
            Row("初期パスワード", _password);
        }

        if (original is not null && session.Entra.IsConfigured)
        {
            Note("Microsoft Entra ID (オブジェクト ID を登録するとサインインで照合されます)");
            _entraObjectId.PlaceholderText = "未設定 (初回サインイン時にメールアドレスで自動紐づけ)";
            Row("オブジェクト ID", _entraObjectId);
        }

        Note("振込先口座 (立替精算の支払・全銀データ出力に使用します)");
        Row("銀行コード", _bankCode);
        Row("支店コード", _branchCode);
        Row("預金種目", _accType);
        Row("口座番号", _accNo);
        Row("口座名義 (半角カナ)", _accKana);
        Row(_active);

        AddButtons(Save);
        LoadValues();
    }

    private void LoadValues()
    {
        if (_original is null)
        {
            _role.SelectedIndex = 0;
            _dept.SelectedIndex = 0;
            _accType.SelectedIndex = 0;
            return;
        }

        _loginId.Text = _original.LoginId;
        _loginId.ReadOnly = true;
        _loginId.BackColor = Ui.Surface;
        _userName.Text = _original.UserName;
        _role.SelectedIndex = Math.Max(0, Array.FindIndex(Roles, r => r.Code == _original.RoleCode));
        _dept.SelectedIndex = Math.Max(0, _departments.FindIndex(d => d.DeptCode == _original.DeptCode));
        _email.Text = _original.Email ?? "";
        _entraObjectId.Text = _original.EntraObjectId ?? "";
        _bankCode.Text = _original.BankCode ?? "";
        _branchCode.Text = _original.BranchCode ?? "";
        _accType.SelectedIndex = _original.BankAccountType switch { "1" => 1, "2" => 2, _ => 0 };
        _accNo.Text = _original.BankAccountNo ?? "";
        _accKana.Text = _original.BankAccountKana ?? "";
        _active.Checked = _original.IsActive;
    }

    private void Save()
    {
        if (string.IsNullOrWhiteSpace(_loginId.Text)) { Ui.Warn(this, "ログインIDを入力してください。"); return; }
        if (string.IsNullOrWhiteSpace(_userName.Text)) { Ui.Warn(this, "氏名を入力してください。"); return; }
        if (_dept.SelectedItem is not Department dept) { Ui.Warn(this, "部門を選択してください。"); return; }

        var user = new User
        {
            UserId = _original?.UserId ?? 0,
            LoginId = _loginId.Text.Trim(),
            UserName = _userName.Text.Trim(),
            RoleCode = Roles[Math.Max(0, _role.SelectedIndex)].Code,
            DeptCode = dept.DeptCode,
            Email = Empty(_email.Text),
            BankCode = Empty(_bankCode.Text),
            BranchCode = Empty(_branchCode.Text),
            BankAccountType = _accType.SelectedIndex switch { 1 => "1", 2 => "2", _ => null },
            BankAccountNo = Empty(_accNo.Text),
            BankAccountKana = Empty(_accKana.Text),
            IsActive = _active.Checked,
        };

        var error = _original is null
            ? _session.Master.CreateUser(_session.CurrentUser, user, _password.Text)
            : _session.Master.UpdateUser(_session.CurrentUser, user);

        if (error is not null) { Ui.Warn(this, error); return; }

        if (_original is not null && _session.Entra.IsConfigured
            && Empty(_entraObjectId.Text) != _original.EntraObjectId)
        {
            try
            {
                _session.Auth.SetEntraObjectId(_session.CurrentUser, _original.UserId, Empty(_entraObjectId.Text));
            }
            catch (Exception ex)
            {
                Ui.ShowException(this, ex);
                return;
            }
        }

        Done();
    }

    private static string? Empty(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

/*====================================================================
 * 部門
 *==================================================================*/
public sealed class DeptEditForm : MasterEditFormBase
{
    private readonly Session _session;
    private readonly Department? _original;

    private readonly TextBox _code = Ui.Text(140);
    private readonly TextBox _name = Ui.Text(240);
    private readonly ComboBox _parent = Ui.Combo(240);
    private readonly ComboBox _manager = Ui.Combo(240);
    private readonly NumericUpDown _order = new() { Width = 100, Font = Ui.FontBase, Maximum = 9999, TextAlign = HorizontalAlignment.Right };
    private readonly CheckBox _active = new() { Text = "有効", Font = Ui.FontBase, AutoSize = true, Checked = true };

    private readonly List<Department> _departments;
    private readonly List<User> _users;

    public DeptEditForm(Session session, Department? original)
        : base(original is null ? "部門の新規登録" : "部門の編集", 500, 360)
    {
        _session = session;
        _original = original;
        _departments = session.Master.ListDepartments(activeOnly: false, includeCommon: true);
        _users = session.Master.ListUsers(activeOnly: false);

        _parent.Items.Add("(なし)");
        foreach (var d in _departments.Where(d => d.DeptCode != original?.DeptCode)) _parent.Items.Add(d);

        _manager.Items.Add("(未設定)");
        foreach (var u in _users) _manager.Items.Add(u);

        Row("部門コード", _code);
        Row("部門名", _name);
        Row("上位部門", _parent);
        Row("部門長", _manager);
        Row("表示順", _order);
        Row(_active);

        AddButtons(Save);
        LoadValues();
    }

    private void LoadValues()
    {
        _parent.SelectedIndex = 0;
        _manager.SelectedIndex = 0;

        if (_original is null) return;

        _code.Text = _original.DeptCode;
        _code.ReadOnly = true;
        _code.BackColor = Ui.Surface;
        _name.Text = _original.DeptName;
        _order.Value = _original.DisplayOrder;
        _active.Checked = _original.IsActive;

        if (_original.ParentDeptCode is { } pc)
        {
            var list = _departments.Where(d => d.DeptCode != _original.DeptCode).ToList();
            var idx = list.FindIndex(d => d.DeptCode == pc);
            if (idx >= 0) _parent.SelectedIndex = idx + 1;
        }

        if (_original.ManagerUserId is { } mid)
        {
            var idx = _users.FindIndex(u => u.UserId == mid);
            if (idx >= 0) _manager.SelectedIndex = idx + 1;
        }
    }

    private void Save()
    {
        if (string.IsNullOrWhiteSpace(_code.Text)) { Ui.Warn(this, "部門コードを入力してください。"); return; }
        if (string.IsNullOrWhiteSpace(_name.Text)) { Ui.Warn(this, "部門名を入力してください。"); return; }

        var dept = new Department
        {
            DeptCode = _code.Text.Trim(),
            DeptName = _name.Text.Trim(),
            ParentDeptCode = (_parent.SelectedItem as Department)?.DeptCode,
            ManagerUserId = (_manager.SelectedItem as User)?.UserId,
            DisplayOrder = (int)_order.Value,
            IsActive = _active.Checked,
        };

        _session.Master.SaveDepartment(_session.CurrentUser, dept, _original is null);
        Done();
    }
}

/*====================================================================
 * 勘定科目
 *==================================================================*/
public sealed class AccountEditForm : MasterEditFormBase
{
    private readonly Session _session;
    private readonly Account? _original;

    private readonly TextBox _code = Ui.Text(140);
    private readonly TextBox _name = Ui.Text(260);
    private readonly TextBox _kana = Ui.Text(260);
    private readonly ComboBox _type = Ui.Combo(160);
    private readonly ComboBox _normalBalance = Ui.Combo(120);
    private readonly ComboBox _statement = Ui.Combo(120);
    private readonly ComboBox _category = Ui.Combo(260);
    private readonly NumericUpDown _order = new() { Width = 110, Font = Ui.FontBase, Maximum = 999999, TextAlign = HorizontalAlignment.Right };
    private readonly CheckBox _requiresDept = new() { Text = "部門の入力を必須にする", Font = Ui.FontBase, AutoSize = true };
    private readonly CheckBox _requiresPartner = new() { Text = "取引先の入力を必須にする", Font = Ui.FontBase, AutoSize = true };
    private readonly CheckBox _isTax = new() { Text = "消費税の科目", Font = Ui.FontBase, AutoSize = true };
    private readonly CheckBox _isControl = new() { Text = "集計専用 (直接仕訳できない)", Font = Ui.FontBase, AutoSize = true };
    private readonly CheckBox _active = new() { Text = "有効", Font = Ui.FontBase, AutoSize = true, Checked = true };

    private static readonly (byte Type, string Name)[] Types =
    {
        (Codes.TypeAsset, "資産"), (Codes.TypeLiability, "負債"), (Codes.TypeEquity, "純資産"),
        (Codes.TypeRevenue, "収益"), (Codes.TypeExpense, "費用"),
    };

    private static readonly (string Code, string Name)[] BsCategories =
    {
        ("CA", "流動資産"), ("FA", "固定資産"), ("CL", "流動負債"), ("FL", "固定負債"), ("NA", "純資産"),
    };

    private static readonly (string Code, string Name)[] PlCategories =
    {
        ("SALES", "売上高"), ("COGS", "売上原価"), ("SGA", "販売費及び一般管理費"),
        ("NOI", "営業外収益"), ("NOE", "営業外費用"), ("EXI", "特別利益"), ("EXE", "特別損失"),
        ("TAX", "法人税、住民税及び事業税"), ("SUMM", "決算振替"),
    };

    public AccountEditForm(Session session, Account? original)
        : base(original is null ? "勘定科目の新規登録" : "勘定科目の編集", 560, 560)
    {
        _session = session;
        _original = original;

        foreach (var (_, n) in Types) _type.Items.Add(n);
        _normalBalance.Items.AddRange(new object[] { "借方", "貸方" });
        _statement.Items.AddRange(new object[] { "貸借対照表", "損益計算書" });

        Row("科目コード", _code);
        Row("科目名", _name);
        Row("カナ", _kana);
        Row("区分", _type);
        Row("正常残高", _normalBalance);
        Row("表示帳票", _statement);
        Row("表示区分", _category);
        Row("表示順", _order);
        Row(_requiresDept);
        Row(_requiresPartner);
        Row(_isTax);
        Row(_isControl);
        Row(_active);

        _statement.SelectedIndexChanged += (_, _) => LoadCategories();
        _type.SelectedIndexChanged += (_, _) => SyncFromType();

        AddButtons(Save);
        LoadValues();
    }

    private void SyncFromType()
    {
        if (_original is not null) return;

        // 新規登録時は区分から既定値を補完する
        switch (_type.SelectedIndex)
        {
            case 0: _normalBalance.SelectedIndex = 0; _statement.SelectedIndex = 0; break;   // 資産
            case 1:
            case 2: _normalBalance.SelectedIndex = 1; _statement.SelectedIndex = 0; break;   // 負債・純資産
            case 3: _normalBalance.SelectedIndex = 1; _statement.SelectedIndex = 1; break;   // 収益
            case 4: _normalBalance.SelectedIndex = 0; _statement.SelectedIndex = 1; break;   // 費用
        }
    }

    private void LoadCategories()
    {
        var selected = (_category.SelectedIndex >= 0 && _category.Items.Count > 0)
            ? _category.SelectedItem?.ToString() : null;

        _category.Items.Clear();
        var source = _statement.SelectedIndex == 0 ? BsCategories : PlCategories;
        foreach (var (_, n) in source) _category.Items.Add(n);

        var idx = Array.FindIndex(source, c => c.Name == selected);
        _category.SelectedIndex = idx >= 0 ? idx : 0;
    }

    private void LoadValues()
    {
        if (_original is null)
        {
            _type.SelectedIndex = 0;
            _normalBalance.SelectedIndex = 0;
            _statement.SelectedIndex = 0;
            LoadCategories();
            return;
        }

        _code.Text = _original.AccountCode;
        _code.ReadOnly = true;
        _code.BackColor = Ui.Surface;
        _name.Text = _original.AccountName;
        _kana.Text = _original.AccountKana ?? "";
        _type.SelectedIndex = Math.Max(0, Array.FindIndex(Types, t => t.Type == _original.AccountType));
        _normalBalance.SelectedIndex = _original.NormalBalance == Codes.Debit ? 0 : 1;
        _statement.SelectedIndex = _original.StatementType == Codes.StBs ? 0 : 1;
        LoadCategories();

        var source = _statement.SelectedIndex == 0 ? BsCategories : PlCategories;
        var code = _statement.SelectedIndex == 0 ? _original.BsCategory : _original.PlCategory;
        var idx = Array.FindIndex(source, c => c.Code == code);
        if (idx >= 0) _category.SelectedIndex = idx;

        _order.Value = Math.Min(_order.Maximum, _original.DisplayOrder);
        _requiresDept.Checked = _original.RequiresDept;
        _requiresPartner.Checked = _original.RequiresPartner;
        _isTax.Checked = _original.IsTaxAccount;
        _isControl.Checked = _original.IsControl;
        _active.Checked = _original.IsActive;
    }

    private void Save()
    {
        if (string.IsNullOrWhiteSpace(_code.Text)) { Ui.Warn(this, "科目コードを入力してください。"); return; }
        if (string.IsNullOrWhiteSpace(_name.Text)) { Ui.Warn(this, "科目名を入力してください。"); return; }

        var isBs = _statement.SelectedIndex == 0;
        var source = isBs ? BsCategories : PlCategories;
        var categoryCode = _category.SelectedIndex >= 0 ? source[_category.SelectedIndex].Code : null;

        var account = new Account
        {
            AccountCode = _code.Text.Trim(),
            AccountName = _name.Text.Trim(),
            AccountKana = string.IsNullOrWhiteSpace(_kana.Text) ? null : _kana.Text.Trim(),
            AccountType = Types[Math.Max(0, _type.SelectedIndex)].Type,
            NormalBalance = _normalBalance.SelectedIndex == 0 ? Codes.Debit : Codes.Credit,
            StatementType = isBs ? Codes.StBs : Codes.StPl,
            BsCategory = isBs ? categoryCode : null,
            PlCategory = isBs ? null : categoryCode,
            DisplayOrder = (int)_order.Value,
            RequiresDept = _requiresDept.Checked,
            RequiresPartner = _requiresPartner.Checked,
            IsTaxAccount = _isTax.Checked,
            IsControl = _isControl.Checked,
            IsActive = _active.Checked,
        };

        _session.Master.SaveAccount(_session.CurrentUser, account, _original is null);
        Done();
    }
}

/*====================================================================
 * 経費費目
 *==================================================================*/
public sealed class CategoryEditForm : MasterEditFormBase
{
    private readonly Session _session;
    private readonly ExpenseCategory? _original;

    private readonly TextBox _code = Ui.Text(140);
    private readonly TextBox _name = Ui.Text(260);
    private readonly ComboBox _account = Ui.Combo(300);
    private readonly ComboBox _tax = Ui.Combo(220);
    private readonly CheckBox _hasLimit = new() { Text = "1件あたりの上限を設ける", Font = Ui.FontBase, AutoSize = true };
    private readonly NumericUpDown _limit = Ui.Money(140);
    private readonly NumericUpDown _receipt = Ui.Money(140);
    private readonly CheckBox _requiresPartner = new() { Text = "取引先の入力を必須にする", Font = Ui.FontBase, AutoSize = true };
    private readonly CheckBox _requiresAttendees = new() { Text = "参加者・相手先の入力を必須にする", Font = Ui.FontBase, AutoSize = true };
    private readonly TextBox _description = Ui.Text(340);
    private readonly NumericUpDown _order = new() { Width = 110, Font = Ui.FontBase, Maximum = 9999, TextAlign = HorizontalAlignment.Right };
    private readonly CheckBox _active = new() { Text = "有効", Font = Ui.FontBase, AutoSize = true, Checked = true };

    private readonly List<Account> _accounts;
    private readonly List<TaxClass> _taxes;

    public CategoryEditForm(Session session, ExpenseCategory? original)
        : base(original is null ? "経費費目の新規登録" : "経費費目の編集", 560, 540)
    {
        _session = session;
        _original = original;

        _accounts = session.Master.ListAccounts().Where(a => a.StatementType == Codes.StPl).ToList();
        _taxes = session.Master.ListTaxClasses();

        foreach (var a in _accounts) _account.Items.Add(a);
        _tax.DisplayMember = nameof(TaxClass.TaxName);
        foreach (var t in _taxes) _tax.Items.Add(t);

        Row("費目コード", _code);
        Row("費目名", _name);
        Row("対応する勘定科目", _account);
        Row("既定の税区分", _tax);
        Row(_hasLimit);
        Row("1件あたり上限", _limit);
        Row("領収書必須の超過額", _receipt);
        Note("この金額を超える明細は領収書が必須になります。0 円なら常に必須です。");
        Row(_requiresPartner);
        Row(_requiresAttendees);
        Row("運用ルール", _description);
        Row("表示順", _order);
        Row(_active);

        _hasLimit.CheckedChanged += (_, _) => _limit.Enabled = _hasLimit.Checked;

        AddButtons(Save);
        LoadValues();
    }

    private void LoadValues()
    {
        if (_original is null)
        {
            if (_account.Items.Count > 0) _account.SelectedIndex = 0;
            if (_tax.Items.Count > 0) _tax.SelectedIndex = 0;
            _limit.Enabled = false;
            return;
        }

        _code.Text = _original.CategoryCode;
        _code.ReadOnly = true;
        _code.BackColor = Ui.Surface;
        _name.Text = _original.CategoryName;
        _account.SelectedIndex = Math.Max(0, _accounts.FindIndex(a => a.AccountCode == _original.AccountCode));
        _tax.SelectedIndex = Math.Max(0, _taxes.FindIndex(t => t.TaxCode == _original.DefaultTaxCode));
        _hasLimit.Checked = _original.LimitPerLine is not null;
        _limit.Enabled = _hasLimit.Checked;
        _limit.Value = Math.Min(_limit.Maximum, _original.LimitPerLine ?? 0m);
        _receipt.Value = Math.Min(_receipt.Maximum, _original.ReceiptRequiredOver);
        _requiresPartner.Checked = _original.RequiresPartner;
        _requiresAttendees.Checked = _original.RequiresAttendees;
        _description.Text = _original.Description ?? "";
        _order.Value = Math.Min(_order.Maximum, _original.DisplayOrder);
        _active.Checked = _original.IsActive;
    }

    private void Save()
    {
        if (string.IsNullOrWhiteSpace(_code.Text)) { Ui.Warn(this, "費目コードを入力してください。"); return; }
        if (string.IsNullOrWhiteSpace(_name.Text)) { Ui.Warn(this, "費目名を入力してください。"); return; }
        if (_account.SelectedItem is not Account acc) { Ui.Warn(this, "勘定科目を選択してください。"); return; }
        if (_tax.SelectedItem is not TaxClass tax) { Ui.Warn(this, "税区分を選択してください。"); return; }

        var category = new ExpenseCategory
        {
            CategoryCode = _code.Text.Trim(),
            CategoryName = _name.Text.Trim(),
            AccountCode = acc.AccountCode,
            DefaultTaxCode = tax.TaxCode,
            LimitPerLine = _hasLimit.Checked ? _limit.Value : null,
            ReceiptRequiredOver = _receipt.Value,
            RequiresPartner = _requiresPartner.Checked,
            RequiresAttendees = _requiresAttendees.Checked,
            Description = string.IsNullOrWhiteSpace(_description.Text) ? null : _description.Text.Trim(),
            DisplayOrder = (int)_order.Value,
            IsActive = _active.Checked,
        };

        _session.Master.SaveCategory(_session.CurrentUser, category, _original is null);
        Done();
    }
}

/*====================================================================
 * 取引先
 *==================================================================*/
public sealed class PartnerEditForm : MasterEditFormBase
{
    private readonly Session _session;
    private readonly Partner? _original;

    private readonly TextBox _code = Ui.Text(140);
    private readonly TextBox _name = Ui.Text(300);
    private readonly TextBox _kana = Ui.Text(300);
    private readonly TextBox _invoice = Ui.Text(200);
    private readonly TextBox _bankCode = Ui.Text(80);
    private readonly TextBox _branchCode = Ui.Text(80);
    private readonly ComboBox _accType = Ui.Combo(110);
    private readonly TextBox _accNo = Ui.Text(120);
    private readonly TextBox _accKana = Ui.Text(240);
    private readonly NumericUpDown _closingDay = new() { Width = 80, Font = Ui.FontBase, Maximum = 31, TextAlign = HorizontalAlignment.Right };
    private readonly NumericUpDown _payOffset = new() { Width = 80, Font = Ui.FontBase, Maximum = 12, TextAlign = HorizontalAlignment.Right };
    private readonly NumericUpDown _payDay = new() { Width = 80, Font = Ui.FontBase, Maximum = 31, TextAlign = HorizontalAlignment.Right };
    private readonly CheckBox _active = new() { Text = "有効", Font = Ui.FontBase, AutoSize = true, Checked = true };

    public PartnerEditForm(Session session, Partner? original)
        : base(original is null ? "取引先の新規登録" : "取引先の編集", 560, 600)
    {
        _session = session;
        _original = original;

        _accType.Items.AddRange(new object[] { "(なし)", "普通", "当座" });

        Row("取引先コード", _code);
        Row("取引先名", _name);
        Row("カナ", _kana);
        Row("登録番号", _invoice);
        Note("適格請求書発行事業者の登録番号 (T + 数字13桁)。未登録の場合は空欄にしてください。");

        Row("銀行コード", _bankCode);
        Row("支店コード", _branchCode);
        Row("預金種目", _accType);
        Row("口座番号", _accNo);
        Row("口座名義 (半角カナ)", _accKana);

        Row("締日 (31=末日)", _closingDay);
        Row("支払月 (翌月=1)", _payOffset);
        Row("支払日 (31=末日)", _payDay);
        Row(_active);

        AddButtons(Save);
        LoadValues();
    }

    private void LoadValues()
    {
        _accType.SelectedIndex = 0;
        if (_original is null) return;

        _code.Text = _original.PartnerCode;
        _code.ReadOnly = true;
        _code.BackColor = Ui.Surface;
        _name.Text = _original.PartnerName;
        _kana.Text = _original.PartnerKana ?? "";
        _invoice.Text = _original.InvoiceRegNo ?? "";
        _bankCode.Text = _original.BankCode ?? "";
        _branchCode.Text = _original.BranchCode ?? "";
        _accType.SelectedIndex = _original.BankAccountType switch { "1" => 1, "2" => 2, _ => 0 };
        _accNo.Text = _original.BankAccountNo ?? "";
        _accKana.Text = _original.BankAccountKana ?? "";
        _closingDay.Value = _original.ClosingDay ?? 0;
        _payOffset.Value = _original.PaymentMonthOffset ?? 0;
        _payDay.Value = _original.PaymentDay ?? 0;
        _active.Checked = _original.IsActive;
    }

    private void Save()
    {
        if (string.IsNullOrWhiteSpace(_code.Text)) { Ui.Warn(this, "取引先コードを入力してください。"); return; }
        if (string.IsNullOrWhiteSpace(_name.Text)) { Ui.Warn(this, "取引先名を入力してください。"); return; }

        var invoice = string.IsNullOrWhiteSpace(_invoice.Text) ? null : _invoice.Text.Trim();
        if (invoice is not null && !Core.Services.ExpenseService.IsValidInvoiceRegNo(invoice))
        {
            if (!Ui.Confirm(this, $"登録番号 '{invoice}' の形式が正しくありません (T + 数字13桁)。\nこのまま保存しますか?")) return;
        }

        var partner = new Partner
        {
            PartnerCode = _code.Text.Trim(),
            PartnerName = _name.Text.Trim(),
            PartnerKana = Empty(_kana.Text),
            InvoiceRegNo = invoice,
            BankCode = Empty(_bankCode.Text),
            BranchCode = Empty(_branchCode.Text),
            BankAccountType = _accType.SelectedIndex switch { 1 => "1", 2 => "2", _ => null },
            BankAccountNo = Empty(_accNo.Text),
            BankAccountKana = Empty(_accKana.Text),
            ClosingDay = _closingDay.Value == 0 ? null : (int)_closingDay.Value,
            PaymentMonthOffset = _payOffset.Value == 0 ? null : (int)_payOffset.Value,
            PaymentDay = _payDay.Value == 0 ? null : (int)_payDay.Value,
            IsActive = _active.Checked,
        };

        _session.Master.SavePartner(_session.CurrentUser, partner, _original is null);
        Done();
    }

    private static string? Empty(string s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
