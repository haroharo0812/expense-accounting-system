using System.Diagnostics;   // Stopwatch
using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// データクラスタリングと処理分散。
///
/// 重い集計を「シャード」という単位に切り、統制データベースの
/// t_job_shard に並べる。処理する側 (ノード) は、待機中のシャードを
/// 1 件ずつ取り出して片づける。
///
/// 取り出しは UPDATE ... OUTPUT の 1 文で行うため、複数のノードが
/// 同時に取りにきても同じシャードを 2 度処理することはない。
/// ノードは別プロセスでも別の PC でもよく、増やせばそのまま速くなる。
/// </summary>
public sealed class ClusterService
{
    private readonly Database _control;
    private readonly string _nodeId;
    private readonly int _maxParallel;

    /// <param name="nodeId">
    /// このノードの名前。省略すると「マシン名:プロセス ID」になる。
    /// 1 台の PC で複数のワーカーを立てるときは、別の名前を渡して区別する。
    /// </param>
    public ClusterService(AppSettings settings, string? nodeId = null)
    {
        _control = new Database(settings.ControlConnectionString);

        _nodeId = string.IsNullOrWhiteSpace(nodeId)
            ? $"{Environment.MachineName}:{Environment.ProcessId}"
            : nodeId!;

        _maxParallel = settings.ClusterMaxParallel > 0
            ? settings.ClusterMaxParallel
            : Math.Max(2, Math.Min(8, Environment.ProcessorCount));
    }

    public string NodeId => _nodeId;

    /// <summary>この PC が同時に処理するシャードの数。</summary>
    public int MaxParallel => _maxParallel;

    public Database Control => _control;

    /*================================================================
     * ノード
     *==============================================================*/

    /// <summary>このプロセスをノードとして登録する。既に居れば生存時刻だけ更新する。</summary>
    public void RegisterNode()
    {
        _control.Execute(@"
MERGE dbo.t_cluster_node WITH (HOLDLOCK) AS t
USING (SELECT @Id AS NodeId) AS s ON t.NodeId = s.NodeId
WHEN MATCHED THEN UPDATE SET
    LastHeartbeat = SYSDATETIME(), Status = @Status, MaxParallel = @Par
WHEN NOT MATCHED THEN INSERT (NodeId, MachineName, ProcessId, UserName, MaxParallel, Status)
    VALUES (@Id, @Machine, @Pid, @User, @Par, @Status);",
            ("@Id", _nodeId),
            ("@Machine", Environment.MachineName),
            ("@Pid", Environment.ProcessId),
            ("@User", Environment.UserName),
            ("@Par", _maxParallel),
            ("@Status", Codes.NodeOnline));
    }

    public void Heartbeat(string status = Codes.NodeOnline)
    {
        _control.Execute(
            "UPDATE dbo.t_cluster_node SET LastHeartbeat = SYSDATETIME(), Status = @Status WHERE NodeId = @Id;",
            ("@Id", _nodeId), ("@Status", status));
    }

    public void UnregisterNode()
    {
        try
        {
            _control.Execute(
                "UPDATE dbo.t_cluster_node SET Status = @Status, LastHeartbeat = SYSDATETIME() WHERE NodeId = @Id;",
                ("@Id", _nodeId), ("@Status", Codes.NodeOffline));
        }
        catch (Exception)
        {
            /* 終了処理なので、失敗しても無視する */
        }
    }

    /// <summary>生存通知が途絶えたノードを停止扱いにする。</summary>
    public int MarkStaleNodesOffline(int timeoutSeconds = 120)
    {
        return _control.Execute(@"
UPDATE dbo.t_cluster_node
SET Status = @Offline
WHERE Status <> @Offline
  AND DATEDIFF(SECOND, LastHeartbeat, SYSDATETIME()) > @Timeout;",
            ("@Offline", Codes.NodeOffline), ("@Timeout", timeoutSeconds));
    }

