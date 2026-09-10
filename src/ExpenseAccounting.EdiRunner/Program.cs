using System.Text;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.EdiRunner;

/// <summary>
/// EDI 連携のスケジュール実行 (コンソール版)。
///
/// アプリを開いていなくても連携を動かすためのもので、Windows のタスクスケジューラに
/// 登録して使う。既定は「予定が来ている連携をすべて実行して終了」する動作。
///
///   ExpenseAccounting.EdiRunner                    予定分をすべて実行して終了
///   ExpenseAccounting.EdiRunner --interface EDI001 指定した連携を1件だけ実行 (予定に関係なく)
///   ExpenseAccounting.EdiRunner --loop 60          60 秒ごとに予定分を実行し続ける (常駐)
///   ExpenseAccounting.EdiRunner --list             登録されている連携を一覧表示
///
/// 終了コード : 0 = 正常 / 1 = 一部エラー / 2 = 失敗 / 3 = 起動エラー
/// </summary>
internal static class Program
{
    private static int Main(string[] args)
    {
        Console.OutputEncoding = Encoding.UTF8;

        try
        {
            var options = Options.Parse(args);
            if (options.ShowHelp)
            {
                PrintHelp();
                return 0;
            }

            var settings = AppSettings.Load();
            var db = new Database(settings.ConnectionString);

            var error = db.TestConnection();
            if (error is not null)
            {
                Log($"データベースに接続できません : {error}");
                return 3;
            }

            var audit = new AuditService(db);
            var master = new MasterService(db, audit);
            var quotation = new QuotationService(db, audit, master);
            var order = new PurchaseOrderService(db, audit, master, quotation);
            var mail = new MailNotifier(settings);
            var edi = new EdiService(db, audit, master, order, mail);

            if (options.List)
            {
                PrintList(edi, mail);
                return 0;
            }

            return options.LoopSeconds is { } seconds
                ? RunLoop(edi, seconds)
                : RunOnce(edi, master, options.InterfaceCode);
        }
        catch (Exception ex)
        {
            Log($"起動時にエラーが発生しました : {ex.GetType().Name} {ex.Message}");
            return 3;
        }
    }

    /*================================================================
     * 実行
     *==============================================================*/

    private static int RunOnce(EdiService edi, MasterService master, string? interfaceCode)
    {
        List<EdiJobLog> jobs;

        if (interfaceCode is not null)
        {
            var def = edi.GetInterface(interfaceCode);
            if (def is null)
            {
                Log($"連携 '{interfaceCode}' が見つかりません。");
                return 3;
            }

            var actor = master.GetUser(def.RunAsUserId);
            if (actor is null)
            {
                Log($"連携 '{interfaceCode}' の実行者 (UserId={def.RunAsUserId}) が見つかりません。");
                return 3;
            }

            Log($"連携 '{def.InterfaceCode}' を実行します ({def.InterfaceName})");
            jobs = new List<EdiJobLog> { edi.RunNow(actor, interfaceCode) };
        }
        else
        {
            jobs = edi.RunDue();
            if (jobs.Count == 0)
            {
                Log("実行予定の連携はありませんでした。");
                return 0;
            }
        }

        var worst = 0;
        foreach (var job in jobs)
        {
            Log($"[{EdiCodes.StatusName(job.Status)}] {job.InterfaceName} ({job.InterfaceCode}) : {job.Message}");

            foreach (var file in job.Files)
            {
                Log($"    {file.FileName} : 行 {file.RecordCount} / 取込 {file.SuccessCount} / エラー {file.ErrorCount}");
                foreach (var e in file.Errors.Take(10)) Log("      " + e);
                if (file.Errors.Count > 10) Log($"      ... 他 {file.Errors.Count - 10} 件");
            }

            worst = Math.Max(worst, job.Status switch
            {
                EdiCodes.StatusPartial => 1,
                EdiCodes.StatusFailed => 2,
                _ => 0,
            });
        }

        return worst;
    }

