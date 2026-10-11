using System.Collections;
using System.Reflection;
using ExpenseAccounting.App.Controls;
using ExpenseAccounting.App.Forms;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Tests;

/// <summary>
/// 仕訳・振替伝票・支払 (G1b) の画面。通常の大きさと最小の大きさで開いて撮り、
/// 振替伝票の明細税額の修正を、画面の部品を操作して DB で確かめる。
/// </summary>
public class G1bUiTests
{
    private const int W = UiHarness.MinViewWidth;
    private const int H = UiHarness.MinViewHeight;

    [Fact]
    public void 一覧画面を通常と最小の大きさで開く()
    {
        var s = UiHarness.Session("keiri");
        Assert.Empty(UiHarness.OpenView(s, () => new JournalizeView(s), "G1b_経費の仕訳起票"));
        Assert.Empty(UiHarness.OpenView(s, () => new JournalizeView(s), "G1b_経費の仕訳起票_最小", W, H));
        Assert.Empty(UiHarness.OpenView(s, () => new JournalListView(s), "G1b_仕訳一覧"));
        Assert.Empty(UiHarness.OpenView(s, () => new JournalListView(s), "G1b_仕訳一覧_最小", W, H));
        Assert.Empty(UiHarness.OpenView(s, () => new PayableView(s), "G1b_債務支払管理"));
        Assert.Empty(UiHarness.OpenView(s, () => new PayableView(s), "G1b_債務支払管理_最小", W, H));
    }

    [Fact]
    public void 最小の大きさでボタンと検索条件が重ならない()
    {
        var s = UiHarness.Session("keiri");
        var overlaps = UiHarness.OnSta(() =>
        {
            var found = new List<string>();
            foreach (var (name, create) in new (string, Func<ViewBase>)[]
                     {
                         ("仕訳一覧", () => new JournalListView(s)),
                         ("経費の仕訳起票", () => new JournalizeView(s)),
                         ("債務支払管理", () => new PayableView(s)),
                     })
            {
                using var host = new Form
                {
                    FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.Manual,
                    Location = new Point(-4000, 0), ClientSize = new Size(W, H), ShowInTaskbar = false,
                };
                var view = create();
                host.Controls.Add(view);
                host.Show();
                Application.DoEvents();
                view.ReloadData();
                Application.DoEvents();
                found.AddRange(Overlaps(view).Select(o => $"{name}: {o}"));
                host.Close();
            }
            return found;
        });
        Assert.Empty(overlaps);
    }

    /// <summary>同じ親の中で、見えている部品 (ボタン・ラベル・入力) が重なっていないか、親の外にはみ出していないか。</summary>
    private static IEnumerable<string> Overlaps(Control root)
    {
        foreach (Control parent in All(root))
        {
            if (parent is DataGridView or SplitterPanel || parent.Controls.Count < 2 && parent is not FlowLayoutPanel) continue;
            // 画面見出し (Ui.PageHeader) の説明文の折り返しは取りまとめ役が直すため、ここでは見ない
            if (parent.Controls.OfType<Label>().Any(l => l.Font.Equals(Ui.FontHeading))) continue;
            var items = parent.Controls.Cast<Control>()
                .Where(c => c.Visible && c.Dock == DockStyle.None && c is Button or Label or TextBox or ComboBox or DateTimePicker or CheckBox)
                .ToList();
            for (var i = 0; i < items.Count; i++)
            {
                var a = items[i];
                if (a.Right > parent.ClientSize.Width + 1 && parent is not FlowLayoutPanel { WrapContents: false })
                    yield return $"「{a.Text}」が右にはみ出す ({a.Right} > {parent.ClientSize.Width})";
                for (var k = i + 1; k < items.Count; k++)
                    if (a.Bounds.IntersectsWith(items[k].Bounds))
                        yield return $"「{a.Text}」と「{items[k].Text}」が重なる";
            }
        }

        // 下の帯 : ボタンの並びと右の集計欄
        foreach (var flow in All(root).OfType<FlowLayoutPanel>())
        {
            var bottom = flow.Parent;
            if (bottom is null) continue;
            foreach (Control other in bottom.Controls)
            {
                if (other == flow || !other.Visible) continue;
                foreach (Control b in flow.Controls)
                {
                    var r = bottom.RectangleToClient(flow.RectangleToScreen(b.Bounds));
                    if (b.Visible && r.IntersectsWith(other.Bounds)) yield return $"ボタン「{b.Text}」が隣の欄に重なる";
                    if (b.Visible && r.Bottom > bottom.ClientSize.Height + 1) yield return $"ボタン「{b.Text}」が下で切れる";
                }
            }
        }
    }

    private static IEnumerable<Control> All(Control c)
    {
        yield return c;
        foreach (Control child in c.Controls)
            foreach (var x in All(child)) yield return x;
    }

    /*================================================================
     * ダイアログ
     *==============================================================*/

    [Fact]
    public void ダイアログを開く()
    {
        var s = UiHarness.Session("keiri");
        var j = new Journal { JournalDate = new DateTime(2026, 9, 13), JournalType = Codes.JnlNormal, Status = Codes.JnlDraft };
        Assert.Empty(UiHarness.OpenDialog(() => new JournalEditForm(s, j, false), null, "G1b_仕訳の入力"));
        Assert.Empty(UiHarness.OpenDialog(() => new JournalEditForm(s, j, false), f => f.Size = f.MinimumSize, "G1b_仕訳の入力_最小"));
        Assert.Empty(UiHarness.OpenDialog(() => new VoucherEntryForm(s, j, false), null, "G1b_振替伝票"));
        Assert.Empty(UiHarness.OpenDialog(() => new VoucherEntryForm(s, j, false), f => f.Size = f.MinimumSize, "G1b_振替伝票_最小"));

        var approved = s.Expense.Search(new ExpenseFilter { ApprovedOnly = true }).FirstOrDefault();
        if (approved is not null)
            Assert.Empty(UiHarness.OpenDialog(() => new JournalPreviewForm(s, approved.RequestId), null, "G1b_仕訳プレビュー"));

        var payables = s.Payment.ListOpenPayables().Take(2).ToList();
        Assert.Empty(UiHarness.OpenDialog(() => new PaymentCreateForm(s, payables), null, "G1b_支払データの作成"));
    }

