using System.Reflection;
using ExpenseAccounting.App.Controls;
using ExpenseAccounting.App.Forms;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Tests;

/// <summary>
/// G8 (BI・予算・管理会計・レイアウト・グループ会社・連結) の画面。
/// 通常の大きさと、メイン画面が最小のときの大きさの両方で開いて撮る (ui-shots\G8_*.png)。
/// </summary>
public class G8UiTests
{
    private static T Field<T>(object o, string name) =>
        (T)o.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(o)!;

    private static readonly (string Name, Func<Session, ViewBase> Create)[] Views =
    {
        ("予算入力", s => new BudgetView(s)),
        ("予実対比", s => new VarianceView(s)),
        ("管理会計", s => new ManagementView(s)),
        ("経営ダッシュボード", s => new BiDashboardView(s)),
        ("分析用データのコピー", s => new BiExportView(s)),
        ("帳票レイアウト設定", s => new ReportLayoutView(s)),
        ("グループ会社", s => new GroupCompanyView(s)),
        ("連結パッケージ", s => new ConsolidationView(s)),
        ("連結精算表", s => new ConsolWorksheetView(s)),
        ("統合BI", s => new GroupBiView(s)),
        ("連結税務", s => new GroupTaxView(s)),
    };

    [Fact]
    public void 全画面を通常の大きさと最小の大きさで開ける()
    {
        var s = UiHarness.Session("admin");
        var errors = new List<string>();
        foreach (var (name, create) in Views)
        {
            errors.AddRange(UiHarness.OpenView(s, () => create(s), "G8_" + name).Select(e => name + " : " + e));
            errors.AddRange(UiHarness.OpenView(s, () => create(s), "G8_最小_" + name,
                UiHarness.MinViewWidth, UiHarness.MinViewHeight).Select(e => name + " (最小) : " + e));
        }
        Assert.Empty(errors);
    }

    [Fact]
    public void ダイアログを開ける()
    {
        var s = UiHarness.Session("admin");
        var budget = s.Budgets.Get(s.Budgets.ListBudgets(s.CurrentFiscalYear).First().BudgetId)!;
        var company = s.Companies.ListCompanies(activeOnly: false)[1];

        Assert.Empty(UiHarness.OpenDialog(() => new BudgetEditForm(s, budget), null, "G8_予算の編集"));
        Assert.Empty(UiHarness.OpenDialog(() => new BudgetCopyForm(s, budget), null, "G8_予算の複製"));
        Assert.Empty(UiHarness.OpenDialog(() => new BiLayoutForm(s), null, "G8_BI表示設定"));
        Assert.Empty(UiHarness.OpenDialog(() => new ReportLayoutForm(s, ReportCatalog.InvoiceList), null, "G8_帳票レイアウト設定_請求一覧"));
        Assert.Empty(UiHarness.OpenDialog(() => new CompanyEditForm(s, company, false), null, "G8_グループ会社の編集"));
        Assert.Empty(UiHarness.OpenDialog(() => new CompanyEditForm(s, new Company { DisplayOrder = 50 }, true), null, "G8_グループ会社の追加"));
        Assert.Empty(UiHarness.OpenDialog(() => new ConsolidationCreateForm(s), null, "G8_連結パッケージの新規作成"));
        Assert.Empty(UiHarness.OpenDialog(() => new ConsolEliminationForm(s, new ConsolElimination()), null, "G8_消去仕訳の追加"));
    }

    [Fact]
    public void 接続を確認のボタンが画面に収まっている()
    {
        var s = UiHarness.Session("admin");
        var company = s.Companies.ListCompanies(activeOnly: false)[1];
        Assert.Empty(UiHarness.OpenDialog(() => new CompanyEditForm(s, company, false), f =>
        {
            var test = f.Controls.OfType<Button>().First(b => b.Text == "接続を確認");
            Assert.True(test.Bottom <= f.ClientSize.Height, $"ボタンの下端 {test.Bottom} > 画面の高さ {f.ClientSize.Height}");
            var ok = f.Controls.OfType<Button>().First(b => b.Text == "保存");
            Assert.True(test.Bottom <= ok.Top, "接続を確認と保存が重なっている");
        }, "G8_グループ会社の編集_ボタン"));
    }

    [Fact]
    public void 全社共通の予算を開いても部門は全社共通のまま保存できる()
    {
        var s = UiHarness.Session("admin");
        var common = s.Budgets.ListBudgets(s.CurrentFiscalYear).FirstOrDefault(b => b.DeptCode == Codes.DeptCommon);
        Assert.NotNull(common);
        var budget = s.Budgets.Get(common!.BudgetId)!;
        var before = budget.TotalAmount;

        Assert.Empty(UiHarness.OpenDialog(() => new BudgetEditForm(s, budget), f =>
        {
            var dept = Field<ComboBox>(f, "_dept");
            Assert.Equal(Codes.DeptCommon, (dept.SelectedItem as Department)?.DeptCode);
            typeof(BudgetEditForm).GetMethod("Save", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(f, null);
        }, "G8_予算の編集_全社共通"));

        var after = s.Budgets.Get(common.BudgetId)!;
        Assert.Equal(Codes.DeptCommon, after.DeptCode);
        Assert.Equal(before, after.TotalAmount);
    }

    [Fact]
    public void グラフの形と長い項目名()
    {
        UiHarness.OnSta(() =>
        {
            var labels = new[] { "4月", "5月", "6月", "7月", "8月", "9月" };
            decimal[] a = { 1_200_000, 1_500_000, 900_000, 2_100_000, 1_800_000, 2_400_000 };
            decimal[] b = { 800_000, 1_100_000, 1_300_000, 1_000_000, -300_000, 1_600_000 };
            foreach (var kind in Enum.GetValues<ChartKind>())
            {
                using var chart = new ChartPanel { Kind = kind, Title = "見本 " + kind, ShowValues = true, Size = new Size(640, 320) };
                chart.SetData(labels,
                    new ChartSeries("売上", ChartPanel.PaletteAt(0), a),
                    new ChartSeries("費用", ChartPanel.PaletteAt(2), b));
                UiHarness.Shoot(chart, "G8_グラフ_" + kind);
            }

            using var hbar = new ChartPanel { Kind = ChartKind.HorizontalBar, ShowValues = true, ValueSuffix = "%", Size = new Size(640, 240) };
            hbar.SetData(new[] { "業務用パッケージエアコン", "ルームエアコン 6畳用", "とても長い名前の商品で欄に入りきらないもの (業務用・大型・寒冷地向け)" },
                new ChartSeries("消化率", ChartPanel.PaletteAt(0), new decimal[] { 35, 62, 80 }));
            UiHarness.Shoot(hbar, "G8_グラフ_横棒_長い名前");
        });
    }
}
