using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 社員の登録・編集。個人情報・所属・給与の情報をひとつの画面でまとめて扱う。
/// マイナンバーは取り扱いに別の管理体制が要るため、この画面では持たない。
/// </summary>
public sealed class EmployeeEditForm : Form
{
    private readonly Session _session;
    private readonly Employee _employee;

    private readonly TextBox _no = Ui.Text(120);
    private readonly TextBox _lastName = Ui.Text(120);
    private readonly TextBox _firstName = Ui.Text(120);
    private readonly TextBox _lastKana = Ui.Text(120);
    private readonly TextBox _firstKana = Ui.Text(120);
    private readonly ComboBox _gender = Ui.Combo(100);
    private readonly DateTimePicker _birth = Ui.DatePicker();
    private readonly CheckBox _hasBirth = new() { Text = "生年月日あり", Font = Ui.FontBase, AutoSize = true };

    private readonly ComboBox _dept = Ui.Combo(160);
    private readonly ComboBox _position = Ui.Combo(160);
    private readonly ComboBox _type = Ui.Combo(160);
    private readonly ComboBox _status = Ui.Combo(120);
    private readonly ComboBox _user = Ui.Combo(200);
    private readonly DateTimePicker _hire = Ui.DatePicker();
    private readonly DateTimePicker _retire = Ui.DatePicker();
    private readonly CheckBox _hasRetire = new() { Text = "退職日あり", Font = Ui.FontBase, AutoSize = true };

    private readonly TextBox _postal = Ui.Text(90);
    private readonly TextBox _address = Ui.Text(400);
    private readonly TextBox _phone = Ui.Text(140);
    private readonly TextBox _emName = Ui.Text(140);
    private readonly TextBox _emPhone = Ui.Text(140);

    private readonly NumericUpDown _basic = Ui.Money();
    private readonly NumericUpDown _commute = Ui.Money();
    private readonly NumericUpDown _resTax = Ui.Money();
    private readonly NumericUpDown _dependents = new()
    {
        Width = 70, Font = Ui.FontBase, Maximum = 20, TextAlign = HorizontalAlignment.Right,
    };
    private readonly CheckBox _spouse = new() { Text = "配偶者あり", Font = Ui.FontBase, AutoSize = true };
    private readonly CheckBox _health = new() { Text = "健康保険", Font = Ui.FontBase, AutoSize = true };
    private readonly CheckBox _pension = new() { Text = "厚生年金", Font = Ui.FontBase, AutoSize = true };
    private readonly CheckBox _empIns = new() { Text = "雇用保険", Font = Ui.FontBase, AutoSize = true };

    private readonly DataGridView _pays = Ui.Grid();
    private readonly TextBox _remarks = Ui.Text(560);
    private readonly Label _estimate = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<PayItem> _payItems = new();

    public EmployeeEditForm(Session session, Employee employee)
    {
        _session = session;
        _employee = employee;

        Text = employee.EmployeeId == 0 ? "社員の登録" : $"社員 - {employee.DisplayName}";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(1000, 800);
        MinimumSize = new Size(900, 720);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        // C# 版の不具合を修正: 固定の手当とボタン行を本体 (Fill) より先に加えていたため、本体が窓の下まで広がって
        // 固定の手当の表とボタンが隠れていた。Fill を先に加える (後から加えた Dock が外側に並ぶ)
        Controls.Add(BuildBody());
        Controls.Add(BuildPays());
        Controls.Add(BuildBottom());
        Controls.Add(Ui.PageHeader("社員情報",
            "所属・役職・基本給を変更すると、人事異動の履歴が自動で残ります。"));

        LoadMasters();
        LoadEmployee();
    }

    private Control BuildBody()
    {
        var card = Ui.Card("基本情報");
        card.Dock = DockStyle.Fill;

        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, AutoScroll = true };
        var y = 10;

        void Row(params (Control control, int x, int width)[] items)
        {
            foreach (var (c, x, _) in items)
            {
                c.Location = new Point(x, c is Label or CheckBox ? y + 4 : y);
                panel.Controls.Add(c);
            }
            y += 32;
        }

