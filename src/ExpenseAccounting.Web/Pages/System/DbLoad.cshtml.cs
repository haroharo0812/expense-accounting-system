using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.SystemPages;

/// <summary>
/// テーブル負荷状況 (WinForms 版 DbLoadView)。
///
/// 機能が増えてテーブルが 130 を超えたので、
/// どの機能がどれだけ持っていて、どれだけ読み書きされているかを見る。
///
/// 並べるのはテーブル名ではなく機能名にしてある。
/// テーブル名を並べても、どの業務が重いのかが読み取れないため。
/// テーブル名が要るとき ([テーブル名も出す]) だけ列を足す。
///
/// 読み書きの回数はデータベースが開いてからの累計で、閉じると 0 に戻る。
/// そのため画面の上に「いつからの数字か」を必ず出す。
/// 長い期間の傾向は「データベース使用状況」で見る。
///
/// 並び・区分・機能の絞り込み・チェックは、WinForms 版では変えた瞬間に表が変わった。
/// Web 版は値を変えるとすぐ読み直す (GET の条件)。
/// 機能ごとの表の行を押すとその機能だけにし、同じ行をもう一度押すと元に戻す (?feature=)。
/// </summary>
[Feature(Codes.Features.SysDbLoad)]
public sealed class DbLoadModel : KikanPageModel
{
    /// <summary>0=大きさ順 / 1=行数順 / 2=読み書き順 / 3=1行あたり順 / 4=機能順</summary>
    [BindProperty(SupportsGet = true)] public int Sort { get; set; }

    /// <summary>区分。空なら「すべて」。</summary>
    [BindProperty(SupportsGet = true)] public string? Category { get; set; }

    /// <summary>絞り込んでいる機能 (人が押したときだけ入る)。空ならすべて。</summary>
    [BindProperty(SupportsGet = true)] public string? Feature { get; set; }

    [BindProperty(SupportsGet = true)] public bool WithFragment { get; set; }
    [BindProperty(SupportsGet = true)] public bool ShowTable { get; set; }

    public static readonly string[] Sorts = { "大きさ順", "行数順", "読み書き順", "1行あたり順", "機能順" };

    public DbLoadResult Result { get; private set; } = new();
    public List<string> Categories { get; private set; } = new();

    public GridModel Features { get; } = new("features");
    public GridModel Tables { get; } = new("tables") { Selectable = false };
    public ChartSvg Chart { get; } = new()
    {
        Kind = ChartKind.HorizontalBar, Title = "大きさの上位", ValueSuffix = "MB",
        ShowLegend = false, ShowValues = true, Width = 460, Height = 250,
    };

    public string Summary { get; private set; } = "";
    public string Since { get; private set; } = "";

    public void OnGet() => Load();

    private void Load()
    {
        Result = TryGet(() => S.DbStat.Load(WithFragment)) ?? new DbLoadResult();

        /*--- 区分の選択肢。読み込むたびに作り直す ---*/
        Categories = Result.Features.Select(f => f.CategoryName).Distinct().OrderBy(x => x).ToList();
        if (!string.IsNullOrEmpty(Category) && !Categories.Contains(Category)) Category = "";

        FillFeatures();
        FillTables();

        Summary = $"{Result.TableCount} 表 ／ {Result.TotalRows:N0} 行 ／ {SizeText.Of(Result.TotalKb)}";
        Since = Result.StatsAvailable
            ? $"読み書きの回数は {SinceText()} からの累計です"
            : "読み書きの回数は読めませんでした";
    }

    private string SinceText() =>
        Result.StatsSinceAt is null ? "(いつからか不明)"
        : $"{Result.StatsSinceAt:yyyy/MM/dd HH:mm}";

    private void FillFeatures()
    {
        Features.Col("Category", "区分", 100).Col("Feature", "機能", 200).Col("Tables", "表", 50, rightAlign: true)
            .Num("Rows", "行数", 110, "#,##0").Col("Size", "大きさ", 110, rightAlign: true)
            .Col("Share", "占める割合", 100, rightAlign: true)
            .Num("Reads", "読み取り", 110, "#,##0").Num("Writes", "更新", 110, "#,##0");
        Features.SelectedKey = string.IsNullOrEmpty(Feature) ? null : Feature;
        Features.MaxHeight = 250;

        var total = Math.Max(1, Result.TotalKb);
        foreach (var f in Result.Features)
        {
            var row = Features.Add(f.FeatureKey,
                f.CategoryName, f.FeatureName, f.TableCount, f.RowCount,
                SizeText.Of(f.TotalKb), $"{f.TotalKb * 100m / total:0.0}%", f.Reads, f.Writes);
            row.Label = f.FeatureName;
        }

        /*--- グラフは上位 10 機能 ---*/
        var top = Result.Features.Take(10).ToList();
        Chart.SetData(
            top.Select(f => f.FeatureName),
            new ChartSeries("大きさ", ChartSvg.PaletteAt(0), top.Select(f => Math.Round(f.TotalKb / 1024m, 1))));
    }

