using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Tests;

public class BudgetModelTests
{
    private static BudgetLine Line(byte accountType, params decimal[] months)
    {
        var line = new BudgetLine { AccountCode = "6250", AccountType = accountType };
        for (var i = 0; i < months.Length && i < 12; i++) line.Months[i] = months[i];
        line.Recalculate();
        return line;
    }

    [Fact]
    public void 年間合計は12か月の合計になる()
    {
        var l = Line(Codes.TypeExpense, 100, 200, 300);

        Assert.Equal(600m, l.TotalAmount);
        Assert.Equal(600m, l.Recalculate());
    }

    [Fact]
    public void 年額を12か月へ均等に割り振る()
    {
        var l = new BudgetLine();
        l.SpreadEvenly(1_000_000m);

        // 1,000,000 ÷ 12 = 83,333.33… → 各月 83,333、端数は最後の月へ
        Assert.Equal(83_333m, l.Months[0]);
        Assert.Equal(83_337m, l.Months[11]);
        Assert.Equal(1_000_000m, l.TotalAmount);
    }

    [Fact]
    public void 割り切れる年額は全ての月が同じ額になる()
    {
        var l = new BudgetLine();
        l.SpreadEvenly(1_200_000m);

        Assert.All(l.Months, m => Assert.Equal(100_000m, m));
        Assert.Equal(1_200_000m, l.TotalAmount);
    }

    [Fact]
    public void 収益と費用を分けて予算利益を出す()
    {
        var b = new Budget();
        b.Lines.Add(Line(Codes.TypeRevenue, 1_000_000m));
        b.Lines.Add(Line(Codes.TypeExpense, 600_000m));
        b.Lines.Add(Line(Codes.TypeExpense, 100_000m));

        Assert.Equal(1_000_000m, b.RevenueTotal);
        Assert.Equal(700_000m, b.ExpenseTotal);
        Assert.Equal(300_000m, b.ProfitTotal);
    }

    [Fact]
    public void 確定した予算は編集できない()
    {
        Assert.True(new Budget { Status = Codes.BudgetDraft }.IsEditable);
        Assert.False(new Budget { Status = Codes.BudgetFixed }.IsEditable);
        Assert.Equal("確定", Codes.BudgetStatusName(Codes.BudgetFixed));
        Assert.Equal("編集中", Codes.BudgetStatusName(Codes.BudgetDraft));
    }

    [Fact]
    public void 費用の性質の表示名を返す()
    {
        Assert.Equal("変動費", Codes.CostBehaviorName(Codes.CostVariable));
        Assert.Equal("固定費", Codes.CostBehaviorName(Codes.CostFixed));
        Assert.Equal("", Codes.CostBehaviorName(Codes.CostNone));
        Assert.Equal("", Codes.CostBehaviorName(null));
    }
}

public class VarianceRowTests
{
    private static VarianceRow Row(byte type, decimal budget, decimal actual) => new()
    {
        AccountType = type, BudgetAmount = budget, ActualAmount = actual,
    };

    [Fact]
    public void 差異は実績から予算を引いた額になる()
    {
        Assert.Equal(200m, Row(Codes.TypeRevenue, 1000m, 1200m).Difference);
        Assert.Equal(-300m, Row(Codes.TypeExpense, 1000m, 700m).Difference);
    }

    [Fact]
    public void 達成率は予算に対する実績の割合になる()
    {
        Assert.Equal(120m, Row(Codes.TypeRevenue, 1000m, 1200m).AchievementRate);
        Assert.Equal(83.3m, Row(Codes.TypeExpense, 1200m, 1000m).AchievementRate);
    }

    [Fact]
    public void 予算が0なら達成率は0にする()
    {
        Assert.Equal(0m, Row(Codes.TypeRevenue, 0m, 500m).AchievementRate);
    }

    [Fact]
    public void 収益は超過が良く費用は未消化が良い()
    {
        Assert.True(Row(Codes.TypeRevenue, 1000m, 1200m).IsFavorable);    // 売上が予算を超えた
        Assert.False(Row(Codes.TypeRevenue, 1000m, 800m).IsFavorable);    // 売上が届かなかった
        Assert.True(Row(Codes.TypeExpense, 1000m, 800m).IsFavorable);     // 費用が予算内に収まった
        Assert.False(Row(Codes.TypeExpense, 1000m, 1200m).IsFavorable);   // 費用が予算を超えた
    }

