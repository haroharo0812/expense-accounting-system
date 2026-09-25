using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Closing;

/// <summary>
/// 月次締め・決算確定・期首残高 (WinForms 版 ClosingView)。
///
/// 月次締めを行うと、その月の仕訳は登録・変更できなくなる。
/// 決算確定では損益振替と次年度への繰越を行う。
///
/// WinForms 版の 3 つのタブは ?Tab=monthly / year / opening で切り替える。
/// 会計期間の一覧で行を選ぶと (Period=)、その期間の締め前チェックを出し直す (WinForms 版の SelectionChanged)。
/// </summary>
[Feature(Codes.Features.Closing)]
public sealed class IndexModel : KikanPageModel
{
    /// <summary>monthly = 月次締め / year = 決算確定 / opening = 期首残高。</summary>
    [BindProperty(SupportsGet = true)] public string? Tab { get; set; }

    /*--- 月次 ---*/
    [BindProperty(SupportsGet = true)] public int? Year { get; set; }
    [BindProperty(SupportsGet = true)] public int? Period { get; set; }

    /*--- 決算 ---*/
    [BindProperty(SupportsGet = true)] public int? CloseYear { get; set; }

    /*--- 期首残高 ---*/
    [BindProperty(SupportsGet = true)] public int? ObYear { get; set; }

    public string CurrentTab => Tab is "year" or "opening" ? Tab : "monthly";

    public List<FiscalYear> Years { get; private set; } = new();
    public List<FiscalPeriod> Periods { get; private set; } = new();

    public GridModel PeriodGrid { get; } = new("periods");
    public GridModel Checks { get; } = new("checks") { Selectable = false };
    public GridModel YearChecks { get; } = new("yearChecks") { Selectable = false };
    public GridModel Opening { get; } = new("opening") { Selectable = false };

    public FiscalPeriod? SelectedPeriod { get; private set; }

    /// <summary>決算を確定できない理由 (あれば、ボタンを押したときに出す)。</summary>
    public string? YearBlockingMessage { get; private set; }

    /// <summary>決算確定の確認文。</summary>
    public string YearConfirmMessage { get; private set; } = "";

    public string ObSummary { get; private set; } = "";
    public bool ObBalanced { get; private set; } = true;

    public FiscalYear? MonthlyYear => Years.FirstOrDefault(y => y.Year == Year);
    public FiscalYear? SelectedCloseYear => Years.FirstOrDefault(y => y.Year == CloseYear);
    public FiscalYear? SelectedObYear => Years.FirstOrDefault(y => y.Year == ObYear);

    public void OnGet() => ReloadData();

    /*================================================================
     * 読み込み
     *==============================================================*/

    private void ReloadData()
    {
        Years = S.Master.ListFiscalYears();

        Year = PickYear(Year);
        CloseYear = PickYear(CloseYear);
        ObYear = PickYear(ObYear);

        switch (CurrentTab)
        {
            case "year": RunYearChecks(); break;
            case "opening": LoadOpening(); break;
            default: LoadPeriods(); break;
        }
    }

    /// <summary>年度の既定は現在の会計年度 (無ければ最後の年度)。</summary>
    private int? PickYear(int? selected)
    {
        var target = selected ?? S.CurrentFiscalYear;
        var idx = Years.FindIndex(f => f.Year == target);
        if (Years.Count == 0) return null;
        return Years[idx >= 0 ? idx : Years.Count - 1].Year;
    }

    private void LoadPeriods()
    {
        PeriodGrid.Col("PeriodNo", "期間", 60, rightAlign: true).Col("Range", "対象期間", 200)
            .Col("Status", "状態", 90).Col("ClosedAt", "締め日時", 140);
        Checks.Col("Level", "区分", 70).Col("Title", "項目", 160).Col("Detail", "内容", 460);

        if (MonthlyYear is not { } fy) return;

        Periods = S.Master.ListPeriods(fy.Year);

        foreach (var p in Periods)
        {
            var row = PeriodGrid.Add(p.PeriodNo,
                p.PeriodNo == 13 ? "決算" : p.PeriodNo.ToString(),
                $"{p.StartDate:yyyy/MM/dd} 〜 {p.EndDate:yyyy/MM/dd}",
                p.IsClosed ? "締め済み" : "オープン",
                p.ClosedAt?.ToString("yyyy/MM/dd HH:mm") ?? "");
            row.Label = p.DisplayName;
            row.Css("Status", p.IsClosed ? "text-sub" : "text-accent");
        }

        // 最初のオープン期間を選択する
        SelectedPeriod = Periods.FirstOrDefault(p => p.PeriodNo == Period)
                         ?? Periods.FirstOrDefault(p => !p.IsClosed && p.PeriodNo <= 12)
                         ?? Periods.FirstOrDefault();
        PeriodGrid.SelectedKey = SelectedPeriod?.PeriodNo.ToString();

        RunChecks();
    }

