using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Bi;

/// <summary>
/// 予算の登録・編集 (WinForms 版 BudgetEditForm)。勘定科目ごとに 12 か月分を横に並べて入力する。
/// 年額を入れて「12 か月へ均等割り」を押すと、各月へ配分する。
///
/// WinForms 版は表を直接編集し、セルを抜けるたびに行の合計を出し直した。
/// Web 版も表の中で直接入力し、合計は入力中に画面で出すほか、[再計算] と保存のときに
/// サーバーで出し直す (保存するのはサーバーで組み立て直した明細)。
/// 均等割りは行ごとのボタンにした (WinForms 版は選んだ行に対して 1 つのボタン)。
/// </summary>
/// <summary>明細 1 行を描く部分ビュー (_BudgetLine) に渡すもの。</summary>
public sealed record BudgetLineRow(BudgetEditModel Page, string Key, BudgetEditModel.LineInput Line);

[Feature(Codes.Features.BiBudget)]
public sealed class BudgetEditModel : KikanPageModel
{
    public sealed class LineInput
    {
        /// <summary>画面の行の識別 (行ごとのボタンがどの行か)。</summary>
        public string? Key { get; set; }
        public string? AccountCode { get; set; }
        public decimal?[] Months { get; set; } = new decimal?[12];
        public decimal? Total { get; set; }
        public string? Remarks { get; set; }
    }

    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public int FiscalYear { get; set; }
    [BindProperty] public string? DeptCode { get; set; }
    [BindProperty] public string? Title { get; set; }
    [BindProperty] public string? Remarks { get; set; }
    [BindProperty] public List<LineInput> Lines { get; set; } = new();
    [BindProperty] public bool WarningsConfirmed { get; set; }

