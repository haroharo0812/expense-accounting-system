using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

/// <summary>
/// 建設業 29 業種のデモの内容の検証。
///
/// デモは「見せる相手に中身を信用してもらう」ためのもの。
/// とび・土工の工事に内装の予算が並んでいると、
/// その時点で機能の説明まで疑われる。
/// </summary>
public sealed class ConstructionDemoPresetTests
{
    [Fact]
    public void 建設業法の許可業種と同じ_29業種そろっている()
    {
        // 一式 2 (土木一式・建築一式) と専門 27 で 29
        Assert.Equal(29, ConstructionDemoPresets.All.Count);
    }

    [Fact]
    public void 業種コードは_01から29まで重複なく並んでいる()
    {
        var codes = ConstructionDemoPresets.All.Select(p => p.ConstTypeCode).ToList();

        Assert.Equal(codes.Count, codes.Distinct().Count());
        Assert.Equal(Enumerable.Range(1, 29).Select(i => i.ToString("00")), codes);
    }

    [Fact]
    public void すべての業種に_工事が3件ずつある()
    {
        foreach (var p in ConstructionDemoPresets.All)
        {
            Assert.Equal(3, p.Projects.Length);
        }
    }

    [Fact]
    public void すべての工事に_名前と受注金額と予算がある()
    {
        foreach (var p in ConstructionDemoPresets.All)
        {
            foreach (var project in p.Projects)
            {
                Assert.False(string.IsNullOrWhiteSpace(project.Name), $"{p.ConstTypeCode} に名前の無い工事");
                Assert.True(project.Contract > 0, $"{project.Name} の受注金額が 0");
                Assert.NotEmpty(project.Budget);
            }
        }
    }

    [Fact]
    public void 実行予算の原価区分は_使える値だけ()
    {
        var allowed = new[] { Codes.CostMaterial, Codes.CostLabor, Codes.CostSubcon, Codes.CostExpense };

        foreach (var p in ConstructionDemoPresets.All)
        {
            foreach (var project in p.Projects)
            {
                foreach (var (category, item, qty, unit, price) in project.Budget)
                {
                    Assert.Contains(category, allowed);
                    Assert.False(string.IsNullOrWhiteSpace(item), $"{project.Name} に名前の無い予算行");
                    Assert.False(string.IsNullOrWhiteSpace(unit), $"{item} に単位が無い");
                    Assert.True(qty > 0, $"{item} の数量が 0");
                    Assert.True(price > 0, $"{item} の単価が 0");
                }
            }
        }
    }

    [Fact]
    public void 実行予算は_受注金額より小さい()
    {
        /* 予算が受注金額を超えているデモは、最初から赤字の工事になる。
           原価管理の画面が「全件が赤」で埋まって、何も伝わらない */
        foreach (var p in ConstructionDemoPresets.All)
        {
            foreach (var project in p.Projects)
            {
                Assert.True(project.BudgetTotal < project.Contract,
                    $"{p.ConstTypeName} / {project.Name} : 予算 {project.BudgetTotal:N0} ≧ 受注 {project.Contract:N0}");
            }
        }
    }

    [Fact]
    public void 粗利率は_建設業として現実的な範囲に収まっている()
    {
        // 極端に儲かる / 儲からないデモを見せても参考にならない
        foreach (var p in ConstructionDemoPresets.All)
        {
            foreach (var project in p.Projects)
            {
                Assert.InRange(project.MarginRate, 5m, 45m);
            }
        }
    }

    [Fact]
    public void 業種コードから_探せる()
    {
        Assert.Equal("電気工事", ConstructionDemoPresets.Find("08")?.ConstTypeName);
        Assert.Equal("解体工事", ConstructionDemoPresets.Find("29")?.ConstTypeName);
        Assert.Null(ConstructionDemoPresets.Find("99"));
        Assert.Null(ConstructionDemoPresets.Find(null));
        Assert.Null(ConstructionDemoPresets.Find(""));
    }

    [Fact]
    public void 工事名は_業種の中で重複していない()
    {
        foreach (var p in ConstructionDemoPresets.All)
        {
            var names = p.Projects.Select(x => x.Name).ToList();
            Assert.Equal(names.Count, names.Distinct().Count());
        }
    }
}

