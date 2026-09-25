using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

/// <summary>
/// テーブルと機能の対応表の検証。
///
/// この表がずれると、画面に「(未分類)」が並ぶか、
/// もっと悪いことに<b>別の機能の名前で出てしまう</b>。
/// スキーマを足したときに書き忘れることが確実に起きるので、
/// 実データベースと突き合わせて見張る。
/// </summary>
public sealed class TableCatalogTests
{
    [Fact]
    public void テーブル名は_重複していない()
    {
        var names = TableCatalog.Tables.Select(t => t.Table).ToList();

        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    [Fact]
    public void すべての行に_機能キーと内容が入っている()
    {
        foreach (var t in TableCatalog.Tables)
        {
            Assert.False(string.IsNullOrWhiteSpace(t.FeatureKey), $"{t.Table} に機能キーがありません");
            Assert.False(string.IsNullOrWhiteSpace(t.Role), $"{t.Table} に内容がありません");
        }
    }

    [Fact]
    public void 共通の区分は_名前と区分を持っている()
    {
        foreach (var g in TableCatalog.CommonGroups)
        {
            Assert.False(string.IsNullOrWhiteSpace(g.Name));
            Assert.False(string.IsNullOrWhiteSpace(g.Category));
        }

        Assert.True(TableCatalog.IsCommon(TableCatalog.CommonMaster));
        Assert.False(TableCatalog.IsCommon("acc.journal"));
    }

    [Fact]
    public void 探すときは_大文字小文字を区別しない()
    {
        Assert.NotNull(TableCatalog.Find("t_journal"));
        Assert.NotNull(TableCatalog.Find("T_JOURNAL"));
        Assert.Null(TableCatalog.Find("t_nothing"));
    }

    [SkippableFact]
    public void 機能キーは_スクリプトに出てくるものだけ()
    {
        /* m_feature に入るキーは db/*.sql が作る。
           一覧に書き間違いがあると、画面で機能名が出ずキーがそのまま出る。 */
        var scripts = CompanyProvisioner.FindScriptsDirectory();
        Skip.IfNot(Directory.Exists(scripts), "db フォルダが見つからないためスキップします。");

        var sql = string.Join('\n', Directory.GetFiles(scripts, "*.sql").Select(File.ReadAllText));

        foreach (var key in TableCatalog.Tables.Select(t => t.FeatureKey).Distinct())
        {
            if (TableCatalog.IsCommon(key)) continue;
            Assert.True(sql.Contains($"N'{key}'"), $"{key} が db のスクリプトに見つかりません");
        }
    }

    [Fact]
    public void 新しい2つのテーブルも_対応表に載っている()
    {
        Assert.Equal("sys.dbusage", TableCatalog.Find("t_db_snapshot")!.FeatureKey);
        Assert.Equal("sys.dbusage", TableCatalog.Find("t_db_snapshot_table")!.FeatureKey);
    }
}

/// <summary>読み書きの差の取り方と、表示のための計算。</summary>
public sealed class DbStatCalcTests
{
    [Fact]
    public void 累計が増えていれば_差がそのまま期間中の量になる()
    {
        var (value, reset) = DbStatService.Delta(100, 250);

        Assert.Equal(150, value);
        Assert.False(reset);
    }

    [Fact]
    public void 累計が減っていたら_0に戻ったとみなす()
    {
        /* データベースが閉じると sys.dm_db_index_usage_stats は消える。
           「減った」と見せるより、後の値をそのまま期間中の量として出す。 */
        var (value, reset) = DbStatService.Delta(500, 30);

        Assert.Equal(30, value);
        Assert.True(reset);
    }

    [Fact]
    public void 同じ値なら_0で戻っていない()
    {
        var (value, reset) = DbStatService.Delta(42, 42);

        Assert.Equal(0, value);
        Assert.False(reset);
    }

    [Fact]
    public void 大きさは_桁に応じて単位を変える()
    {
        Assert.Equal("0 KB", SizeText.Of(0));
        Assert.Equal("512 KB", SizeText.Of(512));
        Assert.Equal("1.0 MB", SizeText.Of(1024));
        Assert.Equal("1.50 GB", SizeText.Of(1024 * 1024 * 3 / 2));
    }

