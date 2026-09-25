using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

/// <summary>
/// 導入残高の検算の検証。
///
/// 移行の失敗は、たいてい「合計は合っているが中身が合っていない」で起きる。
/// 売掛金 1,000 万円と入れたのに取引先別の合計が 980 万円なら、
/// 20 万円ぶんは誰にも請求できない。ここで気づけるかどうかを押さえる。
/// </summary>
public sealed class OpeningCheckTests
{
    private static OpeningCheckRow Row(string section, string account,
                                       decimal accountAmount, decimal detailAmount, int count = 1) =>
        new()
        {
            Section = section, AccountCode = account, AccountName = account,
            AccountAmount = accountAmount, DetailAmount = detailAmount, DetailCount = count,
        };

    [Fact]
    public void 科目残高と補助明細が同じなら_一致とする()
    {
        var row = Row(Codes.OpeningAr, "1140", 10_000_000m, 10_000_000m);

        Assert.Equal(0m, row.Diff);
        Assert.True(row.IsMatched(0m));
    }

    [Fact]
    public void 差があれば_一致していないとする()
    {
        var row = Row(Codes.OpeningAr, "1140", 10_000_000m, 9_800_000m);

        Assert.Equal(200_000m, row.Diff);
        Assert.False(row.IsMatched(0m));
    }

    [Fact]
    public void 許容差の中なら_一致として扱う()
    {
        // 前のシステムと端数処理が違うと 1 円ずれる。
        // 1 円を追い続けて移行が止まるほうが困るので、許容差を持てるようにしてある
        var row = Row(Codes.OpeningAp, "2110", 5_000_001m, 5_000_000m);

        Assert.True(row.IsMatched(1m));
        Assert.False(row.IsMatched(0m));
    }

    [Fact]
    public void 許容差はマイナス側にも効く()
    {
        var row = Row(Codes.OpeningAp, "2110", 4_999_999m, 5_000_000m);

        Assert.Equal(-1m, row.Diff);
        Assert.True(row.IsMatched(1m));
    }

    [Fact]
    public void 貸借が合っていないと_確定できない()
    {
        var result = new OpeningCheckResult
        {
            TotalDebit = 100_000_000m,
            TotalCredit = 99_000_000m,
        };

        Assert.False(result.IsBalanced);
        Assert.False(result.CanFix);
        Assert.Contains("1,000,000", result.Summary);
    }

    [Fact]
    public void 貸借が合っていても_補助明細が合わなければ確定できない()
    {
        var result = new OpeningCheckResult
        {
            Strict = true,
            TotalDebit = 100_000_000m,
            TotalCredit = 100_000_000m,
            Rows = { Row(Codes.OpeningAr, "1140", 10_000_000m, 9_800_000m) },
        };

        Assert.True(result.IsBalanced);
        Assert.Single(result.Mismatched);
        Assert.False(result.CanFix);
    }

    [Fact]
    public void 注意だけにする設定なら_合わなくても確定できる()
    {
        var result = new OpeningCheckResult
        {
            Strict = false,
            TotalDebit = 100_000_000m,
            TotalCredit = 100_000_000m,
            Rows = { Row(Codes.OpeningAr, "1140", 10_000_000m, 9_800_000m) },
        };

        Assert.True(result.CanFix);
        Assert.Single(result.Mismatched);
    }

    [Fact]
    public void すべて合っていれば_そう伝える()
    {
        var result = new OpeningCheckResult
        {
            TotalDebit = 1m, TotalCredit = 1m,
            Rows = { Row(Codes.OpeningAr, "1140", 100m, 100m) },
        };

        Assert.True(result.CanFix);
        Assert.Equal("貸借も補助明細も一致しています。", result.Summary);
    }
}

/// <summary>導入残高の明細そのものの検証。</summary>
public sealed class OpeningLineTests
{
    [Fact]
    public void 科目残高は_借方から貸方を引いた値を持つ()
    {
        Assert.Equal(1_000m, new OpeningAccountLine { DebitAmount = 1_000m }.NetAmount);
        Assert.Equal(-800m, new OpeningAccountLine { CreditAmount = 800m }.NetAmount);
    }

    [Fact]
    public void 基準日より前の期日は_期限切れとする()
    {
        var line = new OpeningPartnerLine { DueDate = new DateTime(2026, 8, 31) };

        Assert.True(line.IsOverdueOn(new DateTime(2026, 9, 1)));
        Assert.False(line.IsOverdueOn(new DateTime(2026, 8, 31)));
        Assert.False(new OpeningPartnerLine { DueDate = null }.IsOverdueOn(DateTime.Today));
    }

    [Fact]
    public void 在庫の金額は_数量かける単価で検算できる()
    {
        var line = new OpeningStockLine { Quantity = 12.5m, UnitCost = 3_200m, Amount = 40_000m };

        Assert.Equal(40_000m, line.CalculatedAmount);
    }

    [Fact]
    public void 店舗を指定しない在庫は_本部として扱う()
    {
        Assert.Equal("本部", new OpeningStockLine().PlaceLabel);
        Assert.Equal("本店", new OpeningStockLine { StoreCode = "S001", StoreName = "本店" }.PlaceLabel);
    }

    [Fact]
    public void 手形は_基準日から期日までの日数を出せる()
    {
        var note = new OpeningNoteLine { DueDate = new DateTime(2026, 12, 31) };

        Assert.Equal(91, note.DaysToDue(new DateTime(2026, 10, 1)));
    }

