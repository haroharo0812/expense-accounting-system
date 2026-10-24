using System.Data;
using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 分析用データのコピー。
///
/// 集計を本番のデータベースで回すと、業務の入力と取り合いになる。
/// そこで、分析に要るテーブルとビューを別のインスタンス
/// (または同じインスタンスの別のデータベース) へ写してから集計する。
///
///   コピー先を設定から読む → 無ければデータベースを作る
///     → 対象ごとに、テーブルを作り直して SqlBulkCopy で流し込む
///     → 何をいつ何行写したかを記録する
///
/// コピー先は「作り直してよい」前提で扱う。書き戻しはしない。
/// </summary>
public sealed class BiExportService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;

    public BiExportService(Database db, AuditService audit, MasterService master)
    {
        _db = db;
        _audit = audit;
        _master = master;
    }

    /*================================================================
     * 設定
     *==============================================================*/

    public BiTarget LoadTarget()
    {
        var c = _master.LoadConfig();

        string Get(string key, string fallback) =>
            c.TryGetValue(key, out var v) && !string.IsNullOrWhiteSpace(v) ? v.Trim() : fallback;

        var tables = Get(Codes.CfgBiTargetTables, "")
            .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .ToList();

        return new BiTarget
        {
            Server = Get(Codes.CfgBiTargetServer, @".\SQLEXPRESS"),
            Database = Get(Codes.CfgBiTargetDatabase, "ExpenseAccountingBiDb"),
            Auth = Get(Codes.CfgBiTargetAuth, "INTEGRATED"),
            UserId = c.GetValueOrDefault(Codes.CfgBiTargetUser),
            Password = c.GetValueOrDefault(Codes.CfgBiTargetPassword),
            Tables = tables,
        };
    }

    /// <summary>コピー先につながるかを確かめる。画面の「接続を確認」で使う。</summary>
    public (bool Ok, string Message) TestConnection(BiTarget target)
    {
        try
        {
            // データベースがまだ無くても確かめられるよう master へつなぐ
            using var con = new SqlConnection(target.ConnectionString("master"));
            con.Open();

            using var cmd = new SqlCommand("SELECT @@VERSION;", con);
            var version = Convert.ToString(cmd.ExecuteScalar()) ?? "";
            var firstLine = version.Split('\n')[0].Trim();

            var exists = DatabaseExists(con, target.Database);

            return (true, $"接続できました。\n{firstLine}\n\nコピー先のデータベース : "
                + (exists ? "既にあります" : "まだありません (コピー時に作成します)"));
        }
        catch (Exception ex)
        {
            return (false, $"接続できませんでした。\n\n{ex.Message}");
        }
    }

    private static bool DatabaseExists(SqlConnection masterConnection, string database)
    {
        using var cmd = new SqlCommand("SELECT COUNT(*) FROM sys.databases WHERE name = @Name;", masterConnection);
        cmd.Parameters.AddWithValue("@Name", database);
        return Convert.ToInt32(cmd.ExecuteScalar()) > 0;
    }

    /*================================================================
     * コピー
     *==============================================================*/

    /// <summary>
    /// 設定した対象をコピー先へ写す。
    /// 会計年度を指定すると、年度の列を持つ対象だけその年度に絞る。
    /// </summary>
    public BiSnapshot Export(User actor, BiTarget target, int? fiscalYear, Action<string>? progress = null)
    {
        RequirePermission(actor);

        if (target.Tables.Count == 0)
            throw new BusinessException("コピーする対象が設定されていません。システム設定の BI_TARGET_TABLES を確認してください。");

        if (string.Equals(target.Database, CurrentDatabaseName(), StringComparison.OrdinalIgnoreCase)
            && IsSameServer(target.Server))
        {
            throw new BusinessException("コピー先が業務用のデータベースと同じです。別のデータベースを指定してください。");
        }

        var snapshotId = Convert.ToInt32(_db.Scalar(@"
INSERT INTO dbo.t_bi_snapshot (TargetServer, TargetDatabase, FiscalYear, CreatedByUserId)
OUTPUT INSERTED.SnapshotId
VALUES (@Server, @Db, @Year, @User);",
            ("@Server", target.Server), ("@Db", target.Database),
            ("@Year", fiscalYear), ("@User", actor.UserId)));

        long totalRows = 0;
        var tableCount = 0;

        try
        {
            progress?.Invoke("コピー先のデータベースを確認しています ...");
            EnsureDatabase(target);

            using var dest = new SqlConnection(target.ConnectionString());
            dest.Open();

            foreach (var name in target.Tables)
            {
                progress?.Invoke($"{name} をコピーしています ...");

                var started = Environment.TickCount64;
                try
                {
                    var rows = CopyOne(dest, name, fiscalYear);
                    var elapsed = (int)(Environment.TickCount64 - started);

                    RecordTable(snapshotId, name, rows, elapsed, null);
                    totalRows += rows;
                    tableCount++;
                }
                catch (Exception ex)
                {
                    // 1 つ失敗しても残りは続ける。何が落ちたかは記録に残す
                    RecordTable(snapshotId, name, 0, (int)(Environment.TickCount64 - started), ex.Message);
                }
            }

            var failed = Convert.ToInt32(_db.Scalar(
                "SELECT COUNT(*) FROM dbo.t_bi_snapshot_table WHERE SnapshotId = @Id AND ErrorMessage IS NOT NULL;",
                ("@Id", snapshotId)));

            Finish(snapshotId, failed == 0 ? Codes.SnapSuccess : Codes.SnapFailed, tableCount, totalRows,
                failed == 0 ? null : $"{failed} 件の対象でエラーが発生しました。");

            _audit.Log(actor, "BI_EXPORT", "BI", snapshotId.ToString(),
                $"{target.Server}/{target.Database} {tableCount}件 {totalRows:N0}行");
        }
        catch (Exception ex)
        {
            Finish(snapshotId, Codes.SnapFailed, tableCount, totalRows, ex.Message);
            throw new BusinessException($"コピーに失敗しました。\n\n{ex.Message}");
        }

        return GetSnapshot(snapshotId)!;
    }

    /// <summary>コピー先のデータベースが無ければ作る。</summary>
    private static void EnsureDatabase(BiTarget target)
    {
        using var con = new SqlConnection(target.ConnectionString("master"));
        con.Open();

        if (DatabaseExists(con, target.Database)) return;

        // データベース名は識別子なのでパラメータにできない。角かっこで囲み、閉じかっこをエスケープする
        var safe = target.Database.Replace("]", "]]");

        using var cmd = new SqlCommand($"CREATE DATABASE [{safe}];", con);
        cmd.ExecuteNonQuery();

        // SQL Server Express は新しい DB を AUTO_CLOSE ON で作るので、作った直後に OFF にする（使うたびに開き直して遅くなるのを防ぐ）
        using var autoClose = new SqlCommand($"ALTER DATABASE [{safe}] SET AUTO_CLOSE OFF;", con);
        autoClose.ExecuteNonQuery();
    }

    /// <summary>
    /// 対象を 1 つコピーする。
    /// コピー先は毎回作り直すので、業務側で列が増えても写した先に持ち越さない。
    /// </summary>
    private long CopyOne(SqlConnection dest, string sourceName, int? fiscalYear)
    {
        if (!IsSafeName(sourceName))
            throw new BusinessException($"コピー対象の名前が不正です : {sourceName}");

        // 対象が業務側に実在するか (テーブルでもビューでもよい)
        var exists = Convert.ToInt32(_db.Scalar(@"
SELECT COUNT(*) FROM sys.objects
WHERE name = @Name AND type IN ('U', 'V') AND SCHEMA_NAME(schema_id) = 'dbo';",
            ("@Name", sourceName)));

        if (exists == 0)
            throw new BusinessException($"{sourceName} は業務側に存在しません。");

        var hasYear = Convert.ToInt32(_db.Scalar(@"
SELECT COUNT(*) FROM sys.columns
WHERE object_id = OBJECT_ID('dbo.' + @Name) AND name = 'FiscalYear';",
            ("@Name", sourceName))) > 0;

        var where = fiscalYear is not null && hasYear ? " WHERE FiscalYear = @Year" : "";

        var table = new DataTable();
        using (var con = _db.OpenConnection())
        using (var cmd = new SqlCommand($"SELECT * FROM dbo.[{sourceName}]{where};", con))
        {
            if (where.Length > 0) cmd.Parameters.AddWithValue("@Year", fiscalYear);
            cmd.CommandTimeout = 300;

            using var reader = cmd.ExecuteReader();
            table.Load(reader);
        }

        // コピー先を作り直す
        using (var drop = new SqlCommand($"IF OBJECT_ID(N'dbo.[{sourceName}]', 'U') IS NOT NULL DROP TABLE dbo.[{sourceName}];", dest))
        {
            drop.ExecuteNonQuery();
        }

        using (var create = new SqlCommand(BuildCreateTable(sourceName, table), dest))
        {
            create.ExecuteNonQuery();
        }

        if (table.Rows.Count == 0) return 0;

        using var bulk = new SqlBulkCopy(dest)
        {
            DestinationTableName = $"dbo.[{sourceName}]",
            BatchSize = 5000,
            BulkCopyTimeout = 300,
        };

        foreach (DataColumn c in table.Columns)
            bulk.ColumnMappings.Add(c.ColumnName, c.ColumnName);

        bulk.WriteToServer(table);
        return table.Rows.Count;
    }

    /// <summary>読み込んだ内容から、コピー先のテーブル定義を組み立てる。</summary>
    private static string BuildCreateTable(string tableName, DataTable table)
    {
        var columns = table.Columns.Cast<DataColumn>()
            .Select(c => $"    [{c.ColumnName.Replace("]", "]]")}] {SqlTypeOf(c)} NULL");

        return $"CREATE TABLE dbo.[{tableName}] (\n{string.Join(",\n", columns)}\n);";
    }

    /// <summary>.NET の型から、コピー先で使う SQL Server の型を決める。</summary>
    private static string SqlTypeOf(DataColumn c)
    {
        var t = c.DataType;

        if (t == typeof(string)) return c.MaxLength is > 0 and <= 4000 ? $"NVARCHAR({c.MaxLength})" : "NVARCHAR(MAX)";
        if (t == typeof(decimal)) return "DECIMAL(18,4)";
        if (t == typeof(int)) return "INT";
        if (t == typeof(long)) return "BIGINT";
        if (t == typeof(short)) return "SMALLINT";
        if (t == typeof(byte)) return "TINYINT";
        if (t == typeof(bool)) return "BIT";
        if (t == typeof(DateTime)) return "DATETIME2(0)";
        if (t == typeof(Guid)) return "UNIQUEIDENTIFIER";
        if (t == typeof(double)) return "FLOAT";
        if (t == typeof(byte[])) return "VARBINARY(MAX)";

        return "NVARCHAR(MAX)";
    }

    /// <summary>対象名に使えるのは英数字とアンダースコアだけ。SQL を組み立てる前に弾く。</summary>
    private static bool IsSafeName(string name) =>
        name.Length is > 0 and <= 128 && name.All(ch => char.IsLetterOrDigit(ch) || ch == '_');

    private void RecordTable(int snapshotId, string name, long rows, int elapsedMs, string? error) =>
        _db.Execute(@"
INSERT INTO dbo.t_bi_snapshot_table (SnapshotId, TableName, RowCountCopied, ElapsedMs, ErrorMessage)
VALUES (@Id, @Name, @Rows, @Ms, @Error);",
            ("@Id", snapshotId), ("@Name", name), ("@Rows", rows), ("@Ms", elapsedMs),
            ("@Error", error is null ? null : Truncate(error, 1000)));

    private void Finish(int snapshotId, string status, int tableCount, long rows, string? error) =>
        _db.Execute(@"
UPDATE dbo.t_bi_snapshot
SET FinishedAt = SYSDATETIME(), Status = @Status, TableCount = @Tables,
    RowCountTotal = @Rows, ErrorMessage = @Error
WHERE SnapshotId = @Id;",
            ("@Id", snapshotId), ("@Status", status), ("@Tables", tableCount),
            ("@Rows", rows), ("@Error", error is null ? null : Truncate(error, 1000)));

    private static string Truncate(string s, int max) => s.Length <= max ? s : s[..max];

    private string CurrentDatabaseName() => Convert.ToString(_db.Scalar("SELECT DB_NAME();")) ?? "";

    /// <summary>コピー先が業務用と同じサーバーかどうか (書式の揺れを吸収する)。</summary>
    private bool IsSameServer(string server)
    {
        var current = Convert.ToString(_db.Scalar("SELECT @@SERVERNAME;")) ?? "";

        static string Normalize(string s) => s.Replace(".", Environment.MachineName)
            .Replace("(local)", Environment.MachineName, StringComparison.OrdinalIgnoreCase)
            .Trim().ToUpperInvariant();

        return Normalize(current) == Normalize(server);
    }

    /*================================================================
     * 実行履歴
     *==============================================================*/

    public List<BiSnapshot> ListSnapshots(int limit = 50) => _db.Query($@"
SELECT TOP {Math.Clamp(limit, 1, 500)}
       s.SnapshotId, s.StartedAt, s.FinishedAt, s.TargetServer, s.TargetDatabase,
       s.FiscalYear, s.TableCount, s.RowCountTotal, s.Status, s.ErrorMessage,
       s.CreatedByUserId, u.UserName AS CreatedByName
FROM dbo.t_bi_snapshot s
INNER JOIN dbo.m_user u ON u.UserId = s.CreatedByUserId
ORDER BY s.SnapshotId DESC;", MapSnapshot);

    public BiSnapshot? GetSnapshot(int snapshotId)
    {
        var s = _db.QueryFirst(@"
SELECT s.SnapshotId, s.StartedAt, s.FinishedAt, s.TargetServer, s.TargetDatabase,
       s.FiscalYear, s.TableCount, s.RowCountTotal, s.Status, s.ErrorMessage,
       s.CreatedByUserId, u.UserName AS CreatedByName
FROM dbo.t_bi_snapshot s
INNER JOIN dbo.m_user u ON u.UserId = s.CreatedByUserId
WHERE s.SnapshotId = @Id;", MapSnapshot, ("@Id", snapshotId));

        if (s is null) return null;

        s.Tables = _db.Query(@"
SELECT SnapshotTableId, SnapshotId, TableName, RowCountCopied, ElapsedMs, ErrorMessage
FROM dbo.t_bi_snapshot_table
WHERE SnapshotId = @Id
ORDER BY SnapshotTableId;",
            r => new BiSnapshotTable
            {
                SnapshotTableId = Database.GetInt(r, "SnapshotTableId"),
                SnapshotId = Database.GetInt(r, "SnapshotId"),
                TableName = Database.GetString(r, "TableName"),
                RowCountCopied = Database.GetLong(r, "RowCountCopied"),
                ElapsedMs = Database.GetInt(r, "ElapsedMs"),
                ErrorMessage = Database.GetStringOrNull(r, "ErrorMessage"),
            }, ("@Id", snapshotId));

        return s;
    }

    private static BiSnapshot MapSnapshot(SqlDataReader r) => new()
    {
        SnapshotId = Database.GetInt(r, "SnapshotId"),
        StartedAt = Database.GetDate(r, "StartedAt"),
        FinishedAt = Database.GetDateOrNull(r, "FinishedAt"),
        TargetServer = Database.GetString(r, "TargetServer"),
        TargetDatabase = Database.GetString(r, "TargetDatabase"),
        FiscalYear = Database.GetIntOrNull(r, "FiscalYear"),
        TableCount = Database.GetInt(r, "TableCount"),
        RowCountTotal = Database.GetLong(r, "RowCountTotal"),
        Status = Database.GetString(r, "Status"),
        ErrorMessage = Database.GetStringOrNull(r, "ErrorMessage"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        CreatedByName = Database.GetStringOrNull(r, "CreatedByName"),
    };

    /// <summary>コピーは経理・システム管理者だけが実行できる。</summary>
    public static void RequirePermission(User actor)
    {
        if (actor.RoleCode is Codes.RoleAccounting or Codes.RoleAdmin) return;

        throw new BusinessException("分析用データのコピーは経理・システム管理者だけが実行できます。");
    }

    public static bool CanRun(User actor) =>
        actor.RoleCode is Codes.RoleAccounting or Codes.RoleAdmin;
}
