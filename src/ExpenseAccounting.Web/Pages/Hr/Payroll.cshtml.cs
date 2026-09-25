using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Hr;

/// <summary>
/// 給与計算 (WinForms 版 PayrollView + PayrollCreateForm)。左に年月ごとの給与、右に社員ごとの計算結果を出す。
///
///   年月を作る → 計算する → 勤務日数と時間外時間を直して再計算する → 確定する
///
/// 確定すると金額が固定され、給与仕訳が起票される。
/// 「対象年月の作成」ダイアログは同じ画面の中に入力欄を出す。勤怠の入力 (PayrollInputForm) は /Hr/PayrollInput、
/// 給与明細書 (PaySlipForm) は /Hr/PaySlip。
/// </summary>
[Feature(Codes.Features.HrPayroll)]
public sealed class PayrollModel : KikanPageModel
{
    /// <summary>選んでいる対象年月 (無ければ先頭)。</summary>
    [BindProperty(SupportsGet = true)] public int? Sel { get; set; }

    /// <summary>「対象年月を作成」の入力欄を出す。</summary>
    [BindProperty(SupportsGet = true)] public bool Create { get; set; }

    /*--- 対象年月の作成 ---*/
    [BindProperty] public int NewYear { get; set; } = DateTime.Today.Year;
    [BindProperty] public int NewMonth { get; set; } = DateTime.Today.Month;
    [BindProperty] public DateTime NewPayDate { get; set; } = NextPayDate(DateTime.Today.Year, DateTime.Today.Month);
    [BindProperty] public string? NewTitle { get; set; }

    public GridModel PayrollGrid { get; } = new("payrolls");
    public GridModel DetailGrid { get; } = new("details");
    public List<global::ExpenseAccounting.Core.Models.Payroll> Rows { get; private set; } = new();
    public global::ExpenseAccounting.Core.Models.Payroll? Current { get; private set; }

    public string StatusText { get; private set; } = "";
    public string Summary { get; private set; } = "";

    /// <summary>翌月 25 日を既定の支給日にする。</summary>
    public static DateTime NextPayDate(int year, int month) => new DateTime(year, month, 1).AddMonths(1).AddDays(24);

    public void OnGet() => Load();

    private void Load()
    {
        Rows = TryGet(() => S.Payroll.ListPayrolls()) ?? new();

        PayrollGrid.Col("Period", "対象", 110).Date("PayDate", "支給日", 96).Col("Count", "人数", 56, rightAlign: true)
            .Money("Net", "差引支給額", 120).Col("Status", "状態", 70);
        foreach (var p in Rows)
        {
            var row = PayrollGrid.Add(p.PayrollId, p.PeriodText, p.PayDate, p.EmployeeCount, p.TotalNet, p.StatusName);
            row.Label = p.PeriodText;
            if (p.IsFixed)
                foreach (var c in PayrollGrid.Columns) row.Css(c.Name, "text-accent");
        }

        var selId = Sel is int s && Rows.Any(r => r.PayrollId == s) ? s : Rows.FirstOrDefault()?.PayrollId;
        if (selId is int id) PayrollGrid.SelectedKey = id.ToString();
        LoadDetails(selId);
    }

    private void LoadDetails(int? payrollId)
    {
        DetailGrid.Col("No", "社員番号", 90).Col("Name", "氏名", 120).Col("Dept", "所属", 100)
            .Num("Days", "勤務日数", 84, "0.#").Num("Hours", "時間外", 72, "0.#")
            .Money("Earning", "支給合計", 110).Money("Base", "標準報酬", 110).Money("Health", "健康保険", 100)
            .Money("Pension", "厚生年金", 100).Money("EmpIns", "雇用保険", 90).Money("Tax", "源泉所得税", 105)
            .Money("ResTax", "住民税", 95).Money("Deduction", "控除合計", 110).Money("Net", "差引支給額", 115);

        Current = null;
        if (payrollId is not int id)
        {
            StatusText = "";
            Summary = Rows.Count == 0 ? "給与計算がまだありません。「対象年月を作成」から始めます。" : "";
            return;
        }

        Current = TryGet(() => S.Payroll.Get(id));
        if (Current is null) return;

        foreach (var d in Current.Details)
        {
            var row = DetailGrid.Add(d.PayrollDetailId,
                d.EmployeeNo ?? "", d.EmployeeName ?? "", d.DeptName ?? "", d.WorkDays, d.OvertimeHours,
                d.TotalEarning, d.InsuranceBase, d.HealthInsurance, d.PensionInsurance,
                d.EmploymentInsurance, d.IncomeTax, d.ResidentTax, d.TotalDeduction, d.NetPay);
            row.Label = $"{d.EmployeeNo} {d.EmployeeName}";
            row.Href = SlipUrl(d.PayrollDetailId);
        }

        StatusText = $"{Current.PeriodText} : {Current.StatusName}"
            + (Current.JournalNo is null ? "" : $" / 仕訳 {Current.JournalNo}");

        Summary = $"支給計 {Current.TotalEarning:N0} 円 − 控除計 {Current.TotalDeduction:N0} 円 "
            + $"= 差引支給額 {Current.TotalNet:N0} 円 ({Current.EmployeeCount} 名)";
    }

