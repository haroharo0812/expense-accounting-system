using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Reports;

/// <summary>
/// 損益計算書・貸借対照表 (WinForms 版 StatementView)。
///
/// 期首から指定期間末までの累計で作成する。損益振替仕訳は除外し、当期純利益を純資産に加算して表示する。
/// WinForms 版のタブ (P/L・B/S) は ?Tab=pl / ?Tab=bs の切り替えにした。
/// 帳票 (Excel・印刷・レイアウト) も、選んでいるタブに合わせて P/L と B/S を切り替える。
/// </summary>
[Feature(Codes.Features.RepStatement)]
public sealed class StatementModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int? Year { get; set; }
    [BindProperty(SupportsGet = true)] public int? To { get; set; }
    [BindProperty(SupportsGet = true)] public string? Dept { get; set; }

    /// <summary>pl = 損益計算書 / bs = 貸借対照表。</summary>
    [BindProperty(SupportsGet = true)] public string? Tab { get; set; }

    public GridModel Pl { get; } = new("pl") { Selectable = false };
    public GridModel Bs { get; } = new("bs") { Selectable = false };

    public List<FiscalYear> Years { get; private set; } = new();
    public List<FiscalPeriod> Periods { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();

    public string Caption { get; private set; } = "";

    public bool IsBs => string.Equals(Tab, "bs", StringComparison.OrdinalIgnoreCase);
    public string ReportKey => IsBs ? ReportCatalog.BalanceSheet : ReportCatalog.ProfitAndLoss;
    public string ReportName => IsBs ? "貸借対照表" : "損益計算書";

    public FiscalYear? SelectedYear => Years.FirstOrDefault(y => y.Year == Year);
    public FiscalPeriod? ToPeriod => Periods.FirstOrDefault(p => p.PeriodNo == To);
    public Department? SelectedDept => Departments.FirstOrDefault(d => d.DeptCode == Dept);

    public void OnGet() => Load();

    private void Load()
    {
        Years = S.Master.ListFiscalYears();
        if (Year is null || Years.All(y => y.Year != Year))
        {
            var idx = Years.FindIndex(f => f.Year == S.CurrentFiscalYear);
            Year = idx >= 0 ? Years[idx].Year : Years.LastOrDefault()?.Year;
        }

        Departments = S.Master.ListDepartments();
        if (Year is { } y) Periods = S.Master.ListPeriods(y);

        /* 集計期間末の既定は今月 (無ければ最後の期間) */
        if (Periods.Count > 0 && (To is null || Periods.All(p => p.PeriodNo != To)))
        {
            var today = DateTime.Today;
            var current = Periods.FindIndex(p => p.PeriodNo <= 12 && today >= p.StartDate && today <= p.EndDate);
            To = Periods[current >= 0 ? current : Periods.Count - 1].PeriodNo;
        }

        SetupStatementGrid(Pl);
        SetupStatementGrid(Bs);

        if (SelectedYear is not { } fy || ToPeriod is not { } to) return;

        var deptCode = SelectedDept?.DeptCode;
        var deptLabel = deptCode is null ? "全社" : SelectedDept!.DeptName;

        List<StatementRow> pl, bs;
        try
        {
            pl = S.Report.GetProfitAndLoss(fy.Year, to.PeriodNo, deptCode);
            bs = S.Report.GetBalanceSheet(fy.Year, to.PeriodNo, deptCode);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return;
        }

        Fill(Pl, pl);
        Fill(Bs, bs);

        Caption = $"{S.CompanyName}   {fy.StartDate:yyyy/MM/dd} 〜 {to.EndDate:yyyy/MM/dd}   ({deptLabel})";
    }

    private static void SetupStatementGrid(GridModel g)
    {
        g.Col("Label", "科目", 420).Money("Amount", "金額", 170).Col("Code", "コード", 80);
    }

    private static void Fill(GridModel grid, List<StatementRow> rows)
    {
        foreach (var r in rows)
        {
            if (r.Kind == StatementRowKind.Blank)
            {
                grid.Add(null, "", null, "").RowClass = "blank";
                continue;
            }

            var row = grid.Add(null,
                r.IndentedLabel,
                r.Kind == StatementRowKind.Section ? null : r.Amount,
                r.AccountCode ?? "");

            row.RowClass = r.Kind switch
            {
                StatementRowKind.Section => "bold section",
                StatementRowKind.Subtotal => "bold subtotal",
                StatementRowKind.Total => "total",
                _ => null,
            };

            if (r.Kind != StatementRowKind.Section && r.Amount < 0)
                row.Css("Amount", "text-danger");
        }
    }

    /// <summary>出力した紙に、どの年度・どこまでの期間かを残す。</summary>
    public string FilterNote()
    {
        var dept = SelectedDept is { } d ? d.DeptName : "全部門";
        // C# 版の不具合を修正: 年度の ToString (「2026年度 (期間)」) に「年度」を重ねて付けていたので、年だけにする
        return $"{SelectedYear?.Year} 年度　{ToPeriod?.DisplayName} まで　{dept}";
    }

    protected override ReportSource? GetReport(string? which)
    {
        Load();
        var bs = string.Equals(which, "bs", StringComparison.OrdinalIgnoreCase);
        return bs
            ? new ReportSource(Bs, ReportCatalog.BalanceSheet, "貸借対照表", FilterNote())
            : new ReportSource(Pl, ReportCatalog.ProfitAndLoss, "損益計算書", FilterNote());
    }

    public IActionResult OnGetCsv()
    {
        Load();
        var grid = IsBs ? Bs : Pl;
        if (grid.Rows.Count == 0)
        {
            FlashError = "出力する内容がありません。";
            return ReturnToSelf();
        }
        return Csv(grid, ReportName);
    }

    /// <summary>タブを切り替える URL (検索条件はそのまま)。</summary>
    public string TabUrl(string tab)
    {
        var q = Request.Query
            .Where(x => !string.Equals(x.Key, "handler", StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(x.Key, "Tab", StringComparison.OrdinalIgnoreCase))
            .Select(x => new KeyValuePair<string, string?>(x.Key, x.Value.ToString()))
            .Append(new("Tab", tab));
        return Request.Path + QueryString.Create(q).ToUriComponent();
    }
}
