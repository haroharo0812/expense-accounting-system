using System.Reflection;
using ExpenseAccounting.App.Forms;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Tests;

/// <summary>
/// G9a 班の画面 (手形・債権管理 / 期日管理・資金繰り / 明細検索 / 導入残高登録 と、その入力画面) を
/// 通常の大きさ (1440×860) と最小 (890×610) の両方で開いて撮る。撮影は ui-shots\G9a_*.png。
/// 明細検索の「勝手に絞り込まれる」不具合の修正は、画面の部品を操作して確かめる。
/// </summary>
public class G9aUiTests
{
    private static T Field<T>(object owner, string name)
        => (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static void Both(Session s, Func<ViewBase> create, string name)
    {
        Assert.Empty(UiHarness.OpenView(s, create, "G9a_" + name));
        Assert.Empty(UiHarness.OpenView(s, create, "G9a_最小_" + name, UiHarness.MinViewWidth, UiHarness.MinViewHeight));
    }

    [Fact]
    public void 手形債権管理と期日管理と明細検索を_通常と最小の大きさで開ける()
    {
        var s = UiHarness.Session("keiri");
        Both(s, () => new NoteView(s), "手形・債権管理");
        Both(s, () => new DueScheduleView(s), "期日管理・資金繰り");
        Both(s, () => new DetailSearchView(s), "明細検索");
    }

    [Fact]
    public void 導入残高登録を_通常と最小の大きさで開ける()
    {
        var s = UiHarness.Session("keiri");
        var id = s.Opening.CreateBatch(s.CurrentUser, 2035, new DateTime(2035, 3, 31), "画面の大きさの確認", null);
        try
        {
            Both(s, () => new OpeningView(s), "導入残高登録");
        }
        finally
        {
            s.Opening.DeleteBatch(s.CurrentUser, id);
        }
    }

    [Fact]
    public void 証書の入力画面は_中身が収まる()
    {
        var s = UiHarness.Session("keiri");
        Assert.Empty(UiHarness.OpenDialog(() => new NoteEditForm(s, Codes.NoteReceivable), null, "G9a_受取の登録"));
        Assert.Empty(UiHarness.OpenDialog(() => new NoteEditForm(s, Codes.NotePayable), null, "G9a_振出の登録"));

        var note = s.Notes.Search(new NoteFilter { NoteKind = Codes.NoteReceivable, OpenOnly = true }).First();
        foreach (var mode in Enum.GetValues<NoteActionForm.Mode>())
        {
            Assert.Empty(UiHarness.OpenDialog(() => new NoteActionForm(s, note, mode), f =>
            {
                /* 備考の欄がカードの中に収まり、ボタンが画面の中にあること */
                var remarks = Field<TextBox>(f, "_remarks");
                var card = remarks.Parent!;
                Assert.True(remarks.Bottom <= card.ClientSize.Height, $"{mode} : 備考がカードからはみ出している");
                Assert.True(card.Bottom < f.ClientSize.Height - 32, $"{mode} : ボタンがカードに重なっている");
            }, "G9a_証書の操作_" + mode));
        }

        Assert.Empty(UiHarness.OpenDialog(() => new NoteEditForm(s, Codes.NoteReceivable), f =>
        {
            /* 充当の合計は表の下にあり、表と重ならない */
            var label = Field<Label>(f, "_pickedTotal");
            var grid = Field<DataGridView>(f, "_targets");
            var gridBottom = f.PointToClient(grid.Parent!.PointToScreen(new Point(0, grid.Parent.Height))).Y;
            Assert.True(label.Top >= gridBottom, "充当の合計が表に重なっている");
        }, "G9a_受取の登録_充当"));
    }

    [Fact]
    public void 明細検索は_利用者が内訳を選んだときだけ探す種類を絞る()
    {
        var s = UiHarness.Session("keiri");
        UiHarness.OnSta(() =>
        {
            lock (Ui.TestMessages) Ui.TestMessages.Clear();
            using var host = new Form
            {
                FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
                Location = new Point(-4000, 0), ClientSize = new Size(1440, 860), ShowInTaskbar = false,
            };
            var view = new DetailSearchView(s);
            host.Controls.Add(view);
            host.Show();
            Application.DoEvents();

            Field<DateTimePicker>(view, "_from").Value = new DateTime(2000, 1, 1);
            Field<DateTimePicker>(view, "_to").Value = new DateTime(2100, 12, 31);
            view.ReloadData();
            view.ReloadData();
            Application.DoEvents();

            /* 検索しただけでは絞らない (直す前は、先頭の種類だけに絞られていた) */
            var sources = Field<CheckedListBox>(view, "_sources");
            for (var i = 0; i < sources.Items.Count; i++) Assert.True(sources.GetItemChecked(i), "検索しただけで探す種類が絞られた");

            /* 内訳で仕訳以外の種類を選ぶと、その種類だけに絞って一覧を出す (直す前は列名のエラーで止まっていた) */
            var breakdown = Field<DataGridView>(view, "_breakdown");
            var rows = Field<List<DetailBreakdownRow>>(view, "_breakdownRows");
            var idx = rows.FindIndex(r => r.SourceType != Codes.SrcJournal);
            Assert.True(idx >= 0, "仕訳以外の明細が無い");
            breakdown.CurrentCell = breakdown.Rows[idx].Cells[0];
            Application.DoEvents();

            for (var i = 0; i < sources.Items.Count; i++)
                Assert.Equal(Codes.DetailSources[i].Value == rows[idx].SourceType, sources.GetItemChecked(i));
            var grid = Field<DataGridView>(view, "_grid");
            Assert.True(grid.Rows.Count > 0);
            Assert.All(grid.Rows.Cast<DataGridViewRow>(), r => Assert.Equal(rows[idx].SourceTypeName, r.Cells["SourceType"].Value));

            UiHarness.Shoot(host, "G9a_明細検索_内訳で絞る");
            lock (Ui.TestMessages)
                Assert.DoesNotContain(Ui.TestMessages, m => m.StartsWith("EXCEPTION|") || m.StartsWith("ERROR|"));
        });
    }
    /// <summary>
    /// 試算表からのドリルダウンは、未転記の仕訳や決算振替を集計と同じ条件で扱い、合計が集計と一致する。
    /// (直す前は未転記の仕訳も明細に出て「集計との差」になっていた)
    /// </summary>
    [Fact]
    public void 試算表のドリルダウンは_未転記の仕訳があっても集計と一致する()
    {
        var s = UiHarness.Session("keiri");

        /* 未転記の仕訳を 1 本置く (試算表は転記済みだけを集計する) */
        var db = new ExpenseAccounting.Core.Data.Database(ExpenseAccounting.Tests.TestDatabases.ConnectionString);
        db.InTransaction((con, tx) =>
        {
            ExpenseAccounting.Core.Services.JournalService.CreateInternal(con, tx, s.CurrentUser, new Journal
            {
                JournalDate = new DateTime(2026, 10, 11),
                JournalType = Codes.JnlNormal,
                Description = "未転記のテスト (画面)",
                Lines =
                {
                    new JournalLine { DrCr = Codes.Debit, AccountCode = "6120", DeptCode = Codes.DeptCommon, Amount = 333m },
                    new JournalLine { DrCr = Codes.Credit, AccountCode = "1120", DeptCode = Codes.DeptCommon, Amount = 333m },
                },
            });
        });

        /* 第 1〜12 期間 (第 13 期間の決算振替を拾わないこと) と、第 1〜13 期間 (含むこと) */
        foreach (var (includeTransfer, toNo) in new[] { (false, 13), (true, 13), (true, 12) })
        {
            UiHarness.OnSta(() =>
            {
                lock (Ui.TestMessages) Ui.TestMessages.Clear();
                using var host = new Form
                {
                    FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
                    Location = new Point(-4000, 0), ClientSize = new Size(1440, 860), ShowInTaskbar = false,
                };
                var view = new TrialBalanceView(s);
                host.Controls.Add(view);
                host.Show();
                Application.DoEvents();
                view.ReloadData();

                var year = Field<ComboBox>(view, "_year");
                year.SelectedIndex = year.Items.Cast<object>().ToList().FindIndex(o => o is FiscalYear { Year: 2026 });
                var from = Field<ComboBox>(view, "_fromPeriod");
                var to = Field<ComboBox>(view, "_toPeriod");
                from.SelectedIndex = 0;
                to.SelectedIndex = to.Items.Cast<object>().ToList().FindIndex(o => o is FiscalPeriod { PeriodNo: var n } && n == toNo);
                Field<CheckBox>(view, "_includeTransfer").Checked = includeTransfer;
                view.ReloadData();
                Application.DoEvents();

                var grid = Field<DataGridView>(view, "_grid");
                var row = grid.Rows.Cast<DataGridViewRow>().First(r => r.Tag as string == "6120");
                grid.CurrentCell = row.Cells[0];

                var create = typeof(TrialBalanceView).GetMethod("CreateDrillDown", BindingFlags.Instance | BindingFlags.NonPublic)!;
                using var drill = (DetailDrillForm)create.Invoke(view, null)!;
                drill.StartPosition = FormStartPosition.Manual;
                drill.Location = new Point(-4000, 0);
                drill.ShowInTaskbar = false;
                drill.Show();
                Application.DoEvents();

                var foot = Field<Label>(drill, "_foot").Text;
                UiHarness.Shoot(drill, $"G9a_試算表ドリルダウン_1から{toNo}期間_" + (includeTransfer ? "決算振替あり" : "決算振替なし"));
                var rows = Field<List<DetailRow>>(drill, "_rows");
                Assert.DoesNotContain(rows, r => r.Description == "未転記のテスト (画面)");
                Assert.Contains("集計と一致", foot);
                drill.Close();
            });
        }
    }
}
