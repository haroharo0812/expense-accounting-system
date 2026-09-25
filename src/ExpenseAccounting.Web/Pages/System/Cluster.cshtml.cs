using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.SystemPages;

/// <summary>
/// 分散処理モニタ (WinForms 版 ClusterMonitorView)。
///
/// 重い集計は「シャード」という単位に切って統制データベースに並べ、
/// 処理する側 (ノード) が 1 件ずつ取り出して片づける。
/// この画面では、いま動いているノードと、ジョブの進み具合を見る。
///
/// ノードは別プロセス・別 PC でもよい。同じジョブを別の PC で開けば、
/// そのまま分担して処理が進む。Web 版では Web サーバーのプロセスが 1 つのノードになる
/// (連結パッケージの取込などを Web から実行すると、このプロセスが処理に加わる)。
///
/// WinForms 版の [自動更新] (3 秒ごとのタイマー) は、画面を 3 秒ごとに読み直すことで再現する。
/// 自動更新の読み直しでは、WinForms 版の RefreshQuiet と同じく
/// 「応答の無いノードをオフラインにする」処理を通さない (?auto=1)。
/// </summary>
[Feature(Codes.Features.ClusterMonitor)]
public sealed class ClusterModel : KikanPageModel
{
    /// <summary>0=すべて / 1=待機 / 2=実行中 / 3=完了 / 4=失敗あり / 5=中止</summary>
    [BindProperty(SupportsGet = true)] public int Status { get; set; }

    /// <summary>選んでいるジョブ。</summary>
    [BindProperty(SupportsGet = true)] public int? Job { get; set; }

    /// <summary>shards / logs / rules</summary>
    [BindProperty(SupportsGet = true)] public string? Tab { get; set; }

    /// <summary>自動更新中か (3 秒ごとに読み直す)。</summary>
    [BindProperty(SupportsGet = true)] public bool Auto { get; set; }

    public static readonly string[] Statuses = { "すべて", "待機", "実行中", "完了", "失敗あり", "中止" };

    public GridModel Nodes { get; } = new("nodes") { Selectable = false };
    public GridModel Jobs { get; } = new("jobs");
    public GridModel Shards { get; } = new("shards") { Selectable = false };
    public GridModel Logs { get; } = new("logs") { Selectable = false };
    public GridModel Rules { get; } = new("rules") { Selectable = false };

    public List<global::ExpenseAccounting.Core.Models.Job> JobRows { get; private set; } = new();
    public global::ExpenseAccounting.Core.Models.Job? Current { get; private set; }
    public string ThisNode { get; private set; } = "";
    public string Summary { get; private set; } = "";
    public bool SummaryError { get; private set; }

    public string ActiveTab => Tab is "logs" or "rules" ? Tab : "shards";

    public void OnGet()
    {
        /* 開いたとき・[更新] のときは、応答の無いノードをオフラインにしてから読む (WinForms 版 ReloadData) */
        if (!Auto)
        {
            try { S.Cluster.MarkStaleNodesOffline(); }
            catch { /* 読めないときは下の RefreshQuiet で理由を出す */ }
        }
        RefreshQuiet();
    }

    private string? SelectedStatus => Status switch
    {
        1 => Codes.JobQueued,
        2 => Codes.JobRunning,
        3 => Codes.JobDone,
        4 => Codes.JobFailed,
        5 => Codes.JobCanceled,
        _ => null,
    };

    private void RefreshQuiet()
    {
        Nodes.Col("Node", "ノード", 200).Col("Machine", "マシン", 140).Col("User", "利用者", 120)
            .Col("Par", "同時処理数", 110, rightAlign: true).Col("Status", "状態", 80)
            .Col("Done", "処理済", 80, rightAlign: true).Col("Heartbeat", "最終通知", 160);

        Jobs.Col("Id", "番号", 60, rightAlign: true).Col("Type", "種類", 140).Col("Title", "内容", 280)
            .Col("Status", "状態", 80).Col("Progress", "進捗", 120).Col("Rows", "処理行数", 110, rightAlign: true)
            .Col("Elapsed", "所要", 90, rightAlign: true).Col("By", "実行者", 100).Col("Queued", "受付", 140);

        Shards.Col("No", "No", 50, rightAlign: true).Col("Label", "対象", 240).Col("Status", "状態", 80)
            .Col("Node", "処理したノード", 180).Col("Rows", "行数", 90, rightAlign: true)
            .Col("Ms", "所要(ms)", 90, rightAlign: true).Col("Error", "エラー", 320);

        Rules.Col("Type", "ジョブ種別", 150).Col("Name", "内容", 240).Col("Split", "分割の軸", 110)
            .Col("Size", "1シャードの単位数", 130, rightAlign: true).Col("Par", "既定の並列数", 110, rightAlign: true)
            .Col("Desc", "説明", 320);

        Logs.Col("At", "日時", 150).Col("Level", "区分", 70).Col("Node", "ノード", 180).Col("Message", "メッセージ", 600);

        try
        {
            /*--- ノード ---*/
            foreach (var n in S.Cluster.ListNodes())
            {
                var row = Nodes.Add(null, n.NodeId, n.MachineName, n.UserName ?? "",
                    n.MaxParallel, n.StatusName, n.DoneShards,
                    n.LastHeartbeat.ToString("yyyy/MM/dd HH:mm:ss"));

                row.Css("Status", n.Status switch
                {
                    Codes.NodeBusy => "text-primary",
                    Codes.NodeOnline => "text-accent",
                    _ => "text-sub",
                });
                if (n.NodeId == S.Cluster.NodeId) row.Css("Node", "bold");
            }

            ThisNode = $"この Web サーバーのノード : {S.Cluster.NodeId} ／ 同時処理数 {S.Cluster.MaxParallel}";

            /*--- ジョブ ---*/
            var filter = new JobFilter { Status = SelectedStatus, MaxRows = 200 };
            JobRows = S.Cluster.ListJobs(filter);

            Current = JobRows.FirstOrDefault(j => j.JobId == Job) ?? JobRows.FirstOrDefault();
            Job = Current?.JobId;
            Jobs.SelectedKey = Current?.JobId.ToString();

            foreach (var j in JobRows)
            {
                var row = Jobs.Add(j.JobId, j.JobId, j.JobType, j.Title, j.StatusName,
                    $"{j.DoneShards + j.FailedShards} / {j.TotalShards}  ({j.ProgressRate:0.#}%)",
                    j.TotalRows, j.ElapsedText, j.RequestedBy ?? "",
                    j.QueuedAt.ToString("yyyy/MM/dd HH:mm"));
                row.Label = $"ジョブ {j.JobId} {j.Title}";

                row.Css("Status", j.Status switch
                {
                    Codes.JobDone => "text-accent",
                    Codes.JobFailed => "text-danger",
                    Codes.JobRunning => "text-primary",
                    Codes.JobCanceled => "text-sub",
                    _ => "",
                });
            }

            ShowDetail();
            LoadRules();

            var running = JobRows.Count(j => j.Status == Codes.JobRunning);
            var failed = JobRows.Count(j => j.Status == Codes.JobFailed);
            Summary = $"ジョブ {JobRows.Count} 件 ／ 実行中 {running} 件 ／ 失敗あり {failed} 件";
        }
        catch (Exception ex)
        {
            Summary = "統制データベースを読めません : " + ex.Message;
            SummaryError = true;
        }
    }