    public List<ClusterNode> ListNodes() => _control.Query(@"
SELECT NodeId, MachineName, ProcessId, UserName, MaxParallel, Status,
       StartedAt, LastHeartbeat, DoneShards
FROM dbo.t_cluster_node
ORDER BY Status, MachineName, ProcessId;",
        r => new ClusterNode
        {
            NodeId = Database.GetString(r, "NodeId"),
            MachineName = Database.GetString(r, "MachineName"),
            ProcessId = Database.GetInt(r, "ProcessId"),
            UserName = Database.GetStringOrNull(r, "UserName"),
            MaxParallel = Database.GetInt(r, "MaxParallel"),
            Status = Database.GetString(r, "Status"),
            StartedAt = Database.GetDate(r, "StartedAt"),
            LastHeartbeat = Database.GetDate(r, "LastHeartbeat"),
            DoneShards = Database.GetInt(r, "DoneShards"),
        });

    /*================================================================
     * 分割規則
     *==============================================================*/

    public List<ShardRule> ListShardRules() => _control.Query(@"
SELECT JobType, JobName, SplitBy, MaxShardSize, DefaultParallel, Description, IsActive
FROM dbo.m_shard_rule ORDER BY JobType;",
        r => new ShardRule
        {
            JobType = Database.GetString(r, "JobType"),
            JobName = Database.GetString(r, "JobName"),
            SplitBy = Database.GetString(r, "SplitBy"),
            MaxShardSize = Database.GetInt(r, "MaxShardSize"),
            DefaultParallel = Database.GetInt(r, "DefaultParallel"),
            Description = Database.GetStringOrNull(r, "Description"),
            IsActive = Database.GetBool(r, "IsActive"),
        });

    public ShardRule? GetShardRule(string jobType) =>
        ListShardRules().FirstOrDefault(r => r.JobType == jobType);

    /*================================================================
     * ジョブ
     *==============================================================*/

    /// <summary>
    /// ジョブを作り、シャードを並べる。
    /// keys は「シャード 1 件が処理する対象」を表す文字列 (会社コード・期・テーブル名など)。
    /// </summary>
    public int CreateJob(string jobType, string title, string? companyCode,
                         IEnumerable<(string Key, string Label)> keys,
                         string? requestedBy = null, string? parameters = null)
    {
        var list = keys.ToList();
        if (list.Count == 0)
            throw new BusinessException("処理する対象がありません。");

        return _control.InTransaction((con, tx) =>
        {
            var jobId = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_job (JobType, Title, CompanyCode, Parameters, Status, TotalShards, RequestedBy)
OUTPUT INSERTED.JobId
VALUES (@Type, @Title, @Company, @Params, @Status, @Total, @By);",
                ("@Type", jobType), ("@Title", title),
                ("@Company", string.IsNullOrWhiteSpace(companyCode) ? null : companyCode),
                ("@Params", parameters), ("@Status", Codes.JobQueued),
                ("@Total", list.Count), ("@By", requestedBy)));

            var no = 0;
            foreach (var (key, label) in list)
            {
                no++;
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_job_shard (JobId, ShardNo, ShardKey, ShardLabel, Status)
VALUES (@JobId, @No, @Key, @Label, @Status);",
                    ("@JobId", jobId), ("@No", no), ("@Key", key),
                    ("@Label", label), ("@Status", Codes.ShardQueued));
            }

            Database.Execute(con, tx,
                "INSERT INTO dbo.t_job_log (JobId, Level, NodeId, Message) VALUES (@JobId, N'INFO', @Node, @Msg);",
                ("@JobId", jobId), ("@Node", _nodeId),
                ("@Msg", $"ジョブを作成しました。シャード {list.Count} 件"));

