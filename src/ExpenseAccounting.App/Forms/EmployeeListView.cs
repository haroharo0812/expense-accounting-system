using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 社員マスタ。個人情報と所属・給与情報を登録し、右側で人事異動の履歴を見る。
/// 個人情報を扱う画面なので、表示できるロールを絞っている。
/// </summary>
public sealed class EmployeeListView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly DataGridView _history = Ui.Grid();
    private readonly ComboBox _dept = Ui.Combo(140);
    private readonly ComboBox _status = Ui.Combo(110);
    private readonly ComboBox _type = Ui.Combo(130);
    private readonly TextBox _keyword = Ui.Text(140);
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<Employee> _rows = new();

    public EmployeeListView(Session session) : base(session)
    {
        var header = Ui.PageHeader("社員マスタ",
            "社員の個人情報・所属・給与の情報を登録します。所属や役職を変えると、人事異動の履歴が自動で残ります。");

        var card = Ui.Card("社員");
        card.Dock = DockStyle.Fill;

        _grid.Columns.AddRange(
            Ui.Col("No", "社員番号", 90),
            Ui.Col("Name", "氏名", 130),
            Ui.Col("Kana", "フリガナ", 150),
            Ui.Col("Dept", "所属", 110),
            Ui.Col("Position", "役職", 100),
            Ui.Col("Type", "雇用区分", 120),
            Ui.Col("Status", "在籍", 70),
            Ui.Col("Hire", "入社日", 96),
            Ui.Col("Years", "勤続", 56, rightAlign: true),
            Ui.Col("Age", "年齢", 56, rightAlign: true),
            Ui.MoneyCol("Basic", "基本給", 110),
            Ui.Col("Insurance", "社会保険", 130),
            Ui.Col("Login", "利用者", 100));

        _grid.SelectionChanged += (_, _) => LoadHistory();
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Edit(); };
        card.Controls.Add(_grid);

        var historyCard = Ui.Card("人事異動の履歴");
        historyCard.Dock = DockStyle.Right;
        historyCard.Width = 420;

        _history.Columns.AddRange(
            Ui.Col("Date", "発令日", 96),
            Ui.Col("Type", "種別", 90),
            Ui.Col("Change", "内容", 190));
        historyCard.Controls.Add(_history);

        Controls.Add(card);
        Controls.Add(historyCard);
        Controls.Add(BuildBottom());
        Controls.Add(BuildFilter());
        Controls.Add(header);
    }

    private Panel BuildFilter()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface };

        var x = 0;
        void Add(Control c, int width)
        {
            c.Location = new Point(x, 10);
            panel.Controls.Add(c);
            x += width;
        }

        // 最小の窓 (中の画面の幅 約 890) に収まるよう、入力欄を少し狭めた (C# 版の不具合を修正)
        Add(Ui.Caption("所属"), 40);
        _dept.FormattingEnabled = true;
        _dept.SelectedIndexChanged += (_, _) => ReloadData();
        Add(_dept, 154);

        Add(Ui.Caption("在籍"), 40);
        _status.FormattingEnabled = true;
        _status.Items.AddRange(new object[] { "在籍", "休職", "退職", "すべて" });
        _status.SelectedIndex = 0;
        _status.SelectedIndexChanged += (_, _) => ReloadData();
        Add(_status, 124);

        Add(Ui.Caption("雇用区分"), 68);
        _type.FormattingEnabled = true;
        _type.Items.AddRange(new object[] { "すべて", "正社員", "契約社員", "パート・アルバイト", "役員" });
        _type.SelectedIndex = 0;
        _type.SelectedIndexChanged += (_, _) => ReloadData();
        Add(_type, 144);

        Add(Ui.Caption("検索"), 40);
        _keyword.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) ReloadData(); };
        Add(_keyword, 150);

        var search = Ui.NormalButton("絞り込み", 90);
        search.Click += (_, _) => ReloadData();
        Add(search, 96);

        return panel;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("社員を登録", 110);
        newBtn.Click += (_, _) => Edit(new Employee());

        var editBtn = Ui.NormalButton("編集", 80);
        editBtn.Click += (_, _) => Edit();

        var historyBtn = Ui.NormalButton("異動を登録", 110);
        historyBtn.Click += (_, _) => AddHistory();

        var csv = Ui.NormalButton("CSV出力", 100);
        csv.Click += (_, _) => Export();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { newBtn, editBtn, historyBtn, csv });

        _summary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 460, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);
        // 狭い窓ではボタンと件数の表示が重なっていた (C# 版の不具合を修正)。並びきらなければ表示を下の行へ回す
        G7Responsive.WrapInfo(bottom, flow, right, 460, 48, 36);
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

        var filter = new EmployeeFilter
        {
            DeptCode = _dept.SelectedItem is Department d2 ? d2.DeptCode : null,
            Status = _status.SelectedIndex switch
            {
                0 => Codes.EmpActive,
                1 => Codes.EmpLeave,
                2 => Codes.EmpRetired,
                _ => null,
            },
            EmploymentType = _type.SelectedIndex switch
            {
                1 => Codes.EmpRegular,
                2 => Codes.EmpContract,
                3 => Codes.EmpPart,
                4 => Codes.EmpOfficer,
                _ => null,
            },
            Keyword = _keyword.Text,
        };

        _rows = Ui.BusyResult(this, () => Session.Employees.Search(filter));

        _grid.Rows.Clear();
        foreach (var e in _rows)
        {
            var insurance = new List<string>();
            if (e.HealthInsured) insurance.Add("健保");
            if (e.PensionInsured) insurance.Add("厚年");
            if (e.EmploymentInsured) insurance.Add("雇用");

            var i = _grid.Rows.Add(
                e.EmployeeNo, e.FullName, e.FullNameKana, e.DeptName ?? "", e.PositionName ?? "",
                e.EmploymentTypeName, e.StatusName, e.HireDate.ToString("yyyy/MM/dd"),
                $"{e.ServiceYears}年", e.Age?.ToString() ?? "-", e.BasicSalary,
                insurance.Count == 0 ? "なし" : string.Join("・", insurance),
                e.UserLoginId ?? "-");

            _grid.Rows[i].Tag = e.EmployeeId;
            if (!e.IsActive) _grid.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
        }

        var active = _rows.Count(e => e.IsActive);
        _summary.Text = $"{_rows.Count} 名 (在籍 {active} 名) / 基本給合計 {_rows.Where(e => e.IsActive).Sum(e => e.BasicSalary):N0} 円";

        LoadHistory();
    }

    private void LoadHistory()
    {
        _history.Rows.Clear();
        if (Selected() is not { } e) return;

        foreach (var h in Session.Employees.ListHistory(e.EmployeeId))
            _history.Rows.Add(h.EventDate.ToString("yyyy/MM/dd"), h.EventTypeName,
                string.IsNullOrEmpty(h.ChangeText) ? h.Description ?? "" : h.ChangeText);
    }

    private Employee? Selected()
    {
        if (_grid.CurrentRow?.Tag is not int id) return null;
        return _rows.FirstOrDefault(e => e.EmployeeId == id);
    }

    private void Edit()
    {
        if (Selected() is not { } e)
        {
            Ui.Warn(this, "編集する社員を選んでください。");
            return;
        }

        Edit(Session.Employees.Get(e.EmployeeId) ?? e);
    }

    private void Edit(Employee employee)
    {
        if (!EmployeeService.CanEdit(Session.CurrentUser))
        {
            Ui.Warn(this, "社員情報の登録・変更は部門長・経理・役員・システム管理者だけが行えます。");
            return;
        }

        using var form = new EmployeeEditForm(Session, employee);
        if (form.ShowDialog(this) == DialogResult.OK) ReloadData();
    }

    private void AddHistory()
    {
        if (Selected() is not { } e)
        {
            Ui.Warn(this, "対象の社員を選んでください。");
            return;
        }

        using var form = new EmployeeHistoryForm(Session, e);
        if (form.ShowDialog(this) == DialogResult.OK) LoadHistory();
    }

    private void Export()
    {
        using var dialog = new SaveFileDialog
        {
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"社員一覧_{DateTime.Today:yyyyMMdd}.csv",
        };

        if (dialog.ShowDialog(this) != DialogResult.OK) return;

        Ui.ExportGridToCsv(_grid, dialog.FileName);
        Ui.Info(this, "CSV に出力しました。");
    }
}
