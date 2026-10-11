using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// データベースの負荷と使用状況。
///
/// 見るもの
///   ・テーブルごとの行数と大きさ  … sys.tables / sys.partitions / sys.allocation_units
///   ・テーブルごとの読み書き回数  … sys.dm_db_index_usage_stats
///   ・索引の断片化                … sys.dm_db_index_physical_stats (任意)
///   ・ファイルの大きさと空き      … sys.database_files
///
/// 画面には<b>機能名</b>で出す。テーブル名を並べても、
/// どの業務が重いのかが読み取れないため。対応は TableCatalog が持つ。
///
/// 読み書きの回数は<b>データベースが開いてからの累計</b>であって、
/// 導入してからの累計ではない。AUTO_CLOSE が有効だと、
/// 最後の接続が切れた時点で 0 に戻る。
/// だから「記録を取って差を見る」形にしてある (t_db_snapshot)。
/// </summary>
public sealed class DbStatService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;

    public DbStatService(Database db, AuditService audit, MasterService master)
    {
        _db = db;
        _audit = audit;
        _master = master;
    }

    /*================================================================
     * 設定
     *==============================================================*/

    private int ConfigInt(string key, int fallback)
    {
        var value = _master.GetConfig(key);
        return int.TryParse(value, out var n) ? n : fallback;
    }

    public int WarnRows => ConfigInt("DBSTAT_WARN_ROWS", 1_000_000);
    public int WarnKb => ConfigInt("DBSTAT_WARN_KB", 512_000);
    public int WarnFragment => ConfigInt("DBSTAT_WARN_FRAG", 30);
    public int FragmentMinPages => ConfigInt("DBSTAT_FRAG_MIN_PAGES", 64);
    public int KeepMonths => ConfigInt("DBSTAT_KEEP_MONTHS", 24);

    /*================================================================
     * いまの負荷
     *==============================================================*/

    private const string SizeSql = @"
SELECT t.name AS TableName,
       SUM(CASE WHEN p.index_id IN (0, 1) THEN p.rows ELSE 0 END)        AS RowCnt,
       SUM(CASE WHEN p.index_id IN (0, 1) THEN a.used_pages ELSE 0 END)  AS DataPages,
       SUM(CASE WHEN p.index_id NOT IN (0, 1) THEN a.used_pages ELSE 0 END) AS IndexPages,
       SUM(a.total_pages)                                                AS TotalPages,
       COUNT(DISTINCT CASE WHEN i.index_id > 0 THEN i.index_id END)      AS IndexCount
  FROM sys.tables t
  JOIN sys.indexes i      ON i.object_id = t.object_id
  JOIN sys.partitions p   ON p.object_id = i.object_id AND p.index_id = i.index_id
  JOIN sys.allocation_units a ON a.container_id = p.partition_id
 WHERE t.is_ms_shipped = 0
 GROUP BY t.name;";

    private const string UsageSql = @"