    [Fact]
    public void 工事は_原価と出来高の進みをそれぞれ出す()
    {
        var p = new OpeningProjectLine
        {
            ContractAmount = 100_000_000m,
            BudgetAmount = 80_000_000m,
            CostToDate = 40_000_000m,
            ProgressAmount = 45_000_000m,
            BilledAmount = 30_000_000m,
        };

        Assert.Equal(50.0m, p.CostRate);
        Assert.Equal(45.0m, p.ProgressRate);
        Assert.Equal(15_000_000m, p.UnbilledAmount);
    }

    [Fact]
    public void 原価だけ先に進んでいる工事を_見分けられる()
    {
        // 予算の 7 割を使っているのに出来高は 4 割 ＝ このままなら赤字になる
        var risky = new OpeningProjectLine
        {
            ContractAmount = 100_000_000m, BudgetAmount = 80_000_000m,
            CostToDate = 56_000_000m, ProgressAmount = 40_000_000m,
        };

        var normal = new OpeningProjectLine
        {
            ContractAmount = 100_000_000m, BudgetAmount = 80_000_000m,
            CostToDate = 40_000_000m, ProgressAmount = 48_000_000m,
        };

        Assert.True(risky.IsCostAhead);
        Assert.False(normal.IsCostAhead);
    }

    [Fact]
    public void 金額の入っていない工事は_危険と判定しない()
    {
        // 受注も予算も 0 の行で「原価が先行」と出ると、意味のない注意が並ぶ
        Assert.False(new OpeningProjectLine().IsCostAhead);
    }

    [Fact]
    public void 仕掛ロットの単価は_できている数で割る()
    {
        var lot = new OpeningLotLine
        {
            PlannedQty = 100m, CompletedQty = 40m,
            MaterialCost = 200_000m, LaborCost = 120_000m, OverheadCost = 80_000m,
        };

        Assert.Equal(400_000m, lot.TotalCost);
        Assert.Equal(10_000m, lot.UnitCost);
        Assert.Equal(40.0m, lot.ProgressRate);
    }

    [Fact]
    public void まだ1個もできていないロットの単価は_ゼロ割りにせずゼロ()
    {
        var lot = new OpeningLotLine { PlannedQty = 100m, CompletedQty = 0m, MaterialCost = 200_000m };

        Assert.Equal(0m, lot.UnitCost);
    }

    [Fact]
    public void 補助明細の名前が_すべて付いている()
    {
        foreach (var s in new[] { Codes.OpeningAccount, Codes.OpeningAr, Codes.OpeningAp,
                                  Codes.OpeningStock, Codes.OpeningNote,
                                  Codes.OpeningProject, Codes.OpeningLot })
        {
            Assert.NotEqual(s, Codes.OpeningSectionName(s));
        }
    }
}

/// <summary>実データベースに対する検証。</summary>
public sealed class OpeningDatabaseTests
{
    private static readonly Lazy<Database?> Db = new(() =>
    {
        var db = new Database(AppSettings.Load().ConnectionString);
        return db.TestConnection() is null ? db : null;
    });

    private static bool Available => Db.Value is not null;

    private static OpeningService Service() => new(Db.Value!, new AuditService(Db.Value!));

    [SkippableFact]
    public void 導入残高の表が_すべて作られている()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        var tables = Db.Value!.Query("SELECT name FROM sys.tables;", r => r.GetString(0))
                              .ToHashSet(StringComparer.OrdinalIgnoreCase);

        foreach (var t in new[] { "t_opening_batch", "t_opening_account", "t_opening_ar",
                                  "t_opening_ap", "t_opening_stock", "t_opening_note",
                                  "t_opening_project", "t_opening_lot" })
        {
            Assert.True(tables.Contains(t), $"{t} がありません。db/11_opening_schema.sql を流してください。");
        }
    }

    [SkippableFact]
    public void 確定できる登録は_年度ごとに1本だけ()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        /* 同じ年度で 2 本確定できてしまうと、どちらが期首残高か決まらない。
           フィルター付きの一意索引で止めている */
        var exists = Convert.ToInt32(Db.Value!.Scalar(@"
SELECT COUNT(*) FROM sys.indexes
WHERE name = N'UQ_opb_fixed_year' AND has_filter = 1;"));

        Assert.Equal(1, exists);
    }

    [SkippableFact]
    public void 設定の既定値が_読める()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        var s = Service();

        Assert.True(s.Tolerance >= 0m);
        Assert.True(s.Strict || !s.Strict);   // 例外なく読めること
    }

    [SkippableFact]
    public void 一覧が_例外なく読める()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        Assert.NotNull(Service().ListBatches());
    }

    [SkippableFact]
    public void 補助明細は_親を消すと一緒に消える設定になっている()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        /* 作りかけの導入残高を消したいのに、明細が残って消せない
           ということが起きないよう、CASCADE を付けてある */
        var notCascade = Db.Value!.Query(@"
SELECT f.name
FROM sys.foreign_keys f
WHERE f.referenced_object_id = OBJECT_ID('dbo.t_opening_batch')
  AND f.delete_referential_action <> 1;", r => r.GetString(0));

        Assert.True(notCascade.Count == 0,
            "ON DELETE CASCADE が付いていない外部キー : " + string.Join(", ", notCascade));
    }
}