    [Fact]
    public void 一行あたりの大きさは_行が無ければ0()
    {
        Assert.Equal(0, new TableLoad { RowCount = 0, TotalKb = 800 }.BytesPerRow);
        Assert.Equal(8192, new TableLoad { RowCount = 10, TotalKb = 80 }.BytesPerRow);
    }

    [Fact]
    public void 機能ごとの集計は_行数と大きさを足し上げる()
    {
        var tables = new List<TableLoad>
        {
            new() { TableName = "t_journal", FeatureKey = "acc.journal", FeatureName = "仕訳",
                    CategoryName = "会計", RowCount = 100, TotalKb = 40, Reads = 5, Writes = 2 },
            new() { TableName = "t_journal_line", FeatureKey = "acc.journal", FeatureName = "仕訳",
                    CategoryName = "会計", RowCount = 300, TotalKb = 60, Reads = 7, Writes = 3 },
            new() { TableName = "m_user", FeatureKey = "common.master", FeatureName = "共通マスタ",
                    CategoryName = "管理", RowCount = 9, TotalKb = 16 },
        };

        var summary = DbStatService.Summarize(tables);

        Assert.Equal(2, summary.Count);

        var journal = summary.Single(f => f.FeatureKey == "acc.journal");
        Assert.Equal(2, journal.TableCount);
        Assert.Equal(400, journal.RowCount);
        Assert.Equal(100, journal.TotalKb);
        Assert.Equal(17, journal.Access);

        // 大きい順に並ぶ
        Assert.Equal("acc.journal", summary[0].FeatureKey);
    }

    [Fact]
    public void 使用率は_確保した大きさに対する割合()
    {
        var s = new DbSnapshot { DataSizeKb = 1000, DataUsedKb = 250, LogSizeKb = 200, LogUsedKb = 20 };

        Assert.Equal(25.0m, s.DataUsedPercent);
        Assert.Equal(10.0m, s.LogUsedPercent);
        Assert.Equal(750, s.DataFreeKb);
        Assert.Equal(1200, s.FileSizeKb);
    }

    [Fact]
    public void ファイルの大きさが0なら_使用率は0で割らない()
    {
        var s = new DbSnapshot();

        Assert.Equal(0m, s.DataUsedPercent);
        Assert.Equal(0m, s.LogUsedPercent);
    }

    [Fact]
    public void 増え方から_空きを使い切るまでの日数を出す()
    {
        var g = new DbGrowthResult
        {
            From = new DbSnapshot { TakenAt = new DateTime(2026, 9, 1), TotalKb = 1000 },
            To = new DbSnapshot
            {
                TakenAt = new DateTime(2026, 9, 11), TotalKb = 2000,
                DataSizeKb = 10_000, DataUsedKb = 5_000,
            },
        };

        Assert.Equal(10, g.Days);
        Assert.Equal(1000, g.KbDelta);
        Assert.Equal(100m, g.KbPerDay);
        Assert.Equal(50, g.DaysUntilFull);    // 空き 5,000KB ÷ 100KB/日
    }

    [Fact]
    public void 増えていなければ_使い切るまでの日数は出さない()
    {
        var g = new DbGrowthResult
        {
            From = new DbSnapshot { TakenAt = new DateTime(2026, 9, 1), TotalKb = 2000 },
            To = new DbSnapshot { TakenAt = new DateTime(2026, 9, 11), TotalKb = 2000, DataSizeKb = 10_000 },
        };

        Assert.Equal(0m, g.KbPerDay);
        Assert.Null(g.DaysUntilFull);
    }

    [Fact]
    public void 同じ日の記録どうしでは_1日あたりを出さない()
    {
        // 0 日で割ると落ちる。出せないものは出さない
        var g = new DbGrowthResult
        {
            From = new DbSnapshot { TakenAt = new DateTime(2026, 9, 1, 9, 0, 0) },
            To = new DbSnapshot { TakenAt = new DateTime(2026, 9, 1, 18, 0, 0), TotalKb = 500 },
        };

        Assert.Equal(0, g.Days);
        Assert.Null(g.KbPerDay);
        Assert.Null(g.DaysUntilFull);
    }

    [Fact]
    public void 増加率は_もとが0なら100パーセント()
    {
        Assert.Equal(100m, new DbGrowthRow { FromRows = 0, ToRows = 5 }.RowPercent);
        Assert.Equal(0m, new DbGrowthRow { FromRows = 0, ToRows = 0 }.RowPercent);
        Assert.Equal(50m, new DbGrowthRow { FromRows = 100, ToRows = 150 }.RowPercent);
    }

