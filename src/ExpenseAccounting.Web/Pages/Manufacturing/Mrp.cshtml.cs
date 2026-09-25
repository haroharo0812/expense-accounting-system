using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Manufacturing;

/// <summary>
/// 所要量計算 (MRP) (WinForms 版 MrpView)。部品表を展開し、在庫と入荷予定を引いて
/// 足りない分を製造・購買・外注へ振り分ける。
///
/// 品目が多いときは、品目をいくつかに分けて分散処理で流せる。
/// Web 版では、分散処理は要求の中で最後まで流し、終わった結果 (進み具合の最後の表示) をお知らせに出す。
/// 実行履歴の行を選ぶと (Run=)、その計算結果を出す (WinForms 版の SelectionChanged)。
/// </summary>
[Feature(Codes.Features.MfgMrp)]
public sealed class MrpModel : KikanPageModel
{
    /// <summary>生産計画 (確定済み・完了のもの)。</summary>
    [BindProperty(SupportsGet = true)] public int? Plan { get; set; }

    /// <summary>選んでいる実行履歴。</summary>
    [BindProperty(SupportsGet = true)] public int? Run { get; set; }

    /// <summary>手配が要るものだけ (既定はオン)。</summary>
    [BindProperty(SupportsGet = true)] public bool? ShortageOnly { get; set; }

    /// <summary>分散処理で流す (所要量を計算するときだけ使う)。</summary>
    [BindProperty] public bool Distributed { get; set; }

    public bool ShortageOnlyOn => ShortageOnly ?? true;

    public List<ProductionPlan> Plans { get; private set; } = new();
    public GridModel Runs { get; } = new("runs");
    public GridModel Results { get; } = new("results") { Selectable = false };

    public MrpRun? Current { get; private set; }
    public string Summary { get; private set; } = "";

    public void OnGet() => ReloadData();

    private void LoadPlans()
    {
        Plans = S.Production.ListPlans().Where(p => p.CanRunMrp || p.Status == Codes.PlanClosed).ToList();
        if (Plan is null || Plans.All(p => p.PlanId != Plan)) Plan = Plans.FirstOrDefault()?.PlanId;
    }

    private void ReloadData()
    {
        Runs.Col("No", "実行番号", 130).Col("Plan", "生産計画", 130).Col("At", "実行日時", 140).Col("By", "実行者", 100)
            .Col("Status", "状態", 80).Col("Products", "品目数", 80, rightAlign: true).Col("Shortage", "手配要", 80, rightAlign: true)
            .Col("Elapsed", "所要", 90, rightAlign: true).Col("Job", "分散", 60);
        Results.Col("Level", "階層", 60, rightAlign: true).Col("Product", "品目", 120).Col("Name", "品名", 220)
            .Col("Due", "必要日", 100).Col("Gross", "総所要", 100, rightAlign: true).Col("OnHand", "在庫", 90, rightAlign: true)
            .Col("Scheduled", "入荷予定", 90, rightAlign: true).Col("Safety", "安全在庫", 90, rightAlign: true)
            .Col("Net", "正味所要", 100, rightAlign: true).Col("Order", "手配数量", 100, rightAlign: true)
            .Col("Source", "手配区分", 90).Col("Start", "着手日", 100).Col("Partner", "手配先", 160).Col("Released", "手配", 70);

        List<MrpRun> runRows;
        try
        {
            LoadPlans();
            runRows = S.Production.ListMrpRuns(Plan);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return;
        }

        foreach (var r in runRows)
        {
            var row = Runs.Add(r.MrpRunId, r.RunNo, r.PlanNo ?? "", r.RunAt.ToString("yyyy/MM/dd HH:mm"),
                r.RunByName ?? "", r.Status == Codes.MrpDone ? "完了" : r.Status == Codes.MrpFailed ? "失敗" : "実行中",
                r.ProductCount, r.ShortageCount, r.ElapsedText, r.IsDistributed ? "あり" : "");
            row.Label = r.RunNo;

            if (r.Status == Codes.MrpFailed) row.RowClass = "text-danger";
            if (r.ShortageCount > 0) row.Css("Shortage", "text-warning");
        }

        var runId = Run is { } id && runRows.Any(r => r.MrpRunId == id) ? id : runRows.FirstOrDefault()?.MrpRunId;
        Runs.SelectedKey = runId?.ToString();

        Summary = Plans.Count == 0
            ? "確定した生産計画がありません。先に生産計画を作って確定してください。"
            : $"実行履歴 {runRows.Count} 件";

        ShowResults(runId);
    }