    private void FillTables()
    {
        Tables.Col("Category", "区分", 90).Col("Feature", "機能", 170).Col("Role", "内容", 210);
        if (ShowTable) Tables.Col("Table", "テーブル", 180);
        Tables.Num("Rows", "行数", 100, "#,##0").Col("Data", "データ", 90, rightAlign: true)
            .Col("Index", "索引", 90, rightAlign: true).Col("Total", "合計", 90, rightAlign: true)
            .Col("PerRow", "1行あたり", 110, rightAlign: true)
            .Num("Reads", "読み取り", 100, "#,##0").Num("Writes", "更新", 100, "#,##0")
            .Col("Last", "最終アクセス", 140).Col("Frag", "断片化", 80, rightAlign: true).Col("Warn", "注意", 260);

        var rows = Result.Tables.AsEnumerable();

        /*--- 区分で絞る ---*/
        if (!string.IsNullOrEmpty(Category)) rows = rows.Where(t => t.CategoryName == Category);

        /*--- 機能を押していれば、その機能だけにする ---*/
        if (!string.IsNullOrEmpty(Feature)) rows = rows.Where(t => t.FeatureKey == Feature);

        rows = Sort switch
        {
            1 => rows.OrderByDescending(t => t.RowCount),
            2 => rows.OrderByDescending(t => t.Access),
            3 => rows.OrderByDescending(t => t.BytesPerRow),
            4 => rows.OrderBy(t => t.CategoryName).ThenBy(t => t.FeatureName).ThenBy(t => t.TableName),
            _ => rows.OrderByDescending(t => t.TotalKb),
        };

        int warnRows, warnKb, warnFrag;
        try
        {
            warnRows = S.DbStat.WarnRows;
            warnKb = S.DbStat.WarnKb;
            warnFrag = S.DbStat.WarnFragment;
        }
        catch
        {
            (warnRows, warnKb, warnFrag) = (1_000_000, 512_000, 30);
        }

        foreach (var t in rows)
        {
            var values = new List<object?> { t.CategoryName, t.FeatureName, t.Role };
            if (ShowTable) values.Add(t.TableName);
            values.AddRange(new object?[]
            {
                t.RowCount, SizeText.Of(t.DataKb), SizeText.Of(t.IndexKb), SizeText.Of(t.TotalKb),
                t.RowCount > 0 ? $"{t.BytesPerRow:N0} B" : "—",
                t.Reads, t.Writes,
                t.LastAccessAt?.ToString("yyyy/MM/dd HH:mm") ?? "—",
                t.MaxFragmentPercent is null ? "—" : $"{t.MaxFragmentPercent:0.0}%",
                Warning(t, warnRows, warnKb, warnFrag),
            });

            var row = Tables.Add(null, values.ToArray());
            if (t.FeatureName == "(未分類)") row.RowClass = "text-danger";
        }
    }

    /// <summary>気にしたほうがよい点を 1 つの文にする。無ければ空。</summary>
    private static string Warning(TableLoad t, int warnRows, int warnKb, int warnFrag)
    {
        var notes = new List<string>();

        if (t.RowCount >= warnRows) notes.Add($"行数が多い ({t.RowCount:N0} 行)");
        if (t.TotalKb >= warnKb) notes.Add($"大きい ({SizeText.Of(t.TotalKb)})");
        if (t.MaxFragmentPercent >= warnFrag) notes.Add($"索引の断片化 {t.MaxFragmentPercent:0.0}%");

        /* 索引が 1 つ (主キーだけ) で、よく読まれていて、しかも大きい。
           読み方の割に索引が少ないので、遅くなりやすい */
        if (t.IndexCount <= 1 && t.Reads > 0 && t.TotalKb >= warnKb / 4)
            notes.Add("索引が主キーだけ");

        if (t.FeatureName == "(未分類)") notes.Add("対応表に載っていない");

        return string.Join(" / ", notes);
    }

    /*================================================================
     * 操作
     *==============================================================*/

    /// <summary>[記録を取る] : いまの使用状況を記録に残す。</summary>
    public IActionResult OnPostTake()
    {
        if (TryRun(() => S.DbStat.Take(Me, "テーブル負荷状況から")))
            FlashInfo = "いまの使用状況を記録しました。\n"
                      + "「データベース使用状況」で、前の記録との差を見られます。";
        return ReturnToSelf();
    }

    /// <summary>[CSV 出力] : テーブルごとの表 (いま出している列と行)。</summary>
    public IActionResult OnGetCsv()
    {
        Load();
        var result = Csv(Tables, "テーブル負荷状況");
        if (result is FileContentResult f) f.FileDownloadName = $"テーブル負荷状況_{DateTime.Now:yyyyMMdd_HHmm}.csv";
        return result;
    }
}
