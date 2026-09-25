using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.SystemPages;

/// <summary>
/// データベース使用状況 (WinForms 版 DbUsageView)。
///
/// いまの値を見るだけなら「テーブル負荷状況」で足りる。
/// この画面は記録を残して、いつからどれだけ増えたかを見るためのもの。
///
/// 記録が要る理由は 2 つ。
///   ・読み書きの回数はデータベースが閉じると 0 に戻る
///     (AUTO_CLOSE が有効だと、最後の接続が切れた時点で消える)
///   ・行数と大きさは「いまいくつか」しか分からず、増え方が分からない
///
/// 2 つの記録を選ぶと差が出る。読み書きの回数が途中で 0 に戻っていたら
/// それと分かるように印を付ける。
///
/// 比べる 2 つの記録は ?from= ?to= (記録の ID) で受ける。
/// 指定が無ければ「いちばん古い → 最新」で比べておく (WinForms 版と同じ)。
/// </summary>
[Feature(Codes.Features.SysDbUsage)]
public sealed class DbUsageModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int? From { get; set; }
    [BindProperty(SupportsGet = true)] public int? To { get; set; }

    /// <summary>growth / files</summary>
    [BindProperty(SupportsGet = true)] public string? Tab { get; set; }

    [BindProperty] public string? Note { get; set; }

    public List<DbSnapshot> Rows { get; private set; } = new();
    public GridModel Snapshots { get; } = new("snapshots");
    public GridModel Growth { get; } = new("growth") { Selectable = false };
    public GridModel Files { get; } = new("files") { Selectable = false };
    public ChartSvg Chart { get; } = new()
    {
        Kind = ChartKind.Line, Title = "テーブル合計の推移", ValueSuffix = "MB",
        ShowLegend = true, Width = 460, Height = 260,
    };

    public string Summary { get; private set; } = "";
    public string Forecast { get; private set; } = "";

    /// <summary>比べられなかった理由 (WinForms 版の Ui.Info)。</summary>
    public string? CompareInfo { get; private set; }

    public string ActiveTab => Tab == "files" ? "files" : "growth";

    public void OnGet() => Load();

    private void Load()
    {
        Rows = TryGet(() => S.DbStat.ListSnapshots()) ?? new List<DbSnapshot>();

        FillSnapshots();
        FillFiles();
        FillChart();

        var latest = Rows.FirstOrDefault();
        Summary = latest is null
            ? "まだ記録がありません。[いま記録する] を押してください。"
            : $"最新 {latest.TakenAt:yyyy/MM/dd HH:mm} ／ "
              + $"{latest.TotalRows:N0} 行 ／ {SizeText.Of(latest.TotalKb)}"
              + $" ／ 記録 {Rows.Count} 件";

        Forecast = ForecastText();

        /* 比べる記録。既定は「いちばん古い → 最新」。いちばん知りたいのがそこなので */
        if (Rows.Count >= 2)
        {
            if (From is null || Rows.All(r => r.SnapshotId != From)) From = Rows[^1].SnapshotId;
            if (To is null || Rows.All(r => r.SnapshotId != To)) To = Rows[0].SnapshotId;
            Compare();
        }
        else
        {
            GrowthColumns();
        }
    }

    /// <summary>いちばん古い記録と最新の記録から、増え方をひとこと。</summary>
    private string ForecastText()
    {
        if (Rows.Count < 2) return "記録が 2 件以上あると、増え方を出します。";

        var to = Rows.First();
        var from = Rows.Last();
        var days = Math.Max(0, (to.TakenAt.Date - from.TakenAt.Date).Days);
        if (days <= 0) return "同じ日の記録しかないため、増え方はまだ出せません。";

        var perDay = (to.TotalKb - from.TotalKb) / (decimal)days;
        if (perDay <= 0) return $"この {days} 日で、テーブルの合計は増えていません。";

        var until = to.DataFreeKb / perDay;
        return $"この {days} 日で 1 日あたり {SizeText.Of((long)perDay)} 増えています"
             + $" (いまの空きだと約 {(int)until:N0} 日ぶん)";
    }

    private void FillSnapshots()
    {
        Snapshots.Col("No", "記録番号", 130).Col("At", "日時", 140).Col("By", "取り方", 70)
            .Col("Tables", "表", 50, rightAlign: true).Num("Rows", "行数", 110, "#,##0")
            .Col("Total", "テーブル合計", 110, rightAlign: true).Col("Data", "データファイル", 130, rightAlign: true)
            .Col("DataUsed", "うち使用", 150, rightAlign: true).Col("Free", "空き", 100, rightAlign: true)
            .Col("Log", "ログファイル", 140, rightAlign: true)
            .Num("Reads", "読み取り", 100, "#,##0").Num("Writes", "更新", 100, "#,##0")
            .Col("User", "実行者", 100).Col("Note", "メモ", 220);
        Snapshots.MaxHeight = 260;

        foreach (var s in Rows)
        {
            var row = Snapshots.Add(s.SnapshotId,
                s.SnapshotNo,
                s.TakenAt.ToString("yyyy/MM/dd HH:mm"),
                s.TakenByName,
                s.TableCount,
                s.TotalRows,
                SizeText.Of(s.TotalKb),
                SizeText.Of(s.DataSizeKb),
                $"{SizeText.Of(s.DataUsedKb)} ({s.DataUsedPercent:0.0}%)",
                SizeText.Of(s.DataFreeKb),
                $"{SizeText.Of(s.LogSizeKb)} ({s.LogUsedPercent:0.0}%)",
                s.StatsAvailable ? s.TotalReads : 0,
                s.StatsAvailable ? s.TotalWrites : 0,
                s.TakenByUserName ?? "",
                s.Note ?? "");
            row.Label = $"{s.SnapshotNo} ({s.TakenAt:yyyy/MM/dd HH:mm})";
        }
    }

    private void FillFiles()
    {
        Files.Col("Name", "ファイル", 200).Col("Type", "種類", 80).Col("Size", "確保済み", 110, rightAlign: true)
            .Col("Used", "使用", 110, rightAlign: true).Col("Free", "空き", 110, rightAlign: true)
            .Col("Max", "上限", 110, rightAlign: true).Col("Path", "場所", 520);

        foreach (var f in TryGet(() => S.DbStat.Files()) ?? new List<DbStatService.DbFile>())
        {
            Files.Add(null,
                f.Name,
                f.TypeDesc == "LOG" ? "ログ" : "データ",
                SizeText.Of(f.SizeKb),
                SizeText.Of(f.UsedKb),
                SizeText.Of(f.FreeKb),
                f.Unlimited ? "無制限" : SizeText.Of(f.MaxSizeKb),
                f.PhysicalName);
        }
    }

    private void FillChart()
    {
        /* 記録は新しい順に並んでいるので、グラフは古い順に直す */
        var ordered = Rows.AsEnumerable().Reverse().TakeLast(24).ToList();
        if (ordered.Count == 0) return;

        Chart.SetData(
            ordered.Select(s => s.TakenAt.ToString("MM/dd")),
            new ChartSeries("テーブル合計", ChartSvg.PaletteAt(0),
                            ordered.Select(s => Math.Round(s.TotalKb / 1024m, 1))) { AsLine = true },
            new ChartSeries("データファイル", ChartSvg.PaletteAt(1),
                            ordered.Select(s => Math.Round(s.DataSizeKb / 1024m, 1))) { AsLine = true });
    }

    private void GrowthColumns()
    {
        if (Growth.Columns.Count > 0) return;
        Growth.Col("Category", "区分", 90).Col("Feature", "機能", 180).Col("Role", "内容", 220)
            .Num("FromRows", "前の行数", 110, "#,##0").Num("ToRows", "後の行数", 110, "#,##0")
            .Num("RowDelta", "増えた行数", 110, "#,##0;△#,##0").Col("RowPercent", "増加率", 80, rightAlign: true)
            .Col("KbDelta", "増えた大きさ", 120, rightAlign: true)
            .Num("Reads", "期間中の読み取り", 130, "#,##0").Num("Writes", "期間中の更新", 120, "#,##0")
            .Col("Reset", "注記", 220);
    }

    /// <summary>[比べる] : 選んだ 2 つの記録の差を出す。</summary>
    private void Compare()
    {
        GrowthColumns();

        if (From is null || To is null)
        {
            CompareInfo = "比べる 2 つの記録を選んでください。";
            return;
        }

        if (From == To)
        {
            CompareInfo = "同じ記録どうしは比べられません。";
            return;
        }

        var from = From.Value;
        var to = To.Value;
        var result = TryGet(() => S.DbStat.Compare(from, to));
        if (result is null) return;

        foreach (var r in result.Rows)
        {
            var row = Growth.Add(null,
                r.CategoryName, r.FeatureName, r.Role,
                r.FromRows, r.ToRows, r.RowDelta,
                $"{r.RowPercent:0.0}%",
                SizeText.Delta(r.KbDelta),
                r.Reads, r.Writes,
                r.CounterReset ? "読み書きの回数が途中で 0 に戻っています" : "");

            if (r.RowDelta < 0) row.RowClass = "text-danger";
        }

        var g = result;
        var perDay = g.KbPerDay;
        var until = g.DaysUntilFull;

        Forecast =
            $"{g.From.TakenAt:yyyy/MM/dd} → {g.To.TakenAt:yyyy/MM/dd} ({g.Days} 日) ／ "
            + $"行 {g.RowDelta:+#,##0;△#,##0;±0} ／ {SizeText.Delta(g.KbDelta)}"
            + (perDay is null ? "" : $" ／ 1 日 {SizeText.Of((long)perDay.Value)}")
            + (until is null ? "" : $" ／ 空きまで約 {until:N0} 日");
    }

    /*================================================================
     * 操作
     *==============================================================*/

    /// <summary>[いま記録する]</summary>
    public IActionResult OnPostTake()
    {
        TryRun(() => S.DbStat.Take(Me, Note ?? ""));
        return ReturnToSelf(new { from = "", to = "" });
    }

    /// <summary>[記録を消す] (確認は画面側)。</summary>
    public IActionResult OnPostDelete(int? id)
    {
        if (id is not { } sid) return ReturnToSelf();
        TryRun(() => S.DbStat.DeleteSnapshot(Me, sid));
        return ReturnToSelf(new { from = "", to = "" });
    }

    /// <summary>[CSV 出力] : 記録の一覧。</summary>
    public IActionResult OnGetCsv()
    {
        Load();
        var result = Csv(Snapshots, "データベース使用状況");
        if (result is FileContentResult f) f.FileDownloadName = $"データベース使用状況_{DateTime.Now:yyyyMMdd_HHmm}.csv";
        return result;
    }
}
