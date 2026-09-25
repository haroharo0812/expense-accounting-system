using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Board;

/// <summary>
/// 掲示の既読状況 (WinForms 版 BulletinView の [既読状況] で出すメッセージ)。
/// 既読者と未読者をそれぞれ最大 20 人まで出す。
/// </summary>
[Feature(Codes.Features.Board)]
public sealed class ReadersModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    public string Text { get; private set; } = "";

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Board" : ReturnUrl;

    public IActionResult OnGet()
    {
        var ok = TryRun(() =>
        {
            var detail = S.Bulletin.Get(Me, Id);
            var readers = S.Bulletin.ListReaders(Id);
            var unread = S.Bulletin.ListUnreadUsers(Id);

            var lines = new List<string>
            {
                detail?.Title ?? "",
                "",
                $"既読 {readers.Count} 人 / 宛先 {detail?.TargetUserCount ?? 0} 人"
                    + (detail is null ? "" : $" ({detail.ReadRate:0.#}%)"),
                "",
                "── 既読 ──",
            };

            lines.AddRange(readers.Take(20).Select(r => $"　{r.DeptName} {r.UserName} ({r.ReadAt:MM/dd HH:mm})"));
            if (readers.Count == 0) lines.Add("　(まだいません)");

            lines.Add("");
            lines.Add("── 未読 ──");
            lines.AddRange(unread.Take(20).Select(u => $"　{u.DeptName} {u.UserName}"));
            if (unread.Count == 0) lines.Add("　(全員が読みました)");

            Text = string.Join("\n", lines);
        });

        if (!ok) return Redirect(Back);
        return Page();
    }
}