    private void RunChecks()
    {
        if (MonthlyYear is not { } fy || SelectedPeriod is not { } period) return;

        List<ClosingCheck> checks;
        try
        {
            checks = S.Closing.CheckMonthlyClosing(fy.Year, period.PeriodNo);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return;
        }

        foreach (var c in checks)
        {
            var row = Checks.Add(null, c.Level, c.Title, c.Detail);
            if (c.IsBlocking) row.RowClass = "text-danger";
        }

        if (checks.Count == 0)
            Checks.Add(null, "確認", "問題なし", "締め処理を実行できます。");
    }

    private void RunYearChecks()
    {
        YearChecks.Col("Level", "区分", 70).Col("Title", "項目", 180).Col("Detail", "内容", 700);

        if (SelectedCloseYear is not { } fy) return;

        List<ClosingCheck> checks;
        try
        {
            checks = S.Closing.CheckYearClosing(fy.Year);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return;
        }

        foreach (var c in checks)
        {
            var row = YearChecks.Add(null, c.Level, c.Title, c.Detail);
            if (c.IsBlocking) row.RowClass = "text-danger";
        }

        /* ボタンを押したときの確かめ (WinForms 版と同じ文言) を先に作っておく */
        var blocking = checks.Where(c => c.IsBlocking).ToList();
        if (blocking.Count > 0)
        {
            YearBlockingMessage = "決算を確定できません。\n\n" +
                string.Join("\n", blocking.Select(c => $"・{c.Title} : {c.Detail}"));
            return;
        }

        try
        {
            var netIncome = S.Report.GetNetIncome(fy.Year, 13);
            YearConfirmMessage = YearConfirmText(fy, netIncome);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
        }
    }

    private static string YearConfirmText(FiscalYear fy, decimal netIncome) =>
        $"{fy.Year}年度 ({fy.StartDate:yyyy/MM/dd} 〜 {fy.EndDate:yyyy/MM/dd}) の決算を確定します。\n\n" +
        $"当期純利益 : {GridModel.Yen(netIncome)} 円\n\n" +
        "・損益振替仕訳を作成して転記します\n" +
        $"・{fy.Year + 1}年度の期首残高を作成します\n" +
        "・この年度の仕訳は以後変更できなくなります\n\n" +
        "実行してよろしいですか?";

    private void LoadOpening()
    {
        Opening.Col("AccountCode", "コード", 80).Col("AccountName", "勘定科目", 220).Col("DeptCode", "部門", 100)
            .Money("Debit", "借方", 150).Money("Credit", "貸方", 150);

        if (SelectedObYear is not { } fy) return;

        List<OpeningBalance> rows;
        try
        {
            rows = S.Closing.GetOpeningBalances(fy.Year);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return;
        }

        foreach (var b in rows)
            Opening.Add(null, b.AccountCode, b.AccountName ?? "", b.DeptCode, b.DebitAmount, b.CreditAmount);

        var dr = rows.Sum(b => b.DebitAmount);
        var cr = rows.Sum(b => b.CreditAmount);

        if (rows.Count > 0)
            Opening.Add(null, "", "合計", "", dr, cr).RowClass = "total";

        ObBalanced = dr == cr;
        ObSummary = ObBalanced
            ? $"貸借一致  {dr:N0} 円   ({rows.Count} 件)"
            : $"※ 貸借不一致  借方 {dr:N0} 円 / 貸方 {cr:N0} 円";
    }

    /*================================================================
     * 月次締め
     *==============================================================*/