/// <summary>消す順番の決め方の検証。</summary>
public sealed class DemoDeleteOrderTests
{
    [Fact]
    public void 参照している側を_先に消す()
    {
        var tables = new[] { "t_parent", "t_child" };
        var fks = new[] { ("t_child", "t_parent") };

        var order = DemoDataService.OrderForDelete(tables, fks);

        Assert.Equal(new[] { "t_child", "t_parent" }, order);
    }

    [Fact]
    public void 三段の親子でも_葉から順に消す()
    {
        var tables = new[] { "t_a", "t_b", "t_c" };
        var fks = new[] { ("t_c", "t_b"), ("t_b", "t_a") };

        var order = DemoDataService.OrderForDelete(tables, fks);

        Assert.Equal(new[] { "t_c", "t_b", "t_a" }, order);
    }

    [Fact]
    public void 対象外の表への参照は_順番に影響しない()
    {
        // マスタ (消さない表) を参照していても、消す順番は決められる
        var tables = new[] { "t_x" };
        var fks = new[] { ("t_x", "m_partner") };

        Assert.Equal(new[] { "t_x" }, DemoDataService.OrderForDelete(tables, fks));
    }

    [Fact]
    public void 自分自身への参照は_順番を決められなくしない()
    {
        // 承認ルートのように、同じ表の中で親子になっているものがある
        var tables = new[] { "t_tree" };
        var fks = new[] { ("t_tree", "t_tree") };

        Assert.Equal(new[] { "t_tree" }, DemoDataService.OrderForDelete(tables, fks));
    }

    [Fact]
    public void 環になっていても_全部の表を返す()
    {
        /* お互いに参照し合う組があると並べきれない。
           そこで止めるのではなく、残りを後ろに付けて返す。
           呼ぶ側が「消せなかった」と気づけるほうが、
           黙って一部だけ消えるより良い */
        var tables = new[] { "t_a", "t_b" };
        var fks = new[] { ("t_a", "t_b"), ("t_b", "t_a") };

        var order = DemoDataService.OrderForDelete(tables, fks);

        Assert.Equal(2, order.Count);
        Assert.Contains("t_a", order);
        Assert.Contains("t_b", order);
    }

    [Fact]
    public void 消す対象は_伝票の表と_業務データを持つ表だけ()
    {
        /* 科目・部門・取引先のような設定は消さない。
           消してしまうと、次にデモを入れることも本番を始めることもできない */
        foreach (var t in DemoDataService.TransactionTables)
        {
            Assert.True(t.StartsWith("t_")
                        || DemoDataService.ExtraTransactionTables.Contains(t),
                        $"{t} が消す対象に入っています。");
        }
    }

    [Fact]
    public void 工事は_名前がマスタ風でも消す対象に入る()
    {
        // m_project は「この会社が請けた 1 本の工事」で、設定ではない。
        // 残すと、デモの工事名が本番の工事一覧に並ぶ
        Assert.Contains("m_project", DemoDataService.TransactionTables);
        Assert.Contains("m_project_jv", DemoDataService.TransactionTables);
    }

    [Fact]
    public void 科目や部門は_消す対象に入らない()
    {
        foreach (var t in new[] { "m_account", "m_department", "m_partner", "m_user",
                                  "m_product", "m_construction_type", "m_store" })
        {
            Assert.DoesNotContain(t, DemoDataService.TransactionTables);
        }
    }

    [Fact]
    public void 採番と記録の表は_消す対象に入らない()
    {
        /* 採番を消すと次の番号が前の続きになり、
           記録を消すと「いつ誰が消したか」が分からなくなる */
        foreach (var keep in DemoDataService.KeepTables)
        {
            Assert.DoesNotContain(keep, DemoDataService.TransactionTables);
        }
    }

    [Fact]
    public void 主な伝票の表は_消す対象に入っている()
    {
        foreach (var t in new[] { "t_journal", "t_expense_request", "m_project", "t_lot",
                                  "t_store_move", "t_opening_batch" })
        {
            Assert.Contains(t, DemoDataService.TransactionTables);
        }
    }
}

/// <summary>デモの状態の表し方の検証。</summary>
public sealed class DemoStateTests
{
    [Fact]
    public void 伝票が1行も無ければ_本番を始められる状態とする()
    {
        Assert.True(new DemoState { TransactionRows = 0 }.IsEmpty);
        Assert.False(new DemoState { TransactionRows = 1 }.IsEmpty);
    }