    /// <summary>常駐して一定間隔で実行する。Ctrl+C で止める。</summary>
    private static int RunLoop(EdiService edi, int seconds)
    {
        using var cancel = new CancellationTokenSource();
        Console.CancelKeyPress += (_, e) =>
        {
            e.Cancel = true;
            cancel.Cancel();
            Log("停止を受け付けました。実行中の処理が終わったら終了します。");
        };

        Log($"{seconds} 秒ごとに予定分を実行します。Ctrl+C で終了します。");

        while (!cancel.IsCancellationRequested)
        {
            try
            {
                var jobs = edi.RunDue();
                foreach (var job in jobs)
                    Log($"[{EdiCodes.StatusName(job.Status)}] {job.InterfaceName} : {job.Message}");
            }
            catch (Exception ex)
            {
                // 1 回の失敗で常駐を止めない
                Log($"実行中にエラーが発生しました : {ex.GetType().Name} {ex.Message}");
            }

            try { Task.Delay(TimeSpan.FromSeconds(seconds), cancel.Token).Wait(cancel.Token); }
            catch (OperationCanceledException) { break; }
            catch (AggregateException) { break; }
        }

        Log("終了しました。");
        return 0;
    }

    private static void PrintList(EdiService edi, MailNotifier mail)
    {
        var list = edi.ListInterfaces(activeOnly: false, withFields: true);

        Console.WriteLine();
        Console.WriteLine("  コード       連携名                 種別            スケジュール    次回予定           状態");
        Console.WriteLine("  " + new string('-', 100));

        foreach (var d in list)
        {
            Console.WriteLine(
                $"  {Pad(d.InterfaceCode, 12)} {Pad(d.InterfaceName, 22)} {Pad(d.DataTypeName, 15)} "
                + $"{Pad(d.ScheduleText, 15)} {Pad(d.NextRunAt?.ToString("MM/dd HH:mm") ?? "-", 18)} "
                + (d.IsActive ? "有効" : "無効")
                + (d.Unsupported() is null ? "" : "  ※ 拡張枠 (未実装)"));
        }

        Console.WriteLine();
        Console.WriteLine(mail.IsConfigured
            ? "  メール通知 : 設定済"
            : $"  メール通知 : 未設定 ({mail.ConfigurationProblem})");
        Console.WriteLine();
    }

    private static void PrintHelp()
    {
        Console.WriteLine();
        Console.WriteLine("  EDI 連携 スケジュール実行");
        Console.WriteLine();
        Console.WriteLine("    ExpenseAccounting.EdiRunner                     予定が来ている連携をすべて実行して終了");
        Console.WriteLine("    ExpenseAccounting.EdiRunner --interface <コード> 指定した連携を1件だけ実行");
        Console.WriteLine("    ExpenseAccounting.EdiRunner --loop [秒]          一定間隔で実行し続ける (既定 60 秒)");
        Console.WriteLine("    ExpenseAccounting.EdiRunner --list               登録されている連携の一覧");
        Console.WriteLine();
        Console.WriteLine("  終了コード : 0=正常 / 1=一部エラー / 2=失敗 / 3=起動エラー");
        Console.WriteLine("  接続先は実行ファイルと同じフォルダの appsettings.json を参照します。");
        Console.WriteLine();
    }

    private static void Log(string message) =>
        Console.WriteLine($"[{DateTime.Now:yyyy/MM/dd HH:mm:ss}] {message}");

    /// <summary>全角を考慮せず、一覧の見た目をおおまかに揃えるだけの詰め物。</summary>
    private static string Pad(string s, int width) =>
        s.Length >= width ? s[..width] : s.PadRight(width);

    /*================================================================
     * 引数
     *==============================================================*/

    private sealed class Options
    {
        public string? InterfaceCode { get; private init; }
        public int? LoopSeconds { get; private init; }
        public bool List { get; private init; }
        public bool ShowHelp { get; private init; }

        public static Options Parse(string[] args)
        {
            string? code = null;
            int? loop = null;
            var list = false;
            var help = false;

            for (var i = 0; i < args.Length; i++)
            {
                switch (args[i].ToLowerInvariant())
                {
                    case "--interface" or "-i":
                        if (i + 1 < args.Length) code = args[++i];
                        break;

                    case "--loop" or "-l":
                        loop = i + 1 < args.Length && int.TryParse(args[i + 1], out var s) ? s : 60;
                        if (i + 1 < args.Length && int.TryParse(args[i + 1], out _)) i++;
                        break;

                    case "--list":
                        list = true;
                        break;

                    case "--help" or "-h" or "/?":
                        help = true;
                        break;
                }
            }

            return new Options { InterfaceCode = code, LoopSeconds = loop, List = list, ShowHelp = help };
        }
    }
}
