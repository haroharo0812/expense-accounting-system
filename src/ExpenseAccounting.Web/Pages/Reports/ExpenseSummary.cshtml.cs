using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Reports;

/// <summary>
/// 経費の費目別・部門別集計 (WinForms 版 ExpenseSummaryView)。
/// 申請日を基準に集計する。下書き・却下・取下げの申請は含まない。
/// </summary>
[Feature(Codes.Features.RepExpense)]
public sealed class ExpenseSummaryModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }

    public GridModel ByCategory { get; } = new("byCategory") { Selectable = false };
    public GridModel ByDept { get; } = new("byDept") { Selectable = false };

    public string Summary { get; private set; } = "";

    /// <summary>申請日の既定の始まり : 今年度の期首 (4/1)。</summary>
    public static DateTime DefaultFrom =>
        new DateTime(DateTime.Today.Year, 4, 1) > DateTime.Today
            ? new DateTime(DateTime.Today.Year - 1, 4, 1)
            : new DateTime(DateTime.Today.Year, 4, 1);

    /// <summary>[今月] ボタンの行き先。</summary>
    public static string ThisMonthUrl =>
        $"/Reports/ExpenseSummary?From={new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1):yyyy-MM-dd}&To={DateTime.Today:yyyy-MM-dd}";

    public void OnGet() => Build();

    private void Build()
    {
        From ??= DefaultFrom;
        To ??= DateTime.Today;

        var from = From.Value.Date;
        var to = To.Value.Date;

        ByCategory.Col("Code", "コード", 70).Col("Name", "費目", 180).Col("Count", "件数", 70, rightAlign: true)
            .Money("Amount", "金額 (税込)", 140).Col("Ratio", "構成比", 80, rightAlign: true).Col("Bar", "", 200);
        ByDept.Col("Code", "コード", 70).Col("Name", "部門", 140).Col("Count", "件数", 70, rightAlign: true)
            .Money("Amount", "金額 (税込)", 140).Col("Ratio", "構成比", 80, rightAlign: true);

        List<(string Code, string Name, decimal Amount, int Count)> byCat, byDept;
        try
        {
            byCat = S.Report.GetExpenseByCategory(from, to);
            byDept = S.Report.GetExpenseByDept(from, to);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return;
        }

        var total = byCat.Sum(c => c.Amount);

        foreach (var (code, name, amount, count) in byCat.OrderByDescending(c => c.Amount))
        {
            var ratio = total == 0 ? 0 : amount / total;
            ByCategory.Add(code, code, name, count, amount, $"{ratio:P1}", Bar(ratio));
        }

        if (byCat.Count > 0)
            ByCategory.Add(null, "", "合計", byCat.Sum(c => c.Count), total, "100.0%", "").RowClass = "total";

        var deptTotal = byDept.Sum(d => d.Amount);
        foreach (var (code, name, amount, count) in byDept.OrderByDescending(d => d.Amount))
        {
            var ratio = deptTotal == 0 ? 0 : amount / deptTotal;
            ByDept.Add(code, code, name, count, amount, $"{ratio:P1}");
        }

        if (byDept.Count > 0)
            ByDept.Add(null, "", "合計", byDept.Sum(d => d.Count), deptTotal, "100.0%").RowClass = "total";

        Summary = $"{from:yyyy/MM/dd} 〜 {to:yyyy/MM/dd}   合計 {total:N0} 円";
    }

    /// <summary>構成比を全角ブロックで簡易的に可視化する。</summary>
    private static string Bar(decimal ratio)
    {
        var n = (int)Math.Round(ratio * 20m, MidpointRounding.AwayFromZero);
        return new string('█', Math.Clamp(n, 0, 20));
    }

    public IActionResult OnGetCsv()
    {
        Build();
        if (ByCategory.Rows.Count == 0)
        {
            FlashError = "出力する内容がありません。";
            return ReturnToSelf();
        }
        return Csv(ByCategory, "経費集計_費目別");
    }
}
