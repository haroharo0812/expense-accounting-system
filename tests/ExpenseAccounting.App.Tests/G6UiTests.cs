using System.Reflection;
using ExpenseAccounting.App.Forms;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Tests;

/// <summary>
/// G6 (工事: 案件・実行予算・労務・進捗・原価・積算・経審・注文請書) の画面を、
/// 通常の大きさと最小の大きさで開いて撮る。あわせて、直した不具合
/// (JV の表に入力できない・積算の複合単価コードが落ちる・実行予算の「閉じる」が隠れる) を画面の部品から確かめる。
/// 撮影は ui-shots\G6_*.png。
/// </summary>
public class G6UiTests
{
    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(owner)!;

    private static object? Call(object owner, string name, params object?[] args) =>
        owner.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(owner, args);

    private static void OpenBoth(Session s, Func<ViewBase> create, string name)
    {
        Assert.Empty(UiHarness.OpenView(s, create, "G6_" + name));
        Assert.Empty(UiHarness.OpenView(s, create, "G6_最小_" + name, UiHarness.MinViewWidth, UiHarness.MinViewHeight));
    }

    private static void AssertNoFailure()
    {
        var bad = UiHarness.Messages().Where(m => m.StartsWith("BUSINESS|") || m.StartsWith("EXCEPTION|") || m.StartsWith("WARN|")).ToList();
        Assert.Empty(bad);
    }

    [Fact]
    public void 担当の全画面を通常と最小の大きさで開ける()
    {
        var s = UiHarness.Session("admin");
        OpenBoth(s, () => new ProjectListView(s), "工事マスタ");
        OpenBoth(s, () => new ProjectCostView(s), "工事原価管理");
        OpenBoth(s, () => new ProjectLaborView(s), "工数入力");
        OpenBoth(s, () => new ProjectProgressView(s), "出来高査定");
        OpenBoth(s, () => new EstimateListView(s), "積算");
        OpenBoth(s, () => new KeishinView(s), "経営事項審査");
        OpenBoth(s, () => new AcceptanceView(s), "発注書・請書");
    }

    [Fact]
    public void 最小の大きさでも下段のボタンと集計が重ならない()
    {
        var s = UiHarness.Session("admin");
        UiHarness.OnSta(() =>
        {
            foreach (var (view, name) in new (ViewBase, string)[]
            {
                (new ProjectListView(s), "工事マスタ"), (new ProjectCostView(s), "工事原価管理"),
                (new ProjectLaborView(s), "工数入力"), (new ProjectProgressView(s), "出来高査定"),
            })
            {
                using var host = new Form
                {
                    FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
                    Location = new Point(-4000, 0), ClientSize = new Size(UiHarness.MinViewWidth, UiHarness.MinViewHeight),
                    ShowInTaskbar = false,
                };
                host.Controls.Add(view);
                host.Show();
                Application.DoEvents();
                view.ReloadData();
                Application.DoEvents();

                // 下段 (Dock = Bottom) の中の、ボタンの並び (FlowLayoutPanel) と集計の入れ物 (Panel) が重ならないこと
                foreach (var bottom in view.Controls.OfType<Panel>().Where(p => p.Dock == DockStyle.Bottom))
                {
                    var flow = bottom.Controls.OfType<FlowLayoutPanel>().FirstOrDefault();
                    var right = bottom.Controls.OfType<Panel>().FirstOrDefault(p => p is not FlowLayoutPanel);
                    if (flow is null || right is null) continue;
                    Assert.False(flow.Bounds.IntersectsWith(right.Bounds), $"{name} : ボタンと集計が重なっています");
                    Assert.True(flow.Right <= bottom.ClientSize.Width, $"{name} : ボタンが下段からはみ出しています");
                }
                host.Close();
            }
        });
    }

    [Fact]
    public void 工事の編集画面でJVの構成員を入力して保存できる()
    {
        var s = UiHarness.Session("admin");
        Ui.TestConfirmAnswer = true;
        var jv = s.Projects.GetByCode("K2026-004")!;
        var before = s.Projects.Get(jv.ProjectId)!;

        Assert.Empty(UiHarness.OpenDialog(() => new ProjectEditForm(s, s.Projects.Get(jv.ProjectId)!, isNew: false), f =>
        {
            var grid = Field<DataGridView>(f, "_jvGrid");
            // 以前は Ui.Grid() の ReadOnly = true のままで入力できなかった
            Assert.False(grid.ReadOnly);
            Assert.True(grid.AllowUserToAddRows);
            Assert.True(grid.Rows[grid.Rows.Count - 1].IsNewRow);

            grid.Rows[0].Cells["Remarks"].Value = "画面で入力";
            UiHarness.Shoot(f, "G6_工事の編集_JV入力");
            Call(f, "Save");
        }, "G6_工事の編集_JV入力"));
        AssertNoFailure();

        var after = s.Projects.Get(jv.ProjectId)!;
        Assert.Equal(before.JvMembers.Count, after.JvMembers.Count);
        Assert.Contains(after.JvMembers, m => m.Remarks == "画面で入力");
    }