    private void ShowResults(int? runId)
    {
        Current = runId is { } id ? S.Production.GetMrpRun(id) : null;
        if (Current is null) return;

        var rows = S.Production.ListMrpResults(Current.MrpRunId, ShortageOnlyOn);

        foreach (var r in rows)
        {
            var row = Results.Add(null, r.BomLevel, r.ProductCode, r.LevelIndent + (r.ProductName ?? ""),
                r.DueDate.ToString("yyyy/MM/dd"),
                r.GrossQty.ToString("N0"), r.OnHandQty.ToString("N0"), r.ScheduledQty.ToString("N0"),
                r.SafetyQty.ToString("N0"), r.NetQty.ToString("N0"), r.OrderQty.ToString("N0"),
                r.SourceTypeName, r.StartDate?.ToString("yyyy/MM/dd") ?? "",
                r.PartnerName ?? "", r.IsReleased ? "済" : "");

            if (r.IsLate) row.Css("Start", "text-danger bold");
            if (r.HasShortage) row.Css("Net", "text-warning");
            if (r.IsReleased) row.RowClass = "muted";
        }

        var late = rows.Count(r => r.IsLate);
        Summary = $"{Current.RunNo} ／ {rows.Count} 行 ／ 手配が要るもの {Current.ShortageCount} 件" +
                  (late > 0 ? $" ／ 着手日が過ぎているもの {late} 件" : "") +
                  $" ／ 所要 {Current.ElapsedText}";
    }

    /// <summary>
    /// 所要量計算を実行する。
    /// 「分散処理で流す」に印を付けると、品目をいくつかに分けてシャードにし、
    /// このサーバーの空いている分だけ並行して処理する。
    /// </summary>
    public IActionResult OnPostRunMrp()
    {
        try { LoadPlans(); }
        catch (Exception ex) { FlashError = Describe(ex); return ReturnToSelf(); }

        var plan = Plans.FirstOrDefault(p => p.PlanId == Plan);
        if (plan is null)
        {
            FlashWarn = "生産計画を選んでください。";
            return ReturnToSelf();
        }

        if (!Distributed)
        {
            TryRun(() => S.Production.RunMrp(Me, plan.PlanId));
            return ReturnToSelf(new { Run = "" });
        }

        /*--- 分散処理 : 品目をまとめてシャードにする ---*/
        TryRun(() =>
        {
            var rule = S.Cluster.GetShardRule(Codes.JobMrp);
            var size = Math.Max(1, rule?.MaxShardSize ?? 20);

            var products = S.Production.GetPlan(plan.PlanId)!.Lines
                .Select(l => l.ProductCode).Distinct().ToList();

            var shards = products
                .Select((code, index) => (code, index))
                .GroupBy(x => x.index / size)
                .Select(g => (Key: string.Join(",", g.Select(x => x.code)),
                              Label: $"品目 {g.First().index + 1}〜{g.Last().index + 1}"))
                .ToList();

            var runner = new DistributedJobRunner(S.Cluster);
            var user = Me;
            var production = S.Production;

            var result = runner.CreateAndRun(
                Codes.JobMrp, $"{plan.PlanNo} 所要量計算", null, shards,
                shard =>
                {
                    var codes = shard.ShardKey.Split(',', StringSplitOptions.RemoveEmptyEntries);
                    var run = production.RunMrp(user, plan.PlanId, shard.JobId, codes);
                    return ShardOutcome.Rows(run.Results.Count);
                },
                user.LoginId);

            FlashInfo = result.Summary;
        });

        return ReturnToSelf(new { Run = "" });
    }

    public IActionResult OnPostReleaseMake(int? id)
    {
        var run = id is { } rid ? S.Production.GetMrpRun(rid) : null;
        if (run is null)
        {
            FlashWarn = "計算結果を選んでください。";
            return ReturnToSelf();
        }

        var dept = Me.DeptCode;
        var n = 0;
        if (TryRun(() => n = S.Production.ReleaseMakeOrders(Me, run.MrpRunId, dept)))
            FlashInfo = $"製造ロットを {n} 件作成しました。\n「製造ロット」の画面で確認してください。";
        return ReturnToSelf(new { Run = run.MrpRunId });
    }

    public IActionResult OnGetCsv()
    {
        ReloadData();
        if (Results.Rows.Count == 0)
        {
            FlashWarn = "出力するデータがありません。";
            return ReturnToSelf();
        }
        return Csv(Results, "所要量計算");
    }

    /// <summary>実行履歴を選び直す URL。</summary>
    public string SelectUrlTemplate()
    {
        var q = Request.Query
            .Where(x => !string.Equals(x.Key, "handler", StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(x.Key, "Run", StringComparison.OrdinalIgnoreCase))
            .Select(x => new KeyValuePair<string, string?>(x.Key, x.Value.ToString()))
            .Append(new("Run", "__K__"));
        return Request.Path + QueryString.Create(q).ToUriComponent();
    }
}
