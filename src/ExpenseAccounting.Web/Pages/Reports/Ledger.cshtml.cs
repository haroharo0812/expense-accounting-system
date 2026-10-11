using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Reports;

/// <summary>
/// 総勘定元帳 (WinForms 版 LedgerView)。
///
/// 勘定科目ごとの明細と累計残高を表示する。相手勘定も併せて確認できる。
/// 他の画面 (合計残高試算表) から科目を指定して開く場合は Account に科目コードを付けて呼ぶ
/// (WinForms 版の PendingAccountCode に当たる)。
/// </summary>
[Feature(Codes.Features.RepLedger)]
public sealed class LedgerModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int? Year { get; set; }
    [BindProperty(SupportsGet = true)] public string? Account { get; set; }
    [BindProperty(SupportsGet = true)] public int? From { get; set; }
    [BindProperty(SupportsGet = true)] public int? To { get; set; }
    [BindProperty(SupportsGet = true)] public string? Dept { get; set; }

    public GridModel Grid { get; } = new();
    public List<FiscalYear> Years { get; private set; } = new();
    public List<Account> Accounts { get; private set; } = new();
    public List<FiscalPeriod> Periods { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();

    public string Summary { get; private set; } = "";

    public FiscalYear? SelectedYear => Years.FirstOrDefault(y => y.Year == Year);
    public Account? SelectedAccount => Accounts.FirstOrDefault(a => a.AccountCode == Account);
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

        Accounts = S.Master.ListAccounts(activeOnly: false, includeSummary: true);
        if (Account is null || Accounts.All(a => a.AccountCode != Account))
            Account = Accounts.FirstOrDefault()?.AccountCode;

        Departments = S.Master.ListDepartments(activeOnly: false, includeCommon: true);

        if (Year is { } y) Periods = S.Master.ListPeriods(y);

        /* 期間の既定は、年度の最初 〜 最後 */
        if (Periods.Count > 0)
        {
            if (From is null || Periods.All(p => p.PeriodNo != From)) From = Periods[0].PeriodNo;
            if (To is null || Periods.All(p => p.PeriodNo != To)) To = Periods[^1].PeriodNo;
        }
    }

    private void Load()
    {
        LoadLookups();

        Grid.Date("Date", "計上日", 90).Col("JournalNo", "仕訳番号", 140).Col("CounterAccount", "相手勘定", 200)
            .Col("Dept", "部門", 110).Col("Partner", "取引先", 140).Col("Description", "摘要", 320)
            .Money("Debit", "借方", 120).Money("Credit", "貸方", 120).Money("Balance", "残高", 130);

        if (SelectedYear is not { } fy || SelectedAccount is not { } acc || FromPeriod is not { } from || ToPeriod is not { } to) return;

        var deptCode = SelectedDept?.DeptCode;

        List<LedgerRow> rows;
        try
        {
            rows = S.Report.GetLedger(fy.Year, acc.AccountCode, from.PeriodNo, to.PeriodNo, deptCode);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return;
        }

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var r in rows)
        {
            var isOpening = r.JournalDate == DateTime.MinValue;
            var row = Grid.Add(r.JournalId == 0 ? null : r.JournalId,
                isOpening ? null : r.JournalDate,
                r.JournalNo,
                r.CounterAccount,
                r.DeptName ?? r.DeptCode,
                r.PartnerName ?? "",
                r.Description,
                r.DebitAmount, r.CreditAmount, r.DisplayBalance);
            row.Label = $"{r.JournalNo} {r.Description}";
            if (r.JournalId != 0) row.Href = $"/Accounting/Voucher?id={r.JournalId}&returnUrl={back}";

            /* 前期繰越の行は目立たせる */
            if (isOpening) row.RowClass = "total";
        }

        var lastBalance = rows.Count > 0 ? rows[^1].DisplayBalance : 0m;
        var dr = rows.Sum(r => r.DebitAmount);
        var cr = rows.Sum(r => r.CreditAmount);

        Summary = $"{acc.AccountCode} {acc.AccountName}   借方計 {dr:N0} 円   貸方計 {cr:N0} 円   期末残高 {GridModel.Yen(lastBalance)} 円";
    }

    /// <summary>出力した紙に、どの科目・どの期間かを残す。</summary>
    public string FilterNote()
    {
        var dept = SelectedDept is { } d ? d.DeptName : "全部門";
        // C# 版の不具合を修正: 年度の ToString (「2026年度 (期間)」) に「年度」を重ねて付けていたので、年だけにする
        return $"{SelectedAccount}　{SelectedYear?.Year} 年度　{FromPeriod?.DisplayName} 〜 {ToPeriod?.DisplayName}　{dept}";
    }

    protected override ReportSource? GetReport(string? which)
    {
        Load();
        return new ReportSource(Grid, ReportCatalog.Ledger, "総勘定元帳", FilterNote());
    }

    public IActionResult OnGetCsv()
    {
        Load();
        if (Grid.Rows.Count == 0)
        {
            FlashError = "出力する明細がありません。";
            return ReturnToSelf();
        }
        var accName = SelectedAccount?.AccountName ?? "元帳";
        return Csv(Grid, $"総勘定元帳_{accName}");
    }
}
