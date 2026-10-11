using ExpenseAccounting.App.Forms;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;
using ExpenseAccounting.Tests;

namespace ExpenseAccounting.App.Tests;

/// <summary>
/// G7 (掲示板・作業依頼・人事・給与・源泉徴収票・人員手配) の画面。
/// 通常の大きさ (1440×860) と最小 (890×610) で全画面を開いて撮り、
/// 直した操作 (宛先・固定手当の表への入力、ダイアログの大きさ) を画面の部品を動かして確かめる。
/// </summary>
public class G7UiTests
{
    private static readonly (string Name, Func<Session, ViewBase> Create)[] Views =
    {
        ("掲示板", s => new BulletinView(s)),
        ("作業依頼", s => new TaskListView(s)),
        ("社員マスタ", s => new EmployeeListView(s)),
        ("給与計算", s => new PayrollView(s)),
        ("源泉徴収票", s => new WithholdingSlipView(s)),
        ("人員手配", s => new AssignmentView(s)),
    };

    [Fact]
    public void 全画面を通常の大きさと最小の大きさで開ける()
    {
        var s = UiHarness.Session("admin");
        var failures = new List<string>();
        foreach (var (name, create) in Views)
        {
            failures.AddRange(UiHarness.OpenView(s, () => create(s), "G7_" + name).Select(e => name + " : " + e));
            failures.AddRange(UiHarness.OpenView(s, () => create(s), "G7_最小_" + name,
                UiHarness.MinViewWidth, UiHarness.MinViewHeight).Select(e => name + " (最小) : " + e));
        }
        Assert.Empty(failures);
    }

    [Fact]
    public void 最小の大きさでボタンと件数の表示が重ならない()
    {
        var s = UiHarness.Session("admin");
        var problems = UiHarness.OnSta(() =>
        {
            var list = new List<string>();
            foreach (var (name, create) in Views)
            {
                using var host = new Form
                {
                    FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
                    Location = new Point(-4000, 0), ClientSize = new Size(UiHarness.MinViewWidth, UiHarness.MinViewHeight),
                    ShowInTaskbar = false,
                };
                var view = create(s);
                host.Controls.Add(view);
                host.Show();
                Application.DoEvents();
                view.ReloadData();
                Application.DoEvents();

                // ボタンの並び (FlowLayoutPanel) と、同じ行の表示欄 (ラベルを持つ Panel) が重なっていないこと
                foreach (var flow in All<FlowLayoutPanel>(view).Where(f => f.Parent is Panel p && p.Dock == DockStyle.Bottom))
                {
                    var bottom = flow.Parent!;
                    foreach (var info in bottom.Controls.OfType<Panel>().Where(p => p != flow && p.Controls.OfType<Label>().Any()))
                    {
                        if (flow.Bounds.IntersectsWith(info.Bounds))
                            list.Add($"{name} : ボタンと表示欄が重なっている ({flow.Bounds} / {info.Bounds})");
                        foreach (var l in info.Controls.OfType<Label>().Where(l => l.Text.Length > 0))
                            if (l.Right > info.ClientSize.Width + 1 && info.Width < bottom.Width - 1)
                                list.Add($"{name} : 表示が切れている ({l.Text})");
                    }
                }
                host.Close();
            }
            return list;
        });
        Assert.Empty(problems);
    }

    /*================================================================
     * 掲示の宛先の表 (以前は ReadOnly で入力できなかった)
     *==============================================================*/

