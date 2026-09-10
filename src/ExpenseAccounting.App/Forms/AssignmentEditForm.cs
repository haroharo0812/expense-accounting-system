using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 人員手配の登録・編集。社員と期間を決めると、その期間に他の手配がどれだけ入っているかを
/// その場で表示する。重なっていても保存はできる (応援や掛け持ちは実務で起こるため)。
/// </summary>
public sealed class AssignmentEditForm : Form
{
    private readonly Session _session;
    private readonly Assignment _assignment;

    private readonly ComboBox _type = Ui.Combo(140);
    private readonly ComboBox _target = Ui.Combo(400);
    private readonly ComboBox _employee = Ui.Combo(240);
    private readonly TextBox _role = Ui.Text(180);
    private readonly DateTimePicker _start = Ui.DatePicker();
    private readonly DateTimePicker _end = Ui.DatePicker();
    private readonly NumericUpDown _rate = new()
    {
        Width = 80, Font = Ui.FontBase, Minimum = 1, Maximum = 100, Value = 100,
        TextAlign = HorizontalAlignment.Right,
    };
    private readonly NumericUpDown _hours = new()
    {
        Width = 100, Font = Ui.FontBase, DecimalPlaces = 1, Maximum = 100000,
        TextAlign = HorizontalAlignment.Right,
    };
    private readonly ComboBox _status = Ui.Combo(120);
    private readonly TextBox _remarks = Ui.Text(400);
    private readonly Label _overlap = new() { Font = Ui.FontBase, AutoSize = true };

    private List<Employee> _employees = new();

    public AssignmentEditForm(Session session, Assignment assignment)
    {
        _session = session;
        _assignment = assignment;

        Text = assignment.AssignmentId == 0 ? "人員手配の登録" : "人員手配の編集";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(760, 480);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        Controls.Add(BuildBody());
        Controls.Add(BuildBottom());
        Controls.Add(Ui.PageHeader("人員手配",
            "手配先と社員・期間・稼働率を決めます。同じ日に他の手配があるときは下に表示します。"));

        LoadMasters();
        LoadAssignment();
    }