    public string SelfUrl(int? payrollId) => payrollId is int id ? $"/Hr/Payroll?sel={id}" : "/Hr/Payroll";

    public string SlipUrl(int detailId) =>
        $"/Hr/PaySlip?detailId={detailId}&payrollId={Current?.PayrollId}&returnUrl={Uri.EscapeDataString(SelfUrl(Current?.PayrollId))}";

    /// <summary>CSV 出力 (いま出している社員ごとの計算結果)。</summary>
    public IActionResult OnGetCsv()
    {
        Load();
        if (DetailGrid.Rows.Count == 0)
        {
            FlashWarn = "出力する明細がありません。";
            return Redirect(SelfUrl(Current?.PayrollId));
        }

        var ym = Current?.PeriodYm ?? DateTime.Today.ToString("yyyyMM");
        var result = Csv(DetailGrid, $"給与_{ym}");
        if (result is FileContentResult f) f.FileDownloadName = $"給与_{ym}.csv";
        return result;
    }

    /*================================================================
     * 対象年月の作成
     *==============================================================*/

    /// <summary>[作成] : 作ったあと、続けて計算する (WinForms 版と同じ)。</summary>
    public IActionResult OnPostCreate()
    {
        int createdId = 0;
        try
        {
            var ym = $"{NewYear:0000}{NewMonth:00}";
            createdId = S.Payroll.Create(Me, ym, NewPayDate.Date, string.IsNullOrWhiteSpace(NewTitle) ? null : NewTitle.Trim());
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            Create = true;
            Load();
            return Page();
        }

        return Calculate(createdId);
    }

    /*================================================================
     * 操作
     *==============================================================*/

    /// <summary>[計算]</summary>
    public IActionResult OnPostCalculate(int payrollId) => Calculate(payrollId);

    private IActionResult Calculate(int payrollId)
    {
        var p = payrollId > 0 ? S.Payroll.Get(payrollId, withDetails: false) : null;
        if (p is null)
        {
            FlashWarn = "対象年月を選んでください。";
            return Redirect(SelfUrl(null));
        }
        if (p.IsFixed)
        {
            FlashWarn = "確定済みの給与は再計算できません。";
            return Redirect(SelfUrl(payrollId));
        }

        if (TryRun(() => S.Payroll.Calculate(Me, payrollId)))
            FlashInfo = "計算しました。勤務日数と時間外時間を入れる場合は「勤怠を入力」から直して、もう一度計算してください。";
        return Redirect(SelfUrl(payrollId));
    }

    /// <summary>[確定して仕訳]</summary>
    public IActionResult OnPostFix(int payrollId)
    {
        var p = payrollId > 0 ? S.Payroll.Get(payrollId) : null;
        if (p is null)
        {
            FlashWarn = "対象年月を選んでください。";
            return Redirect(SelfUrl(null));
        }
        if (p.IsFixed)
        {
            FlashWarn = "この給与は既に確定しています。";
            return Redirect(SelfUrl(payrollId));
        }
        if (p.Details.Count == 0)
        {
            FlashWarn = "先に計算を実行してください。";
            return Redirect(SelfUrl(payrollId));
        }

        var journalId = 0;
        if (TryRun(() => journalId = S.Payroll.Fix(Me, payrollId)))
            FlashInfo = $"確定しました。給与仕訳 (仕訳ID {journalId}) を起票しています。";
        return Redirect(SelfUrl(payrollId));
    }

    /// <summary>[削除]</summary>
    public IActionResult OnPostDelete(int payrollId)
    {
        if (payrollId <= 0)
        {
            FlashWarn = "削除する対象年月を選んでください。";
            return Redirect(SelfUrl(null));
        }
        if (TryRun(() => S.Payroll.Delete(Me, payrollId))) return Redirect(SelfUrl(null));
        return Redirect(SelfUrl(payrollId));
    }
}