    [Fact]
    public void 予算どおりも良い方向として扱う()
    {
        Assert.True(Row(Codes.TypeRevenue, 1000m, 1000m).IsFavorable);
        Assert.True(Row(Codes.TypeExpense, 1000m, 1000m).IsFavorable);
    }

    [Fact]
    public void 望ましくない方向に1割以上ずれたら要注意にする()
    {
        Assert.False(Row(Codes.TypeExpense, 1000m, 1100m).NeedsAttention);   // ちょうど 10% は含めない
        Assert.True(Row(Codes.TypeExpense, 1000m, 1101m).NeedsAttention);
        Assert.True(Row(Codes.TypeRevenue, 1000m, 899m).NeedsAttention);
        Assert.False(Row(Codes.TypeRevenue, 1000m, 2000m).NeedsAttention);   // 良い方向のずれは要注意にしない
    }

    [Fact]
    public void 予算のない実績は要注意にしない()
    {
        // 予算に無い科目で実績が出ることはある。差異としては見せるが、警告の対象にはしない
        Assert.False(Row(Codes.TypeExpense, 0m, 500_000m).NeedsAttention);
    }
}

public class ManagementProfitTests
{
    private static ManagementProfit Profit(decimal revenue, decimal variable, decimal fixedCost,
        decimal unclassified = 0m) => new()
    {
        DeptName = "営業部", Revenue = revenue, VariableCost = variable,
        FixedCost = fixedCost, UnclassifiedCost = unclassified,
    };

    [Fact]
    public void 限界利益は売上から変動費を引いた額になる()
    {
        var p = Profit(10_000_000m, 6_000_000m, 3_000_000m);

        Assert.Equal(4_000_000m, p.MarginalProfit);
        Assert.Equal(40m, p.MarginalRate);
    }

    [Fact]
    public void 営業利益は限界利益から固定費を引いた額になる()
    {
        var p = Profit(10_000_000m, 6_000_000m, 3_000_000m);

        Assert.Equal(1_000_000m, p.OperatingProfit);
        Assert.Equal(10m, p.OperatingRate);
        Assert.True(p.IsProfitable);
    }

    [Fact]
    public void 未分類の費用も営業利益から引く()
    {
        var p = Profit(10_000_000m, 6_000_000m, 3_000_000m, unclassified: 500_000m);

        Assert.Equal(4_000_000m, p.MarginalProfit);   // 限界利益は変わらない
        Assert.Equal(500_000m, p.OperatingProfit);
    }

    [Fact]
    public void 損益分岐点売上高は固定費を限界利益率で割った額になる()
    {
        var p = Profit(10_000_000m, 6_000_000m, 3_000_000m);

        // 固定費 3,000,000 ÷ 限界利益率 0.4 = 7,500,000
        Assert.Equal(7_500_000m, p.BreakEvenSales);
    }

    [Fact]
    public void 安全余裕率は損益分岐点をどれだけ上回っているかになる()
    {
        var p = Profit(10_000_000m, 6_000_000m, 3_000_000m);

        // (10,000,000 − 7,500,000) ÷ 10,000,000 = 25%
        Assert.Equal(25m, p.SafetyMarginRate);
    }

    [Fact]
    public void 変動費が売上を超えたら損益分岐点は求めない()
    {
        var p = Profit(10_000_000m, 12_000_000m, 1_000_000m);

        Assert.True(p.MarginalProfit < 0m);
        Assert.Null(p.BreakEvenSales);
        Assert.Null(p.SafetyMarginRate);
        Assert.False(p.IsProfitable);
    }

    [Fact]
    public void 売上が0なら率は0にして損益分岐点も求めない()
    {
        var p = Profit(0m, 0m, 1_000_000m);

        Assert.Equal(0m, p.MarginalRate);
        Assert.Equal(0m, p.OperatingRate);
        Assert.Null(p.BreakEvenSales);
        Assert.Equal(-1_000_000m, p.OperatingProfit);
    }

