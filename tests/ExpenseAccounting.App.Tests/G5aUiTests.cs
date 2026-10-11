using System.Reflection;
using ExpenseAccounting.App.Forms;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Tests;

/// <summary>
/// G5a (商品・販売見積・粗利・製造ロット・在庫・工程) の画面を、通常の大きさと最小の大きさで開いて撮る。
/// 直した操作 (見積一覧の期限切れの絞り込み) も、画面の部品を操作して確かめる。
/// </summary>
public class G5aUiTests
{
    private static T Field<T>(object owner, string name) =>
        (T)owner.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(owner)!;

    private static readonly (string Name, Func<Session, ViewBase> Create)[] Views =
    {
        ("商品マスタ", s => new ProductListView(s)),
        ("販売見積", s => new SalesQuotationListView(s)),
        ("粗利管理", s => new SalesProfitView(s)),
        ("製造ロット", s => new LotListView(s)),
        ("在庫管理", s => new InventoryView(s)),
        ("工程マスタ", s => new ProcessListView(s)),
    };

    [Fact]
    public void 一覧画面を通常の大きさで開ける()
    {
        var s = UiHarness.Session("admin");
        foreach (var (name, create) in Views)
            Assert.Empty(UiHarness.OpenView(s, () => create(s), "G5a_" + name));
    }

    [Fact]
    public void 一覧画面を最小の大きさで開ける()
    {
        var s = UiHarness.Session("admin");
        foreach (var (name, create) in Views)
            Assert.Empty(UiHarness.OpenView(s, () => create(s), "G5a_最小_" + name, UiHarness.MinViewWidth, UiHarness.MinViewHeight));
    }

    /// <summary>ダイアログを最小の大きさにする。</summary>
    private static void Shrink(Form f)
    {
        f.Size = f.MinimumSize;
        Application.DoEvents();
    }

    [Fact]
    public void ダイアログを通常と最小の大きさで開ける()
    {
        var s = UiHarness.Session("admin");
        Func<Form>[] dialogs =
        {
            () => new ProductEditForm(s, s.Product.Get("B1010")!, isNew: false),
            () => new ProductCostForm(s),
            () =>
            {
                var q = s.SalesQuote.CreateNew(s.CurrentUser);
                q.Lines.Add(s.SalesQuote.BuildLine("A1010", 1m, q.DeptCode));
                return new SalesQuotationEditForm(s, q, readOnly: false);
            },
            () => new LotEditForm(s, null),
        };
        string[] names = { "商品の編集", "製造原価の反映", "販売見積の編集", "製造ロットの発行" };
        for (var i = 0; i < dialogs.Length; i++)
        {
            Assert.Empty(UiHarness.OpenDialog(dialogs[i], null, "G5a_" + names[i]));
            Assert.Empty(UiHarness.OpenDialog(dialogs[i], Shrink, "G5a_最小_" + names[i]));
        }
    }

    [Fact]
    public void 見積一覧を期限切れで絞り込むと有効期限を過ぎた見積が出る()
    {
        var s = UiHarness.Session("admin");
        var q = s.SalesQuote.CreateNew(s.CurrentUser);
        q.PartnerCode = "P0040";
        q.Title = "G5a 画面の期限切れ見積";
        q.QuoteDate = DateTime.Today.AddDays(-40);
        q.ExpiryDate = DateTime.Today.AddDays(-10);
        q.Lines.Add(s.SalesQuote.BuildLine("A3010", 1m, q.DeptCode));
        var id = s.SalesQuote.Save(s.CurrentUser, q);

        var tags = new List<object?>();

        UiHarness.OnSta(() =>
        {
            using var v = new SalesQuotationListView(s);
            Field<ComboBox>(v, "_status").SelectedIndex = 5;   // 期限切れ
            v.ReloadData();
            var grid = Field<DataGridView>(v, "_grid");
            foreach (DataGridViewRow r in grid.Rows) tags.Add(r.Tag);
        });

        Assert.Contains(id, tags.OfType<int>());
        foreach (var t in tags.OfType<int>())
        {
            var row = s.SalesQuote.Get(t, withLines: false)!;
            Assert.True(row.IsExpired || row.Status == Codes.SqExpired);
        }
    }
}
