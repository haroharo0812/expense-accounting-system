using System.Reflection;
using ExpenseAccounting.App.Forms;
using ExpenseAccounting.App.Printing;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Tests;

/// <summary>
/// G2 (レポート・決算・税務・帳票出力) の画面を、通常の大きさと最小の大きさで開いて撮る。
/// あわせて、直した不具合 (帳票の合計の二重・副題の「年度」の二重) を画面の部品から確かめる。
/// 撮影は ui-shots\G2_*.png。
/// </summary>
public class G2UiTests
{
    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(owner)!;

    private static object? Call(object owner, string name, params object?[] args) =>
        owner.GetType().GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(owner, args);

    private static void OpenBoth(Session s, Func<ViewBase> create, string name)
    {
        Assert.Empty(UiHarness.OpenView(s, create, "G2_" + name));
        Assert.Empty(UiHarness.OpenView(s, create, "G2_最小_" + name, UiHarness.MinViewWidth, UiHarness.MinViewHeight));
    }

    private static Func<ViewBase> WithTab<T>(Func<T> create, int tab) where T : ViewBase => () =>
    {
        var v = create();
        Field<TabControl>(v, "_tabs").SelectedIndex = tab;
        return v;
    };

    [Fact]
    public void 担当の全画面を通常と最小の大きさで開ける()
    {
        var s = UiHarness.Session("admin");
        OpenBoth(s, () => new DashboardView(s), "ダッシュボード");
        OpenBoth(s, () => new TrialBalanceView(s), "合計残高試算表");
        OpenBoth(s, () => new LedgerView(s), "総勘定元帳");
        OpenBoth(s, () => new StatementView(s), "損益計算書");
        OpenBoth(s, WithTab(() => new StatementView(s), 1), "貸借対照表");
        OpenBoth(s, () => new ExpenseSummaryView(s), "経費集計");
        for (var i = 0; i < 3; i++)
        {
            OpenBoth(s, WithTab(() => new ClosingView(s), i), "締め_" + i);
            OpenBoth(s, WithTab(() => new TaxReturnView(s), i), "税務申告_" + i);
        }
        var y = UiHarness.Session("yamada");
        OpenBoth(y, () => new DashboardView(y), "ダッシュボード_yamada");
    }

    [Fact]
    public void 明細ドリルダウンと印刷プレビューを開ける()
    {
        var s = UiHarness.Session("admin");
        var filter = new DetailFilter { FiscalYear = s.CurrentFiscalYear, FromPeriod = 1, ToPeriod = 13, AccountCode = "1110" };
        Assert.Empty(UiHarness.OpenDialog(() => new DetailDrillForm(s, filter, "1110 現金"), null, "G2_明細ドリルダウン"));

        UiHarness.OnSta(() =>
        {
            using var host = new Form { ClientSize = new Size(1440, 860), Location = new Point(-4000, 0), StartPosition = FormStartPosition.Manual, ShowInTaskbar = false };
            var v = new TrialBalanceView(s);
            host.Controls.Add(v);
            host.Show();
            v.ReloadData();
            var grid = Field<DataGridView>(v, "_grid");
            var layout = ReportCatalog.DefaultLayout(ReportCatalog.TrialBalance);
            var table = ReportOutput.BuildTable(grid, layout, "合計残高試算表", "テスト");

            // 印刷プレビューと同じ方法 (PreviewPrintController) でページを画像にして撮る
            using var doc = new ReportPrinter(table, layout, s.CompanyName).CreateDocument();
            var preview = new System.Drawing.Printing.PreviewPrintController();
            doc.PrintController = preview;
            doc.Print();
            var pages = preview.GetPreviewPageInfo();
            Assert.True(pages.Length >= 1);
            for (var i = 0; i < pages.Length; i++)
            {
                using var bmp = new Bitmap(pages[i].PhysicalSize.Width * 96 / 100, pages[i].PhysicalSize.Height * 96 / 100);
                using (var g = Graphics.FromImage(bmp))
                {
                    g.Clear(Color.White);
                    g.DrawImage(pages[i].Image, 0, 0, bmp.Width, bmp.Height);
                }
                bmp.Save(Path.Combine(UiHarness.ShotsDir, $"G2_印刷ページ{i + 1}.png"), System.Drawing.Imaging.ImageFormat.Png);
                pages[i].Image.Dispose();
            }
        });
    }

    [Fact]
    public void 試算表の合計行は帳票の明細に入れず合計は画面と一致する()
    {
        var s = UiHarness.Session("admin");
        UiHarness.OnSta(() =>
        {
            using var host = new Form { ClientSize = new Size(1440, 860), Location = new Point(-4000, 0), StartPosition = FormStartPosition.Manual, ShowInTaskbar = false };
            var v = new TrialBalanceView(s);
            host.Controls.Add(v);
            host.Show();
            v.ReloadData();

            var grid = Field<DataGridView>(v, "_grid");
            var last = grid.Rows[grid.Rows.Count - 1];
            Assert.Equal("合計", last.Cells["AccountName"].Value);

            var layout = ReportCatalog.DefaultLayout(ReportCatalog.TrialBalance);
            Assert.True(layout.ShowTotalRow);
            var table = ReportOutput.BuildTable(grid, layout, "合計残高試算表", null);

            // 画面の合計行は明細に入れない (帳票の合計行で二重に足さない)
            Assert.Equal(grid.Rows.Count - 1, table.Rows.Count);
            var total = table.BuildTotalRow()!;
            var idx = table.Columns.FindIndex(c => c.ColumnKey == "BalanceDebit");
            Assert.True(idx >= 0);
            Assert.Equal((decimal)last.Cells["BalanceDebit"].Value!, (decimal)total[idx]!);

            // 合計行を出さない設定なら、画面の合計行はそのまま載せる
            layout.ShowTotalRow = false;
            Assert.Equal(grid.Rows.Count, ReportOutput.BuildTable(grid, layout, "合計残高試算表", null).Rows.Count);

            // 副題の年度は「2026 年度」 (年度の表示に「年度」を重ねない)
            var note = (string)Call(v, "FilterNote")!;
            Assert.StartsWith($"{s.CurrentFiscalYear} 年度　", note);
            Assert.DoesNotContain("年度 (", note);
        });
    }

    [Fact]
    public void 元帳と財務諸表の副題も年度を重ねない()
    {
        var s = UiHarness.Session("admin");
        UiHarness.OnSta(() =>
        {
            using var host = new Form { ClientSize = new Size(1440, 860), Location = new Point(-4000, 0), StartPosition = FormStartPosition.Manual, ShowInTaskbar = false };
            var ledger = new LedgerView(s);
            var st = new StatementView(s);
            host.Controls.Add(ledger);
            host.Show();
            ledger.ReloadData();
            var note = (string)Call(ledger, "FilterNote")!;
            Assert.Contains($"　{s.CurrentFiscalYear} 年度　", note);
            Assert.DoesNotContain("年度 (", note);

            host.Controls.Clear();
            host.Controls.Add(st);
            st.ReloadData();
            note = (string)Call(st, "FilterNote")!;
            Assert.StartsWith($"{s.CurrentFiscalYear} 年度　", note);
        });
    }
}
