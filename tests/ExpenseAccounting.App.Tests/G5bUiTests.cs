using ExpenseAccounting.App.Forms;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Tests;

/// <summary>
/// G5b (生産計画・所要量・外注・設備負荷・製造小売) の画面を、通常の大きさとメイン画面が最小のときの大きさで開いて撮り、
/// 窓が狭い・低いときに部品が重ならない・表が潰れないことを、部品の位置で確かめる。
/// </summary>
public class G5bUiTests
{
    private static readonly (string Name, Func<Session, ViewBase> Create)[] Views =
    {
        ("生産計画", s => new ProductionPlanView(s)),
        ("所要量計算", s => new MrpView(s)),
        ("設備負荷", s => new WorkcenterLoadView(s)),
        ("外注加工", s => new SubcontractView(s)),
        ("店舗・店舗在庫", s => new StoreView(s)),
        ("販売計画", s => new SalesPlanView(s)),
        ("店舗売上・消化率", s => new SellThroughView(s)),
    };

    [Fact]
    public void 全画面を通常の大きさと最小の大きさで開ける()
    {
        var s = UiHarness.Session("admin");
        var errors = new List<string>();
        foreach (var (name, create) in Views)
        {
            errors.AddRange(UiHarness.OpenView(s, () => create(s), "G5b_" + name).Select(e => name + " : " + e));
            errors.AddRange(UiHarness.OpenView(s, () => create(s), "G5b_最小_" + name,
                UiHarness.MinViewWidth, UiHarness.MinViewHeight).Select(e => name + " (最小) : " + e));
        }
        Assert.Empty(errors);
    }

    [Fact]
    public void ダイアログをすべて開ける()
    {
        var s = UiHarness.Session("admin");
        var errors = new List<string>();
        void Open(string name, Func<Form> create) =>
            errors.AddRange(UiHarness.OpenDialog(create, null, "G5b_" + name).Select(e => name + " : " + e));

        var plan = s.Production.ListPlans().First();
        Open("生産計画の新規作成", () => new ProductionPlanEditForm(s, new ProductionPlan { DeptCode = s.CurrentUser.DeptCode }));
        Open("生産計画の編集", () => new ProductionPlanEditForm(s, s.Production.GetPlan(plan.PlanId)!));

        var sub = s.Production.SearchSubcontracts(new SubcontractFilter()).First();
        var subFull = s.Production.GetSubcontract(sub.SubcontractId)!;
        Open("外注加工の新規作成", () => new SubcontractEditForm(s, new SubcontractOrder { DeptCode = s.CurrentUser.DeptCode }));
        Open("外注加工の編集", () => new SubcontractEditForm(s, subFull));
        Open("外注加工の受入", () => new SubcontractReceiveForm(subFull));

        Open("店舗の登録", () => new StoreEditForm(s, null));
        Open("店舗の修正", () => new StoreEditForm(s, s.Spa.ListStores().First()));
        foreach (var type in new[] { Codes.SMoveShip, Codes.SMoveTransfer, Codes.SMoveReturn, Codes.SMoveAdjust })
            Open("店舗在庫を動かす_" + type, () => new StoreMoveForm(s, type, null));
        Open("店頭売上の登録", () => new StoreSaleForm(s));

        var salesPlan = s.Spa.ListPlans().First();
        Open("販売計画の作成", () => new SalesPlanEditForm(s, null));
        Open("販売計画の表示", () => new SalesPlanEditForm(s, salesPlan.PlanId));
        Open("生産計画へ展開", () => new SalesPlanReleaseForm(s, s.Spa.GetPlan(salesPlan.PlanId)!));
        Open("製造原価を商品原価へ反映", () => new ProductCostForm(s));

        Assert.Empty(errors);
    }

    /*================================================================
     * 最小の窓での配置
     *==============================================================*/

    /// <summary>画面を指定の大きさで開き、ReloadData の後に部品の位置を調べる。</summary>
    private static List<string> Inspect(Session s, Func<ViewBase> create, string shotName, int width, int height,
        Func<ViewBase, IEnumerable<string>> check)
    {
        return UiHarness.OnSta(() =>
        {
            var problems = new List<string>();
            using var host = new Form
            {
                FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
                Location = new Point(-4000, 0), ClientSize = new Size(width, height), ShowInTaskbar = false,
            };
            var view = create();
            host.Controls.Add(view);
            host.Show();
            Application.DoEvents();
            view.ReloadData();
            Application.DoEvents();
            view.PerformLayout();
            Application.DoEvents();
            problems.AddRange(check(view));
            UiHarness.Shoot(host, shotName);
            host.Close();
            return problems;
        });
    }

