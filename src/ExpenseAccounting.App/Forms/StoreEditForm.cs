using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 店舗の登録と修正。
///
/// 閉店した店舗は削除せず、閉店日を入れて残す。
/// 消してしまうと、その店で売った過去の売上がどこのものか分からなくなる。
/// </summary>
public sealed class StoreEditForm : Form
{
    private readonly Session _session;
    private readonly Store _store;
    private readonly bool _isNew;

    private readonly TextBox _code = Ui.Text(140);
    private readonly TextBox _name = Ui.Text(300);
    private readonly TextBox _kana = Ui.Text(300);
    private readonly ComboBox _type = Ui.Combo(180);
    private readonly ComboBox _dept = Ui.Combo(220);
    private readonly TextBox _area = Ui.Text(180);
    private readonly TextBox _floor = Ui.Text(120);
    private readonly DateTimePicker _open = Ui.DatePicker();
    private readonly CheckBox _hasOpen = Check("開店日を入れる");
    private readonly DateTimePicker _close = Ui.DatePicker();
    private readonly CheckBox _hasClose = Check("閉店日を入れる");
    private readonly TextBox _remarks = Ui.Text(480);
    private readonly TextBox _order = Ui.Text(100);
    private readonly CheckBox _active = Check("使う");

    private List<Department> _depts = new();

    public StoreEditForm(Session session, Store? store)
    {
        _session = session;
        _isNew = store is null;
        _store = store ?? new Store { IsActive = true };

        Text = _isNew ? "店舗の登録" : "店舗の修正";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(720, 520);
        MinimumSize = new Size(680, 480);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        Controls.Add(BuildBody());
        Controls.Add(BuildBottom());
        Controls.Add(Ui.PageHeader(_isNew ? "店舗の登録" : "店舗の修正",
            "売上と粗利を集める部門を決めておくと、部門別の損益にそのまま乗ります。"));

        LoadMasters();
        LoadStore();
    }

    private static CheckBox Check(string text) => new()
    {
        Text = text, Font = Ui.FontBase, AutoSize = true,
    };

    private Panel BuildBody()
    {
        var body = new Panel { Dock = DockStyle.Fill, BackColor = Color.White, Padding = new Padding(16) };

        foreach (var (value, label) in Codes.StoreTypes) _type.Items.Add($"{label}\t{value}");
        _type.DisplayMember = "";

        var y = 14;
        Add(body, Ui.Caption("店舗コード"), 16, y + 4);
        Add(body, _code, 120, y);
        Add(body, Ui.Caption("種類"), 300, y + 4);
        Add(body, _type, 350, y);
        y += 34;

        Add(body, Ui.Caption("店舗名"), 16, y + 4);
        Add(body, _name, 120, y);
        y += 34;

        Add(body, Ui.Caption("店舗名カナ"), 16, y + 4);
        Add(body, _kana, 120, y);
        y += 34;

        Add(body, Ui.Caption("部門"), 16, y + 4);
        Add(body, _dept, 120, y);
        Add(body, Ui.Caption("エリア"), 370, y + 4);
        Add(body, _area, 430, y);
        y += 34;

        Add(body, Ui.Caption("売場面積 (㎡)"), 16, y + 4);
        _floor.TextAlign = HorizontalAlignment.Right;
        Add(body, _floor, 120, y);
        Add(body, Ui.Caption("表示順"), 300, y + 4);
        _order.TextAlign = HorizontalAlignment.Right;
        Add(body, _order, 360, y);
        y += 34;

        Add(body, Ui.Caption("開店日"), 16, y + 4);
        Add(body, _hasOpen, 120, y + 4);
        Add(body, _open, 240, y);
        y += 32;

        Add(body, Ui.Caption("閉店日"), 16, y + 4);
        Add(body, _hasClose, 120, y + 4);
        Add(body, _close, 240, y);
        y += 32;

        Add(body, Ui.Caption("備考"), 16, y + 4);
        Add(body, _remarks, 120, y);
        y += 34;

        Add(body, _active, 120, y);

        _hasOpen.CheckedChanged += (_, _) => _open.Enabled = _hasOpen.Checked;
        _hasClose.CheckedChanged += (_, _) => _close.Enabled = _hasClose.Checked;

        return body;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 60, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var save = Ui.PrimaryButton("保存", 100);
        save.Click += (_, _) => Save();

        var delete = Ui.DangerButton("削除", 90);
        delete.Enabled = !_isNew;
        delete.Click += (_, _) => Delete();

        var cancel = Ui.NormalButton("閉じる", 90);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { save, delete, cancel });
        bottom.Controls.Add(flow);

