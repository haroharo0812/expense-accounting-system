using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Procurement;

/// <summary>
/// EDI 連携 (WinForms 版 EdiView)。取引先とのファイル連携の設定と、実行ログを 1 画面で扱う。
/// スケジュール実行はアプリ起動中の定期実行と、コンソール版 (タスクスケジューラ) の両方から行える。
///
/// WinForms 版のタブ (連携設定 / 実行ログ) は ?tab=settings / ?tab=log で切り替える。
/// </summary>
[Feature(Codes.Features.ProcEdi)]
public sealed class EdiModel : KikanPageModel
{
    public const string TabSettings = "settings";
    public const string TabLog = "log";

    [BindProperty(SupportsGet = true)] public string? Tab { get; set; }

    /*--- 実行ログの検索条件 ---*/
    [BindProperty(SupportsGet = true)] public string? LogInterface { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }
    [BindProperty(SupportsGet = true)] public bool FailureOnly { get; set; }

    public bool IsLog => Tab == TabLog;

    public List<EdiInterface> Defs { get; private set; } = new();
    public GridModel Interfaces { get; } = new("interfaces");
    public RowAttrs Attrs { get; } = new("interfaces");
    public string InterfaceSummary { get; private set; } = "";
    public bool MailConfigured { get; private set; }

    public List<EdiJobLog> JobRows { get; private set; } = new();
    public GridModel Jobs { get; } = new("jobs");
    public string LogSummary { get; private set; } = "";
    public bool LogHasFailure { get; private set; }

    public void OnGet() => Load();

    private void Load()
    {
        ReloadInterfaces();
        if (IsLog) ReloadJobs();
    }

    /*================================================================
     * 連携設定
     *==============================================================*/

    private void ReloadInterfaces()
    {
        Defs = S.Edi.ListInterfaces(activeOnly: false, withFields: true);

        Interfaces.Col("Code", "連携コード", 120).Col("Name", "連携名", 200).Col("DataType", "データ種別", 150)
            .Col("Partner", "取引先", 150).Col("Format", "形式", 100).Col("Source", "取得方法", 170)
            .Col("Path", "取得元", 260).Col("Schedule", "スケジュール", 120).Col("Fields", "項目数", 66, rightAlign: true)
            .Col("LastRun", "前回実行", 130).Col("LastStatus", "前回結果", 90).Col("Active", "状態", 70);

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var d in Defs)
        {
            var row = Interfaces.Add(d.InterfaceCode,
                d.InterfaceCode, d.InterfaceName, d.DataTypeName, d.PartnerName ?? "(すべて)",
                $"{d.FileFormat} / {d.FileEncoding}", d.SourceTypeName,
                $"{d.SourcePath}\\{d.FilePattern}", d.ScheduleText, d.Fields.Count,
                d.LastRunAt?.ToString("yyyy/MM/dd HH:mm") ?? "", d.LastStatusName,
                d.IsActive ? "有効" : "無効");
            row.Label = $"{d.InterfaceCode} {d.InterfaceName}";
            row.Href = $"/Procurement/EdiInterfaceEdit?code={Uri.EscapeDataString(d.InterfaceCode)}&returnUrl={back}";

            row.Css("LastStatus", d.LastStatus switch
            {
                EdiCodes.StatusSuccess => "text-accent",
                EdiCodes.StatusPartial => "text-warning",
                EdiCodes.StatusFailed => "text-danger",
                _ => "",
            });
            if (!d.IsActive) row.RowClass = "muted";

            // 拡張枠 (未実装の取得方法・送信) は色を落として区別する
            if (d.Unsupported() is not null) row.Css("Source", "text-warning");

            /* 今すぐ実行の確認文。実行できない設定は確認を出さずにサーバーで理由を返す */
            Attrs.Set(d.InterfaceCode, "run", d.Unsupported() is not null ? null :
                $"{d.InterfaceCode} {d.InterfaceName}\n\n"
                + $"取得元 : {d.SourcePath}\\{d.FilePattern}\n"
                + $"処理   : {d.DataTypeName}\n\n今すぐ実行しますか?");
        }