    [Fact]
    public void 掲示の宛先の表に入力して保存できる()
    {
        var s = UiHarness.Session("admin");
        Ui.TestConfirmAnswer = true;
        var title = "G7画面 掲示 " + Guid.NewGuid().ToString("N")[..6];
        var me = s.CurrentUser;

        Assert.Empty(UiHarness.OpenDialog(() => new BulletinEditForm(s, BulletinService.CreateNew()), f =>
        {
            All<TextBox>(f).First(t => t.Width == 520).Text = title;
            All<RichTextBox>(f).First().Text = "宛先の表からの入力の確認";
            var grid = All<DataGridView>(f).First(g => g.Columns.Contains("Type"));
            Assert.False(grid.ReadOnly);
            grid.Rows.Clear();
            TypeIntoNewRow(grid, ("Type", "部門"), ("Key", "部門:D200 工事部"));
            TypeIntoNewRow(grid, ("Type", "個人"), ("Key", $"個人:{me.UserId} {me.UserName}"));
            Assert.Equal("部門:D200 工事部 に所属する人", grid.Rows[0].Cells["Note"].Value);
            Assert.True(grid.Columns["Note"]!.ReadOnly);
            UiHarness.Shoot(f, "G7_掲示の作成_入力後");
            Button(f, "保存").PerformClick();
        }, "G7_掲示の作成"));
        Assert.DoesNotContain(UiHarness.Messages(), m => m.StartsWith("BUSINESS|") || m.StartsWith("WARN|"));

        var db = new Database(TestDatabases.ConnectionString);
        var id = Convert.ToInt32(db.Scalar("SELECT BulletinId FROM dbo.t_bulletin WHERE Title = @T;", ("@T", title)));
        var saved = s.Bulletin.Get(me, id)!;
        Assert.Equal(2, saved.Targets.Count);
        Assert.Contains(saved.Targets, t => t.TargetType == Codes.TargetDept && t.TargetKey == "D200");
        Assert.Contains(saved.Targets, t => t.TargetType == Codes.TargetUser && t.TargetKey == me.UserId.ToString());

        // 既存の掲示にロールを足す
        Assert.Empty(UiHarness.OpenDialog(() => new BulletinEditForm(s, s.Bulletin.Get(me, id)!), f =>
        {
            var grid = All<DataGridView>(f).First(g => g.Columns.Contains("Type"));
            TypeIntoNewRow(grid, ("Type", "ロール"), ("Key", $"ロール:{Codes.RoleAccounting} {Codes.RoleName(Codes.RoleAccounting)}"));
            UiHarness.Shoot(f, "G7_掲示の編集_入力後");
            Button(f, "保存").PerformClick();
        }, "G7_掲示の編集"));
        saved = s.Bulletin.Get(me, id)!;
        Assert.Equal(3, saved.Targets.Count);
        Assert.Contains(saved.Targets, t => t.TargetType == Codes.TargetRole && t.TargetKey == Codes.RoleAccounting);
    }

    /*================================================================
     * 社員の固定手当の表 (以前は ReadOnly で入力できなかった)
     *==============================================================*/

    [Fact]
    public void 社員の固定手当の表に入力して保存できる()
    {
        var s = UiHarness.Session("admin");
        Ui.TestConfirmAnswer = true;
        var no = "G7U" + Guid.NewGuid().ToString("N")[..6].ToUpperInvariant();

        Assert.Empty(UiHarness.OpenDialog(() => new EmployeeEditForm(s, new Employee()), f =>
        {
            var texts = All<TextBox>(f).Where(t => t.Width == 120).ToList();
            texts[0].Text = no;      // 社員番号
            texts[1].Text = "画面";  // 姓
            texts[2].Text = "花子";  // 名
            All<NumericUpDown>(f).First(n => n.Width == 130).Value = 260000m;   // 基本給
            var grid = All<DataGridView>(f).First(g => g.Columns.Contains("Item"));
            Assert.False(grid.ReadOnly);
            TypeIntoNewRow(grid, ("Item", "資格手当"), ("Amount", "12000"));
            UiHarness.Shoot(f, "G7_社員の登録_入力後");
            Button(f, "保存").PerformClick();
        }, "G7_社員の登録"));

        var found = s.Employees.Search(new EmployeeFilter { Keyword = no, Status = null });
        Assert.Single(found);
        var emp = s.Employees.Get(found[0].EmployeeId)!;
        Assert.Single(emp.FixedPays);
        Assert.Equal("QUALIFY", emp.FixedPays[0].PayItemCode);
        Assert.Equal(12000m, emp.FixedPays[0].Amount);

        // 既存の社員 : 金額を直し、手当を足す
        Assert.Empty(UiHarness.OpenDialog(() => new EmployeeEditForm(s, s.Employees.Get(emp.EmployeeId)!), f =>
        {
            var grid = All<DataGridView>(f).First(g => g.Columns.Contains("Item"));
            EditCell(grid, 0, "Amount", "13000");
            TypeIntoNewRow(grid, ("Item", "家族手当"), ("Amount", "8000"));
            UiHarness.Shoot(f, "G7_社員の編集_入力後");
            Button(f, "保存").PerformClick();
        }, "G7_社員の編集"));

        var pays = s.Employees.Get(emp.EmployeeId)!.FixedPays;
        Assert.Equal(2, pays.Count);
        Assert.Contains(pays, p => p.PayItemCode == "QUALIFY" && p.Amount == 13000m);
        Assert.Contains(pays, p => p.PayItemCode == "FAMILY" && p.Amount == 8000m);
    }

