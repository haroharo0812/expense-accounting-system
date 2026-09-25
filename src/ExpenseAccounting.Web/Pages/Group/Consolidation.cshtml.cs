using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Group;

/// <summary>
/// 連結パッケージ (WinForms 版 ConsolidationView + ConsolidationCreateForm)。
///
/// 連結決算の本体。各社の残高を取り込み、内部取引を照合し、
/// 消去仕訳を作るところまでを 1 つの画面で行う。
///
/// 各社の取込は分散処理のジョブとして流すので、会社が増えても
/// 同じ手順のまま速さを保てる。Web 版では、要求を受けた Web サーバーの
/// プロセスが 1 つのノードとして処理に加わる (DistributedJobRunner が登録する)。
/// 他の PC で同じジョブを開いていれば、そちらも一緒に処理する。
///
/// 左の一覧で選んだ連結パッケージ (?id=) の内訳を、右のタブ (?tab=) に出す。
/// 新規作成のダイアログは、画面内の入力欄 (折りたたみ) に置き換えた。
/// 消去仕訳の入力は /Group/Elimination。
/// </summary>
[Feature(Codes.Features.ConsolPackage)]
public sealed class ConsolidationModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int? Id { get; set; }

    /// <summary>companies / interco / elims</summary>
    [BindProperty(SupportsGet = true)] public string? Tab { get; set; }

    /// <summary>取込・抽出の進み具合 (WinForms 版の _progress)。処理が終わった時点の要約を出す。</summary>
    [TempData] public string? ProgressText { get; set; }

    /* 新規作成 (WinForms 版 ConsolidationCreateForm) */
    [BindProperty] public int NewFiscalYear { get; set; }

    /// <summary>0 = 通期 (年度末) / 1〜12 = 第n期</summary>
    [BindProperty] public int NewPeriod { get; set; }
    [BindProperty] public string? NewTitle { get; set; }
    [BindProperty] public DateTime NewBaseDate { get; set; }

    public static readonly string[] Periods =
    {
        "通期 (年度末)", "第1期", "第2期", "第3期", "第4期",
        "第5期", "第6期", "第7期", "第8期", "第9期", "第10期", "第11期", "第12期",
    };

    public GridModel List { get; } = new("list");
    public GridModel Companies { get; } = new("companies") { Selectable = false };
    public GridModel Interco { get; } = new("interco") { Selectable = false };
    public GridModel Elims { get; } = new("elims");

    public List<Consolidation> Rows { get; private set; } = new();
    public Consolidation? Current { get; private set; }
    public string Summary => $"連結パッケージ {Rows.Count} 件";

    /// <summary>新規作成の入力欄を開いておくか (入力エラーで戻ったとき)。</summary>
    public bool CreateOpen { get; private set; }

    public string ActiveTab => Tab is "interco" or "elims" ? Tab : "companies";

    public void OnGet()
    {
        SetCreateDefaults();
        Load();
    }

    private void SetCreateDefaults()
    {
        var year = S.CurrentFiscalYear;
        NewFiscalYear = year;
        NewPeriod = 0;
        NewBaseDate = new DateTime(year + 1, 3, 31);
        NewTitle = $"{year}年度 連結決算";
    }

    private void Load()
    {
        Rows = TryGet(() => S.Consolidation.ListConsolidations()) ?? new List<Consolidation>();

        /* 選んでいる行。無ければ先頭 (WinForms 版と同じ) */
        var selectedId = Id is { } id && Rows.Any(r => r.ConsolidationId == id)
            ? id
            : Rows.FirstOrDefault()?.ConsolidationId;

        Current = selectedId is { } sid ? TryGet(() => S.Consolidation.Get(sid)) : null;

        List.Col("No", "連結番号", 130).Col("Period", "対象", 140).Col("Title", "件名", 220)
            .Col("Base", "決算日", 100).Col("Status", "状態", 100).Col("Companies", "対象会社", 80, rightAlign: true);
        List.SelectedKey = Current?.ConsolidationId.ToString();

        foreach (var c in Rows)
        {
            /* 対象会社の数は、選んでいるパッケージだけ出す (WinForms 版と同じ) */
            object count = Current is { } cur && cur.ConsolidationId == c.ConsolidationId ? cur.Companies.Count : "";
            var row = List.Add(c.ConsolidationId, c.ConsolNo, c.PeriodText, c.Title,
                c.BaseDate.ToString("yyyy/MM/dd"), c.StatusName, count);
            row.Label = $"{c.ConsolNo} {c.Title}";
            row.Css("Status", c.Status switch
            {
                Codes.CnsFixed => "text-accent",
                Codes.CnsDraft => "text-sub",
                _ => "text-primary",
            });
        }

        Companies.Col("Code", "会社", 80).Col("Name", "会社名", 190).Col("Ratio", "持株", 60, rightAlign: true)
            .Col("Status", "取込", 80).Col("Count", "科目数", 70, rightAlign: true)
            .Money("Debit", "借方", 120).Money("Credit", "貸方", 120).Col("Error", "メモ", 200);

        Interco.Col("Type", "種類", 90).Col("From", "計上", 70).Col("To", "相手", 70).Col("Account", "科目", 160)
            .Money("Amount", "自社計上", 120).Money("Counter", "相手計上", 120).Money("Diff", "差額", 110);

        Elims.Col("No", "No", 50, rightAlign: true).Col("Type", "種類", 150).Col("Desc", "内容", 300)
            .Money("Debit", "借方計", 120).Money("Credit", "貸方計", 120).Col("Auto", "作成", 70);

        if (Current is not { } p) return;

        foreach (var c in p.Companies)
        {
            var row = Companies.Add(null, c.CompanyCode, c.CompanyName, $"{c.OwnershipRatio:0.##}%",
                c.ImportStatusName, c.AccountCount, c.TotalDebit, c.TotalCredit,
                c.ErrorMessage ?? (c.AccountCount > 0 && !c.IsBalanced ? "借方と貸方が一致していません" : ""));
            row.Css("Status", c.ImportStatus switch
            {
                Codes.ImpDone => "text-accent",
                Codes.ImpFailed => "text-danger",
                _ => "text-sub",
            });
            if (c.IsParent) row.Css("Name", "bold");
        }

        foreach (var x in TryGet(() => S.Consolidation.ListInterco(p.ConsolidationId)) ?? new List<ConsolInterco>())
        {
            var row = Interco.Add(null, x.TypeName, x.CompanyCode, x.CounterCompanyCode,
                x.ConsolAccountName ?? x.ConsolAccountCode, x.Amount, x.CounterAmount, x.Difference);
            if (x.NeedsCheck) row.Css("Diff", "text-danger");
        }

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var e in TryGet(() => S.Consolidation.ListEliminations(p.ConsolidationId)) ?? new List<ConsolElimination>())
        {
            var row = Elims.Add(e.ElimId, e.ElimNo, e.TypeName, e.Description,
                e.TotalDebit, e.TotalCredit, e.IsAuto ? "自動" : "手入力");
            row.Label = $"No.{e.ElimNo} {e.Description}";
            row.Href = $"/Group/Elimination?consolidationId={p.ConsolidationId}&id={e.ElimId}&returnUrl={back}";
            if (!e.IsBalanced) row.RowClass = "text-danger";
        }
    }

    /*================================================================
     * 操作
     *==============================================================*/

    /// <summary>[新規作成] (WinForms 版 ConsolidationCreateForm の [作成])。</summary>
    public IActionResult OnPostCreate()
    {
        if (string.IsNullOrWhiteSpace(NewTitle))
        {
            ViewData["Error"] = "件名を入力してください。";
            CreateOpen = true;
            Load();
            return Page();
        }

        var periodNo = NewPeriod == 0 ? 13 : Math.Clamp(NewPeriod, 1, 12);
        var newId = 0;
        if (TryRun(() => newId = S.Consolidation.Create(Me, NewFiscalYear, periodNo, NewTitle.Trim(), NewBaseDate.Date)))
            return ReturnToSelf(new { id = newId });
        return ReturnToSelf();
    }

    /// <summary>対象会社 (連結対象外を除く)。</summary>
    private static List<(string Key, string Label)> Targets(Consolidation c) =>
        c.Companies
            .Where(x => x.ConsolidationScope != Codes.ConsolNone)
            .Select(x => (Key: x.CompanyCode, Label: x.CompanyName))
            .ToList();

    /// <summary>
    /// [各社の残高を取込] : 会社ごとに 1 シャードのジョブにして、
    /// このサーバーの空いている分だけ並行して処理する。
    /// 他の PC で同じジョブを開いていれば、そちらも一緒に処理する。
    /// </summary>
    public IActionResult OnPostImport()
    {
        if (Posted() is not { } c) { FlashWarn = "連結パッケージを選んでください。"; return ReturnToSelf(); }
        if (!c.IsEditable) { FlashWarn = "確定済みの連結は取り込み直せません。"; return ReturnToSelf(); }

        var targets = Targets(c);
        if (targets.Count == 0) { FlashWarn = "取り込む会社がありません。"; return ReturnToSelf(); }

        var user = Me;
        TryRun(() =>
        {
            var runner = new DistributedJobRunner(S.Cluster);

            var result = runner.CreateAndRun(
                Codes.JobConsolImport,
                $"{c.ConsolNo} 各社残高の取込",
                null, targets,
                shard => ShardOutcome.Rows(
                    S.Consolidation.ImportOneCompany(c.ConsolidationId, shard.ShardKey)),
                user.LoginId);

            S.Consolidation.FinishImport(user, c.ConsolidationId);
            ProgressText = result.Summary;

            if (!result.Success)
                throw new BusinessException("取り込めなかった会社があります。" +
                    Environment.NewLine + string.Join(Environment.NewLine, result.Errors));
        });

        return ReturnToSelf(new { id = c.ConsolidationId });
    }

    /// <summary>[内部取引を抽出]</summary>
    public IActionResult OnPostInterco()
    {
        if (Posted() is not { } c) { FlashWarn = "連結パッケージを選んでください。"; return ReturnToSelf(); }

        var targets = Targets(c);
        TryRun(() =>
        {
            var runner = new DistributedJobRunner(S.Cluster);

            var result = runner.CreateAndRun(
                Codes.JobConsolInterco,
                $"{c.ConsolNo} 内部取引の抽出",
                null, targets,
                shard => ShardOutcome.Rows(
                    S.Consolidation.ExtractIntercoFor(c.ConsolidationId, shard.ShardKey)),
                Me.LoginId);

            S.Consolidation.MatchInterco(c.ConsolidationId);
            ProgressText = result.Summary;
        });

        return ReturnToSelf(new { id = c.ConsolidationId, tab = "interco" });
    }

    /// <summary>[消去仕訳を自動作成] (確認は画面側)。</summary>
    public IActionResult OnPostGenerate()
    {
        if (Posted() is not { } c) { FlashWarn = "連結パッケージを選んでください。"; return ReturnToSelf(); }

        var made = 0;
        if (TryRun(() => made = S.Consolidation.GenerateAutoEliminations(Me, c.ConsolidationId)))
        {
            // 作れなかったものは黙って飲み込まない。数だけ出すと、
            // 足りていないことに気づかないまま連結を締めてしまう。
            var warnings = S.Consolidation.LastWarnings;
            var note = warnings.Count == 0
                ? ""
                : Environment.NewLine + Environment.NewLine + "作れなかったもの"
                  + Environment.NewLine + "  ・"
                  + string.Join(Environment.NewLine + "  ・", warnings);

            FlashInfo = $"消去仕訳を {made} 件作成しました。" + note;
        }
        return ReturnToSelf(new { id = c.ConsolidationId, tab = "elims" });
    }

    /// <summary>[確定] (確認は画面側)。</summary>
    public IActionResult OnPostFix()
    {
        if (Posted() is not { } c) return ReturnToSelf();
        if (TryRun(() => S.Consolidation.Fix(Me, c.ConsolidationId)))
            FlashInfo = $"{c.ConsolNo} を確定しました。";
        return ReturnToSelf(new { id = c.ConsolidationId });
    }

    /// <summary>[削除] (確認は画面側)。</summary>
    public IActionResult OnPostDelete()
    {
        if (Posted() is not { } c) return ReturnToSelf();
        if (TryRun(() => S.Consolidation.Delete(Me, c.ConsolidationId)))
        {
            FlashInfo = $"{c.ConsolNo} を削除しました。";
            return ReturnToSelf(new { id = "" });
        }
        return ReturnToSelf(new { id = c.ConsolidationId });
    }

    /// <summary>POST で送られた連結パッケージ (?id=)。</summary>
    private Consolidation? Posted() => Id is { } id ? S.Consolidation.Get(id) : null;
}
