using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Tasks;

/// <summary>
/// 担当者の変更 (WinForms 版 TaskListView の [担当を変更] で開く小さなダイアログ)。
/// 担当者とコメントを入れて TaskService.Assign を呼ぶ。
/// </summary>
[Feature(Codes.Features.Task)]
public sealed class AssignModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public int AssigneeUserId { get; set; }
    [BindProperty] public string? Comment { get; set; }

    public WorkTask T { get; private set; } = new();
    public List<User> Users { get; private set; } = new();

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
        Users = S.Master.ListUsers();

        /* いまの担当者を選んでおく。未割当なら先頭 */
        AssigneeUserId = Users.Any(u => u.UserId == t.AssigneeUserId)
            ? t.AssigneeUserId!.Value
            : Users.FirstOrDefault()?.UserId ?? 0;
        return Page();
    }

    public IActionResult OnPost()
    {
        if (AssigneeUserId <= 0) return Redirect(Back);

        if (!TryRun(() => S.Tasks.Assign(Me, Id, AssigneeUserId,
                string.IsNullOrWhiteSpace(Comment) ? null : Comment.Trim())))
            return Redirect($"/Tasks/Assign?id={Id}&returnUrl={Uri.EscapeDataString(Back)}");

        return Redirect(Back);
    }
}