            return jobId;
        });
    }

    /// <summary>
    /// 待機中のシャードを 1 件だけ確保する。
    /// UPDATE ... OUTPUT なので、同時に呼ばれても 1 つのノードしか取れない。
    /// </summary>
    public JobShard? TryPickShard(int jobId)
    {
        return _control.QueryFirst(@"
UPDATE TOP (1) s
SET Status = @Running, NodeId = @Node, Attempt = s.Attempt + 1, StartedAt = SYSDATETIME()
OUTPUT INSERTED.ShardId, INSERTED.JobId, INSERTED.ShardNo, INSERTED.ShardKey,
       INSERTED.ShardLabel, INSERTED.Status, INSERTED.NodeId, INSERTED.Attempt
FROM dbo.t_job_shard s WITH (READPAST, UPDLOCK)
WHERE s.JobId = @JobId AND s.Status = @Queued;",
            r => new JobShard
            {
                ShardId = Database.GetInt(r, "ShardId"),
                JobId = Database.GetInt(r, "JobId"),
                ShardNo = Database.GetInt(r, "ShardNo"),
                ShardKey = Database.GetString(r, "ShardKey"),
                ShardLabel = Database.GetStringOrNull(r, "ShardLabel"),
                Status = Database.GetString(r, "Status"),
                NodeId = Database.GetStringOrNull(r, "NodeId"),
                Attempt = Database.GetInt(r, "Attempt"),
            },
            ("@Running", Codes.ShardRunning), ("@Queued", Codes.ShardQueued),
            ("@Node", _nodeId), ("@JobId", jobId));
    }

    public void CompleteShard(int shardId, long rows, int elapsedMs, string status = Codes.ShardDone)
    {
        _control.Execute(@"
UPDATE dbo.t_job_shard
SET Status = @Status, RowCountValue = @Rows, ElapsedMs = @Ms,
    FinishedAt = SYSDATETIME(), ErrorMessage = NULL
WHERE ShardId = @Id;",
            ("@Id", shardId), ("@Status", status), ("@Rows", rows), ("@Ms", elapsedMs));

        _control.Execute(
            "UPDATE dbo.t_cluster_node SET DoneShards = DoneShards + 1 WHERE NodeId = @Node;",
            ("@Node", _nodeId));
    }

    public void FailShard(int shardId, string message, int elapsedMs)
    {
        _control.Execute(@"
UPDATE dbo.t_job_shard
SET Status = @Status, ElapsedMs = @Ms, FinishedAt = SYSDATETIME(), ErrorMessage = @Msg
WHERE ShardId = @Id;",
            ("@Id", shardId), ("@Status", Codes.ShardFailed), ("@Ms", elapsedMs),
            ("@Msg", Truncate(message, 1000)));
    }

    /// <summary>失敗したシャードを待機中に戻して、もう一度流せるようにする。</summary>
    public int RetryFailedShards(int jobId)
    {
        var n = _control.Execute(@"
UPDATE dbo.t_job_shard
SET Status = @Queued, NodeId = NULL, StartedAt = NULL, FinishedAt = NULL, ErrorMessage = NULL
WHERE JobId = @JobId AND Status = @Failed;",
            ("@JobId", jobId), ("@Queued", Codes.ShardQueued), ("@Failed", Codes.ShardFailed));

        if (n > 0)
        {
            _control.Execute(@"
UPDATE dbo.t_job SET Status = @Queued, FinishedAt = NULL, ErrorMessage = NULL WHERE JobId = @JobId;",
                ("@JobId", jobId), ("@Queued", Codes.JobQueued));
            Log(jobId, null, "INFO", $"失敗した {n} 件を待機に戻しました。");
        }
        return n;
    }

    public void StartJob(int jobId)
    {
        _control.Execute(@"
UPDATE dbo.t_job
SET Status = @Running, StartedAt = ISNULL(StartedAt, SYSDATETIME())
WHERE JobId = @Id AND Status IN (@Queued, @Running);",
            ("@Id", jobId), ("@Running", Codes.JobRunning), ("@Queued", Codes.JobQueued));
    }

    /// <summary>シャードの状況からジョブの進捗と状態を求め直す。</summary>
    public Job RefreshJobStatus(int jobId)
    {
        _control.Execute(@"
UPDATE j
SET DoneShards   = x.DoneCount,
    FailedShards = x.FailCount,
    TotalRows    = x.Rows,
    Status = CASE
        WHEN j.Status = @Canceled THEN @Canceled
        WHEN x.DoneCount + x.FailCount + x.SkipCount >= j.TotalShards AND x.FailCount > 0 THEN @Failed
        WHEN x.DoneCount + x.FailCount + x.SkipCount >= j.TotalShards THEN @Done
        WHEN x.RunCount > 0 OR x.DoneCount > 0 OR x.FailCount > 0 THEN @Running
        ELSE @Queued END,
    FinishedAt = CASE
        WHEN x.DoneCount + x.FailCount + x.SkipCount >= j.TotalShards THEN ISNULL(j.FinishedAt, SYSDATETIME())
        ELSE NULL END
FROM dbo.t_job j
CROSS APPLY (
    SELECT
        SUM(CASE WHEN Status = @ShDone    THEN 1 ELSE 0 END) AS DoneCount,
        SUM(CASE WHEN Status = @ShFailed  THEN 1 ELSE 0 END) AS FailCount,
        SUM(CASE WHEN Status = @ShSkipped THEN 1 ELSE 0 END) AS SkipCount,
        SUM(CASE WHEN Status = @ShRunning THEN 1 ELSE 0 END) AS RunCount,
        ISNULL(SUM(CAST(RowCountValue AS BIGINT)), 0)        AS Rows
    FROM dbo.t_job_shard WHERE JobId = j.JobId
) x
WHERE j.JobId = @Id;",
            ("@Id", jobId),
            ("@Queued", Codes.JobQueued), ("@Running", Codes.JobRunning),
            ("@Done", Codes.JobDone), ("@Failed", Codes.JobFailed), ("@Canceled", Codes.JobCanceled),
            ("@ShDone", Codes.ShardDone), ("@ShFailed", Codes.ShardFailed),
            ("@ShSkipped", Codes.ShardSkipped), ("@ShRunning", Codes.ShardRunning));

        return GetJob(jobId) ?? throw new BusinessException("ジョブが見つかりません。");
    }

    public void CancelJob(int jobId)
    {
        _control.InTransaction((con, tx) =>
        {
            Database.Execute(con, tx, @"
UPDATE dbo.t_job_shard SET Status = @Skipped, FinishedAt = SYSDATETIME()
WHERE JobId = @Id AND Status = @Queued;",
                ("@Id", jobId), ("@Skipped", Codes.ShardSkipped), ("@Queued", Codes.ShardQueued));

            Database.Execute(con, tx, @"
UPDATE dbo.t_job SET Status = @Canceled, FinishedAt = SYSDATETIME() WHERE JobId = @Id;",
                ("@Id", jobId), ("@Canceled", Codes.JobCanceled));
        });
        Log(jobId, null, "WARN", "利用者の操作で中止しました。");
    }

    public void SetJobError(int jobId, string message)
    {
        _control.Execute(@"
UPDATE dbo.t_job SET Status = @Failed, ErrorMessage = @Msg, FinishedAt = SYSDATETIME()
WHERE JobId = @Id;",
            ("@Id", jobId), ("@Failed", Codes.JobFailed), ("@Msg", Truncate(message, 1000)));
    }

    /*================================================================
     * 参照
     *==============================================================*/

    private const string JobSelect = @"