    public Budget Budget { get; private set; } = new();
    public List<int> Years { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public List<Account> Accounts { get; private set; } = new();
    public List<ValidationIssue>? PendingWarnings { get; private set; }

    public string SummaryText { get; private set; } = "";

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Bi/Budgets" : ReturnUrl;

    public bool IsNew => Budget.BudgetId == 0;

    public static string Display(Account a) => $"{a.AccountCode} {a.AccountName}";

    private void LoadMasters()
    {
        Years = S.Master.ListFiscalYears().Select(f => f.Year).OrderByDescending(y => y).ToList();
        if (Years.Count == 0) Years.Add(DateTime.Today.Year);

        // C# 版の不具合を修正: 全社共通 (*) が選択肢に無く、全社共通の予算を開くと先頭の部門に変わり、
        // 保存するとその部門の予算になってしまっていた。全社共通も選べるようにする
        Departments = S.Master.ListDepartments(includeCommon: true);

        // 予算に載せるのは損益に出る科目だけ (資産・負債は予算の対象にしない)
        Accounts = S.Master.ListAccounts()
            .Where(a => a.StatementType == Codes.StPl && !a.IsControl && a.PlCategory != "SUMM")
            .ToList();
    }

    public IActionResult OnGet(int? year)
    {
        if (!BudgetService.CanEdit(Me))
        {
            FlashWarn = "予算の登録・変更は部門長・経理・役員・システム管理者だけが行えます。";
            return Redirect(Back);
        }

        LoadMasters();

        if (Id > 0)
        {
            var b = S.Budgets.Get(Id);
            if (b is null)
            {
                FlashError = "対象の予算が見つかりません。";
                return Redirect(Back);
            }
            Budget = b;
        }
        else
        {
            Budget = new Budget { FiscalYear = year ?? DateTime.Today.Year };
        }

        FromModel();
        return Page();
    }

    /// <summary>モデル → 入力欄 (WinForms 版 LoadBudget)。</summary>
    private void FromModel()
    {
        var b = Budget;
        FiscalYear = Years.Contains(b.FiscalYear) ? b.FiscalYear : Years[0];
        DeptCode = Departments.Any(d => d.DeptCode == b.DeptCode) ? b.DeptCode : Departments.FirstOrDefault()?.DeptCode;
        Title = b.Title;
        Remarks = b.Remarks ?? "";

        Lines = new List<LineInput>();
        foreach (var l in b.Lines)
        {
            if (Accounts.All(a => a.AccountCode != l.AccountCode)) continue;
            Lines.Add(new LineInput
            {
                AccountCode = l.AccountCode,
                Months = l.Months.Select(m => (decimal?)m).ToArray(),
                Total = l.TotalAmount,
                Remarks = l.Remarks ?? "",
            });
        }

        if (b.BudgetId == 0 && string.IsNullOrWhiteSpace(Title)) Title = AutoTitle();
        UpdateSummary();
    }

    /// <summary>新規のときの名称 (「2026年度 営業部予算」)。既存の名称は勝手に書き換えない。</summary>
    private string AutoTitle()
    {
        var dept = Departments.FirstOrDefault(d => d.DeptCode == DeptCode)?.DeptName ?? "";
        return $"{FiscalYear}年度 {dept}予算";
    }

    /*================================================================
     * 入力の補助
     *==============================================================*/

    /// <summary>行の合計を出し直す (WinForms 版 UpdateRowTotal)。</summary>
    public IActionResult OnPostRecalc()
    {
        if (!Prepare(out var r)) return r!;
        foreach (var l in Lines) l.Total = l.Months.Sum(m => m ?? 0m);
        Redisplay();
        return Page();
    }

    /// <summary>「年間合計」に入れた年額を 12 か月へ均等割りする (WinForms 版 SpreadEvenly)。</summary>
    public IActionResult OnPostSpread(string? row)
    {
        if (!Prepare(out var r)) return r!;

        var index = Lines.FindIndex(l => l.Key == row);
        if (index < 0)
        {
            ViewData["Error"] = "配分する行を選んでください。";
            Redisplay();
            return Page();
        }

        var input = Lines[index];
        var annual = input.Total ?? 0m;
        if (annual <= 0m)
        {
            ViewData["Error"] = "「年間合計」に年額を入れてから押してください。";
            Redisplay();
            return Page();
        }

        var line = new BudgetLine();
        line.SpreadEvenly(annual);
        input.Months = line.Months.Select(m => (decimal?)m).ToArray();
        input.Total = input.Months.Sum(m => m ?? 0m);

        Redisplay();
        return Page();
    }

    private void UpdateSummary()
    {
        decimal revenue = 0m, expense = 0m;
        foreach (var l in Lines)
        {
            var account = Accounts.FirstOrDefault(a => a.AccountCode == l.AccountCode);
            if (account is null) continue;

            var total = l.Total ?? 0m;
            if (account.AccountType == Codes.TypeRevenue) revenue += total;
            else expense += total;
        }

        SummaryText = $"収益 {revenue:N0} 円 − 費用 {expense:N0} 円 = 予算利益 {revenue - expense:N0} 円";
    }

    /// <summary>POST の値を出し直す (入力し直した値を優先させる)。</summary>
    private void Redisplay()
    {
        var lines = Lines;
        ModelState.Clear();
        Lines = lines;
        UpdateSummary();
    }

    /*================================================================
     * 保存
     *==============================================================*/

    public IActionResult OnPostSave()
    {
        if (!Prepare(out var r)) return r!;

        var b = Budget;
        b.FiscalYear = Years.Contains(FiscalYear) ? FiscalYear : DateTime.Today.Year;
        b.DeptCode = Departments.Any(d => d.DeptCode == DeptCode) ? DeptCode! : Codes.DeptCommon;
        b.Title = Title?.Trim() ?? "";
        b.Remarks = Remarks?.Trim() ?? "";
        b.Lines = ReadLines();

        foreach (var l in Lines) l.Total = l.Months.Sum(m => m ?? 0m);
        Redisplay();

        try
        {
            /* 警告は、内容を見せて確かめてから保存する (WinForms 版の確認ダイアログと同じ) */
            var warnings = S.Budgets.Validate(b).Where(i => !i.IsError).ToList();
            if (warnings.Count > 0 && !WarningsConfirmed)
            {
                PendingWarnings = warnings;
                return Page();
            }

            S.Budgets.Save(Me, b);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        FlashInfo = "予算を保存しました。";
        return Redirect(Back);
    }

    /// <summary>POST のたびに、元の予算とマスタを読み直す。</summary>
    private bool Prepare(out IActionResult? result)
    {
        result = null;
        if (!BudgetService.CanEdit(Me))
        {
            FlashWarn = "予算の登録・変更は部門長・経理・役員・システム管理者だけが行えます。";
            result = Redirect(Back);
            return false;
        }

        LoadMasters();

        if (Id > 0)
        {
            var b = S.Budgets.Get(Id);
            if (b is null)
            {
                FlashError = "対象の予算が見つかりません。";
                result = Redirect(Back);
                return false;
            }
            Budget = b;
        }
        else
        {
            Budget = new Budget();
        }

        Lines ??= new List<LineInput>();
        foreach (var l in Lines)
        {
            if (l.Months is null || l.Months.Length != 12)
            {
                var m = new decimal?[12];
                if (l.Months is not null) Array.Copy(l.Months, m, Math.Min(12, l.Months.Length));
                l.Months = m;
            }
        }
        return true;
    }

    /// <summary>画面の行 → 予算明細 (WinForms 版 ReadLines)。科目の無い行は読み飛ばす。</summary>
    private List<BudgetLine> ReadLines()
    {
        var list = new List<BudgetLine>();

        foreach (var row in Lines)
        {
            var account = Accounts.FirstOrDefault(a => a.AccountCode == row.AccountCode);
            if (account is null) continue;

            var line = new BudgetLine
            {
                BudgetId = Budget.BudgetId,
                AccountCode = account.AccountCode,
                AccountName = account.AccountName,
                AccountType = account.AccountType,
                CostBehavior = account.CostBehavior,
                Remarks = row.Remarks,
            };

            for (var i = 0; i < 12; i++) line.Months[i] = row.Months[i] ?? 0m;

            line.Recalculate();
            list.Add(line);
        }

        return list;
    }
}