        Row((Ui.Caption("社員番号"), 12, 0), (_no, 90, 0),
            (Ui.Caption("利用者"), 240, 0), (_user, 300, 0),
            (Ui.Caption("在籍"), 530, 0), (_status, 580, 0));

        Row((Ui.Caption("姓"), 12, 0), (_lastName, 90, 0),
            (Ui.Caption("名"), 230, 0), (_firstName, 270, 0),
            (Ui.Caption("性別"), 420, 0), (_gender, 470, 0));

        Row((Ui.Caption("セイ"), 12, 0), (_lastKana, 90, 0),
            (Ui.Caption("メイ"), 230, 0), (_firstKana, 270, 0),
            (Ui.Caption("生年月日"), 420, 0), (_birth, 490, 0), (_hasBirth, 630, 0));

        Row((Ui.Caption("所属"), 12, 0), (_dept, 90, 0),
            (Ui.Caption("役職"), 270, 0), (_position, 320, 0),
            (Ui.Caption("雇用区分"), 500, 0), (_type, 570, 0));

        Row((Ui.Caption("入社日"), 12, 0), (_hire, 90, 0),
            (Ui.Caption("退職日"), 240, 0), (_retire, 300, 0), (_hasRetire, 440, 0));

        y += 6;
        Row((Ui.Caption("郵便番号"), 12, 0), (_postal, 90, 0),
            (Ui.Caption("住所"), 200, 0), (_address, 250, 0));

        Row((Ui.Caption("電話"), 12, 0), (_phone, 90, 0),
            (Ui.Caption("緊急連絡先"), 250, 0), (_emName, 330, 0), (_emPhone, 480, 0));

        y += 6;
        Row((Ui.Caption("基本給"), 12, 0), (_basic, 90, 0),
            (Ui.Caption("通勤手当"), 240, 0), (_commute, 310, 0),
            (Ui.Caption("住民税"), 460, 0), (_resTax, 520, 0));

        Row((Ui.Caption("扶養親族"), 12, 0), (_dependents, 90, 0), (_spouse, 175, 0),
            (Ui.Caption("加入"), 290, 0), (_health, 330, 0), (_pension, 420, 0), (_empIns, 510, 0));

        Row((Ui.Caption("備考"), 12, 0), (_remarks, 90, 0));

        _estimate.Location = new Point(90, y + 4);
        panel.Controls.Add(_estimate);

        _basic.ValueChanged += (_, _) => UpdateEstimate();
        _commute.ValueChanged += (_, _) => UpdateEstimate();
        _position.SelectedIndexChanged += (_, _) => UpdateEstimate();

