using ExpenseAccounting.App.Forms;

namespace ExpenseAccounting.App.Tests;

/// <summary>
/// G9b (システム管理) の画面を、通常の大きさとメイン画面が最小のときの大きさの両方で開き、
/// ボタンが文字の上に重なったり、右にはみ出したりしていないことを確かめる。
/// </summary>
public class G9bUiTests
{
    private static readonly (string Name, Func<Session, ViewBase> Create)[] Views =
    {
        ("マスタ保守", s => new MasterView(s)),
        ("監査ログ", s => new AuditLogView(s)),
        ("テーブル負荷状況", s => new DbLoadView(s)),
        ("データベース使用状況", s => new DbUsageView(s)),
        ("分散処理モニタ", s => new ClusterMonitorView(s)),
        ("デモデータ切替", s => new DemoDataView(s)),
    };

    /// <summary>画面の中の部品の、画面から見た位置。</summary>
    private static Rectangle BoundsIn(Control root, Control c) =>
        root.RectangleToClient(c.Parent!.RectangleToScreen(c.Bounds));

    private static IEnumerable<Control> All(Control c)
    {
        foreach (Control child in c.Controls)
        {
            yield return child;
            foreach (var x in All(child)) yield return x;
        }
    }

    /// <summary>
    /// ボタン・入力欄が、文字のラベルや他のボタンに重なっていないか、右にはみ出していないか。
    /// 表やグラフの中は見ない。
    /// </summary>
    private static List<string> Overlaps(Control root)
    {
        var problems = new List<string>();
        var parts = All(root)
            .Where(c => c.Visible && c is Button or CheckBox or ComboBox or TextBox or DateTimePicker
                        || (c is Label l && l.Visible && !string.IsNullOrEmpty(l.Text)))
            .Where(c => c.Parent is not DataGridView)
            .Select(c => (Control: c, Bounds: BoundsIn(root, c)))
            .Where(x => x.Bounds.Width > 0 && x.Bounds.Height > 0)
            .ToList();

        foreach (var (c, b) in parts)
        {
            if (c is not Label && b.Right > root.ClientSize.Width)
                problems.Add($"{c.GetType().Name} '{c.Text}' が右にはみ出しています ({b.Right} > {root.ClientSize.Width})");
        }

        for (var i = 0; i < parts.Count; i++)
        for (var j = i + 1; j < parts.Count; j++)
        {
            var (a, ab) = parts[i];
            var (b, bb) = parts[j];
            if (a is Label && b is Label) continue;   // 見出しと説明などラベルどうしは見ない
            if ((a.Parent is TabPage) != (b.Parent is TabPage)) continue;
            if (!ab.IntersectsWith(bb)) continue;
            var inter = Rectangle.Intersect(ab, bb);
            if (inter.Width < 3 || inter.Height < 3) continue;   // 枠が 1〜2 px 触れるのは見ない
            problems.Add($"{a.GetType().Name} '{a.Text}' と {b.GetType().Name} '{b.Text}' が重なっています");
        }
        return problems;
    }

    private static List<string> OpenAndCheck(string name, Func<Session, ViewBase> create, int width, int height)
    {
        var s = UiHarness.Session("admin");
        var problems = new List<string>();
        var errors = UiHarness.OnSta(() =>
        {
            lock (Ui.TestMessages) Ui.TestMessages.Clear();
            using var host = new Form
            {
                FormBorderStyle = FormBorderStyle.None,
                StartPosition = FormStartPosition.Manual,
                Location = new Point(-4000, 0),
                ClientSize = new Size(width, height),
                ShowInTaskbar = false,
                BackColor = Ui.Surface,
                Font = Ui.FontBase,
            };
            var list = new List<string>();
            try
            {
                var view = create(s);
                host.Controls.Add(view);
                host.Show();
                Application.DoEvents();
                view.ReloadData();
                Application.DoEvents();
                problems.AddRange(Overlaps(view));
            }
            catch (Exception ex)
            {
                list.Add("例外: " + ex);
            }
            finally
            {
                host.Close();
            }
            return list;
        });
        errors.AddRange(UiHarness.OpenView(s, () => create(s), $"G9b_{name}_{width}x{height}", width, height));
        return errors.Concat(problems.Select(p => $"{name} ({width}×{height}) : {p}")).ToList();
    }

    [Fact]
    public void 通常の大きさで全画面を開けて重ならない()
    {
        var all = Views.SelectMany(v => OpenAndCheck(v.Name, v.Create, 1440, 860)).ToList();
        Assert.Empty(all);
    }

    [Fact]
    public void 最小の大きさでも全画面を開けて重ならない()
    {
        var all = Views.SelectMany(v => OpenAndCheck(v.Name, v.Create, UiHarness.MinViewWidth, UiHarness.MinViewHeight)).ToList();
        Assert.Empty(all);
    }

    [Fact]
    public void マスタ保守の全タブを開ける()
    {
        var s = UiHarness.Session("admin");
        foreach (var tab in new[] { "利用者", "部門", "勘定科目", "経費費目", "取引先", "税区分", "承認ルート", "申請種別", "機能表示設定", "システム設定" })
        {
            Assert.Empty(UiHarness.OpenView(s, () => { var v = new MasterView(s); v.SelectTab(tab); return v; }, "G9b_マスタ保守_" + tab));
            Assert.Empty(UiHarness.OpenView(s, () => { var v = new MasterView(s); v.SelectTab(tab); return v; }, "G9b_最小_マスタ保守_" + tab,
                UiHarness.MinViewWidth, UiHarness.MinViewHeight));
        }
    }

    [Fact]
    public void 伝票データを消す確認の_チェックが文に重ならず_決めた語で押せる()
    {
        var s = UiHarness.Session("admin");
        var state = s.DemoData.GetState();
        var problems = new List<string>();
        Assert.Empty(UiHarness.OpenDialog(() => new DemoClearForm(state, "削除"), f =>
        {
            var checkBox = All(f).OfType<CheckBox>().Single();
            var message = All(f).OfType<Label>().Single(l => l.Text.StartsWith("伝票データ "));
            if (BoundsIn(f, checkBox).IntersectsWith(BoundsIn(f, message))) problems.Add("チェックが文に重なっています");

            var ok = All(f).OfType<Button>().Single(b => b.Text == "消す");
            var input = All(f).OfType<TextBox>().Single();
            if (ok.Enabled) problems.Add("入力前に [消す] が押せます");
            input.Text = "さくじょ";
            if (ok.Enabled) problems.Add("違う語で [消す] が押せます");
            input.Text = " 削除 ";
            if (!ok.Enabled) problems.Add("決めた語で [消す] が押せません");
            problems.AddRange(Overlaps(f));
        }, "G9b_伝票データを消す"));
        Assert.Empty(problems);
    }

    [Fact]
    public void 監査ログを最小の幅で開くと_検索は2段目に移って押せる()
    {
        var s = UiHarness.Session("admin");
        var found = UiHarness.OnSta(() =>
        {
            using var host = new Form { ClientSize = new Size(UiHarness.MinViewWidth, UiHarness.MinViewHeight), ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual, Location = new Point(-4000, 0) };
            var view = new AuditLogView(s);
            host.Controls.Add(view);
            host.Show();
            Application.DoEvents();
            var search = All(view).OfType<Button>().Single(b => b.Text == "検索");
            var b = BoundsIn(view, search);
            host.Close();
            return b;
        });
        Assert.True(found.Right <= UiHarness.MinViewWidth, $"[検索] が右にはみ出しています ({found.Right})");
        Assert.True(found.Top > 100, "2 段目に移っていません");
    }
}
