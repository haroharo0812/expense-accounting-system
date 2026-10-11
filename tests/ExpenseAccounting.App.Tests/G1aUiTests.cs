using System.Reflection;
using ExpenseAccounting.App.Controls;
using ExpenseAccounting.App.Forms;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Tests;

/// <summary>
/// G1a (経費・申請・承認) の画面を、通常の大きさと最小の大きさで開いて撮影し、直した操作を確かめる。
/// </summary>
public class G1aUiTests
{
    private static readonly string Store = Path.Combine(Path.GetTempPath(), "g1a_cs_ui_" + Guid.NewGuid().ToString("N"));

    private static Session S(string loginId)
    {
        var s = UiHarness.Session(loginId);
        Directory.CreateDirectory(Store);
        s.Settings.ReceiptFolder = Store;
        return s;
    }

    private static object? Call(object target, string method, params object?[] args)
        => target.GetType().GetMethod(method, BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!
            .Invoke(target, args);

    private static T Field<T>(object target, string name)
        => (T)target.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(target)!;

    private static int NewExpense(Session s, string title)
    {
        var u = s.CurrentUser;
        return s.Expense.Save(u, new ExpenseRequest
        {
            ApplicantUserId = u.UserId, DeptCode = u.DeptCode, RequestDate = DateTime.Today, Title = title,
            Lines =
            {
                new ExpenseLine
                {
                    ExpenseDate = DateTime.Today.AddDays(-3), CategoryCode = "E220", AccountCode = "6250", DeptCode = u.DeptCode,
                    Description = "テスト用 消耗品", Amount = 3300m, TaxCode = "T10", HasReceipt = true,
                    HasInvoiceReg = false,
                },
            },
        });
    }

    private static int NewRingi(Session s, string title)
    {
        var u = s.CurrentUser;
        return s.General.Save(u, new GeneralRequest
        {
            RequestTypeCode = "RINGI", ApplicantUserId = u.UserId, DeptCode = u.DeptCode, RequestDate = DateTime.Today,
            Title = title, Amount = 10_000m, Body = "テスト用の稟議です。",
            Values = { [1] = "業務効率化のため", [2] = DateTime.Today.AddDays(10).ToString("yyyy/MM/dd") },
        });
    }

    private static List<string> BusinessErrors()
        => UiHarness.Messages().Where(m => m.StartsWith("BUSINESS|") || m.StartsWith("EXCEPTION|")).ToList();

    /*================================================================
     * 一覧 (通常と最小)
     *==============================================================*/

    [Fact]
    public void 一覧画面を通常と最小の大きさで開く()
    {
        var s = S("yamada");
        NewExpense(s, "G1a UI 一覧");
        NewRingi(s, "G1a UI 一覧");
        var w = UiHarness.MinViewWidth;
        var h = UiHarness.MinViewHeight;
        Assert.Empty(UiHarness.OpenView(s, () => new ExpenseListView(s), "G1a_経費申請一覧"));
        Assert.Empty(UiHarness.OpenView(s, () => new ExpenseListView(s), "G1a_最小_経費申請一覧", w, h));
        Assert.Empty(UiHarness.OpenView(s, () => new GeneralRequestListView(s), "G1a_申請一覧"));
        Assert.Empty(UiHarness.OpenView(s, () => new GeneralRequestListView(s), "G1a_最小_申請一覧", w, h));

        var s2 = S("suzuki");
        Assert.Empty(UiHarness.OpenView(s2, () => new ApprovalInboxView(s2), "G1a_承認待ち"));
        Assert.Empty(UiHarness.OpenView(s2, () => new ApprovalInboxView(s2), "G1a_最小_承認待ち", w, h));
    }

    [Fact]
    public void 最小幅では検索条件とボタン列が折り返して画面に収まる()
    {
        var s = S("yamada");
        var outside = UiHarness.OnSta(() =>
        {
            using var host = new Form { ClientSize = new Size(UiHarness.MinViewWidth, UiHarness.MinViewHeight), ShowInTaskbar = false,
                StartPosition = FormStartPosition.Manual, Location = new Point(-4000, 0) };
            var view = new ExpenseListView(s);
            host.Controls.Add(view);
            host.Show();
            Application.DoEvents();
            var list = new List<string>();
            void Walk(Control c)
            {
                foreach (Control child in c.Controls)
                {
                    if (child is Button or ComboBox or DateTimePicker or TextBox)
                    {
                        var r = view.RectangleToClient(child.RectangleToScreen(child.ClientRectangle));
                        if (r.Right > view.ClientSize.Width) list.Add($"{child.GetType().Name} {child.Text} : right {r.Right}");
                    }
                    Walk(child);
                }
            }
            Walk(view);
            host.Close();
            return list;
        });
        Assert.Empty(outside);
    }

    /*================================================================
     * 経費申請
     *==============================================================*/

    [Fact]
    public void 経費申請の作成と編集と明細の画面()
    {
        var s = S("yamada");
        var u = s.CurrentUser;

        var draft = new ExpenseRequest { ApplicantUserId = u.UserId, DeptCode = u.DeptCode, RequestDate = DateTime.Today };
        Assert.Empty(UiHarness.OpenDialog(() => new ExpenseEditForm(s, draft), null, "G1a_経費申請の作成"));

        // 既存の申請 (仮払で 3 行の合計欄・インボイスなしの警告)
        var id = NewExpense(s, "G1a UI 編集");
        var req = s.Expense.Get(id)!;
        req.PaymentMethod = Codes.PayAdvance;
        req.AdvanceAmount = 10_000m;
        string totals = "";
        Assert.Empty(UiHarness.OpenDialog(() => new ExpenseEditForm(s, req), f =>
        {
            totals = Field<Label>(f, "_totals").Text;
            Assert.Equal(76, Field<Label>(f, "_totals").Height);
        }, "G1a_経費申請の編集_仮払"));
        Assert.Contains("費用計上額", totals.Split("\r\n")[0]);
        Assert.Contains("仮払 10,000 円 → 返金 6,700 円", totals);

        Assert.Empty(UiHarness.OpenDialog(() => new ExpenseEditForm(s, s.Expense.Get(id)!),
            f => { f.Size = f.MinimumSize; }, "G1a_最小_経費申請の編集"));

        // 下書き保存 (画面の保存ボタンの処理)
        var form2Id = 0;
        Assert.Empty(UiHarness.OpenDialog(() => new ExpenseEditForm(s, s.Expense.Get(id)!), f =>
        {
            Field<TextBox>(f, "_title").Text = "G1a UI 編集 (保存)";
            Call(f, "Save", false);
            form2Id = id;
        }, "G1a_経費申請の編集_保存"));
        Assert.Empty(BusinessErrors());
        Assert.Equal("G1a UI 編集 (保存)", s.Expense.Get(form2Id)!.Title);

        // 明細の入力 : 「領収書あり」を切り替えると注意書きが変わる
        var line = new ExpenseLine { ExpenseDate = DateTime.Today, DeptCode = u.DeptCode };
        string before = "", after = "";
        Assert.Empty(UiHarness.OpenDialog(() => new ExpenseLineForm(s, line, u.DeptCode), f =>
        {
            var category = Field<ComboBox>(f, "_category");
            category.SelectedItem = category.Items.Cast<object>().OfType<ExpenseCategory>().First(c => c.CategoryCode == "E220");   // 消耗品 : 0 円超で領収書必須
            Field<CheckBox>(f, "_hasInvoice").Checked = true;
            Field<NumericUpDown>(f, "_amount").Value = 11_000m;
            Field<CheckBox>(f, "_hasReceipt").Checked = false;
            before = Field<Label>(f, "_hint").Text;
            Field<CheckBox>(f, "_hasReceipt").Checked = true;
            after = Field<Label>(f, "_hint").Text;
        }, "G1a_経費明細の追加"));
        Assert.Contains("領収書が必要です", before);
        Assert.DoesNotContain("領収書が必要です", after);   // 修正前は更新されず残っていた
    }

    [Fact]
    public void 経費申請の詳細画面を通常と最小の大きさで開く()
    {
        var s = S("yamada");
        var id = NewExpense(s, "G1a UI 詳細");
        s.Expense.Submit(s.CurrentUser, id);
        var s2 = S("suzuki");
        Assert.Empty(UiHarness.OpenDialog(() => new ExpenseDetailForm(s2, id), null, "G1a_経費申請の詳細"));
        Assert.Empty(UiHarness.OpenDialog(() => new ExpenseDetailForm(s2, id), f => { f.Size = f.MinimumSize; }, "G1a_最小_経費申請の詳細"));
    }

    /*================================================================
     * 稟議など
     *==============================================================*/

    [Fact]
    public void 汎用申請の画面を通常と最小の大きさで開く()
    {
        var s = S("yamada");
        Assert.Empty(UiHarness.OpenDialog(() => new RequestTypePickerForm(s), null, "G1a_申請種別の選択"));

        var type = s.General.GetType("RINGI")!;
        var id = NewRingi(s, "G1a UI 稟議");
        Assert.Empty(UiHarness.OpenDialog(() => new GeneralRequestEditForm(s, s.General.Get(id)!, type), null, "G1a_稟議の編集"));
        Assert.Empty(UiHarness.OpenDialog(() => new GeneralRequestEditForm(s, s.General.Get(id)!, type),
            f => { f.Size = f.MinimumSize; }, "G1a_最小_稟議の編集"));
        foreach (var code in new[] { "LEAVE", "TRIP", "PURCHASE", "CONTRACT" })
        {
            var t = s.General.GetType(code)!;
            var r = new GeneralRequest { RequestTypeCode = code, TypeName = t.TypeName, ApplicantUserId = s.CurrentUser.UserId,
                DeptCode = s.CurrentUser.DeptCode, RequestDate = DateTime.Today };
            Assert.Empty(UiHarness.OpenDialog(() => new GeneralRequestEditForm(s, r, t), null, "G1a_汎用申請の作成_" + code));
        }

        s.General.Submit(s.CurrentUser, id);
        var s2 = S("suzuki");
        Assert.Empty(UiHarness.OpenDialog(() => new GeneralRequestDetailForm(s2, id), null, "G1a_汎用申請の詳細"));
        Assert.Empty(UiHarness.OpenDialog(() => new GeneralRequestDetailForm(s2, id), f => { f.Size = f.MinimumSize; }, "G1a_最小_汎用申請の詳細"));
    }

    /*================================================================
     * 証憑
     *==============================================================*/

    [Fact]
    public void 証憑の一覧を小さな枠に入れても一覧が見え_選んだ行でボタンが切り替わる()
    {
        var s = S("keiri");
        var y = S("yamada");
        var id = NewExpense(y, "G1a UI 証憑");
        Directory.CreateDirectory(Store);
        var f1 = Path.Combine(Store, "one.pdf");
        Directory.CreateDirectory(Path.Combine(Store, "src2"));
        var f2 = Path.Combine(Store, "src2", "two.pdf");
        File.WriteAllText(f1, "one");
        File.WriteAllText(f2, "two");
        var e1 = s.Evidence.Register(y.CurrentUser, EvidenceSource.ExpenseRequest, id, null, f1);
        s.Evidence.Register(y.CurrentUser, EvidenceSource.ExpenseRequest, id, null, f2, EvidenceStorage.Link);
        s.Evidence.LockFolder(s.CurrentUser, e1.EvidenceId);
        try
        {
            bool compact = false, bigCompact = true;
            int gridHeight = 0;
            Assert.Empty(UiHarness.OpenDialog(() =>
            {
                var f = new Form { ClientSize = new Size(460, 200), Text = "小さな枠" };
                var card = Ui.Card("証憑");
                card.Dock = DockStyle.Top;
                card.Height = 132;
                var p = new EvidencePanel(s, EvidenceSource.ExpenseRequest);
                card.Controls.Add(p);
                f.Controls.Add(card);
                p.Bind(id);
                return f;
            }, f =>
            {
                var p = (EvidencePanel)f.Controls[0].Controls[0];
                compact = p.IsCompactMode;
                gridHeight = p.Grid.Height;
            }, "G1a_証憑_小さな枠"));
            Assert.True(compact);
            Assert.True(gridHeight >= 50, $"一覧の高さ {gridHeight}");

            bool lockAfterFirst = true, unlockAfterFirst = false, lockAfterSecond = false;
            Assert.Empty(UiHarness.OpenDialog(() =>
            {
                var f = new Form { ClientSize = new Size(460, 420), Text = "大きな枠" };
                var p = new EvidencePanel(s, EvidenceSource.ExpenseRequest);
                f.Controls.Add(p);
                p.Bind(id);
                return f;
            }, f =>
            {
                var p = (EvidencePanel)f.Controls[0];
                bigCompact = p.IsCompactMode;
                // 1 行目 (ロック中) を選ぶ → 「フォルダをロック」は押せず、「ロック解除」は押せる
                p.Grid.CurrentCell = p.Grid.Rows[0].Cells[0];
                lockAfterFirst = Field<Button>(p, "_lock").Enabled;
                unlockAfterFirst = Field<Button>(p, "_unlock").Enabled;
                // 2 行目 (元の場所を参照・ロックしていない) を選ぶ → 「フォルダをロック」が押せるようになる (修正前は変わらなかった)
                p.Grid.CurrentCell = p.Grid.Rows[1].Cells[0];
                lockAfterSecond = Field<Button>(p, "_lock").Enabled;
            }, "G1a_証憑_大きな枠"));
            Assert.False(bigCompact);
            Assert.False(lockAfterFirst);
            Assert.True(unlockAfterFirst);
            Assert.True(lockAfterSecond);
        }
        finally
        {
            s.Evidence.UnlockFolder(s.CurrentUser, e1.EvidenceId, "テストの後始末");
        }
    }
}