    public IActionResult OnPostCloseMonthly(int? id)
    {
        Years = S.Master.ListFiscalYears();
        Year = PickYear(Year);
        if (MonthlyYear is not { } fy) return ReturnToSelf();

        var period = id is { } no ? S.Master.ListPeriods(fy.Year).FirstOrDefault(p => p.PeriodNo == no) : null;
        if (period is null)
        {
            FlashWarn = "締める会計期間を選択してください。";
            return ReturnToSelf();
        }

        if (TryRun(() => S.Closing.CloseMonthly(Me, fy.Year, period.PeriodNo)))
            FlashInfo = $"{period.DisplayName} を締めました。";
        return ReturnToSelf(new { Period = "" });
    }

    public IActionResult OnPostReopenMonthly(int? id, string? comment)
    {
        Years = S.Master.ListFiscalYears();
        Year = PickYear(Year);
        if (MonthlyYear is not { } fy) return ReturnToSelf();

        var period = id is { } no ? S.Master.ListPeriods(fy.Year).FirstOrDefault(p => p.PeriodNo == no) : null;
        if (period is null)
        {
            FlashWarn = "対象の会計期間を選択してください。";
            return ReturnToSelf();
        }

        if (!period.IsClosed)
        {
            FlashWarn = "この期間は締められていません。";
            return ReturnToSelf();
        }

        if (string.IsNullOrWhiteSpace(comment))
        {
            FlashWarn = "解除の理由を入力してください。";
            return ReturnToSelf();
        }

        if (TryRun(() => S.Closing.ReopenMonthly(Me, fy.Year, period.PeriodNo, comment)))
            FlashInfo = $"{period.DisplayName} の締めを解除しました。";
        return ReturnToSelf(new { Period = "" });
    }

    /*================================================================
     * 決算
     *==============================================================*/

    public IActionResult OnPostCloseFiscalYear()
    {
        Years = S.Master.ListFiscalYears();
        CloseYear = PickYear(CloseYear);
        if (SelectedCloseYear is not { } fy) return ReturnToSelf();

        var blocking = S.Closing.CheckYearClosing(fy.Year).Where(c => c.IsBlocking).ToList();
        if (blocking.Count > 0)
        {
            FlashWarn = "決算を確定できません。\n\n" +
                string.Join("\n", blocking.Select(c => $"・{c.Title} : {c.Detail}"));
            return ReturnToSelf();
        }

        (int TransferJournalId, int NextFiscalYear) result = (0, 0);
        if (!TryRun(() => result = S.Closing.CloseFiscalYear(Me, fy.Year))) return ReturnToSelf();

        S.ReloadConfig();

        FlashInfo =
            $"{fy.Year}年度の決算を確定しました。\n\n" +
            $"損益振替仕訳ID : {result.TransferJournalId}\n" +
            $"次年度 : {result.NextFiscalYear}年度 (期首残高を作成しました)";
        return ReturnToSelf();
    }

    /*================================================================
     * 期首残高
     *==============================================================*/

    public IActionResult OnGetCsv()
    {
        Tab = "opening";
        ReloadData();
        if (Opening.Rows.Count == 0)
        {
            FlashWarn = "出力する内容がありません。";
            return ReturnToSelf();
        }
        return Csv(Opening, "期首残高");
    }

    /// <summary>タブを切り替える URL (各タブの年度はそのまま)。</summary>
    public string TabUrl(string tab)
    {
        var q = Request.Query
            .Where(x => !string.Equals(x.Key, "handler", StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(x.Key, "Tab", StringComparison.OrdinalIgnoreCase))
            .Select(x => new KeyValuePair<string, string?>(x.Key, x.Value.ToString()))
            .Append(new("Tab", tab));
        return Request.Path + QueryString.Create(q).ToUriComponent();
    }

    /// <summary>会計期間を選び直す URL。</summary>
    public string PeriodUrlTemplate()
    {
        var q = Request.Query
            .Where(x => !string.Equals(x.Key, "handler", StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(x.Key, "Period", StringComparison.OrdinalIgnoreCase))
            .Select(x => new KeyValuePair<string, string?>(x.Key, x.Value.ToString()))
            .Append(new("Period", "__P__"));
        return Request.Path + QueryString.Create(q).ToUriComponent();
    }
}
