using ExpenseAccounting.Core.Data;

namespace ExpenseAccounting.Web.Infrastructure;

/// <summary>
/// EDI 連携のスケジュール実行。WinForms 版の MainForm にあった 1 分ごとのタイマーに当たる。
///
/// 会社ごとに <see cref="EdiService.RunDue"/> を呼ぶ。実行対象は DB 側で
/// UPDATE TOP(1) ... OUTPUT により 1 件ずつ確保するので、WinForms 版や EdiRunner が
/// 同時に動いていても二重に処理しない。
/// 失敗しても止めない (次の 1 分でまた見る)。結果は最後の状態として持ち、画面の下端に出す。
/// </summary>
public sealed class EdiSchedulerService : BackgroundService
{
    private readonly AppSettings _settings;
    private readonly ILogger<EdiSchedulerService> _log;

    public EdiSchedulerService(AppSettings settings, ILogger<EdiSchedulerService> log)
    {
        _settings = settings;
        _log = log;
    }

    /// <summary>直近の実行結果 (下端のステータス欄に出す)。</summary>
    public static string? LastMessage { get; private set; }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(1));

        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                RunOnce();
            }
            catch (Exception ex)
            {
                LastMessage = $"EDI 連携の実行でエラー : {ex.Message}";
                _log.LogWarning(ex, "EDI のスケジュール実行に失敗しました");
            }
        }
    }

    public void RunOnce()
    {
        var s = new KikanSession(_settings);

        List<Company> companies;
        try { companies = s.Companies.ListCompanies(); }
        catch { companies = new List<Company>(); }

        var targets = companies.Count == 0 ? new List<Company?> { null } : companies.Cast<Company?>().ToList();

        var total = 0;
        var failed = 0;
        foreach (var c in targets)
        {
            var session = new KikanSession(_settings);
            if (c is not null) session.SwitchCompany(c);

            var jobs = session.Edi.RunDue();
            total += jobs.Count;
            failed += jobs.Count(j => j.IsFailure);
        }

        if (total == 0) return;

        LastMessage = failed == 0
            ? $"EDI 連携を {total} 件実行しました ({DateTime.Now:HH:mm})"
            : $"EDI 連携で {failed} 件の失敗があります ({DateTime.Now:HH:mm})";
    }
}