    [Fact]
    public void 積算の編集画面から保存しても複合単価コードが残る()
    {
        var s = UiHarness.Session("admin");
        var c = s.Estimates.ListComposites(withLines: true).First();
        var e = new Estimate { Title = "G6 画面テスト積算", DeptCode = s.CurrentUser.DeptCode, TaxCode = "T10" };
        e.Lines.Add(s.Estimates.ExpandComposite(c, 3m));
        var id = s.Estimates.Save(s.CurrentUser, e);

        Assert.Empty(UiHarness.OpenDialog(() => new EstimateEditForm(s, s.Estimates.Get(id)!), f =>
        {
            // 「保存」「キャンセル」が下段の中に見えていること (以前は画面の外へ押し出されていた)
            var bottom = f.Controls.OfType<Panel>().First(x => x.Dock == DockStyle.Bottom);
            foreach (var b in bottom.Controls.OfType<Button>().Where(b => b.Text is "保存" or "キャンセル"))
                Assert.True(b.Right <= bottom.ClientSize.Width && b.Left >= 0, $"{b.Text} が下段の外にあります ({b.Bounds})");
            Field<TextBox>(f, "_title").Text = "G6 画面テスト積算 (画面で保存)";
            UiHarness.Shoot(f, "G6_積算の編集_保存");
            Call(f, "Save");
        }, "G6_積算の編集_保存"));
        AssertNoFailure();

        var saved = s.Estimates.Get(id)!;
        Assert.Equal("G6 画面テスト積算 (画面で保存)", saved.Title);
        Assert.Equal(c.CompositeCode, saved.Lines[0].CompositeCode);   // 以前は画面から保存すると落ちていた
    }

    [Fact]
    public void 実行予算の画面で閉じるボタンが合計に隠れない()
    {
        var s = UiHarness.Session("admin");
        var p = s.Projects.GetByCode("K2026-001")!;
        Assert.Empty(UiHarness.OpenDialog(() => new ProjectBudgetForm(s, p.ProjectId), f =>
        {
            var bottom = f.Controls.OfType<Panel>().First(x => x.Dock == DockStyle.Bottom);
            var flow = bottom.Controls.OfType<FlowLayoutPanel>().First();
            var right = bottom.Controls.OfType<Panel>().First(x => x is not FlowLayoutPanel);
            Assert.False(flow.Bounds.IntersectsWith(right.Bounds));
            var close = flow.Controls.OfType<Button>().Last();
            Assert.Equal("閉じる", close.Text);
            Assert.True(close.Visible && flow.Right <= bottom.ClientSize.Width);
        }, "G6_実行予算"));
    }

    [Fact]
    public void 工事のダイアログを開ける()
    {
        var s = UiHarness.Session("admin");
        Assert.Empty(UiHarness.OpenDialog(() => new ProjectEditForm(s, s.Projects.CreateNew(s.CurrentUser), isNew: true), null, "G6_工事の登録"));
        var p2 = s.Projects.Get(s.Projects.GetByCode("K2026-002")!.ProjectId, withJv: false)!;
        var progress = s.ProjectBudget.CreateProgress(p2.ProjectId, DateTime.Today.ToString("yyyyMM"));
        Assert.Empty(UiHarness.OpenDialog(() => new ProgressEditForm(s, p2, progress), null, "G6_出来高査定_入力"));
        var est = s.Estimates.Search(new EstimateFilter()).First();
        Assert.Empty(UiHarness.OpenDialog(() => new EstimateEditForm(s, s.Estimates.Get(est.EstimateId)!), null, "G6_積算の編集_既存"));
        Assert.Empty(UiHarness.OpenDialog(() => new UnitPricePickerForm(s), null, "G6_単価マスタ"));
        Assert.Empty(UiHarness.OpenDialog(() => new CompositePickerForm(s), null, "G6_複合単価"));
        Assert.Empty(UiHarness.OpenDialog(() => new KeishinCreateForm(2026), null, "G6_経審の新規作成"));
        Assert.Empty(UiHarness.OpenDialog(() => new EngineerEditForm(s, s.Keishin.ListEngineers().First()), null, "G6_技術職員の編集"));
        var waiting = s.Acceptance.Search(new AcceptanceFilter()).First(a => a.Status == Codes.AccWaiting);
        Assert.Empty(UiHarness.OpenDialog(() => new AcceptanceReceiveForm(waiting), null, "G6_請書の受領"));
        Assert.Empty(UiHarness.OpenDialog(() => new AcceptanceIssueForm("PO-202609-0004", "テスト外注", 550_000m), null, "G6_発注書の発行"));
    }
}