SELECT OBJECT_NAME(s.object_id) AS TableName,
       SUM(CAST(s.user_seeks AS bigint) + s.user_scans + s.user_lookups) AS Reads,
       SUM(CAST(s.user_updates AS bigint))                               AS Writes,
       MAX(x.LastAt)                                                     AS LastAccessAt
  FROM sys.dm_db_index_usage_stats s
 CROSS APPLY (SELECT MAX(v) AS LastAt FROM (VALUES
        (s.last_user_seek), (s.last_user_scan), (s.last_user_lookup), (s.last_user_update)) AS t(v)) x
 WHERE s.database_id = DB_ID()
 GROUP BY s.object_id;";

    /// <summary>
    /// いまの負荷を読む。
    /// </summary>
    /// <param name="withFragment">
    /// 索引の断片化も調べるか。調べるとページを数えるぶん時間がかかるので、
    /// 画面からは明示的に指定させる。
    /// </param>
    public DbLoadResult Load(bool withFragment = false)
    {
        var result = new DbLoadResult
        {
            DatabaseName = _db.QueryFirst("SELECT DB_NAME() AS Name;",
                                          r => Database.GetString(r, "Name")) ?? "",
            FragmentChecked = withFragment,
        };

        /*--- 1. 大きさ ---*/
        var tables = _db.Query(SizeSql, r => new TableLoad
        {
            TableName = Database.GetString(r, "TableName"),
            RowCount = Database.GetLong(r, "RowCnt"),
            DataKb = Database.GetLong(r, "DataPages") * 8,
            IndexKb = Database.GetLong(r, "IndexPages") * 8,
            TotalKb = Database.GetLong(r, "TotalPages") * 8,
            IndexCount = Database.GetInt(r, "IndexCount"),
        });

        /*--- 2. 読み書き。権限が無ければここで諦める ---*/
        var usage = new Dictionary<string, (long Reads, long Writes, DateTime? Last)>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var row in _db.Query(UsageSql, r => (
                Name: Database.GetStringOrNull(r, "TableName") ?? "",
                Reads: Database.GetLong(r, "Reads"),
                Writes: Database.GetLong(r, "Writes"),
                Last: Database.GetDateOrNull(r, "LastAccessAt"))))
            {
                if (!string.IsNullOrEmpty(row.Name))
                    usage[row.Name] = (row.Reads, row.Writes, row.Last);
            }

            result.StatsAvailable = true;
        }
        catch (SqlException ex)
        {
            /* VIEW DATABASE STATE が無いと読めない。
               大きさは読めているので、そこだけ出して理由を添える */
            result.StatsAvailable = false;
            result.StatsNote = "読み書きの回数を読めませんでした。"
                             + "データベースに対する VIEW DATABASE STATE の権限が要ります。"
                             + $" ({ex.Message})";
        }

        /*--- 3. いつからの数字か ---*/
        result.StatsSinceAt = StatsSince();
        result.AutoClose = IsAutoClose();

        if (result.StatsAvailable && result.AutoClose && result.StatsNote is null)
        {
            result.StatsNote = "このデータベースは AUTO_CLOSE が有効です。"
                             + "最後の接続が切れると読み書きの回数は 0 に戻るため、"
                             + "長い期間の傾向は「使用状況の記録」で見てください。";
        }

        /*--- 4. 断片化 (任意) ---*/
        var fragment = withFragment ? Fragmentation() : new Dictionary<string, decimal>();

        /*--- 5. 機能を結びつける ---*/
        var features = FeatureNames();

        foreach (var t in tables)
        {
            if (usage.TryGetValue(t.TableName, out var u))
            {
                t.Reads = u.Reads;
                t.Writes = u.Writes;
                t.LastAccessAt = u.Last;
            }

            if (fragment.TryGetValue(t.TableName, out var f)) t.MaxFragmentPercent = f;

            var info = TableCatalog.Find(t.TableName);
            t.FeatureKey = info?.FeatureKey ?? "";
            t.Role = info?.Role ?? "";

            if (info is null)
            {
                /* 一覧に載っていないテーブル。スキーマを足して対応を書き忘れると
                   ここに出る。隠さずに、そうと分かる形で出す */
                t.FeatureName = "(未分類)";
                t.CategoryName = "未分類";
            }
            else if (features.TryGetValue(info.FeatureKey, out var f2))
            {
                t.FeatureName = f2.Name;
                t.CategoryName = f2.Category;
            }
            else
            {
                var common = TableCatalog.FindCommon(info.FeatureKey);
                t.FeatureName = common?.Name ?? info.FeatureKey;
                t.CategoryName = common?.Category ?? "その他";
            }
        }

        result.Tables = tables.OrderByDescending(t => t.TotalKb).ToList();
        result.Features = Summarize(result.Tables);
        return result;
    }

    /// <summary>機能ごとにまとめる。</summary>
    public static List<FeatureLoad> Summarize(IEnumerable<TableLoad> tables) =>
        tables.GroupBy(t => t.FeatureKey)
              .Select(g => new FeatureLoad
              {
                  FeatureKey = g.Key,
                  FeatureName = g.First().FeatureName,
                  CategoryName = g.First().CategoryName,
                  TableCount = g.Count(),
                  RowCount = g.Sum(t => t.RowCount),
                  TotalKb = g.Sum(t => t.TotalKb),
                  Reads = g.Sum(t => t.Reads),
                  Writes = g.Sum(t => t.Writes),
              })
              .OrderByDescending(f => f.TotalKb)
              .ToList();

    /// <summary>
    /// 読み書きの回数がいつから積み上がっているか。
    ///
    /// AUTO_CLOSE が無効なら SQL Server の起動時刻。
    /// 有効なら最後にデータベースが開いた時刻に近いが、それを直接示す値は無い。
    /// そのため<b>どちらであっても起動時刻を返し、画面で AUTO_CLOSE の注記を添える</b>。
    /// </summary>
    private DateTime? StatsSince()
    {
        try
        {
            return _db.QueryFirst(
                "SELECT sqlserver_start_time AS StartedAt FROM sys.dm_os_sys_info;",
                r => Database.GetDateOrNull(r, "StartedAt"));
        }
        catch (SqlException)
        {
            // VIEW SERVER STATE が無い。分からないものは分からないままにする
            return null;
        }
    }

    private bool IsAutoClose()
    {
        try
        {
            return _db.QueryFirst(
                "SELECT is_auto_close_on AS AutoClose FROM sys.databases WHERE database_id = DB_ID();",
                r => Database.GetBool(r, "AutoClose"));
        }
        catch (SqlException)
        {
            return false;
        }
    }

    /// <summary>テーブルごとの、いちばん断片化している索引の率。</summary>
    private Dictionary<string, decimal> Fragmentation()
    {
        var map = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var row in _db.Query(@"
SELECT OBJECT_NAME(ps.object_id) AS TableName,
       MAX(ps.avg_fragmentation_in_percent) AS Frag
  FROM sys.dm_db_index_physical_stats(DB_ID(), NULL, NULL, NULL, 'LIMITED') ps
 WHERE ps.page_count >= @MinPages
   AND ps.index_id > 0
 GROUP BY ps.object_id;",
                r => (Name: Database.GetStringOrNull(r, "TableName") ?? "",
                      Frag: Database.GetDecimal(r, "Frag")),
                ("@MinPages", FragmentMinPages)))
            {
                if (!string.IsNullOrEmpty(row.Name)) map[row.Name] = Math.Round(row.Frag, 1);
            }
        }
        catch (SqlException)
        {
            // 権限が無ければ空のまま。画面には「—」が出る
        }
        return map;
    }

    private Dictionary<string, (string Name, string Category)> FeatureNames() =>
        _db.Query("SELECT FeatureKey, FeatureName, CategoryName FROM dbo.m_feature;",
                  r => (Key: Database.GetString(r, "FeatureKey"),
                        Name: Database.GetString(r, "FeatureName"),
                        Category: Database.GetString(r, "CategoryName")))
           .ToDictionary(x => x.Key, x => (x.Name, x.Category), StringComparer.Ordinal);

    /*================================================================
     * ファイル
     *==============================================================*/

    public sealed class DbFile
    {
        public string Name { get; set; } = "";
        public string TypeDesc { get; set; } = "";
        public long SizeKb { get; set; }
        public long UsedKb { get; set; }
        public long MaxSizeKb { get; set; }
        public bool Unlimited => MaxSizeKb < 0;
        public long FreeKb => Math.Max(0, SizeKb - UsedKb);
        public string PhysicalName { get; set; } = "";
    }

    public List<DbFile> Files() => _db.Query(@"
SELECT name, type_desc, physical_name,
       CAST(size AS bigint) * 8                                AS SizeKb,
       CAST(FILEPROPERTY(name, 'SpaceUsed') AS bigint) * 8      AS UsedKb,
       CASE WHEN max_size < 0 THEN max_size
            ELSE CAST(max_size AS bigint) * 8 END               AS MaxSizeKb
  FROM sys.database_files
 ORDER BY type_desc, name;",
        r => new DbFile
        {
            Name = Database.GetString(r, "name"),
            TypeDesc = Database.GetString(r, "type_desc"),
            PhysicalName = Database.GetString(r, "physical_name"),
            SizeKb = Database.GetLong(r, "SizeKb"),
            UsedKb = Database.GetLong(r, "UsedKb"),
            MaxSizeKb = Database.GetLong(r, "MaxSizeKb"),
        });

    /*================================================================
     * 記録を取る
     *==============================================================*/

    /// <summary>
    /// いまの使用状況を記録する。
    /// 読み書きの回数もそのまま残すので、2 つの記録の差で期間中の量が分かる。
    /// </summary>
    public DbSnapshot Take(User actor, string? note = null, string takenBy = DbStatCodes.TakenManual)
    {
        RequireAdmin(actor);

        var load = Load(withFragment: false);
        var files = Files();

        var snapshot = new DbSnapshot
        {
            TakenAt = DateTime.Now,
            DatabaseName = load.DatabaseName,
            TakenBy = takenBy,
            DataSizeKb = files.Where(f => f.TypeDesc == "ROWS").Sum(f => f.SizeKb),
            DataUsedKb = files.Where(f => f.TypeDesc == "ROWS").Sum(f => f.UsedKb),
            LogSizeKb = files.Where(f => f.TypeDesc == "LOG").Sum(f => f.SizeKb),
            LogUsedKb = files.Where(f => f.TypeDesc == "LOG").Sum(f => f.UsedKb),
            DataFileCount = files.Count(f => f.TypeDesc == "ROWS"),
            TableCount = load.TableCount,
            TotalRows = load.TotalRows,
            TotalKb = load.TotalKb,
            TotalReads = load.TotalReads,
            TotalWrites = load.TotalWrites,
            StatsSinceAt = load.StatsSinceAt,
            StatsAvailable = load.StatsAvailable,
            Note = Cut(note, 200),
            TakenByUserId = actor.UserId,
        };

        var id = _db.InTransaction((con, tx) =>
        {
            var no = NumberGenerator.NextByPrefix(con, tx, "DBS", DateTime.Today);

            var snapshotId = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_db_snapshot
 (SnapshotNo, TakenAt, DatabaseName, TakenBy,
  DataSizeKb, DataUsedKb, LogSizeKb, LogUsedKb, DataFileCount,
  TableCount, TotalRows, TotalKb,
  TotalReads, TotalWrites, StatsSinceAt, StatsAvailable, Note, TakenByUserId)
OUTPUT INSERTED.SnapshotId
VALUES (@No, @At, @Db, @By,
        @Dsz, @Dus, @Lsz, @Lus, @Dfc,
        @Tc, @Tr, @Tk,
        @Rd, @Wr, @Since, @Sa, @Note, @User);",
                ("@No", no), ("@At", snapshot.TakenAt), ("@Db", snapshot.DatabaseName),
                ("@By", snapshot.TakenBy),
                ("@Dsz", snapshot.DataSizeKb), ("@Dus", snapshot.DataUsedKb),
                ("@Lsz", snapshot.LogSizeKb), ("@Lus", snapshot.LogUsedKb),
                ("@Dfc", snapshot.DataFileCount),
                ("@Tc", snapshot.TableCount), ("@Tr", snapshot.TotalRows), ("@Tk", snapshot.TotalKb),
                ("@Rd", snapshot.TotalReads), ("@Wr", snapshot.TotalWrites),
                ("@Since", snapshot.StatsSinceAt), ("@Sa", snapshot.StatsAvailable),
                ("@Note", snapshot.Note), ("@User", actor.UserId)));

            snapshot.SnapshotNo = no;

            foreach (var t in load.Tables)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_db_snapshot_table
 (SnapshotId, TableName, RowCnt, DataKb, IndexKb, TotalKb, Reads, Writes, LastAccessAt)
VALUES (@Id, @Table, @Rows, @Data, @Index, @Total, @Reads, @Writes, @Last);",
                    ("@Id", snapshotId), ("@Table", t.TableName), ("@Rows", t.RowCount),
                    ("@Data", t.DataKb), ("@Index", t.IndexKb), ("@Total", t.TotalKb),
                    ("@Reads", t.Reads), ("@Writes", t.Writes), ("@Last", t.LastAccessAt));
            }

            return snapshotId;
        });

        snapshot.SnapshotId = id;

        _audit.Log(actor, "DBSTAT_TAKE", "t_db_snapshot", id.ToString(),
                   $"{snapshot.SnapshotNo} / {snapshot.TableCount} 表 / {snapshot.TotalRows:N0} 行");

        Purge();
        return snapshot;
    }

    /// <summary>古い記録を落とす。0 なら何もしない。</summary>
    private void Purge()
    {
        var months = KeepMonths;
        if (months <= 0) return;

        _db.Execute("DELETE FROM dbo.t_db_snapshot WHERE TakenAt < DATEADD(MONTH, -@M, SYSDATETIME());",
                    ("@M", months));
    }

    /*================================================================
     * 記録を読む
     *==============================================================*/

    private const string SnapshotSelect = @"
