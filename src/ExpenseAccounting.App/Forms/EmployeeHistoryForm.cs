using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 人事異動を手で登録する。所属・役職・基本給の変更は社員の保存時に自動で残るが、
/// 発令日をさかのぼって記録したいときや、休職・復職を記録したいときにこの画面を使う。
/// </summary>
public sealed class EmployeeHistoryForm : Form
{
    private readonly Session _session;
    private readonly Employee _employee;

    private readonly ComboBox _type = Ui.Combo(160);
    private readonly DateTimePicker _date = Ui.DatePicker();
    private readonly ComboBox _dept = Ui.Combo(180);
    private readonly ComboBox _position = Ui.Combo(180);
    private readonly NumericUpDown _basic = Ui.Money();
    private readonly CheckBox _hasBasic = new() { Text = "基本給を記録する", Font = Ui.FontBase, AutoSize = true };
    private readonly TextBox _description = Ui.Text(420);

    public EmployeeHistoryForm(Session session, Employee employee)
    {
        _session = session;
        _employee = employee;

        Text = $"人事異動の登録 - {employee.DisplayName}";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        // 640×380 では「説明」の行が窓の外に出ていた (C# 版の不具合を修正)。収まる高さにする
        Size = new Size(640, 430);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        // C# 版の不具合を修正: 下のボタン行を本体 (Fill) より先に加えていたため、本体が窓の下まで広がって
        // 「登録」「閉じる」のボタンが隠れていた。Fill を先に加える (後から加えた Dock が外側に並ぶ)
        Controls.Add(BuildBody());
        Controls.Add(BuildBottom());
        Controls.Add(Ui.PageHeader("人事異動",
            "発令日と種別を選んで記録します。異動後の所属・役職は必要なときだけ指定します。"));

        LoadMasters();
    }

    private Control BuildBody()
    {
        var card = Ui.Card("内容");
        card.Dock = DockStyle.Fill;

        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        var y = 12;

        void Row(params Control[] items)
        {
            var x = 12;
            foreach (var c in items)
            {
                c.Location = new Point(x, c is Label or CheckBox ? y + 4 : y);
                panel.Controls.Add(c);
                x += c.Width + 12;
            }
            y += 34;
        }

        Row(Ui.Caption("発令日"), _date, Ui.Caption("種別"), _type);
        Row(Ui.Caption("異動後の所属"), _dept);
        Row(Ui.Caption("異動後の役職"), _position);
        Row(Ui.Caption("基本給"), _basic, _hasBasic);
        Row(Ui.Caption("説明"), _description);

        _basic.Enabled = false;
        _hasBasic.CheckedChanged += (_, _) => _basic.Enabled = _hasBasic.Checked;

        card.Controls.Add(panel);
        return card;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Ui.Surface, Padding = new Padding(12, 10, 12, 0) };

        var save = Ui.PrimaryButton("登録", 110);
        save.Click += (_, _) => Save();

        var cancel = Ui.NormalButton("閉じる", 90);
        cancel.Click += (_, _) => Close();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { save, cancel });
        bottom.Controls.Add(flow);
        return bottom;
    }

    private void LoadMasters()
    {
        _type.FormattingEnabled = true;
        _type.Items.AddRange(new object[]
        {
            Codes.HrTransfer, Codes.HrPromote, Codes.HrDemote,
            Codes.HrLeave, Codes.HrReturn, Codes.HrRetire, Codes.HrSalary,
        });
        _type.Format += (_, e) => e.Value = Codes.HrEventName((string)e.ListItem!);
        _type.SelectedIndex = 0;

        _dept.Items.Add("(変更なし)");
        foreach (var d in _session.Master.ListDepartments().Where(d => d.DeptCode != Codes.DeptCommon))
            _dept.Items.Add(d);
        _dept.SelectedIndex = 0;

        _position.Items.Add("(変更なし)");
        foreach (var p in _session.Employees.ListPositions()) _position.Items.Add(p);
        _position.SelectedIndex = 0;

        _basic.Value = _employee.BasicSalary;
    }

    private void Save()
    {
        try
        {
            var h = new EmployeeHistory
            {
                EmployeeId = _employee.EmployeeId,
                EventDate = _date.Value.Date,
                EventType = (string)_type.SelectedItem!,
                DeptCode = _dept.SelectedItem is Department d ? d.DeptCode : null,
                PositionCode = _position.SelectedItem is Position p ? p.PositionCode : null,
                BasicSalary = _hasBasic.Checked ? _basic.Value : null,
                Description = _description.Text.Trim(),
            };

            Ui.Busy(this, () => _session.Employees.AddHistory(_session.CurrentUser, h));

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }
}