        return bottom;
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    /*================================================================
     * 読み書き
     *==============================================================*/

    private void LoadMasters()
    {
        _depts = _session.Master.ListDepartments();
        _dept.Items.Clear();
        _dept.Items.Add("(指定しない)");
        foreach (var d in _depts) _dept.Items.Add($"{d.DeptCode} {d.DeptName}");
        _dept.SelectedIndex = 0;
    }

    private void LoadStore()
    {
        _code.Text = _store.StoreCode;
        _code.Enabled = _isNew;        // コードを変えると過去の在庫と切れてしまう
        _name.Text = _store.StoreName;
        _kana.Text = _store.StoreKana ?? "";
        _area.Text = _store.AreaName ?? "";
        _floor.Text = _store.FloorSpace?.ToString("0.##") ?? "";
        _order.Text = _store.DisplayOrder.ToString();
        _remarks.Text = _store.Remarks ?? "";
        _active.Checked = _store.IsActive;

        var typeIndex = Codes.StoreTypes.ToList().FindIndex(t => t.Value == _store.StoreType);
        _type.SelectedIndex = typeIndex >= 0 ? typeIndex : 0;

        var deptIndex = _depts.FindIndex(d => d.DeptCode == _store.DeptCode);
        _dept.SelectedIndex = deptIndex >= 0 ? deptIndex + 1 : 0;

        _hasOpen.Checked = _store.OpenDate is not null;
        if (_store.OpenDate is { } o) _open.Value = o;
        _open.Enabled = _hasOpen.Checked;

        _hasClose.Checked = _store.CloseDate is not null;
        if (_store.CloseDate is { } c) _close.Value = c;
        _close.Enabled = _hasClose.Checked;
    }

    private void Save()
    {
        decimal? floor = null;
        if (_floor.Text.Trim().Length > 0)
        {
            if (!decimal.TryParse(_floor.Text, out var v))
            {
                Ui.Warn(this, "売場面積は数字で入力してください。");
                return;
            }
            floor = v;
        }

        _store.StoreCode = _code.Text.Trim();
        _store.StoreName = _name.Text.Trim();
        _store.StoreKana = Empty(_kana.Text);
        _store.StoreType = Codes.StoreTypes[Math.Max(0, _type.SelectedIndex)].Value;
        _store.DeptCode = _dept.SelectedIndex > 0 ? _depts[_dept.SelectedIndex - 1].DeptCode : null;
        _store.AreaName = Empty(_area.Text);
        _store.FloorSpace = floor;
        _store.OpenDate = _hasOpen.Checked ? _open.Value.Date : null;
        _store.CloseDate = _hasClose.Checked ? _close.Value.Date : null;
        _store.Remarks = Empty(_remarks.Text);
        _store.DisplayOrder = int.TryParse(_order.Text, out var order) ? order : 0;
        _store.IsActive = _active.Checked;

        try
        {
            Ui.Busy(this, () => _session.Spa.SaveStore(_session.CurrentUser, _store, _isNew));
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        DialogResult = DialogResult.OK;
        Close();
    }

    private void Delete()
    {
        if (!Ui.Confirm(this, $"{_store.StoreName} を削除しますか。")) return;

        try
        {
            Ui.Busy(this, () => _session.Spa.DeleteStore(_session.CurrentUser, _store.StoreCode));
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        DialogResult = DialogResult.OK;
        Close();
    }

    private static string? Empty(string text) =>
        text.Trim().Length == 0 ? null : text.Trim();
}