    /*================================================================
     * 振替伝票 : 明細の消費税額 (不具合の修正)
     *==============================================================*/

    private static IList Rows(Form f) =>
        (IList)typeof(VoucherEntryForm).GetField("_rows", BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f)!;

    private static T Part<T>(object row, string name) =>
        (T)row.GetType().GetProperty(name)!.GetValue(row)!;

    private static T Field<T>(Form f, string name) =>
        (T)typeof(VoucherEntryForm).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance)!.GetValue(f)!;

    private static Button ButtonOf(Control root, string text) =>
        All(root).OfType<Button>().First(b => b.Text == text);

    [Fact]
    public void 振替伝票_明細の消費税額を保存し伝票単位の調整額は端数の差だけになる()
    {
        var s = UiHarness.Session("keiri");
        var j = new Journal { JournalDate = new DateTime(2026, 9, 14), JournalType = Codes.JnlNormal, Status = Codes.JnlDraft };

        Assert.Empty(UiHarness.OpenDialog(() => new VoucherEntryForm(s, j, false), f =>
        {
            var rows = Rows(f);
            var amounts = new[] { 1005m, 1005m, 990m };
            for (var i = 0; i < 3; i++)
            {
                Part<CodePickerBox>(rows[i]!, "DebitAccount").SelectByCode("6210");
                Part<CodePickerBox>(rows[i]!, "DebitTax").SelectByCode("T10");
                Part<TextBox>(rows[i]!, "DebitAmount").Text = amounts[i].ToString("N0");
            }
            Part<CodePickerBox>(rows[0]!, "CreditAccount").SelectByCode("1110");
            Part<TextBox>(rows[0]!, "CreditAmount").Text = "3,000";
            Field<TextBox>(f, "_description").Text = "G1b 振替伝票の税額";

            Ui.TestConfirmAnswer = true;
            ButtonOf(f, "消費税を伝票単位で計算").PerformClick();
            Assert.Equal("消費税 : 伝票単位で計算 (調整額 1 円)", Field<Label>(f, "_taxInfo").Text);   // 修正前は 300 円

            ButtonOf(f, "保存 (Ctrl+Enter)").PerformClick();
        }, "G1b_振替伝票_伝票単位"));

        Assert.True(j.JournalId > 0, string.Join("\n", UiHarness.Messages()));
        var got = s.Journal.Get(j.JournalId)!;
        Assert.Equal(TaxCodes.CalcVoucher, got.TaxCalcMode);
        Assert.Equal(1m, got.TaxAdjustment);
        Assert.Equal(300m, got.Lines.Sum(l => l.TaxAmount));
        // 保存は行の順 (借方1・貸方1・借方2・借方3)。差の 1 円は金額の最も大きい明細に寄せる
        Assert.Equal(new[] { 101m, 0m, 100m, 99m }, got.Lines.Select(l => l.TaxAmount));
    }

    [Fact]
    public void 振替伝票_明細単位でも消費税額を保存し_開き直して保存しても変わらない()
    {
        var s = UiHarness.Session("keiri");
        var j = new Journal { JournalDate = new DateTime(2026, 9, 14), JournalType = Codes.JnlNormal, Status = Codes.JnlDraft };

        Assert.Empty(UiHarness.OpenDialog(() => new VoucherEntryForm(s, j, false), f =>
        {
            var rows = Rows(f);
            Part<CodePickerBox>(rows[0]!, "DebitAccount").SelectByCode("6210");
            Part<CodePickerBox>(rows[0]!, "DebitTax").SelectByCode("T10");
            Part<TextBox>(rows[0]!, "DebitAmount").Text = "11,000";
            Part<CodePickerBox>(rows[0]!, "CreditAccount").SelectByCode("1110");
            Part<TextBox>(rows[0]!, "CreditAmount").Text = "11,000";
            Field<TextBox>(f, "_description").Text = "G1b 明細単位";
            ButtonOf(f, "保存 (Ctrl+Enter)").PerformClick();
        }, "G1b_振替伝票_明細単位"));

        var got = s.Journal.Get(j.JournalId)!;
        Assert.Equal(new[] { 1100m, 0m }, got.Lines.Select(l => l.TaxAmount));   // 修正前は 0
        Assert.Equal(TaxCodes.CalcLine, got.TaxCalcMode);

        // 開き直して摘要だけ変えて保存 : 税額はそのまま
        Assert.Empty(UiHarness.OpenDialog(() => new VoucherEntryForm(s, got, false), f =>
        {
            Field<TextBox>(f, "_description").Text = "G1b 明細単位 (再保存)";
            ButtonOf(f, "保存 (Ctrl+Enter)").PerformClick();
        }, "G1b_振替伝票_再保存"));
        var again = s.Journal.Get(j.JournalId)!;
        Assert.Equal("G1b 明細単位 (再保存)", again.Description);
        Assert.Equal(new[] { 1100m, 0m }, again.Lines.Select(l => l.TaxAmount));
    }
}
