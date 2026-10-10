using System.Reflection;
using ExpenseAccounting.Core.Navigation;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Tests;

/// <summary>
/// メニュー構成 (MenuLayout。Core にあり WinForms 版と ASP.NET 版が共有)。
/// ブラウザ版 (React) は同じ定義を JavaScript で持ち、そちらのテストで突き合わせる。
/// </summary>
public class MenuLayoutTests
{
    private static List<string> AllFeatureKeys() =>
        typeof(Codes.Features).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (string)f.GetValue(null)!)
            .ToList();

    private static List<string> LayoutKeys() =>
        MenuLayout.Groups.SelectMany(g => g.Items).Select(i => i.Key).ToList();

    [Fact]
    public void 全ての機能がメニューにちょうど1回ずつ載っている()
    {
        var keys = LayoutKeys();

        var duplicated = keys.GroupBy(k => k).Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        Assert.True(duplicated.Count == 0, "2 回載っている機能: " + string.Join(", ", duplicated));

        var missing = AllFeatureKeys().Except(keys).ToList();
        Assert.True(missing.Count == 0, "メニューに載っていない機能: " + string.Join(", ", missing));
    }

    [Fact]
    public void メニューにある機能キーは実在する()
    {
        var known = AllFeatureKeys().Append(MenuLayout.HomeKey).ToHashSet();
        var unknown = LayoutKeys().Where(k => !known.Contains(k)).ToList();
        Assert.True(unknown.Count == 0, "存在しない機能キー: " + string.Join(", ", unknown));
    }

    [Fact]
    public void 経理財務と人事総務は1つの区分にまとまっている()
    {
        var group = MenuLayout.Groups.Single(g => g.Title == "経理財務・人事総務");
        var keys = group.Items.Select(i => i.Key).ToList();

        Assert.Contains(Codes.Features.AccJournal, keys);
        Assert.Contains(Codes.Features.Closing, keys);
        Assert.Contains(Codes.Features.FinNote, keys);
        Assert.Contains(Codes.Features.HrEmployee, keys);
        Assert.Contains(Codes.Features.HrPayroll, keys);
        Assert.Equal(group, MenuLayout.GroupOf(Codes.Features.HrPayroll));
    }

    [Fact]
    public void 検索系とBI分析系は1つの区分にまとまっている()
    {
        var group = MenuLayout.Groups.Single(g => g.Title == "検索・BI分析");
        var keys = group.Items.Select(i => i.Key).ToList();

        Assert.Contains(Codes.Features.RepDetail, keys);
        Assert.Contains(Codes.Features.RepLedger, keys);
        Assert.Contains(Codes.Features.BiDashboard, keys);
        Assert.Contains(Codes.Features.BiBudget, keys);
    }

    [Fact]
    public void 業種別業務は業種ごとに業務の流れの順で並ぶ()
    {
        var group = MenuLayout.Groups.Single(g => g.Id == "industry");
        Assert.Equal(new[] { "購買・販売", "工事", "製造", "製造小売" }, group.Lanes.Select(l => l.Title));

        static List<string> Lane(MenuGroup g, string title) => g.Lanes.Single(l => l.Title == title).Items.Select(i => i.Key).ToList();

        // 見積 → 発注 → 請求 → 入金 の順
        var sales = Lane(group, "購買・販売");
        Assert.True(sales.IndexOf(Codes.Features.SalesQuote) < sales.IndexOf(Codes.Features.ProcOrder));
        Assert.True(sales.IndexOf(Codes.Features.ProcOrder) < sales.IndexOf(Codes.Features.ArInvoice));
        Assert.True(sales.IndexOf(Codes.Features.ArInvoice) < sales.IndexOf(Codes.Features.ArReceipt));

        // 工事登録 → 積算 → 工数 → 出来高 → 原価
        var cons = Lane(group, "工事");
        Assert.Equal(Codes.Features.ConstProject, cons[0]);
        Assert.True(cons.IndexOf(Codes.Features.ConstEstimate) < cons.IndexOf(Codes.Features.ConstLabor));
        Assert.True(cons.IndexOf(Codes.Features.ConstProgress) < cons.IndexOf(Codes.Features.ConstCost));

        // 計画 → 所要量 → ロット → 在庫
        var mfg = Lane(group, "製造");
        Assert.True(mfg.IndexOf(Codes.Features.MfgPlan) < mfg.IndexOf(Codes.Features.MfgMrp));
        Assert.True(mfg.IndexOf(Codes.Features.MfgMrp) < mfg.IndexOf(Codes.Features.MfgLot));
        Assert.Equal(Codes.Features.MfgInventory, mfg[^1]);

        Assert.All(group.Lanes, l => Assert.Equal(LaneFlow.Steps, l.Flow));
    }

    [Fact]
    public void 経理は記帳から決算と申告の順()
    {
        var lane = MenuLayout.Groups.Single(g => g.Id == "corporate").Lanes.Single(l => l.Title == "経理");
        var keys = lane.Items.Select(i => i.Key).ToList();
        Assert.True(keys.IndexOf(Codes.Features.AccJournalize) < keys.IndexOf(Codes.Features.AccJournal));
        Assert.True(keys.IndexOf(Codes.Features.AccPayable) < keys.IndexOf(Codes.Features.Closing));
        Assert.Equal(Codes.Features.TaxReturn, keys[^1]);
    }

    [Fact]
    public void 管理とシステムとグループは従来どおり別の区分()
    {
        Assert.Equal("管理", MenuLayout.GroupOf(Codes.Features.Master)!.Title);
        Assert.Equal("システム", MenuLayout.GroupOf(Codes.Features.SysDbLoad)!.Title);
        Assert.Equal("グループ", MenuLayout.GroupOf(Codes.Features.ConsolPackage)!.Title);
    }

    [Fact]
    public void 表示できない機能は落とし_空になった流れと区分も出さない()
    {
        var visible = new[] { Codes.Features.ExpenseNew, Codes.Features.ExpenseList, Codes.Features.ConstProject };
        var groups = MenuLayout.Resolve(visible);

        Assert.Equal(new[] { "home", "request", "industry" }, groups.Select(g => g.Id));
        Assert.Equal(new[] { MenuLayout.HomeKey }, groups[0].Items.Select(i => i.Key));
        Assert.Single(groups[1].Lanes);
        Assert.Equal("工事", groups[2].Lanes.Single().Title);
        Assert.DoesNotContain(groups, g => g.Id == "group");
    }

    [Fact]
    public void 業務メニューを含めない指定ができる()
    {
        var groups = MenuLayout.Resolve(new[] { Codes.Features.Dashboard }, includeHome: false);
        Assert.Equal(new[] { Codes.Features.Dashboard }, groups.SelectMany(g => g.Items).Select(i => i.Key));
    }

    [Fact]
    public void メニューに無い機能はその他に出て消えない()
    {
        var groups = MenuLayout.Resolve(new[] { Codes.Features.Master, "future.feature" });

        var other = groups[^1];
        Assert.Equal(MenuLayout.OtherGroupId, other.Id);
        Assert.Equal("future.feature", other.Items.Single().Key);
        Assert.Null(MenuLayout.GroupOf("future.feature"));
        Assert.Equal(MenuLayout.Glyphs.Page, MenuLayout.GlyphOf("future.feature"));
    }

    [Fact]
    public void どの機能にもアイコンがある()
    {
        Assert.All(MenuLayout.Groups.SelectMany(g => g.Items), i =>
        {
            Assert.Single(i.Glyph);
            Assert.InRange(i.Glyph[0], '\uE000', '\uF8FF');   // 私用領域 (Segoe Fluent Icons)
        });
    }
}
