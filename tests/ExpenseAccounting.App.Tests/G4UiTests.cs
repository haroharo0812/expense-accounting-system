using System.ComponentModel;
using System.Reflection;
using ExpenseAccounting.App.Forms;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;
using ExpenseAccounting.Tests;

namespace ExpenseAccounting.App.Tests;

/// <summary>
/// G4 (EDI 連携・EB データ取込) の画面。通常の大きさと、メイン画面が最小のときの大きさの両方で開いて撮り、
/// 直した不具合 (並べ替え後に別の行を処理する・狭いときの重なり/はみ出し) を確かめる。
/// </summary>
public class G4UiTests
{
    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static Func<ViewBase> Tab(Func<ViewBase> create, int index) => () =>
    {
        var v = create();
        Field<TabControl>(v, "_tabs").SelectedIndex = index;
        return v;
    };

    /// <summary>EB の見本 (全銀 200 バイト) を取り込んで、明細のある取込を用意する。</summary>
    private static void EnsureEbImport(Session s)
    {
        if (s.EbImport.ListImports().Any(i => i.TotalCount >= 2)) return;
        var format = s.EbImport.GetFormat("ZENGIN200")!;
        var path = Path.Combine(Path.GetTempPath(), "g4ui_" + Guid.NewGuid().ToString("N") + ".txt");
        File.WriteAllLines(path, s.EbImport.BuildSample(format), EbFileReader.ResolveEncoding(format.FileEncoding));
        s.EbImport.Import(s.CurrentUser, path, "ZENGIN200");
    }

    [Fact]
    public void すべての画面を通常と最小の大きさで開く()
    {
        var s = UiHarness.Session("admin");
        EnsureEbImport(s);

        var views = new (string Name, Func<ViewBase> Create)[]
        {
            ("G4_EDI連携", () => new EdiView(s)),
            ("G4_EDI実行ログ", Tab(() => new EdiView(s), 1)),
            ("G4_EB入金取込", () => new EbImportView(s)),
            ("G4_EB入金取込_不明一覧", Tab(() => new EbImportView(s), 1)),
            ("G4_EB入金取込_登録済みの名義", Tab(() => new EbImportView(s), 2)),
            ("G4_EBデータ形式設定", () => new EbFormatView(s)),
        };

        foreach (var (name, create) in views)
        {
            Assert.Empty(UiHarness.OpenView(s, create, name));
            Assert.Empty(UiHarness.OpenView(s, create, name + "_最小", UiHarness.MinViewWidth, UiHarness.MinViewHeight));
        }

        var po = s.Edi.GetInterface("EDI-PO-01")!;
        Assert.Empty(UiHarness.OpenDialog(() => new EdiInterfaceEditForm(s, po, isNew: false), null, "G4_EDI連携の編集"));
        var rc = s.Edi.GetInterface("EDI-RC-01")!;
        Assert.Empty(UiHarness.OpenDialog(() => new EdiInterfaceEditForm(s, rc, isNew: false), null, "G4_EDI連携の編集_固定長"));

        var zengin = s.EbImport.GetFormat("ZENGIN200")!;
        Assert.Empty(UiHarness.OpenDialog(() => new EbFormatEditForm(s, zengin.Clone(), isNew: false), f =>
        {
            // 以前は「説明」と「読み飛ばし」がダイアログの右端からはみ出していた
            foreach (var c in AllControls(f).Where(c => c is TextBox or NumericUpDown or ComboBox or CheckBox))
            {
                var panel = c.Parent!;
                Assert.True(c.Right <= panel.ClientSize.Width, $"{c.GetType().Name} ({c.Text}) が右端からはみ出している : {c.Right} > {panel.ClientSize.Width}");
            }
        }, "G4_取込形式の編集_全銀"));

        var line = s.EbImport.ListUnknown().FirstOrDefault() ?? s.EbImport.ListLines(s.EbImport.ListImports().First().ImportId).First();
        Assert.Empty(UiHarness.OpenDialog(() => new EbCandidateForm(s, line), null, "G4_取引先を選ぶ"));
        Assert.Empty(UiHarness.OpenDialog(() => new EbAccountEditForm(s, null), null, "G4_振込依頼人名の登録"));
    }

    [Fact]
    public void 最小の大きさでも下の帯のボタンと説明が切れない()
    {
        var s = UiHarness.Session("admin");
        EnsureEbImport(s);

        foreach (var (name, create) in new (string, Func<ViewBase>)[]
                 {
                     ("EB入金取込", () => new EbImportView(s)),
                     ("EDI連携", () => new EdiView(s)),
                     ("EDI実行ログ", Tab(() => new EdiView(s), 1)),
                     ("EBデータ形式設定", () => new EbFormatView(s)),
                 })
        {
            UiHarness.OnSta(() =>
            {
                using var host = new Form
                {
                    FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
                    Location = new Point(-4000, 0), ClientSize = new Size(UiHarness.MinViewWidth, UiHarness.MinViewHeight),
                    ShowInTaskbar = false, Font = Ui.FontBase,
                };
                var view = create();
                host.Controls.Add(view);
                host.Show();
                Application.DoEvents();
                view.ReloadData();
                Application.DoEvents();

                // 見えているボタン・説明が、親の枠の中に収まっていること (以前は右端で切れていた)
                foreach (var c in AllControls(view).Where(c => c.Visible && (c is Button || c.Parent is FlowLayoutPanel)))
                {
                    if (!IsShown(c)) continue;
                    var parent = c.Parent!;
                    Assert.True(c.Right <= parent.ClientSize.Width,
                        $"{name} : 「{c.Text}」が右端で切れている ({c.Right} > {parent.ClientSize.Width})");
                }
                host.Close();
            });
        }
    }

    [Fact]
    public void EB取込_見出しで並べ替えても選んだ行の明細を操作する()
    {
        // 以前は行番号で一覧を引いていたため、並べ替えると別の明細 (別の入金) を操作していた
        var s = UiHarness.Session("admin");
        EnsureEbImport(s);

        UiHarness.OnSta(() =>
        {
            using var host = new Form { StartPosition = FormStartPosition.Manual, Location = new Point(-4000, 0), ClientSize = new Size(1440, 860), ShowInTaskbar = false };
            var view = new EbImportView(s);
            host.Controls.Add(view);
            host.Show();
            view.ReloadData();
            Application.DoEvents();

            var lines = Field<DataGridView>(view, "_lines");
            Assert.True(lines.Rows.Count >= 2);
            var select = typeof(EbImportView).GetMethod("SelectedLine", BindingFlags.Instance | BindingFlags.NonPublic)!;

            foreach (var dir in new[] { ListSortDirection.Descending, ListSortDirection.Ascending })
            {
                lines.Sort(lines.Columns["Amount"]!, dir);
                lines.CurrentCell = lines.Rows[0].Cells[0];
                var shown = (decimal)lines.Rows[0].Cells["Amount"].Value!;
                var picked = (EbLine?)select.Invoke(view, new object[] { lines });
                Assert.NotNull(picked);
                Assert.Equal(shown, picked!.Amount);
            }
            host.Close();
        });
    }

    private static IEnumerable<Control> AllControls(Control root)
    {
        foreach (Control c in root.Controls)
        {
            yield return c;
            foreach (var d in AllControls(c)) yield return d;
        }
    }

    /// <summary>選ばれていないタブの中などは見えていないので除く。</summary>
    private static bool IsShown(Control c)
    {
        for (var p = c; p is not null; p = p.Parent)
            if (!p.Visible) return false;
        return true;
    }
}
