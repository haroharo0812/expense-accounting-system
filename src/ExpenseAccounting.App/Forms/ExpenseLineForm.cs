using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>経費明細1件の入力ダイアログ。</summary>
public sealed class ExpenseLineForm : Form
{
    private readonly Session _session;
    private readonly ExpenseLine _line;
    private readonly List<ExpenseCategory> _categories;
    private readonly List<Department> _departments;
    private readonly List<Partner> _partners;
    private readonly List<TaxClass> _taxes;
    private readonly List<InvoiceTransition> _transitions;
    private readonly TaxRounding _rounding;

    private readonly DateTimePicker _date = Ui.DatePicker(140);
    private readonly ComboBox _category = Ui.Combo(280);
    private readonly Label _account = Ui.Value("-");
    private readonly ComboBox _dept = Ui.Combo(280);
    private readonly ComboBox _partner = Ui.Combo(280);
    private readonly TextBox _description = Ui.Text(400);
    private readonly TextBox _attendees = Ui.Text(400);
    private readonly NumericUpDown _amount = Ui.Money(140);
    private readonly ComboBox _tax = Ui.Combo(200);
    private readonly CheckBox _hasReceipt = new() { Text = "領収書あり", Font = Ui.FontBase, AutoSize = true };
    private readonly CheckBox _hasInvoice = new() { Text = "適格請求書 (インボイス) あり", Font = Ui.FontBase, AutoSize = true };
    private readonly TextBox _invoiceNo = Ui.Text(180);
    private readonly TextBox _receiptFile = Ui.Text(320);
    private readonly Label _calc = new()
    {
        Font = Ui.FontBase, ForeColor = Ui.PrimaryDark, AutoSize = false,
        Width = 470, Height = 72, BackColor = Ui.PrimaryLight, Padding = new Padding(10, 8, 8, 8),
    };
    private readonly Label _hint = new()
    {
        Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = false, Width = 470, Height = 34,
    };

    private bool _loading = true;

    /// <summary>OK で閉じたときの入力結果。</summary>
    public ExpenseLine Result => _line;

    public ExpenseLineForm(Session session, ExpenseLine line, string defaultDeptCode)
    {
        _session = session;
        _line = line.Clone();

        _categories = session.Master.ListCategories();
        _departments = session.Master.ListDepartments();
        _partners = session.Master.ListPartners();
        _taxes = session.Master.ListTaxClasses();
        _transitions = session.Master.ListInvoiceTransitions();
        _rounding = TaxCalculator.ParseRounding(session.Master.GetConfig(Codes.CfgTaxRounding, "FLOOR"));

        Text = _line.LineId == 0 && string.IsNullOrEmpty(_line.CategoryCode) ? "経費明細の追加" : "経費明細の編集";
        Font = Ui.FontBase;
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(560, 620);

        BuildLayout();
        LoadValues(defaultDeptCode);

        _loading = false;
        Recalculate();
    }

    private void BuildLayout()
    {
        var y = 16;

        Row("発生日", _date, ref y);
        Row("費目", _category, ref y);

        var accCaption = Ui.Caption("勘定科目");
        accCaption.Location = new Point(20, y + 4);
        Controls.Add(accCaption);
        _account.Location = new Point(140, y + 4);
        _account.ForeColor = Ui.TextSub;
        Controls.Add(_account);
        y += 30;

        Row("部門", _dept, ref y);
        Row("取引先", _partner, ref y);
        Row("摘要", _description, ref y);
        Row("参加者・相手先", _attendees, ref y);
        Row("金額 (税込)", _amount, ref y);
        Row("税区分", _tax, ref y);

        _hasReceipt.Location = new Point(140, y);
        Controls.Add(_hasReceipt);
        y += 26;

        _hasInvoice.Location = new Point(140, y);
        Controls.Add(_hasInvoice);
        y += 26;

        var invCaption = Ui.Caption("登録番号");
        invCaption.Location = new Point(20, y + 4);
        Controls.Add(invCaption);
        _invoiceNo.Location = new Point(140, y);
        _invoiceNo.PlaceholderText = "T1234567890123";
        Controls.Add(_invoiceNo);
        y += 34;

        var fileCaption = Ui.Caption("領収書ファイル");
        fileCaption.Location = new Point(20, y + 4);
        Controls.Add(fileCaption);
        _receiptFile.Location = new Point(140, y);
        _receiptFile.Width = 300;
        _receiptFile.ReadOnly = true;
        _receiptFile.BackColor = Color.White;
        Controls.Add(_receiptFile);

        var browse = Ui.NormalButton("参照", 70);
        browse.Location = new Point(448, y - 1);
        browse.Click += (_, _) => BrowseReceipt();
        Controls.Add(browse);
        y += 38;

        _calc.Location = new Point(40, y);
        Controls.Add(_calc);
        y += 78;

        _hint.Location = new Point(40, y);
        Controls.Add(_hint);
        y += 40;

        var ok = Ui.PrimaryButton("確定", 110);
        ok.Location = new Point(320, y);
        ok.Click += (_, _) => Apply();
        Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 100);
        cancel.Location = new Point(440, y);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;

