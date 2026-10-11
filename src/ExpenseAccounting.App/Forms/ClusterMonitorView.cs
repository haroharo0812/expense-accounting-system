using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 分散処理モニタ。
///
/// 重い集計は「シャード」という単位に切って統制データベースに並べ、
/// 処理する側 (ノード) が 1 件ずつ取り出して片づける。
/// この画面では、いま動いているノードと、ジョブの進み具合を見る。
///
/// ノードは別プロセス・別 PC でもよい。同じジョブを別の PC で開けば、
/// そのまま分担して処理が進む。
/// </summary>
public sealed class ClusterMonitorView : ViewBase
{
    private readonly DataGridView _nodes = Ui.Grid();
    private readonly DataGridView _jobs = Ui.Grid();
    private readonly DataGridView _shards = Ui.Grid();
    private readonly DataGridView _rules = Ui.Grid();
    private readonly DataGridView _logs = Ui.Grid();
    private readonly ComboBox _status = Ui.Combo(120);
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly Label _thisNode = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 3000 };

    private readonly Panel _nodeCard = Ui.Card("ノード (処理を実行しているプロセス)");
    private readonly Panel _detailCard = Ui.Card("内訳");

    private List<Job> _jobRows = new();

    public ClusterMonitorView(Session session) : base(session)
    {
        var header = Ui.PageHeader("分散処理モニタ",
            "重い集計をシャードに分けて、複数のノードで手分けして処理します。ノードは別の PC でも構いません。");

        /*--- ノード ---*/
        _nodes.Columns.AddRange(
            Ui.Col("Node", "ノード", 200),
            Ui.Col("Machine", "マシン", 140),
            Ui.Col("User", "利用者", 120),
            Ui.Col("Par", "同時処理数", 110, rightAlign: true),
            Ui.Col("Status", "状態", 80),
            Ui.Col("Done", "処理済", 80, rightAlign: true),
            Ui.Col("Heartbeat", "最終通知", 160));

        var nodeCard = _nodeCard;
        nodeCard.Dock = DockStyle.Top;
        nodeCard.Height = 190;
        nodeCard.Controls.Add(_nodes);

        /*--- ジョブ ---*/
        _jobs.Columns.AddRange(
            Ui.Col("Id", "番号", 60, rightAlign: true),
            Ui.Col("Type", "種類", 140),
            Ui.Col("Title", "内容", 280),
            Ui.Col("Status", "状態", 80),
            Ui.Col("Progress", "進捗", 120),
            Ui.Col("Rows", "処理行数", 110, rightAlign: true),
            Ui.Col("Elapsed", "所要", 90, rightAlign: true),
            Ui.Col("By", "実行者", 100),
            Ui.Col("Queued", "受付", 140));
        _jobs.SelectionChanged += (_, _) => ShowDetail();

        var jobCard = Ui.Card("ジョブ");
        jobCard.Dock = DockStyle.Fill;
        jobCard.Controls.Add(_jobs);

        /*--- 明細 ---*/
        _shards.Columns.AddRange(
            Ui.Col("No", "No", 50, rightAlign: true),
            Ui.Col("Label", "対象", 240),
            Ui.Col("Status", "状態", 80),
            Ui.Col("Node", "処理したノード", 180),
            Ui.Col("Rows", "行数", 90, rightAlign: true),
            Ui.Col("Ms", "所要(ms)", 90, rightAlign: true),
            Ui.Col("Error", "エラー", 320));

        _rules.Columns.AddRange(
            Ui.Col("Type", "ジョブ種別", 150),
            Ui.Col("Name", "内容", 240),
            Ui.Col("Split", "分割の軸", 110),
            Ui.Col("Size", "1シャードの単位数", 130, rightAlign: true),
            Ui.Col("Par", "既定の並列数", 110, rightAlign: true),
            Ui.Col("Desc", "説明", 320));

        _logs.Columns.AddRange(
            Ui.Col("At", "日時", 150),
            Ui.Col("Level", "区分", 70),
            Ui.Col("Node", "ノード", 180),
            Ui.Col("Message", "メッセージ", 600));

        var tabs = new TabControl { Dock = DockStyle.Fill, Font = Ui.FontBase };
        tabs.TabPages.Add(Tab("シャード", _shards));
        tabs.TabPages.Add(Tab("実行ログ", _logs));
        tabs.TabPages.Add(Tab("分割の規則", _rules));

        var detailCard = _detailCard;
        detailCard.Dock = DockStyle.Bottom;
        detailCard.Height = 300;
        detailCard.Controls.Add(tabs);

        Controls.Add(jobCard);
        Controls.Add(BuildBottom());
        Controls.Add(detailCard);
        Controls.Add(nodeCard);
        Controls.Add(BuildFilter());
        Controls.Add(header);

        Resize += (_, _) => Relayout();

        _timer.Tick += (_, _) => RefreshQuiet();
        Disposed += (_, _) => _timer.Dispose();
    }


    /*--- 幅・高さに合わせた組み替え ---*/

    private readonly List<Action<int>> _relayouts = new();

    /// <summary>
    /// 幅・高さに合わせて組み替える。
    /// C# 版の不具合を修正: 以前は狭い画面 (メイン画面の最小 1180×720) で、右の集計が最後のボタンに重なり、
    /// 下の一覧が見えなくなっていた。
    /// </summary>
    private void Relayout()
    {
        var w = ClientSize.Width - Padding.Horizontal;
        var h = ClientSize.Height - Padding.Vertical;
        if (w <= 0 || h <= 0) return;
        foreach (var r in _relayouts) r(w);
        _nodeCard.Height = G9bLayout.Scale(h, 578, 125, 828, 190);
        _detailCard.Height = G9bLayout.Scale(h, 578, 155, 828, 300);
    }

    private static TabPage Tab(string title, Control content)
    {
        var page = new TabPage(title) { BackColor = Color.White, Padding = new Padding(6) };
        content.Dock = DockStyle.Fill;
        page.Controls.Add(content);
        return page;
    }

    private Panel BuildFilter()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface };

        var l = Ui.Caption("状態");
        l.Location = new Point(0, 14);
        panel.Controls.Add(l);

        _status.Items.AddRange(new object[] { "すべて", "待機", "実行中", "完了", "失敗あり", "中止" });
        _status.SelectedIndex = 0;
        _status.SelectedIndexChanged += (_, _) => ReloadData();
        _status.Location = new Point(40, 10);
        panel.Controls.Add(_status);

        _thisNode.Location = new Point(190, 15);
        panel.Controls.Add(_thisNode);

        return panel;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var refresh = Ui.PrimaryButton("更新", 90);
        refresh.Click += (_, _) => ReloadData();

        var resume = Ui.NormalButton("残りを処理", 110);
        resume.Click += (_, _) => ResumeJob();

        var retry = Ui.NormalButton("失敗を再実行", 120);
        retry.Click += (_, _) => RetryFailed();

        var cancel = Ui.DangerButton("中止", 90);
        cancel.Click += (_, _) => CancelJob();

        var purge = Ui.NormalButton("古い記録を削除", 130);
        purge.Click += (_, _) => Purge();

        var auto = new CheckBox { Text = "自動更新", Font = Ui.FontBase, AutoSize = true, Checked = false };
        auto.CheckedChanged += (_, _) => { if (auto.Checked) _timer.Start(); else _timer.Stop(); };

        var x = 0;
        foreach (var b in new Control[] { refresh, resume, retry, cancel, purge })
        {
            b.Location = new Point(x, 6);
            bottom.Controls.Add(b);
            x += b.Width + 8;
        }

        auto.Location = new Point(x + 8, 14);
        bottom.Controls.Add(auto);

        _summary.Location = new Point(x + 100, 14);
        bottom.Controls.Add(_summary);

        /* 狭い画面では集計の文が右にはみ出していた。収まらないときは 2 段目へ移す */
        var sx = x + 100;
        _relayouts.Add(width =>
        {
            var one = sx + Math.Max(260, _summary.PreferredSize.Width) <= width;
            _summary.Location = one ? new Point(sx, 14) : new Point(0, 50);
            bottom.Height = one ? 48 : 72;
        });
        return bottom;
    }

    public override void ReloadData()
    {
        Session.Cluster.MarkStaleNodesOffline();
        RefreshQuiet();
    }

    private void RefreshQuiet()
    {
        try
        {
            /*--- ノード ---*/
            _nodes.Rows.Clear();
            foreach (var n in Session.Cluster.ListNodes())
            {
                var i = Ui.AddRow(_nodes, n.NodeId, n.MachineName, n.UserName ?? "",
                    n.MaxParallel, n.StatusName, n.DoneShards,
                    n.LastHeartbeat.ToString("yyyy/MM/dd HH:mm:ss"));

                _nodes.Rows[i].Cells["Status"].Style.ForeColor = n.Status switch
                {
                    Codes.NodeBusy => Ui.Primary,
                    Codes.NodeOnline => Ui.Accent,
                    _ => Ui.TextSub,
                };
                if (n.NodeId == Session.Cluster.NodeId)
                    _nodes.Rows[i].Cells["Node"].Style.Font = Ui.FontBold;
            }

            _thisNode.Text = $"この PC のノード : {Session.Cluster.NodeId} ／ 同時処理数 {Session.Cluster.MaxParallel}";

            /*--- ジョブ ---*/
            var filter = new JobFilter { Status = SelectedStatus, MaxRows = 200 };
            _jobRows = Session.Cluster.ListJobs(filter);

            var keep = _jobs.CurrentRow?.Tag as int?;
            _jobs.Rows.Clear();

            foreach (var j in _jobRows)
            {
                var i = Ui.AddRow(_jobs, j.JobId, j.JobType, j.Title, j.StatusName,
                    $"{j.DoneShards + j.FailedShards} / {j.TotalShards}  ({j.ProgressRate:0.#}%)",
                    j.TotalRows, j.ElapsedText, j.RequestedBy ?? "",
                    j.QueuedAt.ToString("yyyy/MM/dd HH:mm"));
                _jobs.Rows[i].Tag = j.JobId;

                _jobs.Rows[i].Cells["Status"].Style.ForeColor = j.Status switch
                {
                    Codes.JobDone => Ui.Accent,
                    Codes.JobFailed => Ui.Danger,
                    Codes.JobRunning => Ui.Primary,
                    Codes.JobCanceled => Ui.TextSub,
                    _ => Ui.TextMain,
                };
            }

            if (keep is { } id)
            {
                foreach (DataGridViewRow row in _jobs.Rows)
                    if (row.Tag is int t && t == id) { row.Selected = true; break; }
            }
            else if (_jobs.Rows.Count > 0)
            {
                _jobs.Rows[0].Selected = true;
            }

            ShowDetail();
            LoadRules();

            var running = _jobRows.Count(j => j.Status == Codes.JobRunning);
            var failed = _jobRows.Count(j => j.Status == Codes.JobFailed);
            _summary.Text = $"ジョブ {_jobRows.Count} 件 ／ 実行中 {running} 件 ／ 失敗あり {failed} 件";
        }
        catch (Exception ex)
        {
            _summary.Text = "統制データベースを読めません : " + ex.Message;
            _summary.ForeColor = Ui.Danger;
        }
    }

    private string? SelectedStatus => _status.SelectedIndex switch
    {
        1 => Codes.JobQueued,
        2 => Codes.JobRunning,
        3 => Codes.JobDone,
        4 => Codes.JobFailed,
        5 => Codes.JobCanceled,
        _ => null,
    };

    private Job? Current =>
        _jobs.CurrentRow?.Tag is int id ? _jobRows.FirstOrDefault(j => j.JobId == id) : null;

    private void ShowDetail()
    {
        _shards.Rows.Clear();
        _logs.Rows.Clear();
        if (Current is not { } job) return;

        foreach (var s in Session.Cluster.ListShards(job.JobId))
        {
            var i = Ui.AddRow(_shards, s.ShardNo, s.Label, s.StatusName, s.NodeId ?? "",
                s.RowCountValue, s.ElapsedMs, s.ErrorMessage ?? "");

            _shards.Rows[i].Cells["Status"].Style.ForeColor = s.Status switch
            {
                Codes.ShardDone => Ui.Accent,
                Codes.ShardFailed => Ui.Danger,
                Codes.ShardRunning => Ui.Primary,
                _ => Ui.TextSub,
            };
        }

        foreach (var l in Session.Cluster.ListLogs(job.JobId))
        {
            var i = Ui.AddRow(_logs, l.LoggedAt.ToString("yyyy/MM/dd HH:mm:ss"),
                l.Level, l.NodeId ?? "", l.Message);

            _logs.Rows[i].Cells["Level"].Style.ForeColor = l.Level switch
            {
                "ERROR" => Ui.Danger,
                "WARN" => Ui.Warning,
                _ => Ui.TextSub,
            };
        }
    }

    private void LoadRules()
    {
        if (_rules.Rows.Count > 0) return;

        foreach (var r in Session.Cluster.ListShardRules())
        {
            Ui.AddRow(_rules, r.JobType, r.JobName, r.SplitByName,
                r.MaxShardSize, r.DefaultParallel, r.Description ?? "");
        }
    }

    /// <summary>
    /// 待機中のシャードが残っているジョブを、この PC で引き受けて処理する。
    /// 他の PC が同時に処理していても、同じシャードを二重に処理することはない。
    /// </summary>
    private void ResumeJob()
    {
        if (Current is not { } job) { Ui.Warn(this, "ジョブを選んでください。"); return; }
        if (job.IsFinished && job.FailedShards == 0)
        {
            Ui.Info(this, "このジョブは既に終わっています。");
            return;
        }

        Ui.Warn(this,
            "この画面から処理できるのは、処理の中身をこのアプリが知っているジョブだけです。" +
            Environment.NewLine +
            "連結の取込は「連結パッケージ」、所要量計算は「所要量計算」の画面から実行してください。" +
            Environment.NewLine + Environment.NewLine +
            "この画面は、実行中の様子と失敗したシャードを確かめるためのものです。",
            "処理の再開について");
    }

    private void RetryFailed()
    {
        if (Current is not { } job) { Ui.Warn(this, "ジョブを選んでください。"); return; }
        if (job.FailedShards == 0) { Ui.Info(this, "失敗したシャードはありません。"); return; }

        if (!Ui.Confirm(this, $"失敗した {job.FailedShards} 件を待機に戻します。\n" +
                              "元の画面からもう一度実行すると、戻した分だけが処理されます。")) return;

        var n = 0;
        if (TryRun(() => n = Session.Cluster.RetryFailedShards(job.JobId)))
        {
            Ui.Info(this, $"{n} 件を待機に戻しました。");
            ReloadData();
        }
    }

    private void CancelJob()
    {
        if (Current is not { } job) { Ui.Warn(this, "ジョブを選んでください。"); return; }
        if (job.IsFinished) { Ui.Info(this, "このジョブは既に終わっています。"); return; }
        if (!Ui.Confirm(this, $"ジョブ {job.JobId} を中止します。\n未処理のシャードは「対象なし」になります。")) return;

        if (TryRun(() => Session.Cluster.CancelJob(job.JobId))) ReloadData();
    }

    private void Purge()
    {
        if (!Ui.Confirm(this, "30 日より前に終わったジョブの記録を削除します。")) return;

        var n = 0;
        if (TryRun(() => n = Session.Cluster.PurgeOldJobs()))
        {
            Ui.Info(this, $"{n} 件を削除しました。");
            ReloadData();
        }
    }
}
