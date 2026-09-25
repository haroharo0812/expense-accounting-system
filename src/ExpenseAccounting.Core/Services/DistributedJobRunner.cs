using System.Diagnostics;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>1 シャードを処理した結果。</summary>
public readonly record struct ShardOutcome(long RowCount, bool IsEmpty = false)
{
    public static ShardOutcome Rows(long n) => new(n);
    public static readonly ShardOutcome Empty = new(0, true);
}

/// <summary>ジョブ全体の実行結果。</summary>
public sealed class JobRunResult
{
    public int JobId { get; init; }
    public int DoneShards { get; set; }
    public int FailedShards { get; set; }
    public int SkippedShards { get; set; }
    public long TotalRows { get; set; }
    public int ElapsedMs { get; set; }
    public List<string> Errors { get; } = new();

    public bool Success => FailedShards == 0;

    public string Summary =>
        $"完了 {DoneShards} 件 / 失敗 {FailedShards} 件 / 対象なし {SkippedShards} 件 " +
        $"/ {TotalRows:N0} 行 / {ElapsedMs / 1000.0:0.0} 秒";
}

/// <summary>
/// シャードを取り出して処理する働き手。
///
/// このクラス自身は「何をするか」を知らない。処理の中身は呼び出し側が
/// 渡す。1 つのジョブを複数のノードが同時に処理してよく、
/// 取り合いにはならない (ClusterService.TryPickShard が 1 件ずつ確保する)。
///
/// 同じ PC の中では MaxParallel の数だけ並行して動かす。
/// </summary>
public sealed class DistributedJobRunner
{
    private readonly ClusterService _cluster;

    public DistributedJobRunner(ClusterService cluster)
    {
        _cluster = cluster;
    }

    /// <summary>進み具合の通知 (完了シャード数, 全シャード数, 直近のラベル)。</summary>
    public Action<int, int, string>? Progress { get; set; }

    /// <summary>
    /// ジョブのシャードを、無くなるまで処理する。
    /// handler はシャード 1 件を処理し、扱った行数を返す。
    /// 例外を投げたシャードは失敗として記録し、他のシャードは続行する。
    /// </summary>
    public JobRunResult Run(int jobId, Func<JobShard, ShardOutcome> handler,
                            int? maxParallel = null, CancellationToken cancel = default)
    {
        var parallel = Math.Max(1, maxParallel ?? _cluster.MaxParallel);
        var result = new JobRunResult { JobId = jobId };
        var watch = Stopwatch.StartNew();

        _cluster.RegisterNode();
        _cluster.StartJob(jobId);
        _cluster.Heartbeat(Codes.NodeBusy);

        var job = _cluster.GetJob(jobId);
        var total = job?.TotalShards ?? 0;
        var lockObj = new object();
        var doneCount = 0;

        try
        {
            var workers = new Task[parallel];
            for (var i = 0; i < parallel; i++)
            {
                workers[i] = Task.Run(() =>
                {
                    while (!cancel.IsCancellationRequested)
                    {
                        JobShard? shard;
                        lock (lockObj)
                        {
                            shard = _cluster.TryPickShard(jobId);
                        }
                        if (shard is null) break;

                        var sw = Stopwatch.StartNew();
                        try
                        {
                            var outcome = handler(shard);
                            sw.Stop();

                            var status = outcome.IsEmpty ? Codes.ShardSkipped : Codes.ShardDone;
                            _cluster.CompleteShard(shard.ShardId, outcome.RowCount, (int)sw.ElapsedMilliseconds, status);

                            lock (lockObj)
                            {
                                if (outcome.IsEmpty) result.SkippedShards++;
                                else result.DoneShards++;
                                result.TotalRows += outcome.RowCount;
                                doneCount++;
                                Progress?.Invoke(doneCount, total, shard.Label);
                            }
                        }
                        catch (Exception ex)
                        {
                            sw.Stop();
                            _cluster.FailShard(shard.ShardId, ex.Message, (int)sw.ElapsedMilliseconds);
                            _cluster.Log(jobId, shard.ShardId, "ERROR", $"{shard.Label} : {ex.Message}");

                            lock (lockObj)
                            {
                                result.FailedShards++;
                                result.Errors.Add($"{shard.Label} : {ex.Message}");
                                doneCount++;
                                Progress?.Invoke(doneCount, total, shard.Label);
                            }
                        }
                    }
                }, cancel);
            }

            Task.WaitAll(workers, cancel);
        }
        catch (OperationCanceledException)
        {
            _cluster.Log(jobId, null, "WARN", "処理を中断しました。");
        }
        catch (AggregateException ex)
        {
            foreach (var inner in ex.Flatten().InnerExceptions)
            {
                if (inner is OperationCanceledException) continue;
                result.Errors.Add(inner.Message);
                _cluster.Log(jobId, null, "ERROR", inner.Message);
            }
        }
        finally
        {
            watch.Stop();
            result.ElapsedMs = (int)watch.ElapsedMilliseconds;
            _cluster.RefreshJobStatus(jobId);
            _cluster.Heartbeat(Codes.NodeOnline);
            _cluster.Log(jobId, null, result.Success ? "INFO" : "WARN",
                $"このノードの処理を終えました。{result.Summary}");
        }

        return result;
    }

    /// <summary>
    /// ジョブを作って、そのまま実行する。
    /// 1 回で済ませたい呼び出し側のための短縮形。
    /// </summary>
    public JobRunResult CreateAndRun(
        string jobType, string title, string? companyCode,
        IEnumerable<(string Key, string Label)> keys,
        Func<JobShard, ShardOutcome> handler,
        string? requestedBy = null, int? maxParallel = null,
        CancellationToken cancel = default)
    {
        var jobId = _cluster.CreateJob(jobType, title, companyCode, keys, requestedBy);
        return Run(jobId, handler, maxParallel, cancel);
    }
}
