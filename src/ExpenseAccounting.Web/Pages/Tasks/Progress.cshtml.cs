using System.Globalization;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Tasks;

/// <summary>
/// 進捗の更新 (WinForms 版 TaskListView の [進捗を更新] で開く TaskProgressForm)。
/// 状態・進捗・今回の作業時間・コメントを入れて TaskService.UpdateProgress を呼ぶ。
/// </summary>
[Feature(Codes.Features.Task)]
public sealed class ProgressModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public string NewStatus { get; set; } = Codes.WorkInProgress;
    [BindProperty] public int NewProgress { get; set; }
    [BindProperty] public string? SpentHours { get; set; } = "0";
    [BindProperty] public string? Comment { get; set; }

    public WorkTask T { get; private set; } = new();

    /// <summary>選べる状態 (取消は [取消] ボタンで行うので出さない)。</summary>
    public static readonly string[] StatusChoices =
    {
        Codes.WorkNew, Codes.WorkAssigned, Codes.WorkInProgress, Codes.WorkReview, Codes.WorkDone, Codes.WorkClosed,
    };

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Tasks" : ReturnUrl;

    public IActionResult OnGet()
    {
        var t = S.Tasks.Get(Id);
        if (t is null)
        {
            FlashWarn = "作業依頼が見つかりません。";
            return Redirect(Back);
        }
        T = t;

        /* 新規のものは「対応中」を初期値にする (WinForms 版と同じ) */
        NewStatus = t.Status == Codes.WorkNew ? Codes.WorkInProgress : t.Status;
        if (!StatusChoices.Contains(NewStatus)) NewStatus = Codes.WorkInProgress;
        NewProgress = t.ProgressRate;
        SpentHours = "0";
        return Page();
    }

    public IActionResult OnPost()
    {
        var status = StatusChoices.Contains(NewStatus) ? NewStatus : Codes.WorkInProgress;
        var progress = Math.Clamp(NewProgress, 0, 100);
        var hours = decimal.TryParse(SpentHours?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var h) ? h : 0m;
        var comment = string.IsNullOrWhiteSpace(Comment) ? null : Comment.Trim();

        if (!TryRun(() => S.Tasks.UpdateProgress(Me, Id, status, progress, hours, comment)))
            return Redirect($"/Tasks/Progress?id={Id}&returnUrl={Uri.EscapeDataString(Back)}");

        return Redirect(Back);
    }
}
