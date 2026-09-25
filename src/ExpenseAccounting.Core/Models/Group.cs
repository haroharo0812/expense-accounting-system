namespace ExpenseAccounting.Core.Models;

/*====================================================================
 * グループ会社
 *
 * 業務データは会社ごとに別のデータベースへ完全に分離している。
 * このクラスは「どの会社が、どのデータベースを使うか」だけを持つ。
 *==================================================================*/

public sealed class Company
{
    public string CompanyCode { get; set; } = "";
    public string CompanyName { get; set; } = "";
    public string ShortName { get; set; } = "";

    /// <summary>この会社の業務データが入っているデータベース。</summary>
    public string DatabaseName { get; set; } = "";

    /// <summary>別のインスタンスに置いている場合の接続先。空なら既定と同じ。</summary>
    public string? ServerName { get; set; }

    public string? ParentCompanyCode { get; set; }

    /// <summary>連結の頂点。グループ内で 1 社だけ。</summary>
    public bool IsParent { get; set; }

    /// <summary>親から見た議決権比率 (%)。</summary>
    public decimal OwnershipRatio { get; set; } = 100m;

    /// <summary>FULL = 全部連結 / EQUITY = 持分法 / NONE = 対象外。</summary>
    public string ConsolidationScope { get; set; } = Codes.ConsolFull;

    public string? CorporateNumber { get; set; }
    public string? InvoiceRegNo { get; set; }
    public int FiscalMonth { get; set; } = 3;
    public string? Address { get; set; }
    public string? Remarks { get; set; }
    public int DisplayOrder { get; set; } = 100;
    public bool IsActive { get; set; } = true;
    public byte[]? RowVer { get; set; }

    /// <summary>接続できたかどうか。画面で確かめたときに入れる。</summary>
    public string? ConnectionError { get; set; }

    public string ScopeName => Codes.ConsolScopeName(ConsolidationScope);

    public string DisplayName => $"{CompanyName} ({CompanyCode})";

    /// <summary>連結の合算対象に含めるか。</summary>
    public bool IsConsolidated => IsActive && ConsolidationScope != Codes.ConsolNone;

    /// <summary>非支配株主に帰属する割合 (%)。</summary>
    public decimal MinorityRatio => IsParent ? 0m : Math.Max(0m, 100m - OwnershipRatio);
}

public sealed class CompanyUser
{
    public string CompanyCode { get; set; } = "";
    public string LoginId { get; set; } = "";
    public bool IsActive { get; set; } = true;
}

/*====================================================================
 * 分散処理
 *==================================================================*/

/// <summary>処理を実行するプロセス。別の PC でも同じ表に登録する。</summary>
public sealed class ClusterNode
{
    public string NodeId { get; set; } = "";
    public string MachineName { get; set; } = "";
    public int ProcessId { get; set; }
    public string? UserName { get; set; }
    public int MaxParallel { get; set; } = 4;
    public string Status { get; set; } = Codes.NodeOnline;
    public DateTime StartedAt { get; set; }
    public DateTime LastHeartbeat { get; set; }
    public int DoneShards { get; set; }

    /// <summary>生存通知が途絶えてからの秒数。</summary>
    public double SilentSeconds => (DateTime.Now - LastHeartbeat).TotalSeconds;

    public string StatusName => Codes.NodeStatusName(Status);
}

/// <summary>シャード分割の規則。</summary>
public sealed class ShardRule
{
    public string JobType { get; set; } = "";
    public string JobName { get; set; } = "";
    public string SplitBy { get; set; } = Codes.SplitByCompany;
    public int MaxShardSize { get; set; } = 1;
    public int DefaultParallel { get; set; } = 4;
    public string? Description { get; set; }
    public bool IsActive { get; set; } = true;

    public string SplitByName => Codes.SplitByName(SplitBy);
}

public sealed class Job
{
    public int JobId { get; set; }
    public string JobType { get; set; } = "";
    public string Title { get; set; } = "";
    public string? CompanyCode { get; set; }
    public string? Parameters { get; set; }
    public string Status { get; set; } = Codes.JobQueued;
    public int TotalShards { get; set; }
    public int DoneShards { get; set; }
    public int FailedShards { get; set; }
    public long TotalRows { get; set; }
    public string? RequestedBy { get; set; }
    public DateTime QueuedAt { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string? ErrorMessage { get; set; }

    public List<JobShard> Shards { get; set; } = new();

    public string StatusName => Codes.JobStatusName(Status);

    public bool IsFinished => Status is Codes.JobDone or Codes.JobFailed or Codes.JobCanceled;

    /// <summary>進み具合 (0〜100)。</summary>
    public decimal ProgressRate =>
        TotalShards <= 0 ? 0m : Math.Round((DoneShards + FailedShards) * 100m / TotalShards, 1);

    public TimeSpan? Elapsed =>
        StartedAt is null ? null : (FinishedAt ?? DateTime.Now) - StartedAt.Value;

    public string ElapsedText
    {
        get
        {
            if (Elapsed is not { } e) return "";
            return e.TotalMinutes >= 1 ? $"{(int)e.TotalMinutes}分{e.Seconds}秒" : $"{e.TotalSeconds:0.0}秒";
        }
    }
}

public sealed class JobShard
{
    public int ShardId { get; set; }
    public int JobId { get; set; }
    public int ShardNo { get; set; }
    public string ShardKey { get; set; } = "";
    public string? ShardLabel { get; set; }
    public string Status { get; set; } = Codes.ShardQueued;
    public string? NodeId { get; set; }
    public int Attempt { get; set; }
    public long RowCountValue { get; set; }
    public int ElapsedMs { get; set; }
    public DateTime? StartedAt { get; set; }
    public DateTime? FinishedAt { get; set; }
    public string? ErrorMessage { get; set; }

    public string StatusName => Codes.ShardStatusName(Status);
    public string Label => string.IsNullOrWhiteSpace(ShardLabel) ? ShardKey : ShardLabel!;
}

public sealed class JobLogEntry
{
    public int JobLogId { get; set; }
    public int JobId { get; set; }
    public int? ShardId { get; set; }
    public DateTime LoggedAt { get; set; }
    public string Level { get; set; } = "INFO";
    public string? NodeId { get; set; }
    public string Message { get; set; } = "";
}

/// <summary>分散処理モニタの一覧に出す 1 行。</summary>
public sealed class JobFilter
{
    public string? JobType { get; set; }
    public string? Status { get; set; }
    public string? CompanyCode { get; set; }
    public int MaxRows { get; set; } = 200;
}