    private static IEnumerable<Control> All(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var x in All(c)) yield return x;
        }
    }

    private static Rectangle ScreenBounds(Control c) => c.RectangleToScreen(c.ClientRectangle);

    /// <summary>上のボタン列 (集計の入った FlowLayoutPanel) の部品が、重ならず、画面の幅に収まっているか。</summary>
    private static IEnumerable<string> BarFits(ViewBase view)
    {
        var bar = All(view).OfType<FlowLayoutPanel>()
            .FirstOrDefault(f => f.Controls.OfType<Label>().Any(l => l.Text.Contains("／")));
        if (bar is null) { yield return "集計の入ったボタン列がありません"; yield break; }

        var viewRect = ScreenBounds(view);
        var items = bar.Controls.Cast<Control>().Where(c => c.Visible).ToList();
        foreach (var c in items)
        {
            var r = ScreenBounds(c);
            if (r.Right > viewRect.Right) yield return $"「{c.Text}」が右端からはみ出しています ({r.Right} > {viewRect.Right})";
            if (r.Bottom > ScreenBounds(bar).Bottom) yield return $"「{c.Text}」がボタン列の下にはみ出しています";
        }
        for (var i = 0; i < items.Count; i++)
            for (var j = i + 1; j < items.Count; j++)
                if (ScreenBounds(items[i]).IntersectsWith(ScreenBounds(items[j])))
                    yield return $"「{items[i].Text}」と「{items[j].Text}」が重なっています";
    }

    /// <summary>見えている表がどれも、少なくとも見出し・1 行・横スクロールぶん (およそ 70) の高さと幅を持っているか。</summary>
    private static IEnumerable<string> GridsVisible(ViewBase view, int minHeight = 70, int minWidth = 250)
    {
        foreach (var g in All(view).OfType<DataGridView>().Where(g => g.Visible))
        {
            if (g.Height < minHeight) yield return $"表 ({g.Columns[0].HeaderText}…) の高さが {g.Height} しかありません";
            if (g.Width < minWidth) yield return $"表 ({g.Columns[0].HeaderText}…) の幅が {g.Width} しかありません";
        }
    }

    [Fact]
    public void 最小の窓でも_ボタン列と集計が重ならず_表が潰れない()
    {
        var s = UiHarness.Session("admin");
        var w = UiHarness.MinViewWidth;
        var h = UiHarness.MinViewHeight;
        var problems = new List<string>();

        foreach (var (name, create) in Views)
        {
            problems.AddRange(Inspect(s, () => create(s), "G5b_配置確認_最小_" + name, w, h, v =>
            {
                var list = GridsVisible(v).ToList();
                if (v is StoreView or SalesPlanView or SellThroughView) list.AddRange(BarFits(v));
                return list;
            }).Select(p => name + " : " + p));

            // 広い窓では今までと同じ幅・高さ (配分を変えていない) こと
            problems.AddRange(Inspect(s, () => create(s), "G5b_配置確認_通常_" + name, 1440, 860, v =>
            {
                var list = new List<string>();
                if (v is StoreView or SalesPlanView or SellThroughView) list.AddRange(BarFits(v));
                var cards = All(v).OfType<Panel>().ToList();
                if (v is ProductionPlanView && !cards.Any(c => c.Dock == DockStyle.Left && c.Width == 920))
                    list.Add("一覧の幅が 920 ではありません");
                if (v is WorkcenterLoadView && !cards.Any(c => c.Dock == DockStyle.Left && c.Width == 800))
                    list.Add("合計の幅が 800 ではありません");
                if (v is WorkcenterLoadView && !cards.Any(c => c.Dock == DockStyle.Bottom && c.Height == 280))
                    list.Add("グラフの高さが 280 ではありません");
                if (v is StoreView && !cards.Any(c => c.Dock == DockStyle.Top && c.Height == 230))
                    list.Add("店舗の一覧の高さが 230 ではありません");
                return list;
            }).Select(p => name + " (通常) : " + p));
        }

        Assert.Empty(problems);
    }

    [Fact]
    public void 最小の窓では_左の一覧が縮んで右の明細が見える()
    {
        var s = UiHarness.Session("admin");
        var problems = Inspect(s, () => new ProductionPlanView(s), "G5b_配置確認_生産計画_左右", UiHarness.MinViewWidth, UiHarness.MinViewHeight, v =>
        {
            var left = All(v).OfType<Panel>().First(c => c.Dock == DockStyle.Left);
            var right = All(v).OfType<Panel>().First(c => c.Dock == DockStyle.Fill && c.Parent == v);
            var list = new List<string>();
            if (left.Width >= 920) list.Add($"一覧が縮んでいません ({left.Width})");
            if (right.Width < 300) list.Add($"明細の幅が {right.Width} しかありません");
            if (left.Right > right.Left) list.Add("一覧と明細が重なっています");
            return list;
        });
        Assert.Empty(problems);
    }
}