    [Fact]
    public void 損益分岐点ちょうどなら営業利益は0になる()
    {
        // 売上 7,500,000 / 変動費率 60% / 固定費 3,000,000
        var p = Profit(7_500_000m, 4_500_000m, 3_000_000m);

        Assert.Equal(0m, p.OperatingProfit);
        Assert.Equal(7_500_000m, p.BreakEvenSales);
        Assert.Equal(0m, p.SafetyMarginRate);
    }
}

public class MonthlyTrendTests
{
    [Fact]
    public void 利益は収益から費用を引いた額になる()
    {
        var t = new MonthlyTrend { Revenue = 1_000_000m, Expense = 700_000m };
        Assert.Equal(300_000m, t.Profit);
    }

    [Fact]
    public void 売上の予算達成率を求める()
    {
        var t = new MonthlyTrend { Revenue = 900_000m, BudgetRevenue = 1_000_000m };

        Assert.Equal(90m, t.RevenueRate);
        Assert.Equal(0m, new MonthlyTrend { Revenue = 900_000m }.RevenueRate);
    }
}

public class BiTargetTests
{
    private static BiTarget Target() => new()
    {
        Server = @"SRV01\SQLEXPRESS", Database = "AnalyticsDb", Auth = "INTEGRATED",
    };

    [Fact]
    public void Windows認証の接続文字列を組み立てる()
    {
        var cs = Target().ConnectionString();

        Assert.Contains(@"Server=SRV01\SQLEXPRESS;", cs);
        Assert.Contains("Database=AnalyticsDb;", cs);
        Assert.Contains("Integrated Security=True;", cs);
        Assert.DoesNotContain("Password=", cs);
    }

    [Fact]
    public void SQLServer認証ではログイン名とパスワードを入れる()
    {
        var t = Target();
        t.Auth = "SQL";
        t.UserId = "bi_reader";
        t.Password = "secret";

        var cs = t.ConnectionString();

        Assert.Contains("User ID=bi_reader;", cs);
        Assert.Contains("Password=secret;", cs);
        Assert.DoesNotContain("Integrated Security", cs);
        Assert.False(t.IsIntegrated);
    }

    [Fact]
    public void データベース名を差し替えられる()
    {
        // コピー先がまだ無いときは master へつなぐため
        Assert.Contains("Database=master;", Target().ConnectionString("master"));
    }
}

public class BiSnapshotTests
{
    [Fact]
    public void 実行中は所要時間を出さない()
    {
        var s = new BiSnapshot { StartedAt = DateTime.Now };

        Assert.Null(s.Elapsed);
        Assert.Equal("実行中", s.ElapsedText);
    }

    [Fact]
    public void 終わったら所要時間を秒で出す()
    {
        var start = new DateTime(2026, 9, 8, 10, 0, 0);
        var s = new BiSnapshot { StartedAt = start, FinishedAt = start.AddSeconds(12.5) };

        Assert.Equal(12.5, s.Elapsed!.Value.TotalSeconds, 1);
        Assert.Equal("12.5 秒", s.ElapsedText);
    }

    [Fact]
    public void 状態の表示名を返す()
    {
        Assert.Equal("成功", Codes.SnapshotStatusName(Codes.SnapSuccess));
        Assert.Equal("失敗", Codes.SnapshotStatusName(Codes.SnapFailed));
        Assert.Equal("実行中", Codes.SnapshotStatusName(Codes.SnapRunning));
        Assert.True(new BiSnapshot { Status = Codes.SnapSuccess }.IsSuccess);
        Assert.False(new BiSnapshot { Status = Codes.SnapFailed }.IsSuccess);
    }

    [Fact]
    public void 対象ごとの結果はエラーの有無で決まる()
    {
        var ok = new BiSnapshotTable { TableName = "t_budget", RowCountCopied = 5 };
        var ng = new BiSnapshotTable { TableName = "t_budget", ErrorMessage = "権限がありません" };

        Assert.True(ok.IsSuccess);
        Assert.Equal("5 行", ok.ResultText);
        Assert.False(ng.IsSuccess);
        Assert.Equal("失敗", ng.ResultText);
    }
}
