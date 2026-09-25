using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Bi;

/// <summary>
/// 予算入力 (WinForms 版 BudgetView)。左に年度・部門ごとの予算、右に勘定科目 × 12 か月の明細を出す。
/// 確定すると編集できなくなり、予実対比の基準になる。
///
/// WinForms 版は左の表で行を選ぶと右の明細が切り替わった。Web 版は行を選ぶと
/// その予算を <see cref="Id"/> に入れて開き直す (同じ年度のまま)。
/// 「複製して作成」のダイアログ (BudgetCopyForm) は、同じ画面の中の入力欄 (<see cref="Copy"/>=true) に置き換えた。
/// </summary>
[Feature(Codes.Features.BiBudget)]
public sealed class BudgetsModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int? Year { get; set; }

    /// <summary>選んでいる予算。無ければ一覧の先頭 (WinForms 版の CurrentRow と同じ)。</summary>
    [BindProperty(SupportsGet = true)] public int? Id { get; set; }

    /// <summary>複製の入力欄を開くか (WinForms 版の BudgetCopyForm)。</summary>
    [BindProperty(SupportsGet = true)] public bool Copy { get; set; }

    public List<int> Years { get; private set; } = new();
    public List<Budget> Rows { get; private set; } = new();
    public Budget? Current { get; private set; }

    public GridModel Budgets { get; } = new("budgets");
    public GridModel Lines { get; } = new("lines") { Selectable = false };

    public string StatusText { get; private set; } = "";
    public string SummaryText { get; private set; } = "";

    public void OnGet() => Load();

    private void Load()
    {
        Years = S.Master.ListFiscalYears().Select(f => f.Year).OrderByDescending(y => y).ToList();
        if (Years.Count == 0) Years.Add(DateTime.Today.Year);
        if (Year is null || !Years.Contains(Year.Value)) Year = Years[0];

        Rows = S.Budgets.ListBudgets(Year.Value);

        // 収益・費用の内訳を出すため明細まで読む (年度あたり数件なので負荷にならない)
        for (var i = 0; i < Rows.Count; i++)
            Rows[i] = S.Budgets.Get(Rows[i].BudgetId) ?? Rows[i];

        Budgets.Col("Year", "年度", 60, rightAlign: true, format: "0").Col("Dept", "部門", 110)
               .Money("Revenue", "収益", 110).Money("Expense", "費用", 110).Col("Status", "状態", 70);

        foreach (var b in Rows)
        {
            var row = Budgets.Add(b.BudgetId, b.FiscalYear, b.DeptName ?? b.DeptCode, b.RevenueTotal, b.ExpenseTotal, b.StatusName);
            row.Label = b.Title;
            if (b.IsFixed) row.RowClass = "text-accent";
        }

        Current = Rows.FirstOrDefault(b => b.BudgetId == Id) ?? Rows.FirstOrDefault();
        Budgets.SelectedKey = Current?.BudgetId.ToString();
        LoadLines();
    }

    private void LoadLines()
    {
        Lines.Col("Account", "勘定科目", 150).Col("Behavior", "費用の性質", 90).Money("Total", "年間合計", 120);
        for (var i = 1; i <= 12; i++) Lines.Money($"M{i:00}", $"{i}月目", 95);
        Lines.Col("Remarks", "備考", 200);

        if (Current is null)
        {
            StatusText = "";
            SummaryText = Rows.Count == 0 ? "この年度の予算はまだありません。「予算を作成」から始めます。" : "";
            return;
        }

        foreach (var l in Current.Lines)
        {
            var values = new List<object?> { $"{l.AccountCode} {l.AccountName}", l.CostBehaviorName, l.TotalAmount };
            foreach (var m in l.Months) values.Add(m);
            values.Add(l.Remarks ?? "");

            var row = Lines.Add(null, values.ToArray());
            if (l.IsRevenue) row.RowClass = "text-primary";
        }

        StatusText = $"{Current.Title} : {Current.StatusName}";
        SummaryText = $"収益 {Current.RevenueTotal:N0} 円 − 費用 {Current.ExpenseTotal:N0} 円 "
            + $"= 予算利益 {Current.ProfitTotal:N0} 円 ({Current.Lines.Count} 科目)";
    }

    /// <summary>作成・編集は部門長・経理・役員・システム管理者だけ (WinForms 版と同じく開く前に止める)。</summary>
    public bool CanEdit => BudgetService.CanEdit(Me);

    public const string NoPermission = "予算の登録・変更は部門長・経理・役員・システム管理者だけが行えます。";

    /// <summary>複製の既定の年度 : 複製元の翌年度。無ければ一覧の先頭。</summary>
    public int? DefaultCopyYear =>
        Current is null ? null : Years.Contains(Current.FiscalYear + 1) ? Current.FiscalYear + 1 : Years.FirstOrDefault();

    /*================================================================
     * 操作
     *==============================================================*/

    /// <summary>確定。確定すると編集できなくなる。</summary>
    public IActionResult OnPostFix(int id)
    {
        if (TryRun(() => S.Budgets.Fix(Me, id))) FlashInfo = "予算を確定しました。";
        return ReturnToSelf(new { Id = id });
    }

    /// <summary>確定の解除 (理由必須)。</summary>
    public IActionResult OnPostUnfix(int id, string? comment)
    {
        if (string.IsNullOrWhiteSpace(comment)) return ReturnToSelf(new { Id = id });
        if (TryRun(() => S.Budgets.Unfix(Me, id, comment.Trim()))) FlashInfo = "予算の確定を解除しました。";
        return ReturnToSelf(new { Id = id });
    }

    public IActionResult OnPostDelete(int id)
    {
        if (TryRun(() => S.Budgets.Delete(Me, id))) FlashInfo = "予算を削除しました。";
        return ReturnToSelf(new { Id = "" });
    }

    /// <summary>既存の予算から年度を変えて複製する (WinForms 版 BudgetCopyForm)。</summary>
    public IActionResult OnPostCopy(int sourceId, int? newYear, decimal rate)
    {
        if (newYear is null)
        {
            FlashWarn = "作成する年度を選んでください。";
            return ReturnToSelf(new { Id = sourceId, Copy = "true" });
        }

        if (rate < -90m || rate > 200m)
        {
            FlashWarn = "増減率は -90 〜 200 % の範囲で入力してください。";
            return ReturnToSelf(new { Id = sourceId, Copy = "true" });
        }

        var year = newYear.Value;
        var newId = 0;
        if (!TryRun(() => newId = S.Budgets.CopyFrom(Me, sourceId, year, Math.Round(rate, 1))))
            return ReturnToSelf(new { Id = sourceId, Copy = "true" });

        FlashInfo = "予算を複製しました。";

        // 複製先の年度に切り替えて見せる
        return ReturnToSelf(new { Year = year, Id = newId, Copy = "" });
    }

    public IActionResult OnGetCsv()
    {
        Load();
        if (Lines.Rows.Count == 0)
        {
            FlashWarn = "出力する明細がありません。";
            return ReturnToSelf();
        }
        return Csv(Lines, $"予算_{Current?.FiscalYear}_{Current?.DeptCode}");
    }
}