SELECT s.SnapshotId, s.SnapshotNo, s.TakenAt, s.DatabaseName, s.TakenBy,
       s.DataSizeKb, s.DataUsedKb, s.LogSizeKb, s.LogUsedKb, s.DataFileCount,
       s.TableCount, s.TotalRows, s.TotalKb,
       s.TotalReads, s.TotalWrites, s.StatsSinceAt, s.StatsAvailable,
       s.Note, s.TakenByUserId, u.UserName AS TakenByUserName
  FROM dbo.t_db_snapshot s
  LEFT JOIN dbo.m_user u ON u.UserId = s.TakenByUserId ";

    private static DbSnapshot MapSnapshot(SqlDataReader r) => new()
    {
        SnapshotId = Database.GetInt(r, "SnapshotId"),
        SnapshotNo = Database.GetString(r, "SnapshotNo"),
        TakenAt = Database.GetDate(r, "TakenAt"),
        DatabaseName = Database.GetString(r, "DatabaseName"),
        TakenBy = Database.GetString(r, "TakenBy"),
        DataSizeKb = Database.GetLong(r, "DataSizeKb"),
        DataUsedKb = Database.GetLong(r, "DataUsedKb"),
        LogSizeKb = Database.GetLong(r, "LogSizeKb"),
        LogUsedKb = Database.GetLong(r, "LogUsedKb"),
        DataFileCount = Database.GetInt(r, "DataFileCount"),
        TableCount = Database.GetInt(r, "TableCount"),
        TotalRows = Database.GetLong(r, "TotalRows"),
        TotalKb = Database.GetLong(r, "TotalKb"),
        TotalReads = Database.GetLong(r, "TotalReads"),
        TotalWrites = Database.GetLong(r, "TotalWrites"),
        StatsSinceAt = Database.GetDateOrNull(r, "StatsSinceAt"),
        StatsAvailable = Database.GetBool(r, "StatsAvailable"),
        Note = Database.GetStringOrNull(r, "Note"),
        TakenByUserId = Database.GetIntOrNull(r, "TakenByUserId"),
        TakenByUserName = Database.GetStringOrNull(r, "TakenByUserName"),
    };

    /// <summary>記録の一覧 (新しい順)。</summary>
    public List<DbSnapshot> ListSnapshots(int max = 200) =>
        /* 同じ時刻に 2 つ取ることがあるので、番号でも並べる。
           でないと「新しい順」が入れ替わって見える */
        _db.Query($"SELECT TOP (@Max) * FROM ({SnapshotSelect}) x "
                  + "ORDER BY TakenAt DESC, SnapshotId DESC;",
                  MapSnapshot, ("@Max", max));

    public DbSnapshot? GetSnapshot(int snapshotId, bool withTables = true)
    {
        var snapshot = _db.QueryFirst(SnapshotSelect + " WHERE s.SnapshotId = @Id;",
                                      MapSnapshot, ("@Id", snapshotId));
        if (snapshot is null) return null;

        if (withTables) snapshot.Tables = ListSnapshotTables(snapshotId);
        return snapshot;
    }

    public List<DbSnapshotTable> ListSnapshotTables(int snapshotId) => _db.Query(@"
SELECT SnapshotId, TableName, RowCnt, DataKb, IndexKb, TotalKb, Reads, Writes, LastAccessAt
  FROM dbo.t_db_snapshot_table
 WHERE SnapshotId = @Id
 ORDER BY TotalKb DESC;",
        r => new DbSnapshotTable
        {
            SnapshotId = Database.GetInt(r, "SnapshotId"),
            TableName = Database.GetString(r, "TableName"),
            RowCount = Database.GetLong(r, "RowCnt"),
            DataKb = Database.GetLong(r, "DataKb"),
            IndexKb = Database.GetLong(r, "IndexKb"),
            TotalKb = Database.GetLong(r, "TotalKb"),
            Reads = Database.GetLong(r, "Reads"),
            Writes = Database.GetLong(r, "Writes"),
            LastAccessAt = Database.GetDateOrNull(r, "LastAccessAt"),
        }, ("@Id", snapshotId));

    public void DeleteSnapshot(User actor, int snapshotId)
    {
        RequireAdmin(actor);

        _db.Execute("DELETE FROM dbo.t_db_snapshot WHERE SnapshotId = @Id;", ("@Id", snapshotId));
        _audit.Log(actor, "DBSTAT_DELETE", "t_db_snapshot", snapshotId.ToString());
    }

    /*================================================================
     * 2 つの記録を比べる
     *==============================================================*/

    /// <summary>
    /// 2 つの記録の差を出す。
    ///
    /// 読み書きの回数は累計なので、ふつうは「後 − 前」で期間中の量になる。
    /// ただし途中でデータベースが閉じると 0 に戻るため、
    /// <b>後の値が前より小さければ、後の値をそのまま期間中の量として扱う</b>
    /// (そのぶん実際より少なく出る。減ったように見せるよりは正しい)。
    /// </summary>
    public DbGrowthResult Compare(int fromId, int toId)
    {
        var from = GetSnapshot(fromId) ?? throw new BusinessException("比べるもとの記録が見つかりません。");
        var to = GetSnapshot(toId) ?? throw new BusinessException("比べる先の記録が見つかりません。");

        /* C# 版の不具合を修正: 記録の時刻は秒までなので、同じ秒に取った 2 つは前後が決まらず、
           逆の順に比べてしまうことがあった。同じ時刻なら番号の小さいほうを前とする (一覧の並びと同じ) */
        if (from.TakenAt > to.TakenAt || (from.TakenAt == to.TakenAt && from.SnapshotId > to.SnapshotId))
            (from, to) = (to, from);

        var features = FeatureNames();
        var before = from.Tables.ToDictionary(t => t.TableName, StringComparer.OrdinalIgnoreCase);

        var rows = new List<DbGrowthRow>();
        foreach (var t in to.Tables)
        {
            before.TryGetValue(t.TableName, out var b);

            var info = TableCatalog.Find(t.TableName);
            var row = new DbGrowthRow
            {
                TableName = t.TableName,
                Role = info?.Role ?? "",
                FromRows = b?.RowCount ?? 0,
                ToRows = t.RowCount,
                FromKb = b?.TotalKb ?? 0,
                ToKb = t.TotalKb,
            };

            if (info is not null && features.TryGetValue(info.FeatureKey, out var f))
            {
                row.FeatureName = f.Name;
                row.CategoryName = f.Category;
            }
            else
            {
                var common = info is null ? null : TableCatalog.FindCommon(info.FeatureKey);
                row.FeatureName = common?.Name ?? "(未分類)";
                row.CategoryName = common?.Category ?? "未分類";
            }

            var (reads, resetR) = Delta(b?.Reads ?? 0, t.Reads);
            var (writes, resetW) = Delta(b?.Writes ?? 0, t.Writes);
            row.Reads = reads;
            row.Writes = writes;
            row.CounterReset = resetR || resetW;

            rows.Add(row);
        }

        /* 前にあって後に無いテーブル (消したもの) も出す */
        foreach (var b in from.Tables.Where(x => !to.Tables.Any(
                     y => string.Equals(y.TableName, x.TableName, StringComparison.OrdinalIgnoreCase))))
        {
            var info = TableCatalog.Find(b.TableName);
            rows.Add(new DbGrowthRow
            {
                TableName = b.TableName,
                Role = info?.Role ?? "",
                FeatureName = "(いまは無い)",
                CategoryName = "未分類",
                FromRows = b.RowCount,
                ToRows = 0,
                FromKb = b.TotalKb,
                ToKb = 0,
            });
        }

        return new DbGrowthResult
        {
            From = from,
            To = to,
            Rows = rows.OrderByDescending(r => r.KbDelta).ThenByDescending(r => r.RowDelta).ToList(),
        };
    }

    /// <summary>
    /// 累計の差。後が前より小さければ途中で 0 に戻ったとみなす。
    /// 戻り値は (期間中の量, 戻ったか)。
    /// </summary>
    public static (long Value, bool Reset) Delta(long before, long after) =>
        after >= before ? (after - before, false) : (after, true);

    /*================================================================
     * 共通
     *==============================================================*/

    private static void RequireAdmin(User actor)
    {
        if (!actor.IsAdmin)
            throw new BusinessException("この操作はシステム管理者だけが行えます。");
    }

    private static string? Cut(string? value, int max) =>
        string.IsNullOrWhiteSpace(value) ? null
        : (value!.Length <= max ? value : value[..max]);
}
