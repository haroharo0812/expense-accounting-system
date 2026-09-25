using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Construction;

/// <summary>
/// 出来高査定の入力 (WinForms 版 ProgressEditForm)。
/// id があれば既存の査定を、無ければ projectId と period (yyyyMM) から新しい査定
/// (ProjectBudgetService.CreateProgress。前回までの累計を引き継ぐ) を開く。
/// </summary>
[Feature(Codes.Features.ConstProgress)]
public sealed class ProgressEditModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public int ProjectId { get; set; }
    [BindProperty(SupportsGet = true)] public string? Period { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public DateTime AssessmentDate { get; set; } = DateTime.Today;
    [BindProperty] public string? ProgressRate { get; set; }
    [BindProperty] public string? AssessedAmount { get; set; }
    [BindProperty] public string? Remarks { get; set; }

    public Project? Project { get; private set; }
    public ProjectProgress Progress { get; private set; } = new();

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Construction/Progress" : ReturnUrl;

    public IActionResult OnGet()
    {
        if (!Prepare()) return Redirect(Back);

        AssessmentDate = Progress.AssessmentDate;
        ProgressRate = Progress.ProgressRate.ToString("0.##");
        AssessedAmount = ((long)Progress.AssessedAmount).ToString("N0");
        Remarks = Progress.Remarks ?? "";
        return Page();
    }

    /// <summary>査定と工事を読み込む。開けないときは理由を出して false。</summary>
    private bool Prepare()
    {
        try
        {
            if (Id > 0)
            {
                var row = S.ProjectBudget.GetProgress(Id);
                if (row is null)
                {
                    FlashWarn = "対象の査定を選択してください。";
                    return false;
                }
                if (row.IsFixed)
                {
                    FlashWarn = "確定した査定は編集できません。";
                    return false;
                }
                Progress = row;
                ProjectId = row.ProjectId;
            }
            else
            {
                var period = Period?.Trim() ?? "";
                if (period.Length != 6 || !int.TryParse(period, out _))
                {
                    FlashWarn = "対象年月を yyyyMM の形式で入力してください。";
                    return false;
                }
                Progress = S.ProjectBudget.CreateProgress(ProjectId, period);
            }

            Project = S.Projects.Get(ProjectId, withJv: false);
            if (Project is null)
            {
                FlashWarn = "工事が見つかりません。";
                return false;
            }
            return true;
        }
        catch (Exception ex)
        {
            FlashError = Describe(ex);
            return false;
        }
    }

    public IActionResult OnPost()
    {
        if (!Prepare()) return Redirect(Back);

        try
        {
            Progress.AssessmentDate = AssessmentDate.Date;
            Progress.ProgressRate = ParseDecimal(ProgressRate);
            Progress.AssessedAmount = ParseDecimal(AssessedAmount);
            Progress.Remarks = string.IsNullOrWhiteSpace(Remarks) ? null : Remarks.Trim();

            S.ProjectBudget.SaveProgress(Me, Progress);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        FlashInfo = "保存しました。";
        return Redirect(Back);
    }

    /// <summary>前回との差と請負金額からの目安 (WinForms 版 UpdateInfo と同じ式)。</summary>
    public (string Text, bool Bad) Info
    {
        get
        {
            var amount = ParseDecimal(AssessedAmount);
            var monthly = amount - Progress.PreviousAmount;
            var rate = ParseDecimal(ProgressRate);
            var suggested = decimal.Round((Project?.ContractAmount ?? 0m) * rate / 100m, 0, MidpointRounding.AwayFromZero);

            return ($"前回までの累計 {Progress.PreviousAmount:N0} 円 → 当月 {monthly:N0} 円\n"
                + $"請負金額 × {rate:0.##}% = {suggested:N0} 円 (税込ベースの目安)", monthly < 0);
        }
    }

    private static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;
}