    [Fact]
    public void 記録の取り方に_名前が付いている()
    {
        Assert.Equal("手動", DbStatCodes.TakenByName(DbStatCodes.TakenManual));
        Assert.Equal("自動", DbStatCodes.TakenByName(DbStatCodes.TakenAuto));
    }
}

/// <summary>
/// 実データベースに対する検証。
/// SQL Server に接続できない環境ではスキップする。
/// </summary>
public sealed class DbStatDatabaseTests
{
    private static readonly Lazy<Database?> Db = new(() =>
    {
        var db = new Database(AppSettings.Load().ConnectionString);
        return db.TestConnection() is null ? db : null;
    });

    private static bool Available => Db.Value is not null;

    private static DbStatService Service()
    {
        var db = Db.Value!;
        var audit = new AuditService(db);
        return new DbStatService(db, audit, new MasterService(db, audit));
    }

    [SkippableFact]
    public void データベースの全テーブルが_対応表に載っている()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        var actual = Db.Value!.Query(
            "SELECT name FROM sys.tables WHERE is_ms_shipped = 0 ORDER BY name;",
            r => Database.GetString(r, "name"));

        var missing = actual.Where(t => TableCatalog.Find(t) is null).ToList();

        Assert.True(missing.Count == 0,
            "対応表に無いテーブル : " + string.Join(", ", missing));
    }

    [SkippableFact]
    public void 対応表のテーブルが_すべて実在する()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        var actual = Db.Value!.Query(
            "SELECT name FROM sys.tables WHERE is_ms_shipped = 0;",
            r => Database.GetString(r, "name"))
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var ghost = TableCatalog.Tables.Where(t => !actual.Contains(t.Table)).Select(t => t.Table).ToList();

        Assert.True(ghost.Count == 0, "実在しないテーブル : " + string.Join(", ", ghost));
    }

    [SkippableFact]
    public void 機能キーが_すべて実在する()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        var features = Db.Value!.Query("SELECT FeatureKey FROM dbo.m_feature;",
                                       r => Database.GetString(r, "FeatureKey"))
                                .ToHashSet(StringComparer.Ordinal);

        var missing = TableCatalog.Tables
            .Select(t => t.FeatureKey)
            .Distinct()
            .Where(k => !TableCatalog.IsCommon(k) && !features.Contains(k))
            .ToList();

        Assert.True(missing.Count == 0, "m_feature に無い機能キー : " + string.Join(", ", missing));
    }

    [SkippableFact]
    public void 負荷を読むと_全テーブルに機能名が付く()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        var load = Service().Load();

        Assert.NotEmpty(load.Tables);
        Assert.DoesNotContain(load.Tables, t => t.FeatureName == "(未分類)");
        Assert.DoesNotContain(load.Tables, t => string.IsNullOrEmpty(t.CategoryName));

        // まとめた合計は、明細の合計と一致する
        Assert.Equal(load.Tables.Sum(t => t.TotalKb), load.Features.Sum(f => f.TotalKb));
        Assert.Equal(load.Tables.Sum(t => t.RowCount), load.Features.Sum(f => f.RowCount));
    }

    [SkippableFact]
    public void 読み書きの回数が_いつからの値か分かる()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        var load = Service().Load();

        /* 読めたなら「いつから」も出せていること。
           読めなかったなら、理由が画面に出せる形で入っていること。 */
        if (load.StatsAvailable)
            Assert.True(load.StatsSinceAt is not null || load.StatsNote is not null);
        else
            Assert.False(string.IsNullOrWhiteSpace(load.StatsNote));
    }

    [SkippableFact]
    public void ファイルの一覧に_データとログが出る()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        var files = Service().Files();

        Assert.Contains(files, f => f.TypeDesc == "ROWS");
        Assert.Contains(files, f => f.TypeDesc == "LOG");
        Assert.All(files, f => Assert.True(f.SizeKb > 0));
    }

    [SkippableFact]
    public void 設定が_9番のスクリプトで入っている()
    {
        Skip.IfNot(Available, "データベースに接続できないためスキップします。");

        var service = Service();

        Assert.True(service.WarnRows > 0);
        Assert.True(service.WarnKb > 0);
        Assert.InRange(service.WarnFragment, 1, 100);
        Assert.True(service.FragmentMinPages > 0);
    }
}
