using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Construction;

/// <summary>
/// 工事原価管理 (WinForms 版 ProjectCostView)。実行予算と実際原価を対比し、共通費の配賦もここから実行する。
///
/// 「配賦を試算」「配賦を実行」は、配賦基準と対象年月を URL で受け取って計算する (Mode = preview / execute)。
/// 実行は WinForms 版と同じく、計算結果を見せて確認してから仕訳を起票・転記する。
/// </summary>
[Feature(Codes.Features.ConstCost)]
public sealed class CostModel : KikanPageModel
{
    /// <summary>0=すべて 1=施工中 2=受注 3=完成 4=精算済 (WinForms 版と同じ並び。既定は施工中)。</summary>
    [BindProperty(SupportsGet = true)] public int Status { get; set; } = 1;
    [BindProperty(SupportsGet = true)] public string? Rule { get; set; }
    [BindProperty(SupportsGet = true)] public string? Period { get; set; }

    /// <summary>preview = 配賦の試算 / execute = 配賦の実行 (確認) / 空 = 配賦履歴。</summary>
    [BindProperty(SupportsGet = true)] public string? Mode { get; set; }

    public static readonly string[] StatusItems = { "すべて", "施工中", "受注", "完成", "精算済" };

    public GridModel Grid { get; } = new();
    public GridModel AllocGrid { get; } = new("alloc") { SelectName = "allocationId" };
    public List<ProjectCostRow> Rows { get; private set; } = new();
    public List<AllocationRule> Rules { get; private set; } = new();
    public List<Allocation> Allocations { get; private set; } = new();

    /// <summary>配賦の取消の確認文 (配賦 ID ごと)。取消済みは空。</summary>
    public Dictionary<string, Dictionary<string, string>> ConfirmMap { get; } = new();

    public string SummaryText { get; private set; } = "";
    public string NoteText { get; private set; } = "";
    public string NoteCss { get; private set; } = "text-sub";

    /* 配賦の実行の確認 */
    public string? ExecuteText { get; private set; }

    private string? SelectedStatus => Status switch
    {
        1 => Codes.PjActive,
        2 => Codes.PjOrdered,
        3 => Codes.PjDone,
        4 => Codes.PjClosed,
        _ => null,
    };

    public IActionResult OnGet()
    {
        Load();

        switch (Mode)
        {
            case "preview":
                PreviewAllocation();
                break;
            case "execute":
                return PrepareExecute();
        }

        return Page();
    }

    private void Load()
    {
        if (string.IsNullOrEmpty(Period)) Period = DateTime.Today.ToString("yyyyMM");

        Rules = S.Allocation.ListRules();
        if (string.IsNullOrEmpty(Rule)) Rule = Rules.FirstOrDefault()?.RuleCode;

        Rows = S.Projects.ListCost(new ProjectFilter { Status = SelectedStatus });

        Grid.Col("Code", "工事番号", 110).Col("Name", "工事名", 240).Col("Partner", "発注者", 150)
            .Money("Contract", "請負金額", 126).Money("Budget", "実行予算 (税抜)", 130).Money("Actual", "実際原価 (税抜)", 130)
            .Col("CostRate", "消化率", 74, rightAlign: true).Money("Remaining", "予算残", 120)
            .Col("Progress", "出来高", 74, rightAlign: true).Col("Hours", "工数", 78, rightAlign: true)
            .Col("Status", "状態", 70);

        foreach (var r in Rows)
        {
            var row = Grid.Add(r.ProjectId,
                r.ProjectCode, r.ProjectName, r.PartnerName, r.ContractAmount,
                r.BudgetAmount, r.ActualCost, $"{r.CostRate:0.#}%", r.BudgetRemaining,
                $"{r.ProgressRate:0.#}%", $"{r.LaborHours:0.#}h", r.StatusName);
            row.Label = $"{r.ProjectCode} {r.ProjectName}";

            if (r.IsOverBudget)
            {
                row.Css("Remaining", "text-danger");
                row.Css("CostRate", "text-danger");
            }
            else if (r.CostRate >= 80m)
            {
                row.Css("CostRate", "text-warning");
            }
        }

        AllocGrid.Col("Period", "対象年月", 96).Col("Rule", "配賦基準", 180).Col("Project", "工事", 280)
            .Col("Basis", "基準値", 110, rightAlign: true).Col("Ratio", "比率", 80, rightAlign: true)
            .Money("Amount", "配賦額", 120).Col("Journal", "仕訳", 130).Col("Status", "状態", 80);

        ShowHistory();

        var over = Rows.Count(r => r.IsOverBudget);
        SummaryText = $"{Rows.Count} 件   実行予算 {Rows.Sum(r => r.BudgetAmount):N0} 円 / "
            + $"実際原価 {Rows.Sum(r => r.ActualCost):N0} 円";
        NoteText = over > 0
            ? $"予算を超過している工事が {over} 件あります。"
            : "実際原価は、工事に紐づけた仕訳のうち原価科目 (未成工事支出金・完成工事原価) の金額です。";
        NoteCss = over > 0 ? "text-danger" : "text-sub";
    }

    /// <summary>配賦の内訳・履歴。</summary>
    private void ShowHistory()
    {
        Allocations = S.Allocation.ListHistory(null);

        AllocGrid.Rows.Clear();
        foreach (var a in Allocations)
        {
            ConfirmMap[a.AllocationId.ToString()] = new()
            {
                ["cancel"] = a.Status == Codes.AllocCanceled ? "" :
                    $"{a.RuleName} ({a.PeriodText}) の配賦を取り消します。\n赤伝を起票して打ち消します。よろしいですか?",
            };

            foreach (var line in S.Allocation.ListLines(a.AllocationId))
            {
                var row = AllocGrid.Add(a.AllocationId,
                    a.PeriodText, a.RuleName ?? a.RuleCode, $"{line.ProjectCode} {line.ProjectName}",
                    line.BasisValue.ToString("N0"), $"{line.RatioPercent:0.##}%", line.Amount,
                    a.JournalNo ?? "", a.StatusName);
                row.Label = $"{a.RuleName} ({a.PeriodText})";
                if (a.Status == Codes.AllocCanceled) row.RowClass = "muted";
            }
        }
    }

