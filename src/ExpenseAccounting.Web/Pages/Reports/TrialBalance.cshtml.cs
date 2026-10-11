using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Reports;

/// <summary>
/// 合計残高試算表 (WinForms 版 TrialBalanceView)。
///
/// 期首残高と期間中の仕訳から、勘定科目ごとの合計と残高を集計する。転記済みの仕訳のみが対象。
/// 選んだ科目は「元帳を表示」で総勘定元帳へ、「明細を見る」で集計の元になった仕訳明細へ降りられる。
/// </summary>
[Feature(Codes.Features.RepTrial)]
public sealed class TrialBalanceModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int? Year { get; set; }
    [BindProperty(SupportsGet = true)] public int? From { get; set; }
    [BindProperty(SupportsGet = true)] public int? To { get; set; }
    [BindProperty(SupportsGet = true)] public string? Dept { get; set; }

    /// <summary>残高0の科目を隠す (既定はオン)。</summary>
    [BindProperty(SupportsGet = true)] public bool? HideZero { get; set; }

    /// <summary>決算振替を含む。</summary>
    [BindProperty(SupportsGet = true)] public bool IncludeTransfer { get; set; }

    public GridModel Grid { get; } = new();
    public List<FiscalYear> Years { get; private set; } = new();
    public List<FiscalPeriod> Periods { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();

    public string Summary { get; private set; } = "";
    public bool Balanced { get; private set; } = true;

    /* ドリルダウンで集計値と突き合わせるため、表示した行を持っておく */
    private List<TrialBalanceRow> _rows = new();

    public bool HideZeroOn => HideZero ?? true;

    public FiscalYear? SelectedYear => Years.FirstOrDefault(y => y.Year == Year);
    public FiscalPeriod? FromPeriod => Periods.FirstOrDefault(p => p.PeriodNo == From);
    public FiscalPeriod? ToPeriod => Periods.FirstOrDefault(p => p.PeriodNo == To);
    public Department? SelectedDept => Departments.FirstOrDefault(d => d.DeptCode == Dept);

    public void OnGet() => Load();

    private void LoadLookups()
    {
        Years = S.Master.ListFiscalYears();
        if (Year is null || Years.All(y => y.Year != Year))
        {
            var idx = Years.FindIndex(f => f.Year == S.CurrentFiscalYear);
            Year = idx >= 0 ? Years[idx].Year : Years.LastOrDefault()?.Year;
        }

        Departments = S.Master.ListDepartments();
        if (Year is { } y) Periods = S.Master.ListPeriods(y);

        /* 年度を変えたとき (期間が未指定) は、期首 〜 今月 (無ければ第12期間) にする */
        if (Periods.Count > 0)
        {
            if (From is null || Periods.All(p => p.PeriodNo != From)) From = Periods[0].PeriodNo;
            if (To is null || Periods.All(p => p.PeriodNo != To))
            {
                var today = DateTime.Today;
                var current = Periods.FindIndex(p => p.PeriodNo <= 12 && today >= p.StartDate && today <= p.EndDate);
                To = Periods[current >= 0 ? current : Math.Min(11, Periods.Count - 1)].PeriodNo;
            }
        }
    }

    private void Load()
    {
        LoadLookups();

        Grid.Col("AccountCode", "コード", 70).Col("AccountName", "勘定科目", 190).Col("Type", "区分", 70)
            .Money("OpeningDebit", "前期繰越 借方", 120).Money("OpeningCredit", "前期繰越 貸方", 120)
            .Money("PeriodDebit", "当期間 借方", 120).Money("PeriodCredit", "当期間 貸方", 120)
            .Money("TotalDebit", "累計 借方", 120).Money("TotalCredit", "累計 貸方", 120)
            .Money("BalanceDebit", "残高 借方", 120).Money("BalanceCredit", "残高 貸方", 120);

        if (SelectedYear is not { } fy || FromPeriod is not { } from || ToPeriod is not { } to) return;

        var deptCode = SelectedDept?.DeptCode;

        List<TrialBalanceRow> rows;
        try
        {
            rows = S.Report.GetTrialBalance(fy.Year, from.PeriodNo, to.PeriodNo, deptCode, IncludeTransfer);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return;
        }
        _rows = rows;

        decimal tDrOpen = 0, tCrOpen = 0, tDrPer = 0, tCrPer = 0, tDrBal = 0, tCrBal = 0;

        foreach (var r in rows)
        {
            if (HideZeroOn && !r.HasActivity) continue;

            var row = Grid.Add(r.AccountCode,
                r.AccountCode, r.AccountName,
                r.AccountType switch
                {
                    Codes.TypeAsset => "資産",
                    Codes.TypeLiability => "負債",
                    Codes.TypeEquity => "純資産",
                    Codes.TypeRevenue => "収益",
                    _ => "費用",
                },
                r.OpeningDebit, r.OpeningCredit, r.PeriodDebit, r.PeriodCredit,
                r.TotalDebit, r.TotalCredit, r.BalanceDebit, r.BalanceCredit);
            row.Label = $"{r.AccountCode} {r.AccountName}";
            row.Href = LedgerUrl(r.AccountCode);

            tDrOpen += r.OpeningDebit; tCrOpen += r.OpeningCredit;
            tDrPer += r.PeriodDebit; tCrPer += r.PeriodCredit;
            tDrBal += r.BalanceDebit; tCrBal += r.BalanceCredit;
        }

        // 合計行
        var total = Grid.Add(null, "", "合計", "", tDrOpen, tCrOpen, tDrPer, tCrPer,
            tDrOpen + tDrPer, tCrOpen + tCrPer, tDrBal, tCrBal);
        total.RowClass = "total";
        total.IsSummary = true;

        Balanced = tDrBal == tCrBal;
        Summary = Balanced
            ? $"貸借一致  残高借方 {tDrBal:N0} 円 = 残高貸方 {tCrBal:N0} 円"
            : $"※ 貸借不一致  借方 {tDrBal:N0} 円 / 貸方 {tCrBal:N0} 円 (差額 {tDrBal - tCrBal:N0} 円)";
    }

    /// <summary>
    /// 元帳へ。WinForms 版は科目コードだけを渡して総勘定元帳へ移る (年度・期間は元帳の既定)。
    /// </summary>
    public static string LedgerUrl(string accountCode) =>
        $"/Reports/Ledger?Account={Uri.EscapeDataString(accountCode)}";

    /// <summary>出力した紙に、どの条件で集計したかを残す。</summary>
    public string FilterNote()
    {
        var dept = SelectedDept is { } d ? d.DeptName : "全部門";
        // C# 版の不具合を修正: 年度の ToString (「2026年度 (期間)」) に「年度」を重ねて付けていたので、年だけにする
        return $"{SelectedYear?.Year} 年度　{FromPeriod?.DisplayName} 〜 {ToPeriod?.DisplayName}　{dept}"
             + (IncludeTransfer ? "　決算振替を含む" : "");
    }

    protected override ReportSource? GetReport(string? which)
    {
        Load();
        return new ReportSource(Grid, ReportCatalog.TrialBalance, "合計残高試算表", FilterNote());
    }

    public IActionResult OnGetCsv()
    {
        Load();
        if (Grid.Rows.Count == 0)
        {
            FlashError = "出力する明細がありません。";
            return ReturnToSelf();
        }
        return Csv(Grid, "合計残高試算表");
    }

    /// <summary>
    /// 選んでいる科目の明細を出す。
    ///
    /// 集計の数字を作っている仕訳明細をそのまま見せ、
    /// 合計が集計と一致するかも画面で確かめられるようにしている。
    /// </summary>
    public IActionResult OnGetDrill(string? id)
    {
        Load();
        if (string.IsNullOrEmpty(id) || SelectedYear is not { } fy || FromPeriod is not { } from || ToPeriod is not { } to)
            return ReturnToSelf(new { id = "" });

        var row = _rows.FirstOrDefault(r => r.AccountCode == id);
        if (row is null) return ReturnToSelf(new { id = "" });

        /* 仕訳明細は借方を正・貸方を負で返すため、集計側も同じ向きにそろえる */
        var expected = row.PeriodDebit - row.PeriodCredit;

        var query = QueryString.Create(new Dictionary<string, string?>
        {
            ["FiscalYear"] = fy.Year.ToString(),
            ["FromPeriod"] = from.PeriodNo.ToString(),
            ["ToPeriod"] = to.PeriodNo.ToString(),
            ["AccountCode"] = row.AccountCode,
            ["DeptCode"] = SelectedDept?.DeptCode,
            ["Title"] = $"{row.AccountCode} {row.AccountName}",
            ["Expected"] = expected.ToString(System.Globalization.CultureInfo.InvariantCulture),
            /* C# 版の不具合を修正: 明細も「決算振替を含む」の条件を集計と揃える */
            ["IncludeTransfer"] = IncludeTransfer ? "true" : "false",
            /* C# 版の不具合を修正: 試算表は転記済みの仕訳だけを集計するので、明細も転記済みに絞る */
            ["Status"] = Codes.JnlPosted,
            ["returnUrl"] = SelfUrlWithout("id"),
        }.Where(kv => kv.Value is not null));
        return Redirect("/Reports/DetailDrill" + query.ToUriComponent());
    }

    /// <summary>いまの画面の URL から、指定の問い合わせを除いたもの (ドリルダウンからの戻り先)。</summary>
    private string SelfUrlWithout(string key)
    {
        var q = Request.Query
            .Where(x => !string.Equals(x.Key, "handler", StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase))
            .Select(x => new KeyValuePair<string, string?>(x.Key, x.Value.ToString()));
        return Request.Path + QueryString.Create(q).ToUriComponent();
    }
}