    [Fact]
    public void 建設業のデモは_業種名まで出す()
    {
        var state = new DemoState
        {
            Mode = Codes.DemoConstruction, ConstTypeCode = "08", ConstTypeName = "電気工事",
        };

        Assert.Equal("建設業 (業種別) : 電気工事", state.Label);
    }

    [Fact]
    public void 業種を選んでいなければ_モードの名前だけ出す()
    {
        Assert.Equal("データ無し (本番開始)", new DemoState { Mode = Codes.DemoNone }.Label);
        Assert.Equal("総合デモ", new DemoState { Mode = Codes.DemoStandard }.Label);
    }

    [Fact]
    public void 切替の記録は_操作の名前を持つ()
    {
        Assert.Equal("削除", new DemoHistory { Action = Codes.DemoActionClear }.ActionName);
        Assert.Equal("投入", new DemoHistory { Action = Codes.DemoActionApply }.ActionName);
    }

    [Fact]
    public void 結果のまとめは_削除と投入の両方を出す()
    {
        var result = new DemoSwitchResult { DeletedRows = 12_345, InsertedRows = 67 };

        Assert.Equal("削除 12,345 行 / 投入 67 行", result.Summary);
    }
}

/// <summary>実データベースに対する検証。</summary>
public sealed class DemoDataDatabaseTests
{
    private static readonly Lazy<Database?> Db = new(() =>
    {
        var db = new Database(AppSettings.Load().ConnectionString);
        return db.TestConnection() is null ? db : null;
    });

    private static bool Available => Db.Value is not null;

    private static DemoDataService Service() => new(Db.Value!, new AuditService(Db.Value!));

    [SkippableFact]
    public void 切替の記録の表が_作られている()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        Assert.Equal(1, Convert.ToInt32(Db.Value!.Scalar(
            "SELECT COUNT(*) FROM sys.tables WHERE name = N't_demo_history';")));
    }

    [SkippableFact]
    public void 消す対象の表は_すべて実在する()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        var actual = Db.Value!.Query("SELECT name FROM sys.tables;", r => r.GetString(0))
                              .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var missing = DemoDataService.TransactionTables.Where(t => !actual.Contains(t)).ToList();

        Assert.True(missing.Count == 0, "実在しない表 : " + string.Join(", ", missing));
    }

    [SkippableFact]
    public void 業種の一覧は_マスタと全部対応している()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        var list = Service().ListConstructionTypes();

        Assert.Equal(29, list.Count);
        Assert.All(list, x => Assert.True(x.HasMaster,
            $"{x.Preset.ConstTypeCode} {x.Preset.ConstTypeName} が m_construction_type にありません"));
    }

    [SkippableFact]
    public void 業種名が_マスタと一致している()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        var master = Db.Value!.Query(
            "SELECT ConstTypeCode, ConstTypeName FROM dbo.m_construction_type;",
            r => (Code: r.GetString(0), Name: r.GetString(1)))
            .ToDictionary(x => x.Code, x => x.Name, StringComparer.OrdinalIgnoreCase);

        foreach (var p in ConstructionDemoPresets.All)
        {
            Assert.True(master.TryGetValue(p.ConstTypeCode, out var name),
                        $"{p.ConstTypeCode} がマスタにありません");
            Assert.Equal(name, p.ConstTypeName);
        }
    }

    [SkippableFact]
    public void いまの状態が_例外なく読める()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        var state = Service().GetState();

        Assert.NotNull(state.Counts);
        Assert.True(state.TransactionRows >= 0);
        Assert.NotEmpty(state.Label);
    }

    [SkippableFact]
    public void 件数の表示には_機能名が付く()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        /* 画面にテーブル名だけ出しても、経理の担当者には何のことか分からない。
           機能名 (メニューに出ている名前) に読み替える */
        var counts = Service().CountRows();
        Skip.If(counts.Count == 0, "対象の表が無いためスキップします。");

        foreach (var c in counts)
        {
            Assert.False(string.IsNullOrWhiteSpace(c.FeatureName));
            Assert.NotEqual(c.TableName, c.FeatureName);
        }
    }
}