    private Control BuildBody()
    {
        var card = Ui.Card("内容");
        card.Dock = DockStyle.Fill;

        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        var y = 14;

        void Row(params Control[] items)
        {
            var x = 12;
            foreach (var c in items)
            {
                c.Location = new Point(x, c is Label ? y + 4 : y);
                panel.Controls.Add(c);
                x += c.Width + 10;
            }
            y += 34;
        }

        Row(Ui.Caption("種別"), _type, Ui.Caption("状態"), _status);
        Row(Ui.Caption("手配先"), _target);
        Row(Ui.Caption("社員"), _employee, Ui.Caption("役割"), _role);
        Row(Ui.Caption("期間"), _start, Ui.Value("〜"), _end);
        Row(Ui.Caption("稼働率"), _rate, Ui.Value("%"), Ui.Caption("予定工数"), _hours, Ui.Value("時間"));
        Row(Ui.Caption("備考"), _remarks);

        _overlap.Location = new Point(12, y + 6);
        panel.Controls.Add(_overlap);

        _employee.SelectedIndexChanged += (_, _) => UpdateOverlap();
        _start.ValueChanged += (_, _) => UpdateOverlap();
        _end.ValueChanged += (_, _) => UpdateOverlap();
        _rate.ValueChanged += (_, _) => UpdateOverlap();

        card.Controls.Add(panel);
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

    private void LoadMasters()
    {
        _type.FormattingEnabled = true;
        _type.Items.AddRange(new object[] { Codes.AsgProject, Codes.AsgLot, Codes.AsgTask });
        _type.Format += (_, e) => e.Value = Codes.AssignTargetName((string)e.ListItem!);
        _type.SelectedIndexChanged += (_, _) => LoadTargets();

        _status.FormattingEnabled = true;
        _status.Items.AddRange(new object[] { Codes.AsgPlanned, Codes.AsgConfirmed, Codes.AsgDone, Codes.AsgCanceled });
        _status.Format += (_, e) => e.Value = Codes.AssignStatusName((string)e.ListItem!);

        _employees = _session.Employees.Search(new EmployeeFilter { Status = Codes.EmpActive });
        foreach (var e in _employees) _employee.Items.Add(e);
    }

    private void LoadTargets()
    {
        _target.Items.Clear();
        if (_type.SelectedItem is not string type) return;

        foreach (var (id, name) in _session.Assignments.ListTargets(type))
            _target.Items.Add(new TargetItem(id, name));

        if (_target.Items.Count > 0) _target.SelectedIndex = 0;
    }

    private void LoadAssignment()
    {
        var a = _assignment;

        _type.SelectedItem = a.TargetType;
        if (_type.SelectedIndex < 0) _type.SelectedIndex = 0;

        LoadTargets();
        _target.SelectedItem = _target.Items.Cast<object>()
            .FirstOrDefault(x => x is TargetItem t && t.Id == a.TargetId);

        // 手配先が完成・終了して候補から外れている場合も、名前だけは残して示す
        if (_target.SelectedIndex < 0 && a.TargetId > 0 && a.TargetName is not null)
        {
            var item = new TargetItem(a.TargetId, a.TargetName);
            _target.Items.Insert(0, item);
            _target.SelectedItem = item;
        }

        _employee.SelectedItem = _employees.FirstOrDefault(e => e.EmployeeId == a.EmployeeId);
        _role.Text = a.RoleName ?? "";
        _start.Value = a.StartDate;
        _end.Value = a.EndDate;
        _rate.Value = Math.Clamp(a.AllocationRate, 1, 100);
        _hours.Value = a.PlannedHours;
        _status.SelectedItem = a.Status;
        _remarks.Text = a.Remarks ?? "";

        UpdateOverlap();
    }

    /// <summary>選んだ社員のその期間の手配状況を表示する。</summary>
    private void UpdateOverlap()
    {
        if (_employee.SelectedItem is not Employee e)
        {
            _overlap.Text = "";
            return;
        }

        var exclude = _assignment.AssignmentId == 0 ? (int?)null : _assignment.AssignmentId;
        var other = _session.Assignments.MaxOverlapRate(e.EmployeeId, _start.Value.Date, _end.Value.Date, exclude);
        var max = _session.Assignments.MaxRate();
        var total = other + (int)_rate.Value;

        if (other == 0)
        {
            _overlap.ForeColor = Ui.TextSub;
            _overlap.Text = $"この期間、{e.FullName} に他の手配はありません。";
        }
        else if (total > max)
        {
            _overlap.ForeColor = Ui.Warning;
            _overlap.Text = $"この期間は他の手配が最大 {other}% あり、合わせて {total}% になります (上限 {max}%)。";
        }
        else
        {
            _overlap.ForeColor = Ui.TextSub;
            _overlap.Text = $"この期間は他の手配が最大 {other}% あり、合わせて {total}% です (上限 {max}%)。";
        }
    }

    private void Save()
    {
        try
        {
            var a = _assignment;

            a.TargetType = (string)_type.SelectedItem!;
            a.TargetId = _target.SelectedItem is TargetItem t ? t.Id : 0;
            a.EmployeeId = _employee.SelectedItem is Employee e ? e.EmployeeId : 0;
            a.RoleName = _role.Text.Trim();
            a.StartDate = _start.Value.Date;
            a.EndDate = _end.Value.Date;
            a.AllocationRate = (int)_rate.Value;
            a.PlannedHours = _hours.Value;
            a.Status = (string)_status.SelectedItem!;
            a.Remarks = _remarks.Text.Trim();

            var warnings = _session.Assignments.ValidateForSave(a).Where(i => !i.IsError).ToList();
            if (warnings.Count > 0 && !Ui.Confirm(this,
                string.Join(Environment.NewLine, warnings.Select(i => $"[{i.Target}] {i.Message}"))
                + Environment.NewLine + Environment.NewLine + "このまま保存しますか?"))
            {
                return;
            }

            Ui.Busy(this, () => _session.Assignments.Save(_session.CurrentUser, a));

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    /// <summary>手配先の候補 (コンボに詰める値)。</summary>
    private sealed record TargetItem(int Id, string Name)
    {
        public override string ToString() => Name;
    }
}