        _category.SelectedIndexChanged += (_, _) => OnCategoryChanged();
        _tax.SelectedIndexChanged += (_, _) => Recalculate();
        _amount.ValueChanged += (_, _) => Recalculate();
        _date.ValueChanged += (_, _) => Recalculate();
        _hasInvoice.CheckedChanged += (_, _) => { _invoiceNo.Enabled = _hasInvoice.Checked; Recalculate(); };
        _partner.SelectedIndexChanged += (_, _) => OnPartnerChanged();
        // C# 版の不具合を修正: 「領収書あり」を変えても下の注意書き (領収書が必要です) が更新されなかった
        _hasReceipt.CheckedChanged += (_, _) => Recalculate();
    }

    private void Row(string caption, Control input, ref int y)
    {
        var l = Ui.Caption(caption);
        l.Location = new Point(20, y + 4);
        Controls.Add(l);
        input.Location = new Point(140, y);
        Controls.Add(input);
        y += 32;
    }

    private void LoadValues(string defaultDeptCode)
    {
        _category.DisplayMember = nameof(ExpenseCategory.CategoryName);
        foreach (var c in _categories) _category.Items.Add(c);

        _dept.DisplayMember = nameof(Department.DeptName);
        foreach (var d in _departments) _dept.Items.Add(d);

        _partner.Items.Add("(指定なし)");
        foreach (var p in _partners) _partner.Items.Add(p);

        _tax.DisplayMember = nameof(TaxClass.TaxName);
        foreach (var t in _taxes) _tax.Items.Add(t);

        _date.Value = _line.ExpenseDate == default ? DateTime.Today : _line.ExpenseDate;
        _description.Text = _line.Description;
        _attendees.Text = _line.Attendees ?? "";
        _amount.Value = Math.Min(_amount.Maximum, Math.Max(0m, _line.Amount));
        _hasReceipt.Checked = _line.HasReceipt;
        _hasInvoice.Checked = _line.HasInvoiceReg;
        _invoiceNo.Text = _line.InvoiceRegNo ?? "";
        _invoiceNo.Enabled = _hasInvoice.Checked;
        _receiptFile.Text = _line.ReceiptFileName ?? "";

        SelectByCode(_category, _categories, c => c.CategoryCode, _line.CategoryCode);
        SelectByCode(_dept, _departments, d => d.DeptCode,
            string.IsNullOrEmpty(_line.DeptCode) ? defaultDeptCode : _line.DeptCode);

        if (!string.IsNullOrEmpty(_line.PartnerCode))
        {
            var idx = _partners.FindIndex(p => p.PartnerCode == _line.PartnerCode);
            _partner.SelectedIndex = idx >= 0 ? idx + 1 : 0;
        }
        else
        {
            _partner.SelectedIndex = 0;
        }

        if (!string.IsNullOrEmpty(_line.TaxCode))
            SelectByCode(_tax, _taxes, t => t.TaxCode, _line.TaxCode);
        else if (_category.SelectedItem is ExpenseCategory cat)
            SelectByCode(_tax, _taxes, t => t.TaxCode, cat.DefaultTaxCode);

        UpdateAccountLabel();
    }

    private static void SelectByCode<T>(ComboBox combo, List<T> source, Func<T, string> codeOf, string? code)
    {
        if (string.IsNullOrEmpty(code)) { if (combo.Items.Count > 0) combo.SelectedIndex = 0; return; }
        var idx = source.FindIndex(x => string.Equals(codeOf(x), code, StringComparison.OrdinalIgnoreCase));
        combo.SelectedIndex = idx >= 0 ? idx : (combo.Items.Count > 0 ? 0 : -1);
    }

    private ExpenseCategory? SelectedCategory => _category.SelectedItem as ExpenseCategory;
    private Department? SelectedDept => _dept.SelectedItem as Department;
    private Partner? SelectedPartner => _partner.SelectedItem as Partner;
    private TaxClass? SelectedTax => _tax.SelectedItem as TaxClass;

    private void OnCategoryChanged()
    {
        UpdateAccountLabel();
        if (_loading) return;

        if (SelectedCategory is { } cat)
            SelectByCode(_tax, _taxes, t => t.TaxCode, cat.DefaultTaxCode);

        Recalculate();
    }

    private void OnPartnerChanged()
    {
        if (_loading) return;

        // 取引先に登録番号があれば、インボイスありとして自動反映する
        if (SelectedPartner is { } p && p.HasInvoiceReg)
        {
            _hasInvoice.Checked = true;
            _invoiceNo.Text = p.InvoiceRegNo ?? "";
        }
        Recalculate();
    }

    private void UpdateAccountLabel()
    {
        _account.Text = SelectedCategory is { } c
            ? $"{c.AccountCode} {c.AccountName}"
            : "-";
    }

    private void BrowseReceipt()
    {
        using var dlg = new OpenFileDialog
        {
            Title = "領収書ファイルの選択",
            Filter = "画像・PDF (*.jpg;*.jpeg;*.png;*.pdf)|*.jpg;*.jpeg;*.png;*.pdf|すべてのファイル (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            Directory.CreateDirectory(_session.Settings.ReceiptFolder);
            var name = $"{DateTime.Now:yyyyMMddHHmmssfff}_{Path.GetFileName(dlg.FileName)}";
            var dest = Path.Combine(_session.Settings.ReceiptFolder, name);
            File.Copy(dlg.FileName, dest, overwrite: false);

            _receiptFile.Text = name;
            _hasReceipt.Checked = true;
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    /// <summary>入力値から消費税を計算し、プレビューを更新する。</summary>
    private void Recalculate()
    {
        if (_loading) return;

        var tax = SelectedTax;
        if (tax is null) { _calc.Text = ""; return; }

        var rate = TaxCalculator.FindTransitionRate(_transitions, _date.Value.Date);
        var r = TaxCalculator.Calculate(_amount.Value, tax, _hasInvoice.Checked, rate, _rounding);

        _calc.Text =
            $"税込金額   {r.Amount,12:N0} 円\r\n" +
            $"税抜金額   {r.NetAmount,12:N0} 円     消費税 {r.TaxAmount,10:N0} 円\r\n" +
            $"費用計上額 {r.ExpenseCharge,12:N0} 円     控除対象 {r.DeductibleTax,8:N0} 円 / 控除対象外 {r.NonDeductibleTax:N0} 円";

        var hints = new List<string>();

        if (r.NonDeductibleTax > 0)
            hints.Add($"適格請求書がないため、経過措置により消費税の {rate * 100:0}% のみ控除できます。残り {r.NonDeductibleTax:N0} 円は費用に算入します。");

        if (SelectedCategory is { } cat)
        {
            if (cat.LimitPerLine is { } limit && _amount.Value > limit)
                hints.Add($"この費目の上限 {limit:N0} 円を超えています。");
            else if (!_hasReceipt.Checked && _amount.Value > cat.ReceiptRequiredOver)
                hints.Add($"{cat.ReceiptRequiredOver:N0} 円を超えるため領収書が必要です。");
            else if (!string.IsNullOrWhiteSpace(cat.Description))
                hints.Add(cat.Description);
        }

        _hint.Text = string.Join("  ", hints);
        _hint.ForeColor = r.NonDeductibleTax > 0 || hints.Count > 0 ? Ui.Warning : Ui.TextSub;
    }

    private void Apply()
    {
        if (SelectedCategory is not { } cat) { Ui.Warn(this, "費目を選択してください。"); return; }
        if (SelectedDept is not { } dept) { Ui.Warn(this, "部門を選択してください。"); return; }
        if (SelectedTax is not { } tax) { Ui.Warn(this, "税区分を選択してください。"); return; }

        if (string.IsNullOrWhiteSpace(_description.Text))
        {
            Ui.Warn(this, "摘要を入力してください。");
            _description.Focus();
            return;
        }

        if (_amount.Value <= 0)
        {
            Ui.Warn(this, "金額を入力してください。");
            _amount.Focus();
            return;
        }

        _line.ExpenseDate = _date.Value.Date;
        _line.CategoryCode = cat.CategoryCode;
        _line.CategoryName = cat.CategoryName;
        _line.AccountCode = cat.AccountCode;
        _line.AccountName = cat.AccountName;
        _line.DeptCode = dept.DeptCode;
        _line.DeptName = dept.DeptName;
        _line.PartnerCode = SelectedPartner?.PartnerCode;
        _line.PartnerName = SelectedPartner?.PartnerName;
        _line.Description = _description.Text.Trim();
        _line.Attendees = string.IsNullOrWhiteSpace(_attendees.Text) ? null : _attendees.Text.Trim();
        _line.Amount = _amount.Value;
        _line.TaxCode = tax.TaxCode;
        _line.TaxName = tax.TaxName;
        _line.HasReceipt = _hasReceipt.Checked;
        _line.HasInvoiceReg = _hasInvoice.Checked;
        _line.InvoiceRegNo = _hasInvoice.Checked && !string.IsNullOrWhiteSpace(_invoiceNo.Text)
            ? _invoiceNo.Text.Trim()
            : null;
        _line.ReceiptFileName = string.IsNullOrWhiteSpace(_receiptFile.Text) ? null : _receiptFile.Text;

        var rate = TaxCalculator.FindTransitionRate(_transitions, _line.ExpenseDate);
        TaxCalculator.Apply(_line, tax, _line.HasInvoiceReg, rate, _rounding);

        DialogResult = DialogResult.OK;
        Close();
    }
}
