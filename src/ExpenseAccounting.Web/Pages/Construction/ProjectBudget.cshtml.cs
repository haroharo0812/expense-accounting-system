using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Construction;

/// <summary>
/// 実行予算 (WinForms 版 ProjectBudgetForm)。版を選んで内容を編集し、確定すると有効な版になる。
/// 原価区分ごとの小計と、請負金額に対する見込み利益をその場で表示する。
///
/// 版の切り替えは URL (budgetId) で行う。「新しい版を作る」は new=1 で、直前の版の内容を
/// 引き継いだ未保存の版 (ProjectBudgetService.CreateNextVersion) を出す。
/// </summary>
[Feature(Codes.Features.ConstProject)]
public sealed class ProjectBudgetModel : KikanPageModel
{
    public sealed class LineInput
    {
        public string? CostCategory { get; set; }
        public string? ItemName { get; set; }
        public string? Spec { get; set; }
        public string? Quantity { get; set; }
        public string? UnitName { get; set; }
        public string? UnitPrice { get; set; }
        public string? Remarks { get; set; }

        public decimal Amount => Math.Round(ParseDecimal(Quantity) * ParseDecimal(UnitPrice), 0, MidpointRounding.AwayFromZero);
    }

    [BindProperty(SupportsGet = true)] public int ProjectId { get; set; }
    [BindProperty(SupportsGet = true)] public int? BudgetId { get; set; }
    [BindProperty(SupportsGet = true)] public bool New { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public int Version { get; set; }
    [BindProperty] public string? RowVer { get; set; }
    [BindProperty] public string? BudgetTitle { get; set; }
    [BindProperty] public DateTime BudgetDate { get; set; } = DateTime.Today;
    [BindProperty] public string? Remarks { get; set; }
    [BindProperty] public List<LineInput> Lines { get; set; } = new();
    [BindProperty] public bool WarningsConfirmed { get; set; }

    public Project? Project { get; private set; }
    public List<ProjectBudget> All { get; private set; } = new();
    public ProjectBudget Budget { get; private set; } = new();

    /// <summary>状態の表示 (有効 / 確定 / 作成中 / 新しい版 (未保存))。</summary>
    public string StatusText { get; private set; } = "";
    public string StatusCss { get; private set; } = "";
    public bool Editable => !Budget.IsFixed;

    public List<ValidationIssue>? PendingWarnings { get; private set; }

    public static readonly string[] Categories = { Codes.CostMaterial, Codes.CostLabor, Codes.CostSubcon, Codes.CostExpense };

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Construction/Projects" : ReturnUrl;

    public IActionResult OnGet()
    {
        if (!LoadProject()) return Redirect(Back);

        if (All.Count == 0 || New)
        {
            NewVersion();
        }
        else
        {
            var id = BudgetId is { } b && All.Any(x => x.BudgetId == b)
                ? b
                : (All.FirstOrDefault(x => x.IsCurrent) ?? All[0]).BudgetId;

            var budget = TryGet(() => S.ProjectBudget.GetBudget(id));
            if (budget is null) return Redirect(Back);
            Budget = budget;
            BudgetId = budget.BudgetId;
            SetStatus();
        }

        FromModel(Budget);
        return Page();
    }

    private bool LoadProject()
    {
        Project = TryGet(() => S.Projects.Get(ProjectId, withJv: false));
        if (Project is null)
        {
            FlashWarn ??= "工事が見つかりません。";
            return false;
        }
        All = S.ProjectBudget.ListBudgets(ProjectId);
        return true;
    }

    private void NewVersion()
    {
        Budget = S.ProjectBudget.CreateNextVersion(ProjectId);
        BudgetId = null;
        StatusText = "新しい版 (未保存)";
        StatusCss = "text-warning";
    }

    private void SetStatus()
    {
        StatusText = Budget.IsCurrent ? "有効" : Budget.StatusName;
        StatusCss = Budget.IsCurrent ? "text-accent" : Budget.IsFixed ? "text-primary" : "text-warning";
    }

    private void FromModel(ProjectBudget b)
    {
        Version = b.Version;
        RowVer = b.RowVer is null ? null : Convert.ToBase64String(b.RowVer);
        BudgetTitle = b.Title;
        BudgetDate = b.BudgetDate;
        Remarks = b.Remarks ?? "";
        Lines = b.Lines.Select(l => new LineInput
        {
            CostCategory = l.CostCategory,
            ItemName = l.ItemName,
            Spec = l.Spec ?? "",
            Quantity = l.Quantity.ToString("0.####"),
            UnitName = l.UnitName ?? "",
            UnitPrice = l.UnitPrice.ToString("0.##"),
            Remarks = l.Remarks ?? "",
        }).ToList();
    }

    /// <summary>版の一覧の表示 (WinForms 版の版コンボと同じ文言)。</summary>
    public static string VersionText(ProjectBudget b) =>
        $"第{b.Version}版 {b.Title}" + (b.IsCurrent ? " (有効)" : b.IsFixed ? " (確定)" : " (作成中)");

    /*================================================================
     * 操作
     *==============================================================*/

    public IActionResult OnPostSave()
    {
        if (!LoadProject()) return Redirect(Back);

        if (BudgetId is { } id && id > 0)
        {
            var current = TryGet(() => S.ProjectBudget.GetBudget(id));
            if (current is null) return Redirect(Back);
            Budget = current;
            SetStatus();

            if (Budget.IsFixed)
            {
                ViewData["Error"] = "確定した版は編集できません。「新しい版を作る」を押してください。";
                FromModel(Budget);
                ModelState.Clear();
                return Page();
            }
            Budget.RowVer = string.IsNullOrEmpty(RowVer) ? null : Convert.FromBase64String(RowVer);
        }
        else
        {
            NewVersion();
        }

        Budget.ProjectId = ProjectId;
        Budget.Title = BudgetTitle?.Trim() ?? "";
        Budget.BudgetDate = BudgetDate.Date;
        Budget.Remarks = string.IsNullOrWhiteSpace(Remarks) ? null : Remarks.Trim();

        Budget.Lines.Clear();
        foreach (var r in Lines)
        {
            var item = r.ItemName?.Trim();
            if (string.IsNullOrWhiteSpace(item)) continue;

            Budget.Lines.Add(new ProjectBudgetLine
            {
                CostCategory = Categories.Contains(r.CostCategory) ? r.CostCategory! : Codes.CostMaterial,
                ItemName = item,
                Spec = Blank(r.Spec),
                Quantity = ParseDecimal(r.Quantity) is var q && q > 0 ? q : 1m,
                UnitName = Blank(r.UnitName),
                UnitPrice = ParseDecimal(r.UnitPrice),
                Remarks = Blank(r.Remarks),
            });
        }

        try
        {
            var issues = S.ProjectBudget.ValidateBudget(Budget);
            if (issues.Any(i => i.IsError))
            {
                ViewData["Error"] = string.Join("\n",
                    issues.Where(i => i.IsError).Select(i => $"[{i.Target}] {i.Message}"));
                return Page();
            }

            var warnings = issues.Where(i => !i.IsError).ToList();
            if (warnings.Count > 0 && !WarningsConfirmed)
            {
                PendingWarnings = warnings;
                return Page();
            }

            S.ProjectBudget.SaveBudget(Me, Budget);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        FlashInfo = "保存しました。";
        return RedirectToVersions();
    }

    /// <summary>確定して有効化。</summary>
    public IActionResult OnPostFix()
    {
        if (BudgetId is not { } id || id == 0)
        {
            FlashWarn = "先に保存してください。";
            return ReturnToSelf();
        }

        TryRun(() => S.ProjectBudget.FixBudget(Me, id));
        return RedirectToVersions();
    }

    public IActionResult OnPostDelete()
    {
        if (BudgetId is not { } id || id == 0)
        {
            FlashWarn = "保存されていない版です。";
            return ReturnToSelf();
        }

        TryRun(() => S.ProjectBudget.DeleteBudget(Me, id));
        return RedirectToVersions();
    }

    /// <summary>版を読み直す (WinForms 版 ReloadVersions と同じく、有効な版か最新の版を出す)。</summary>
    private IActionResult RedirectToVersions() =>
        Redirect($"/Construction/ProjectBudget?projectId={ProjectId}&returnUrl={Uri.EscapeDataString(Back)}");

    /*================================================================
     * 表示用 (WinForms 版 UpdateTotals と同じ式)
     *==============================================================*/

    public string TotalsText
    {
        get
        {
            var byCategory = new Dictionary<string, decimal>();
            decimal total = 0m;
            foreach (var l in Lines)
            {
                var cat = Categories.Contains(l.CostCategory) ? l.CostCategory! : Codes.CostMaterial;
                byCategory[cat] = byCategory.GetValueOrDefault(cat) + l.Amount;
                total += l.Amount;
            }

            var parts = Categories.Where(byCategory.ContainsKey)
                .Select(c => $"{Codes.CostCategoryName(c)} {byCategory[c]:N0}");
            return $"予算合計 {total:N0} 円 (税込)   " + string.Join(" / ", parts);
        }
    }

    public (string Text, bool Bad) ProfitText
    {
        get
        {
            var total = Lines.Sum(l => l.Amount);
            var contract = Project?.ContractAmount ?? 0m;
            var profit = contract - total;
            var rate = contract == 0m ? 0m : Math.Round(profit * 100m / contract, 1, MidpointRounding.AwayFromZero);

            return contract == 0m
                ? ("請負金額が未登録のため、見込み利益は計算できません。", false)
                : ($"請負金額 {contract:N0} 円 − 予算 {total:N0} 円 = 見込み利益 {profit:N0} 円 ({rate:0.#}%)", profit < 0);
        }
    }

    public static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
