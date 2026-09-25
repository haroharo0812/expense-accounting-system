using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Construction;

/// <summary>
/// 出来高査定 (WinForms 版 ProjectProgressView)。月ごとに累計の進捗率と出来高金額を確定する。
/// 工事進行基準の工事は、確定した進捗率をもとに当期の収益と原価を計上する。
///
/// 査定の入力ダイアログ (ProgressEditForm) は別ページ /Construction/ProgressEdit にした。
/// 「収益を計上」は計上額を計算してから確認を出す必要があるため、選んだ査定を URL (Revenue) で受け取り、
/// WinForms 版と同じ確認文を画面の上に出してから実行する。
/// </summary>
[Feature(Codes.Features.ConstProgress)]
public sealed class ProgressModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int? ProjectId { get; set; }
    [BindProperty(SupportsGet = true)] public string? Period { get; set; }

    /// <summary>収益計上の確認を出している査定。</summary>
    [BindProperty(SupportsGet = true)] public int? Revenue { get; set; }

    public GridModel Grid { get; } = new();
    public GridModel RevenueGrid { get; } = new("revenue") { Selectable = false };
    public List<Project> Projects { get; private set; } = new();
    public List<ProjectProgress> Rows { get; private set; } = new();
    public List<ProjectRevenue> Revenues { get; private set; } = new();

    /// <summary>行ごとの確認文 (確定・削除)。画面の JS が選んだ行に合わせて出す。</summary>
    public Dictionary<string, Dictionary<string, string>> ConfirmMap { get; } = new();

    /* 収益計上の確認 */
    public ProjectProgress? RevenueRow { get; private set; }
    public string? RevenueText { get; private set; }

    public string SummaryText { get; private set; } = "";

    public IActionResult OnGet()
    {
        Load();
        if (Revenue is { } id) return PrepareRevenue(id);
        return Page();
    }

    private void Load()
    {
        if (string.IsNullOrEmpty(Period)) Period = DateTime.Today.ToString("yyyyMM");

        Projects = S.Projects.Search(new ProjectFilter { ActiveOnly = true });
        if (ProjectId is { } pid && Projects.All(p => p.ProjectId != pid)) ProjectId = null;

        Rows = S.ProjectBudget.ListProgress(ProjectId, null);

        Grid.Col("Period", "対象年月", 96).Col("Project", "工事", 300).Col("Date", "査定日", 96)
            .Col("Rate", "出来高率", 84, rightAlign: true).Money("Cumulative", "累計出来高 (税抜)", 136)
            .Money("Monthly", "当月出来高", 124).Col("AssessedBy", "査定者", 110).Col("Status", "状態", 72)
            .Col("Remarks", "備考", 200);

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var g in Rows)
        {
            var row = Grid.Add(g.ProgressId,
                g.PeriodText, $"{g.ProjectCode} {g.ProjectName}", g.AssessmentDate.ToString("yyyy/MM/dd"),
                $"{g.ProgressRate:0.##}%", g.AssessedAmount, g.MonthlyAmount,
                g.AssessedByName ?? "", g.StatusName, g.Remarks ?? "");
            row.Label = g.PeriodText;
            row.Href = $"/Construction/ProgressEdit?id={g.ProgressId}&returnUrl={back}";
            row.Css("Status", g.IsFixed ? "text-accent" : "text-warning");

            ConfirmMap[g.ProgressId.ToString()] = new()
            {
                ["fix"] = g.IsFixed ? "" :
                    $"{g.PeriodText} の出来高 {g.ProgressRate:0.##}% ({g.AssessedAmount:N0} 円) を確定します。\n確定後は編集できません。よろしいですか?",
                ["delete"] = $"{g.PeriodText} の査定を削除します。よろしいですか?",
            };
        }

        Revenues = S.ProjectBudget.ListRevenue(ProjectId, null);

        RevenueGrid.Col("Period", "年度・期", 110).Col("Project", "工事", 300).Col("Rate", "進捗率", 84, rightAlign: true)
            .Money("Revenue", "計上収益", 130).Money("Cost", "計上原価", 130).Money("Profit", "利益", 120)
            .Col("Journal", "仕訳", 130).Col("Status", "状態", 80);

        foreach (var r in Revenues)
        {
            var row = RevenueGrid.Add(r.ProjectRevenueId,
                $"{r.FiscalYear}年度 第{r.PeriodNo}期", $"{r.ProjectCode} {r.ProjectName}",
                $"{r.RecognizedRate:0.##}%", r.RevenueAmount, r.CostAmount, r.GrossProfit,
                r.JournalNo ?? "", r.StatusName);
            if (r.GrossProfit < 0) row.Css("Profit", "text-danger");
        }

        var fixedCount = Rows.Count(r => r.IsFixed);
        SummaryText = $"査定 {Rows.Count} 件 (確定 {fixedCount})   "
            + $"収益計上 {Revenues.Count} 件 / {Revenues.Sum(r => r.RevenueAmount):N0} 円";
    }

    public string FilterUrl => $"/Construction/Progress?ProjectId={ProjectId}&Period={Uri.EscapeDataString(Period ?? "")}";

    /*================================================================
     * 査定を作成 (工事と対象年月を確かめてから入力画面へ)
     *==============================================================*/

    public IActionResult OnGetNew()
    {
        Load();

        var project = Projects.FirstOrDefault(p => p.ProjectId == ProjectId);
        if (project is null)
        {
            FlashWarn = "対象の工事を選んでください。";
            return Redirect(FilterUrl);
        }

        var period = Period?.Trim() ?? "";
        if (period.Length != 6 || !int.TryParse(period, out _))
        {
            FlashWarn = "対象年月を yyyyMM の形式で入力してください。";
            return Redirect(FilterUrl);
        }

        return Redirect($"/Construction/ProgressEdit?projectId={project.ProjectId}&period={period}&returnUrl={Uri.EscapeDataString(FilterUrl)}");
    }

    /*================================================================
     * 収益を計上 (工事進行基準)
     *==============================================================*/

    private IActionResult PrepareRevenue(int id)
    {
        var row = Rows.FirstOrDefault(r => r.ProgressId == id) ?? S.ProjectBudget.GetProgress(id);
        if (row is null)
        {
            FlashWarn = "対象の査定を選択してください。";
            return Redirect(FilterUrl);
        }

        if (!row.IsFixed)
        {
            FlashWarn = "確定した査定からのみ収益を計上できます。";
            return Redirect(FilterUrl);
        }

        try
        {
            var project = S.Projects.Get(row.ProjectId, withJv: false);
            if (project is null)
            {
                FlashWarn = "工事が見つかりません。";
                return Redirect(FilterUrl);
            }

            if (!project.IsPercentage)
            {
                FlashWarn = "この工事は工事完成基準です。完成時に完成工事振替を行ってください。";
                return Redirect(FilterUrl);
            }

            var period = S.Master.FindPeriodByDate(row.AssessmentDate);
            if (period is null)
            {
                FlashWarn = "査定日を含む会計期間が登録されていません。";
                return Redirect(FilterUrl);
            }

            var revenue = S.ProjectBudget.CalculateRevenue(
                row.ProjectId, period.FiscalYear, period.PeriodNo, row.ProgressRate);

            RevenueRow = row;
            RevenueText = $"{project.ProjectCode} {project.ProjectName}\n"
                + $"{period.FiscalYear}年度 第{period.PeriodNo}期 / 進捗 {row.ProgressRate:0.##}%\n\n"
                + $"　計上収益 : {revenue.RevenueAmount:N0} 円\n"
                + $"　計上原価 : {revenue.CostAmount:N0} 円\n"
                + $"　利益     : {revenue.RevenueAmount - revenue.CostAmount:N0} 円\n\n"
                + "この内容で仕訳を起票して転記します。よろしいですか?";
        }
        catch (Exception ex)
        {
            FlashError = Describe(ex);
            return Redirect(FilterUrl);
        }

        Grid.SelectedKey = row.ProgressId.ToString();
        return Page();
    }

    /// <summary>収益と原価を計上する (確認のあと。計上額は同じ計算をやり直す)。</summary>
    public IActionResult OnPostRevenue(int id)
    {
        var ok = TryRun(() =>
        {
            var row = S.ProjectBudget.GetProgress(id)
                ?? throw new BusinessException("対象の査定を選択してください。");
            if (!row.IsFixed) throw new BusinessException("確定した査定からのみ収益を計上できます。");

            var period = S.Master.FindPeriodByDate(row.AssessmentDate)
                ?? throw new BusinessException("査定日を含む会計期間が登録されていません。");

            var revenue = S.ProjectBudget.CalculateRevenue(
                row.ProjectId, period.FiscalYear, period.PeriodNo, row.ProgressRate);

            S.ProjectBudget.PostRevenue(Me, revenue, row.AssessmentDate, postJournal: true);
        });
        if (ok) FlashInfo = "収益と原価を計上しました。";
        return Redirect(FilterUrl);
    }

    /*================================================================
     * 確定・削除
     *==============================================================*/

    public IActionResult OnPostFix(int id)
    {
        var row = S.ProjectBudget.GetProgress(id);
        if (row is null)
        {
            FlashWarn = "対象の査定を選択してください。";
            return Redirect(FilterUrl);
        }
        if (row.IsFixed)
        {
            FlashWarn = "この査定は既に確定しています。";
            return Redirect(FilterUrl);
        }

        TryRun(() => S.ProjectBudget.FixProgress(Me, id));
        return Redirect(FilterUrl);
    }

    public IActionResult OnPostDelete(int id)
    {
        TryRun(() => S.ProjectBudget.DeleteProgress(Me, id));
        return Redirect(FilterUrl);
    }
}