SELECT JobId, JobType, Title, CompanyCode, Parameters, Status, TotalShards, DoneShards,
       FailedShards, TotalRows, RequestedBy, QueuedAt, StartedAt, FinishedAt, ErrorMessage
FROM dbo.t_job";

    private static Job MapJob(SqlDataReader r) => new()
    {
        JobId = Database.GetInt(r, "JobId"),
        JobType = Database.GetString(r, "JobType"),
        Title = Database.GetString(r, "Title"),
        CompanyCode = Database.GetStringOrNull(r, "CompanyCode"),
        Parameters = Database.GetStringOrNull(r, "Parameters"),
        Status = Database.GetString(r, "Status"),
        TotalShards = Database.GetInt(r, "TotalShards"),
        DoneShards = Database.GetInt(r, "DoneShards"),
        FailedShards = Database.GetInt(r, "FailedShards"),
        TotalRows = Database.GetLong(r, "TotalRows"),
        RequestedBy = Database.GetStringOrNull(r, "RequestedBy"),
        QueuedAt = Database.GetDate(r, "QueuedAt"),
        StartedAt = Database.GetDateOrNull(r, "StartedAt"),
        FinishedAt = Database.GetDateOrNull(r, "FinishedAt"),
        ErrorMessage = Database.GetStringOrNull(r, "ErrorMessage"),
    };

    public List<Job> ListJobs(JobFilter f) => _control.Query($@"
{JobSelect}
WHERE (@Type IS NULL OR JobType = @Type)
  AND (@Status IS NULL OR Status = @Status)
  AND (@Company IS NULL OR CompanyCode = @Company)
ORDER BY JobId DESC
OFFSET 0 ROWS FETCH NEXT {Math.Clamp(f.MaxRows, 1, 2000)} ROWS ONLY;", MapJob,
        ("@Type", string.IsNullOrWhiteSpace(f.JobType) ? null : f.JobType),
        ("@Status", string.IsNullOrWhiteSpace(f.Status) ? null : f.Status),
        ("@Company", string.IsNullOrWhiteSpace(f.CompanyCode) ? null : f.CompanyCode));

    public Job? GetJob(int jobId)
    {
        var job = _control.QueryFirst(JobSelect + " WHERE JobId = @Id;", MapJob, ("@Id", jobId));
        if (job is null) return null;
        job.Shards = ListShards(jobId);
        return job;
    }

    public List<JobShard> ListShards(int jobId) => _control.Query(@"
SELECT ShardId, JobId, ShardNo, ShardKey, ShardLabel, Status, NodeId, Attempt,
       RowCountValue, ElapsedMs, StartedAt, FinishedAt, ErrorMessage
FROM dbo.t_job_shard WHERE JobId = @Id ORDER BY ShardNo;",
        r => new JobShard
        {
            ShardId = Database.GetInt(r, "ShardId"),
            JobId = Database.GetInt(r, "JobId"),
            ShardNo = Database.GetInt(r, "ShardNo"),
            ShardKey = Database.GetString(r, "ShardKey"),
            ShardLabel = Database.GetStringOrNull(r, "ShardLabel"),
            Status = Database.GetString(r, "Status"),
            NodeId = Database.GetStringOrNull(r, "NodeId"),
            Attempt = Database.GetInt(r, "Attempt"),
            RowCountValue = Database.GetLong(r, "RowCountValue"),
            ElapsedMs = Database.GetInt(r, "ElapsedMs"),
            StartedAt = Database.GetDateOrNull(r, "StartedAt"),
            FinishedAt = Database.GetDateOrNull(r, "FinishedAt"),
            ErrorMessage = Database.GetStringOrNull(r, "ErrorMessage"),
        }, ("@Id", jobId));

    public List<JobLogEntry> ListLogs(int jobId, int maxRows = 300) => _control.Query($@"
SELECT TOP ({Math.Clamp(maxRows, 1, 2000)})
       JobLogId, JobId, ShardId, LoggedAt, Level, NodeId, Message
FROM dbo.t_job_log WHERE JobId = @Id ORDER BY JobLogId DESC;",
        r => new JobLogEntry
        {
            JobLogId = Database.GetInt(r, "JobLogId"),
            JobId = Database.GetInt(r, "JobId"),
            ShardId = Database.GetIntOrNull(r, "ShardId"),
            LoggedAt = Database.GetDate(r, "LoggedAt"),
            Level = Database.GetString(r, "Level"),
            NodeId = Database.GetStringOrNull(r, "NodeId"),
            Message = Database.GetString(r, "Message"),
        }, ("@Id", jobId));

    public void Log(int jobId, int? shardId, string level, string message)
    {
        try
        {
            _control.Execute(@"
INSERT INTO dbo.t_job_log (JobId, ShardId, Level, NodeId, Message)
VALUES (@JobId, @ShardId, @Level, @Node, @Msg);",
                ("@JobId", jobId), ("@ShardId", shardId), ("@Level", level),
                ("@Node", _nodeId), ("@Msg", Truncate(message, 1000)));
        }
        catch (Exception)
        {
            /* ログの失敗で処理を止めない */
        }
    }

    /// <summary>古いジョブを消す。既定では 30 日より前のもの。</summary>
    public int PurgeOldJobs(int keepDays = 30) => _control.Execute(@"
DELETE FROM dbo.t_job
WHERE Status IN (@Done, @Canceled)
  AND FinishedAt IS NOT NULL
  AND DATEDIFF(DAY, FinishedAt, SYSDATETIME()) > @Days;",
        ("@Done", Codes.JobDone), ("@Canceled", Codes.JobCanceled), ("@Days", keepDays));

    private static string Truncate(string s, int max) =>
        string.IsNullOrEmpty(s) ? "" : (s.Length <= max ? s : s[..max]);
}