        card.Controls.Add(panel);
        return card;
    }

    private Control BuildPays()
    {
        var card = Ui.Card("固定の手当");
        card.Dock = DockStyle.Bottom;
        card.Height = 170;

        var itemCol = new DataGridViewComboBoxColumn
        {
            Name = "Item", HeaderText = "項目", Width = 200,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };

        _pays.Columns.AddRange(
            itemCol,
            Ui.Col("Amount", "金額", 110, rightAlign: true),
            Ui.Col("Remarks", "備考", 400));
        // C# 版の不具合を修正: Ui.Grid() の ReadOnly = true のままで、固定の手当を追加・編集できなかった。
        _pays.ReadOnly = false;
        _pays.SelectionMode = DataGridViewSelectionMode.CellSelect;
        _pays.AllowUserToAddRows = true;
        _pays.AllowUserToDeleteRows = true;
        _pays.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
        _pays.DataError += (_, e) => e.ThrowException = false;

        card.Controls.Add(_pays);
        return card;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Ui.Surface, Padding = new Padding(12, 10, 12, 0) };

        var save = Ui.PrimaryButton("保存", 110);
        save.Click += (_, _) => Save();

        var cancel = Ui.NormalButton("閉じる", 90);
        cancel.Click += (_, _) => Close();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { save, cancel });
        bottom.Controls.Add(flow);
        return bottom;
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    private void LoadMasters()
    {
        foreach (var d in _session.Master.ListDepartments().Where(d => d.DeptCode != Codes.DeptCommon))
            _dept.Items.Add(d);

        _position.Items.Add("(役職なし)");
        foreach (var p in _session.Employees.ListPositions()) _position.Items.Add(p);

        _user.Items.Add("(ログインしない社員)");
        foreach (var u in _session.Master.ListUsers()) _user.Items.Add(u);

        _gender.FormattingEnabled = true;
        _gender.Items.AddRange(new object[] { "(未設定)", Codes.GenderMale, Codes.GenderFemale, Codes.GenderOther });
        _gender.Format += (_, e) => e.Value = e.ListItem is string s && s.StartsWith('(') ? s : Codes.GenderName((string)e.ListItem!);

        _type.FormattingEnabled = true;
        _type.Items.AddRange(new object[] { Codes.EmpRegular, Codes.EmpContract, Codes.EmpPart, Codes.EmpOfficer });
        _type.Format += (_, e) => e.Value = Codes.EmploymentTypeName((string)e.ListItem!);

        _status.FormattingEnabled = true;
        _status.Items.AddRange(new object[] { Codes.EmpActive, Codes.EmpLeave, Codes.EmpRetired });
        _status.Format += (_, e) => e.Value = Codes.EmployeeStatusName((string)e.ListItem!);

        _payItems = _session.Employees.ListPayItems().Where(i => i.IsEarning && i.CalcType == Codes.PayFixed).ToList();

        var col = (DataGridViewComboBoxColumn)_pays.Columns["Item"]!;
        col.Items.Clear();
        foreach (var i in _payItems) col.Items.Add(i.PayItemName);
    }

    private void LoadEmployee()
    {
        var e = _employee;

        _no.Text = e.EmployeeNo;
        _lastName.Text = e.LastName;
        _firstName.Text = e.FirstName;
        _lastKana.Text = e.LastNameKana ?? "";
        _firstKana.Text = e.FirstNameKana ?? "";

        _gender.SelectedItem = e.Gender is null ? _gender.Items[0] : e.Gender;
        if (_gender.SelectedIndex < 0) _gender.SelectedIndex = 0;

        _hasBirth.Checked = e.BirthDate is not null;
        _birth.Value = e.BirthDate ?? new DateTime(1990, 1, 1);
        _birth.Enabled = _hasBirth.Checked;
        _hasBirth.CheckedChanged += (_, _) => _birth.Enabled = _hasBirth.Checked;

        _dept.SelectedItem = _dept.Items.Cast<object>()
            .FirstOrDefault(x => x is Department d && d.DeptCode == e.DeptCode);
        if (_dept.SelectedIndex < 0 && _dept.Items.Count > 0) _dept.SelectedIndex = 0;

        _position.SelectedItem = _position.Items.Cast<object>()
            .FirstOrDefault(x => x is Position p && p.PositionCode == e.PositionCode) ?? _position.Items[0];

        _user.SelectedItem = _user.Items.Cast<object>()
            .FirstOrDefault(x => x is User u && u.UserId == e.UserId) ?? _user.Items[0];

        _type.SelectedItem = e.EmploymentType;
        _status.SelectedItem = e.Status;

        _hire.Value = e.HireDate;
        _hasRetire.Checked = e.RetireDate is not null;
        _retire.Value = e.RetireDate ?? DateTime.Today;
        _retire.Enabled = _hasRetire.Checked;
        _hasRetire.CheckedChanged += (_, _) => _retire.Enabled = _hasRetire.Checked;

        _postal.Text = e.PostalCode ?? "";
        _address.Text = e.Address ?? "";
        _phone.Text = e.Phone ?? "";
        _emName.Text = e.EmergencyName ?? "";
        _emPhone.Text = e.EmergencyPhone ?? "";

        _basic.Value = e.BasicSalary;
        _commute.Value = e.CommuteAllowance;
        _resTax.Value = e.ResidentTax;
        _dependents.Value = e.DependentCount;
        _spouse.Checked = e.HasSpouse;
        _health.Checked = e.HealthInsured;
        _pension.Checked = e.PensionInsured;
        _empIns.Checked = e.EmploymentInsured;
        _remarks.Text = e.Remarks ?? "";

        _pays.Rows.Clear();
        foreach (var p in e.FixedPays)
        {
            var item = _payItems.FirstOrDefault(i => i.PayItemCode == p.PayItemCode);
            if (item is null) continue;
            _pays.Rows.Add(item.PayItemName, p.Amount.ToString("0"), p.Remarks ?? "");
        }

        UpdateEstimate();
    }

    /// <summary>入力中の月額の目安を出す。給与計算そのものではなく、入力の確認に使う。</summary>
    private void UpdateEstimate()
    {
        var allowance = _position.SelectedItem is Position p ? p.Allowance : 0m;
        var total = _basic.Value + allowance + _commute.Value;
        _estimate.Text = $"月額の目安 : 基本給 {_basic.Value:N0} + 役職手当 {allowance:N0} + 通勤手当 {_commute.Value:N0} = {total:N0} 円 (固定の手当は別)";
    }

    /*================================================================
     * 保存
     *==============================================================*/

    private void Save()
    {
        try
        {
            var e = _employee;

            e.EmployeeNo = _no.Text.Trim();
            e.LastName = _lastName.Text.Trim();
            e.FirstName = _firstName.Text.Trim();
            e.LastNameKana = _lastKana.Text.Trim();
            e.FirstNameKana = _firstKana.Text.Trim();
            e.Gender = _gender.SelectedItem as string is { } g && !g.StartsWith('(') ? g : null;
            e.BirthDate = _hasBirth.Checked ? _birth.Value.Date : null;

            e.DeptCode = _dept.SelectedItem is Department d ? d.DeptCode : "";
            e.PositionCode = _position.SelectedItem is Position p ? p.PositionCode : null;
            e.PositionAllowance = _position.SelectedItem is Position p2 ? p2.Allowance : 0m;
            e.UserId = _user.SelectedItem is User u ? u.UserId : null;
            e.EmploymentType = (string)_type.SelectedItem!;
            e.Status = (string)_status.SelectedItem!;
            e.HireDate = _hire.Value.Date;
            e.RetireDate = _hasRetire.Checked ? _retire.Value.Date : null;

            e.PostalCode = _postal.Text.Trim();
            e.Address = _address.Text.Trim();
            e.Phone = _phone.Text.Trim();
            e.EmergencyName = _emName.Text.Trim();
            e.EmergencyPhone = _emPhone.Text.Trim();

            e.BasicSalary = _basic.Value;
            e.CommuteAllowance = _commute.Value;
            e.ResidentTax = _resTax.Value;
            e.DependentCount = (int)_dependents.Value;
            e.HasSpouse = _spouse.Checked;
            e.HealthInsured = _health.Checked;
            e.PensionInsured = _pension.Checked;
            e.EmploymentInsured = _empIns.Checked;
            e.Remarks = _remarks.Text.Trim();

            e.FixedPays = ReadPays();

            var warnings = _session.Employees.Validate(e).Where(i => !i.IsError).ToList();
            if (warnings.Count > 0 && !Ui.Confirm(this,
                string.Join(Environment.NewLine, warnings.Select(i => $"[{i.Target}] {i.Message}"))
                + Environment.NewLine + Environment.NewLine + "このまま保存しますか?"))
            {
                return;
            }

            Ui.Busy(this, () => _session.Employees.Save(_session.CurrentUser, e));

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private List<EmployeePay> ReadPays()
    {
        var list = new List<EmployeePay>();

        foreach (DataGridViewRow row in _pays.Rows)
        {
            if (row.IsNewRow) continue;

            var name = row.Cells["Item"].Value as string;
            var item = _payItems.FirstOrDefault(i => i.PayItemName == name);
            if (item is null) continue;

            var amount = decimal.TryParse(row.Cells["Amount"].Value?.ToString(), out var a) ? a : 0m;
            if (amount == 0m) continue;

            list.Add(new EmployeePay
            {
                EmployeeId = _employee.EmployeeId,
                PayItemCode = item.PayItemCode,
                Amount = amount,
                Remarks = row.Cells["Remarks"].Value?.ToString(),
            });
        }

        // 同じ項目を 2 行入れられないようにする (データベース側も一意制約で守っている)
        return list.GroupBy(p => p.PayItemCode).Select(g => g.First()).ToList();
    }
}
