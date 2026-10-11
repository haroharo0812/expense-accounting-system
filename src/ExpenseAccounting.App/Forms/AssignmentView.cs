using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 人員手配。工事・製造ロット・作業依頼に社員を割り当て、
/// 同じ人が同じ日に重ねて手配されていないかを確かめる。
///
/// 上の一覧が手配、下の一覧が社員ごとの状況で、
/// 稼働率の合計が上限を超える日がある行には色を付ける。
/// </summary>
public sealed class AssignmentView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly DataGridView _workload = Ui.Grid();
    private readonly ComboBox _type = Ui.Combo(140);
    private readonly ComboBox _dept = Ui.Combo(150);
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly CheckBox _overOnly = new() { Text = "重複だけ", Font = Ui.FontBase, AutoSize = true };
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<Assignment> _rows = new();
    private int _maxRate = 100;

    public AssignmentView(Session session) : base(session)
    {
        var header = Ui.PageHeader("人員手配",
            "工事・製造ロット・作業依頼へ人員を割り当てます。稼働率の合計が上限を超える手配には色が付きます。");

        var card = Ui.Card("手配");
        card.Dock = DockStyle.Fill;

        _grid.Columns.AddRange(
            Ui.Col("Type", "対象", 90),
            Ui.Col("Target", "手配先", 260),
            Ui.Col("No", "社員番号", 90),
            Ui.Col("Name", "氏名", 110),
            Ui.Col("Dept", "所属", 100),
            Ui.Col("Role", "役割", 110),
            Ui.Col("Period", "期間", 190),
            Ui.Col("Days", "日数", 60, rightAlign: true),
            Ui.Col("Rate", "稼働率", 70, rightAlign: true),
            Ui.Col("Overlap", "同日合計", 80, rightAlign: true),
            Ui.Col("Hours", "予定工数", 84, rightAlign: true),
            Ui.Col("Status", "状態", 70),
            Ui.Col("Remarks", "備考", 200));

        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Edit(); };
        card.Controls.Add(_grid);

        var workCard = Ui.Card("社員ごとの状況");
        workCard.Dock = DockStyle.Bottom;
        workCard.Height = 220;

        _workload.Columns.AddRange(
            Ui.Col("No", "社員番号", 90),
            Ui.Col("Name", "氏名", 130),
            Ui.Col("Dept", "所属", 120),
            Ui.Col("Count", "手配件数", 84, rightAlign: true),
            Ui.Col("Hours", "予定工数", 100, rightAlign: true),
            Ui.Col("Over", "超過日数", 90, rightAlign: true),
            Ui.Col("Note", "備考", 260));
        workCard.Controls.Add(_workload);

        Controls.Add(card);
        Controls.Add(BuildBottom());
        Controls.Add(workCard);
        Controls.Add(BuildFilter());
        Controls.Add(header);
    }

    private Panel BuildFilter()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface };

        var x = 0;
        void Add(Control c, int width)
        {
            c.Location = new Point(x, c is CheckBox ? 14 : 10);
            panel.Controls.Add(c);
            x += width;
        }

        Add(Ui.Caption("対象"), 40);
        _type.FormattingEnabled = true;
        _type.Items.AddRange(new object[] { "すべて", "工事", "製造ロット", "作業依頼" });
        _type.SelectedIndex = 0;
        _type.SelectedIndexChanged += (_, _) => ReloadData();
        Add(_type, 154);

        Add(Ui.Caption("所属"), 40);
        _dept.SelectedIndexChanged += (_, _) => ReloadData();
        Add(_dept, 164);

        Add(Ui.Caption("期間"), 40);
        _from.Value = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        _from.ValueChanged += (_, _) => ReloadData();
        Add(_from, 140);

        Add(Ui.Value("〜"), 24);
        _to.Value = _from.Value.AddMonths(6).AddDays(-1);
        _to.ValueChanged += (_, _) => ReloadData();
        Add(_to, 140);

        _overOnly.CheckedChanged += (_, _) => ReloadData();
        Add(_overOnly, 100);

        return panel;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("手配を登録", 110);
        newBtn.Click += (_, _) => Edit(new Assignment
        {
            StartDate = _from.Value.Date,
            EndDate = _from.Value.Date.AddDays(6),
        });

        var edit = Ui.NormalButton("編集", 80);
        edit.Click += (_, _) => Edit();

        var confirm = Ui.NormalButton("確定", 80);
        confirm.Click += (_, _) => Change(a => Session.Assignments.Confirm(Session.CurrentUser, a.AssignmentId));

        var complete = Ui.NormalButton("完了", 80);
        complete.Click += (_, _) => Change(a => Session.Assignments.Complete(Session.CurrentUser, a.AssignmentId));

        var cancel = Ui.NormalButton("取消", 80);
        cancel.Click += (_, _) => Change(a => Session.Assignments.Cancel(Session.CurrentUser, a.AssignmentId));

        var del = Ui.NormalButton("削除", 80);
        del.Click += (_, _) => Delete();

        var csv = Ui.NormalButton("CSV出力", 100);
        csv.Click += (_, _) => Export();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { newBtn, edit, confirm, complete, cancel, del, csv });

        _summary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 470, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);
        // 狭い窓ではボタンと件数の表示が重なっていた (C# 版の不具合を修正)。並びきらなければ表示を下の行へ回す
        G7Responsive.WrapInfo(bottom, flow, right, 470, 48, 36);
        return bottom;
    }

    public override void ReloadData()
    {
        if (_dept.Items.Count == 0)
        {
            _dept.Items.Add("すべて");
            foreach (var d in Session.Master.ListDepartments().Where(d => d.DeptCode != Codes.DeptCommon))
                _dept.Items.Add(d);
            _dept.SelectedIndex = 0;
        }

        _maxRate = Session.Assignments.MaxRate();

        var filter = new AssignmentFilter
        {
            TargetType = _type.SelectedIndex switch
            {
                1 => Codes.AsgProject,
                2 => Codes.AsgLot,
                3 => Codes.AsgTask,
                _ => null,
            },
            DeptCode = _dept.SelectedItem is Department d2 ? d2.DeptCode : null,
            From = _from.Value.Date,
            To = _to.Value.Date,
        };

        _rows = Ui.BusyResult(this, () => Session.Assignments.Search(filter));
        if (_overOnly.Checked) _rows = _rows.Where(a => a.IsOverBooked(_maxRate)).ToList();

        _grid.Rows.Clear();
        foreach (var a in _rows)
        {
            var i = _grid.Rows.Add(
                a.TargetTypeName, a.TargetName ?? "(対象なし)", a.EmployeeNo ?? "", a.EmployeeName ?? "",
                a.DeptName ?? "", a.RoleName ?? "", a.PeriodText, a.Days, $"{a.AllocationRate}%",
                $"{a.OverlapRate}%", $"{a.PlannedHours:0.#}", a.StatusName, a.Remarks ?? "");

            _grid.Rows[i].Tag = a.AssignmentId;

            if (a.IsOverBooked(_maxRate))
            {
                _grid.Rows[i].DefaultCellStyle.BackColor = Color.FromArgb(255, 244, 232);
                _grid.Rows[i].DefaultCellStyle.ForeColor = Ui.Warning;
            }
            else if (!a.IsActive)
            {
                _grid.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
            }
        }

        LoadWorkload();

        var over = _rows.Count(a => a.IsOverBooked(_maxRate));
        _summary.Text = $"{_rows.Count} 件 / 予定工数 {_rows.Sum(a => a.PlannedHours):N1} 時間"
            + (over > 0 ? $" / 稼働率が上限 {_maxRate}% を超える手配 {over} 件" : "");
    }

    private void LoadWorkload()
    {
        var dept = _dept.SelectedItem is Department d ? d.DeptCode : null;
        var rows = Session.Assignments.Workload(_from.Value.Date, _to.Value.Date, dept, _maxRate);

        _workload.Rows.Clear();
        foreach (var w in rows)
        {
            var note = w.IsFree ? "この期間の手配なし"
                     : w.OverBookedDays > 0 ? $"稼働率が上限を超える日が {w.OverBookedDays} 日あります"
                     : "";

            var i = _workload.Rows.Add(w.EmployeeNo, w.EmployeeName, w.DeptName,
                w.Count, $"{w.PlannedHours:N1}", w.OverBookedDays, note);

            if (w.OverBookedDays > 0) _workload.Rows[i].DefaultCellStyle.ForeColor = Ui.Warning;
            else if (w.IsFree) _workload.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
        }
    }

    private Assignment? Selected()
    {
        if (_grid.CurrentRow?.Tag is not int id) return null;
        return _rows.FirstOrDefault(a => a.AssignmentId == id);
    }

    private void Edit()
    {
        if (Selected() is not { } a)
        {
            Ui.Warn(this, "編集する手配を選んでください。");
            return;
        }

        Edit(Session.Assignments.Get(a.AssignmentId) ?? a);
    }

    private void Edit(Assignment assignment)
    {
        using var form = new AssignmentEditForm(Session, assignment);
        if (form.ShowDialog(this) == DialogResult.OK) ReloadData();
    }

    private void Change(Action<Assignment> action)
    {
        if (Selected() is not { } a)
        {
            Ui.Warn(this, "対象の手配を選んでください。");
            return;
        }

        try
        {
            Ui.Busy(this, () => action(a));
            ReloadData();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void Delete()
    {
        if (Selected() is not { } a)
        {
            Ui.Warn(this, "削除する手配を選んでください。");
            return;
        }

        if (!Ui.Confirm(this, $"{a.EmployeeName} の手配 ({a.PeriodText}) を削除します。よろしいですか?")) return;

        Change(x => Session.Assignments.Delete(Session.CurrentUser, x.AssignmentId));
    }

    private void Export()
    {
        if (_rows.Count == 0)
        {
            Ui.Warn(this, "出力する手配がありません。");
            return;
        }

        using var dialog = new SaveFileDialog
        {
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"人員手配_{_from.Value:yyyyMMdd}-{_to.Value:yyyyMMdd}.csv",
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        Ui.ExportGridToCsv(_grid, dialog.FileName);
        Ui.Info(this, "CSV に出力しました。");
    }
}