    /*================================================================
     * ダイアログの大きさ (以前は最後の行が窓の外に出ていた)
     *==============================================================*/

    [Fact]
    public void ダイアログの最後の行が窓に収まる()
    {
        var s = UiHarness.Session("admin");
        var payroll = s.Payroll.ListPayrolls().First(p => !p.IsFixed);
        var full = s.Payroll.Get(payroll.PayrollId)!;
        if (full.Details.Count == 0) full = s.Payroll.Calculate(s.CurrentUser, full.PayrollId);
        var employee = s.Employees.Search(new EmployeeFilter())[0];

        var checks = new (string Name, Func<Form> Create)[]
        {
            ("G7_対象年月の作成", () => new PayrollCreateForm(s)),
            ("G7_勤怠の入力", () => new PayrollInputForm(s, full, full.Details[0])),
            ("G7_人事異動の登録", () => new EmployeeHistoryForm(s, employee)),
        };

        foreach (var (name, create) in checks)
        {
            var cut = new List<string>();
            Assert.Empty(UiHarness.OpenDialog(create, f =>
            {
                foreach (var c in All<Control>(f).Where(c => c is TextBox or ComboBox or NumericUpDown or DateTimePicker))
                {
                    var r = f.RectangleToClient(c.RectangleToScreen(c.ClientRectangle));
                    if (r.Bottom > f.ClientSize.Height - 56) cut.Add($"{name} : {c.GetType().Name} が窓の外 ({r})");
                    // 入れ物 (カード) の中に収まっていること
                    var card = c.Parent!;
                    if (c.Bottom > card.ClientSize.Height) cut.Add($"{name} : {c.GetType().Name} がカードの外 ({c.Bounds} / {card.ClientSize})");
                }
            }, name));
            Assert.Empty(cut);
        }
    }

    /*================================================================
     * 補助
     *==============================================================*/

    private static IEnumerable<T> All<T>(Control root) where T : Control
    {
        foreach (Control c in root.Controls)
        {
            if (c is T t) yield return t;
            foreach (var x in All<T>(c)) yield return x;
        }
    }

    private static Button Button(Control root, string text) => All<Button>(root).First(b => b.Text == text);

    /// <summary>利用者と同じように、入力用の空行のセルを選んで編集し、確定する。</summary>
    private static void TypeIntoNewRow(DataGridView grid, params (string Column, string Value)[] values)
    {
        var row = grid.NewRowIndex;
        foreach (var (col, value) in values) EditCell(grid, row, col, value);
    }

    private static void EditCell(DataGridView grid, int row, string column, string value)
    {
        grid.CurrentCell = grid.Rows[row].Cells[column];
        Assert.True(grid.BeginEdit(true), $"{column} を編集できない");
        switch (grid.EditingControl)
        {
            case DataGridViewComboBoxEditingControl combo:
                combo.SelectedItem = value;
                Assert.Equal(value, combo.SelectedItem);
                break;
            case TextBox text:
                text.Text = value;
                break;
            default:
                throw new InvalidOperationException("編集用の部品がありません: " + grid.EditingControl?.GetType().Name);
        }
        grid.NotifyCurrentCellDirty(true);
        grid.EndEdit();
        Application.DoEvents();
    }
}