    private void ShowDetail()
    {
        if (Current is not { } job) return;

        foreach (var s in S.Cluster.ListShards(job.JobId))
        {
            var row = Shards.Add(null, s.ShardNo, s.Label, s.StatusName, s.NodeId ?? "",
                s.RowCountValue, s.ElapsedMs, s.ErrorMessage ?? "");

            row.Css("Status", s.Status switch
            {
                Codes.ShardDone => "text-accent",
                Codes.ShardFailed => "text-danger",
                Codes.ShardRunning => "text-primary",
                _ => "text-sub",
            });
        }

        foreach (var l in S.Cluster.ListLogs(job.JobId))
        {
            var row = Logs.Add(null, l.LoggedAt.ToString("yyyy/MM/dd HH:mm:ss"),
                l.Level, l.NodeId ?? "", l.Message);

            row.Css("Level", l.Level switch
            {
                "ERROR" => "text-danger",
                "WARN" => "text-warning",
                _ => "text-sub",
            });
        }
    }

    private void LoadRules()
    {
        foreach (var r in S.Cluster.ListShardRules())
        {
            Rules.Add(null, r.JobType, r.JobName, r.SplitByName,
                r.MaxShardSize, r.DefaultParallel, r.Description ?? "");
        }
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private global::ExpenseAccounting.Core.Models.Job? Posted(int? id) =>
        id is { } v ? S.Cluster.GetJob(v) : null;

    /// <summary>
    /// [残りを処理] : 待機中のシャードが残っているジョブを引き受けて処理する…のは、
    /// 処理の中身を知っている元の画面だけ。ここでは案内を出す (WinForms 版と同じ)。
    /// </summary>
    public IActionResult OnPostResume(int? id)
    {
        if (Posted(id) is not { } job) { FlashWarn = "ジョブを選んでください。"; return ReturnToSelf(); }
        if (job.IsFinished && job.FailedShards == 0)
        {
            FlashInfo = "このジョブは既に終わっています。";
            return ReturnToSelf();
        }

        FlashWarn =
            "処理の再開について" + Environment.NewLine + Environment.NewLine +
            "この画面から処理できるのは、処理の中身をこのアプリが知っているジョブだけです。" +
            Environment.NewLine +
            "連結の取込は「連結パッケージ」、所要量計算は「所要量計算」の画面から実行してください。" +
            Environment.NewLine + Environment.NewLine +
            "この画面は、実行中の様子と失敗したシャードを確かめるためのものです。";
        return ReturnToSelf();
    }

    /// <summary>[失敗を再実行] : 失敗したシャードを待機に戻す (確認は画面側)。</summary>
    public IActionResult OnPostRetry(int? id)
    {
        if (Posted(id) is not { } job) { FlashWarn = "ジョブを選んでください。"; return ReturnToSelf(); }
        if (job.FailedShards == 0) { FlashInfo = "失敗したシャードはありません。"; return ReturnToSelf(); }

        var n = 0;
        if (TryRun(() => n = S.Cluster.RetryFailedShards(job.JobId)))
            FlashInfo = $"{n} 件を待機に戻しました。";
        return ReturnToSelf();
    }

    /// <summary>[中止] (確認は画面側)。</summary>
    public IActionResult OnPostCancel(int? id)
    {
        if (Posted(id) is not { } job) { FlashWarn = "ジョブを選んでください。"; return ReturnToSelf(); }
        if (job.IsFinished) { FlashInfo = "このジョブは既に終わっています。"; return ReturnToSelf(); }

        TryRun(() => S.Cluster.CancelJob(job.JobId));
        return ReturnToSelf();
    }

    /// <summary>[古い記録を削除] (確認は画面側)。</summary>
    public IActionResult OnPostPurge()
    {
        var n = 0;
        if (TryRun(() => n = S.Cluster.PurgeOldJobs()))
            FlashInfo = $"{n} 件を削除しました。";
        return ReturnToSelf();
    }
}