        MailConfigured = S.Mail.IsConfigured;
        var active = Defs.Count(d => d.IsActive);
        var scheduled = Defs.Count(d => d.IsActive && d.ScheduleType != EdiCodes.ScheduleManual);
        InterfaceSummary = $"{Defs.Count} 件 (有効 {active} / スケジュール実行 {scheduled})"
            + (MailConfigured ? "   メール通知 : 設定済" : "   メール通知 : 未設定 (通知はログに残ります)");
    }

    /*================================================================
     * 実行ログ
     *==============================================================*/

    private void ReloadJobs()
    {
        From ??= DateTime.Today.AddMonths(-1);
        To ??= DateTime.Today;

        JobRows = S.Edi.SearchJobs(new EdiLogFilter
        {
            From = From.Value.Date,
            To = To.Value.Date,
            InterfaceCode = string.IsNullOrEmpty(LogInterface) ? null : LogInterface,
            FailureOnly = FailureOnly,
        });

        Jobs.Col("StartedAt", "実行日時", 140).Col("Interface", "連携", 200).Col("Trigger", "契機", 90)
            .Col("Status", "結果", 90).Col("Files", "ファイル", 76, rightAlign: true).Col("Records", "行数", 70, rightAlign: true)
            .Col("Success", "取込", 70, rightAlign: true).Col("Errors", "エラー", 70, rightAlign: true)
            .Col("Duration", "所要", 76).Col("Message", "メッセージ", 330);

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var j in JobRows)
        {
            var row = Jobs.Add(j.JobLogId, j.StartedAt.ToString("yyyy/MM/dd HH:mm"), j.InterfaceName ?? j.InterfaceCode,
                j.TriggeredByName, j.StatusName, j.FileCount, j.RecordCount, j.SuccessCount, j.ErrorCount,
                j.DurationText, j.Message ?? "");
            row.Href = $"/Procurement/EdiJob?id={j.JobLogId}&returnUrl={back}";
            row.Css("Status", j.Status switch
            {
                EdiCodes.StatusSuccess => "text-accent",
                EdiCodes.StatusPartial => "text-warning",
                EdiCodes.StatusFailed => "text-danger",
                _ => "",
            });
        }

        var failed = JobRows.Count(j => j.IsFailure);
        LogHasFailure = failed > 0;
        LogSummary = $"{JobRows.Count} 件   失敗・一部エラー {failed} 件"
            + $"   取込 {JobRows.Sum(j => j.SuccessCount)} 件 / エラー {JobRows.Sum(j => j.ErrorCount)} 件";
    }

    public IActionResult OnGetCsv()
    {
        Tab = TabLog;
        Load();
        if (Jobs.Rows.Count == 0)
        {
            FlashWarn = "出力する明細がありません。";
            return ReturnToSelf();
        }
        return Csv(Jobs, "EDI実行ログ");
    }

    /*================================================================
     * 操作
     *==============================================================*/

    public IActionResult OnPostDelete(string? id)
    {
        if (string.IsNullOrEmpty(id))
        {
            FlashWarn = "対象の連携を選択してください。";
            return ReturnToSelf();
        }
        TryRun(() => S.Edi.DeleteInterface(Me, id));
        return ReturnToSelf();
    }

    /// <summary>今すぐ実行 (WinForms 版と同じ EdiService.RunNow を呼ぶ)。</summary>
    public IActionResult OnPostRunNow(string? id)
    {
        var d = string.IsNullOrEmpty(id) ? null : S.Edi.GetInterface(id, withFields: false);
        if (d is null)
        {
            FlashWarn = "対象の連携を選択してください。";
            return ReturnToSelf();
        }

        if (d.Unsupported() is { } reason)
        {
            FlashWarn = reason;
            return ReturnToSelf();
        }

        try
        {
            var job = S.Edi.RunNow(Me, d.InterfaceCode);
            return ShowResult(new[] { job });
        }
        catch (Exception ex)
        {
            FlashError = Describe(ex);
            return ReturnToSelf();
        }
    }

    /// <summary>スケジュールが来ているものをまとめて実行する (アプリ起動中の手動トリガー)。</summary>
    public IActionResult OnPostRunDue()
    {
        try
        {
            var jobs = S.Edi.RunDue();
            if (jobs.Count == 0)
            {
                FlashInfo = "実行予定の連携はありませんでした。";
                return ReturnToSelf();
            }
            return ShowResult(jobs);
        }
        catch (Exception ex)
        {
            FlashError = Describe(ex);
            return ReturnToSelf();
        }
    }

    /// <summary>実行結果を出す。失敗があれば「実行ログ」タブへ移る (WinForms 版 ShowResult)。</summary>
    private IActionResult ShowResult(IReadOnlyList<EdiJobLog> jobs)
    {
        var text = "実行結果\n\n" + string.Join("\n", jobs.Select(j => $"{j.InterfaceName} : {j.StatusName} / {j.Message}"));

        if (jobs.Any(j => j.IsFailure))
        {
            FlashWarn = text + "\n\n詳細は「実行ログ」タブで確認できます。";
            return ReturnToSelf(new { tab = TabLog });
        }

        FlashInfo = text;
        return ReturnToSelf();
    }
}
