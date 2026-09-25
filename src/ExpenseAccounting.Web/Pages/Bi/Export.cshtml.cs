using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Bi;

/// <summary>
/// 分析用データのコピー (WinForms 版 BiExportView)。
/// 集計を業務用のデータベースで回すと入力と取り合いになるため、
/// 分析に要るテーブルとビューを別のインスタンス (または別のデータベース) へ写す。
///
/// WinForms 版は実行中の進み具合 (どのテーブルを写しているか) を画面に出した。
/// Web 版は 1 回の要求で最後まで実行し、終わったところで結果を出す。
/// 上の実行履歴で行を選ぶと、下に対象ごとの結果を出す (<see cref="Id"/>)。
/// </summary>
[Feature(Codes.Features.BiExport)]
public sealed class ExportModel : KikanPageModel
{
    /// <summary>選んでいる実行記録。無ければ先頭 (直近)。</summary>
    [BindProperty(SupportsGet = true)] public int? Id { get; set; }

    public BiTarget Target { get; private set; } = new();
    public string TargetText { get; private set; } = "";
    public List<int> Years { get; private set; } = new();
    public List<BiSnapshot> Rows { get; private set; } = new();

    public GridModel Snapshots { get; } = new("snapshots");
    public GridModel Tables { get; } = new("tables") { Selectable = false };
    public string Summary { get; private set; } = "";

    public bool CanRun => BiExportService.CanRun(Me);

    public void OnGet() => Load();

    private void Load()
    {
        Target = S.BiExport.LoadTarget();
        TargetText = $"{Target.Description}   対象 {Target.Tables.Count} 件 : {string.Join(", ", Target.Tables)}";

        Years = S.Master.ListFiscalYears().Select(f => f.Year).OrderByDescending(y => y).ToList();

        Rows = S.BiExport.ListSnapshots();

        Snapshots.Col("Started", "開始", 140).Col("Target", "コピー先", 300).Col("Year", "対象年度", 80)
            .Col("Tables", "対象数", 70, rightAlign: true).Col("Rows", "行数", 100, rightAlign: true)
            .Col("Elapsed", "所要", 80, rightAlign: true).Col("Status", "結果", 70)
            .Col("User", "実行者", 110).Col("Error", "エラー", 320);

        foreach (var s in Rows)
        {
            var row = Snapshots.Add(s.SnapshotId,
                s.StartedAt.ToString("yyyy/MM/dd HH:mm"), s.TargetText,
                s.FiscalYear?.ToString() ?? "すべて", s.TableCount, $"{s.RowCountTotal:N0}",
                s.ElapsedText, s.StatusName, s.CreatedByName ?? "", s.ErrorMessage ?? "");

            if (!s.IsSuccess && s.Status != Codes.SnapRunning) row.RowClass = "text-danger";
        }

        Summary = Rows.Count == 0
            ? "まだコピーを実行していません。「コピーを実行」を押します。"
            : $"直近の実行 : {Rows[0].StartedAt:yyyy/MM/dd HH:mm} {Rows[0].StatusName} "
              + $"({Rows[0].TableCount} 件 / {Rows[0].RowCountTotal:N0} 行 / {Rows[0].ElapsedText})";

        var current = Rows.FirstOrDefault(r => r.SnapshotId == Id) ?? Rows.FirstOrDefault();
        Snapshots.SelectedKey = current?.SnapshotId.ToString();
        LoadTables(current?.SnapshotId);
    }

    private void LoadTables(int? id)
    {
        Tables.Col("Name", "対象", 240).Col("Rows", "行数", 110, rightAlign: true)
              .Col("Ms", "所要 (ms)", 100, rightAlign: true).Col("Error", "エラー", 500);

        if (id is null) return;

        var snapshot = S.BiExport.GetSnapshot(id.Value);
        if (snapshot is null) return;

        foreach (var t in snapshot.Tables)
        {
            var row = Tables.Add(null, t.TableName, $"{t.RowCountCopied:N0}", t.ElapsedMs, t.ErrorMessage ?? "");
            if (!t.IsSuccess) row.RowClass = "text-danger";
        }
    }

    /// <summary>接続を確認する (データベースは変えないので GET)。</summary>
    public IActionResult OnGetTest()
    {
        var target = S.BiExport.LoadTarget();
        var (ok, message) = S.BiExport.TestConnection(target);

        if (ok) FlashInfo = message;
        else FlashError = message;
        return ReturnToSelf();
    }

    /// <summary>コピーを実行する。</summary>
    public IActionResult OnPostRun(string? year)
    {
        if (!BiExportService.CanRun(Me))
        {
            FlashWarn = "分析用データのコピーは経理・システム管理者だけが実行できます。";
            return ReturnToSelf();
        }

        var target = S.BiExport.LoadTarget();
        int? fiscalYear = int.TryParse(year, out var y) ? y : null;

        try
        {
            var snapshot = S.BiExport.Export(Me, target, fiscalYear);

            if (snapshot.IsSuccess)
            {
                FlashInfo = $"コピーが完了しました。\n\n"
                    + $"コピー先 : {snapshot.TargetText}\n"
                    + $"対象 {snapshot.TableCount} 件 / {snapshot.RowCountTotal:N0} 行 / {snapshot.ElapsedText}";
            }
            else
            {
                FlashWarn = $"一部の対象でエラーが発生しました。\n\n{snapshot.ErrorMessage}";
            }
        }
        catch (Exception ex)
        {
            FlashError = Describe(ex);
        }

        return ReturnToSelf(new { Id = "" });
    }

    public IActionResult OnGetCsv()
    {
        Load();
        if (Rows.Count == 0)
        {
            FlashWarn = "出力する履歴がありません。";
            return ReturnToSelf();
        }
        return Csv(Snapshots, "分析用データのコピー履歴");
    }
}