    public string FilterUrl =>
        $"/Construction/Cost?Status={Status}&Rule={Uri.EscapeDataString(Rule ?? "")}&Period={Uri.EscapeDataString(Period ?? "")}";

    /*================================================================
     * 配賦
     *==============================================================*/

    private AllocationRule? SelectedRule => Rules.FirstOrDefault(r => r.RuleCode == Rule);

    private void PreviewAllocation()
    {
        if (SelectedRule is not { } rule)
        {
            ViewData["Error"] = "配賦基準を選んでください。";
            return;
        }

        try
        {
            var allocation = S.Allocation.Calculate(rule.RuleCode, Period?.Trim() ?? "");

            AllocGrid.Rows.Clear();
            AllocGrid.Selectable = false;
            foreach (var line in allocation.Lines)
            {
                AllocGrid.Add(null,
                    allocation.PeriodText, rule.RuleName, $"{line.ProjectCode} {line.ProjectName}",
                    line.BasisValue.ToString("N0"), $"{line.RatioPercent:0.##}%", line.Amount,
                    "", "試算");
            }

            SummaryText = $"配賦の試算 : {rule.RuleName} ({allocation.PeriodText})   "
                + $"配賦元 {allocation.SourceAmount:N0} 円 → {allocation.Lines.Count} 件";
            NoteText = allocation.SourceAmount <= 0m
                ? $"配賦元の {rule.SourceAccountName} に、この月の発生額がありません。"
                : $"基準 : {rule.BasisName} / 配賦先 : {rule.TargetAccountName}";
            NoteCss = allocation.SourceAmount <= 0m ? "text-warning" : "text-sub";
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
        }
    }

    private IActionResult PrepareExecute()
    {
        if (SelectedRule is not { } rule)
        {
            FlashWarn = "配賦基準を選んでください。";
            return Redirect(FilterUrl);
        }

        try
        {
            var allocation = S.Allocation.Calculate(rule.RuleCode, Period?.Trim() ?? "");

            if (allocation.SourceAmount <= 0m)
            {
                FlashWarn = $"配賦元の {rule.SourceAccountName} に、この月の発生額がありません。";
                return Redirect(FilterUrl);
            }

            if (allocation.Lines.Count == 0)
            {
                FlashWarn = "配賦先の工事がありません。";
                return Redirect(FilterUrl);
            }

            var detail = string.Join("\n", allocation.Lines
                .OrderByDescending(l => l.Amount)
                .Take(8)
                .Select(l => $"　{l.ProjectCode} : {l.Amount:N0} 円 ({l.RatioPercent:0.##}%)"));

            ExecuteText = $"{rule.RuleName} ({allocation.PeriodText})\n"
                + $"配賦元 {rule.SourceAccountName} : {allocation.SourceAmount:N0} 円\n\n" + detail
                + (allocation.Lines.Count > 8 ? "\n" + $"　ほか {allocation.Lines.Count - 8} 件" : "")
                + "\n\nこの内容で仕訳を起票して転記します。よろしいですか?";
        }
        catch (Exception ex)
        {
            FlashError = Describe(ex);
            return Redirect(FilterUrl);
        }

        return Page();
    }

    /// <summary>配賦を実行する (確認のあと。配賦額は同じ計算をやり直す)。</summary>
    public IActionResult OnPostExecute()
    {
        Rules = S.Allocation.ListRules();
        if (SelectedRule is not { } rule)
        {
            FlashWarn = "配賦基準を選んでください。";
            return Redirect(FilterUrl);
        }

        var ok = TryRun(() =>
        {
            var allocation = S.Allocation.Calculate(rule.RuleCode, Period?.Trim() ?? "");

            if (allocation.SourceAmount <= 0m)
                throw new BusinessException($"配賦元の {rule.SourceAccountName} に、この月の発生額がありません。");
            if (allocation.Lines.Count == 0)
                throw new BusinessException("配賦先の工事がありません。");

            var date = new DateTime(
                int.Parse(allocation.PeriodYm[..4]), int.Parse(allocation.PeriodYm[4..]), 1)
                .AddMonths(1).AddDays(-1);

            S.Allocation.Execute(Me, allocation, date, postJournal: true);
        });
        if (ok) FlashInfo = "配賦を実行しました。";
        return Redirect(FilterUrl);
    }

    /// <summary>配賦を取消 (赤伝で打ち消す)。</summary>
    public IActionResult OnPostCancel(int allocationId)
    {
        var allocation = S.Allocation.ListHistory(null).FirstOrDefault(a => a.AllocationId == allocationId);
        if (allocation is null) return Redirect(FilterUrl);

        if (allocation.Status == Codes.AllocCanceled)
        {
            FlashWarn = "この配賦は既に取り消されています。";
            return Redirect(FilterUrl);
        }

        TryRun(() => S.Allocation.Cancel(Me, allocationId, "画面から取消"));
        return Redirect(FilterUrl);
    }

    public IActionResult OnGetCsv()
    {
        Load();
        if (Grid.Rows.Count == 0)
        {
            FlashWarn = "出力する明細がありません。";
            return Redirect(FilterUrl);
        }
        return Csv(Grid, "工事原価");
    }
}
