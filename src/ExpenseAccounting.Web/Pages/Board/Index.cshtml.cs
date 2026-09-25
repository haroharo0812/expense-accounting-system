using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Board;

/// <summary>
/// 掲示板 (WinForms 版 BulletinView)。自分宛て (全社・部門・ロール・個人) のお知らせを読む画面。
/// 部門長以上は掲示の作成・公開もここから行う。
///
/// 一覧で掲示を選ぶと右に本文を出し、掲載中なら既読にする (既読の記録は画面から POST で送る)。
/// </summary>
[Feature(Codes.Features.Board)]
public sealed class IndexModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public string? Category { get; set; }
    [BindProperty(SupportsGet = true)] public string? Keyword { get; set; }
    [BindProperty(SupportsGet = true)] public bool UnreadOnly { get; set; }

    /// <summary>自分宛て以外も表示 (作成者向け。下書き・掲載終了も出す)。</summary>
    [BindProperty(SupportsGet = true)] public bool AllPosts { get; set; }

    public GridModel Grid { get; } = new();
    public List<Bulletin> Rows { get; private set; } = new();

    public static readonly (string? Code, string Name)[] Categories =
    {
        (null, "すべて"), (Codes.BoardNotice, "お知らせ"), (Codes.BoardRule, "規程・通達"),
        (Codes.BoardSystem, "システム連絡"), (Codes.BoardEvent, "行事"), (Codes.BoardOther, "その他"),
    };

    /// <summary>画面の本文欄に出すための掲示の中身 (ID → 表示内容)。</summary>
    public Dictionary<string, object> Details { get; } = new();

    public void OnGet() => Load();

    private void Load()
    {
        Rows = S.Bulletin.Search(Me, new BulletinFilter
        {
            Category = string.IsNullOrEmpty(Category) ? null : Category,
            Keyword = Keyword?.Trim() ?? "",
            MineOnly = !AllPosts,
            UnreadOnly = UnreadOnly,
            // 自分宛ての一覧は掲載中のものだけ。作成者向けの表示では下書きも見せる
            Status = AllPosts ? null : Codes.BoardPublished,
            IncludeExpired = AllPosts,
        });

        Grid.Col("Read", "既読", 58).Col("Importance", "重要度", 66).Col("Category", "分類", 90)
            .Col("Title", "件名", 240).Col("Target", "宛先", 120).Col("Period", "掲載期間", 140)
            .Col("Author", "作成者", 90).Col("Status", "状態", 72);

        foreach (var b in Rows)
        {
            var row = Grid.Add(b.BulletinId, b.IsRead ? "" : "●", b.ImportanceName, b.CategoryName, b.Title,
                b.TargetText, b.PeriodText, b.CreatedByName ?? "", b.StatusName);
            row.Label = $"「{b.Title}」";

            if (!b.IsRead)
            {
                row.Css("Read", "text-danger");
                row.Css("Title", "bold");
            }

            row.Css("Importance", b.Importance switch
            {
                Codes.ImpUrgent => "text-danger",
                Codes.ImpHigh => "text-warning",
                _ => "text-sub",
            });

            if (b.IsPinned) row.CellClass["Title"] = (row.CellClass.TryGetValue("Title", out var c) ? c + " " : "") + "text-primary";
            if (b.Status != Codes.BoardPublished) row.RowClass = "text-sub";

            Details[b.BulletinId.ToString()] = new
            {
                title = b.Title,
                info = $"{b.CategoryName} / {b.ImportanceName}   {b.PeriodText}   宛先 : {b.TargetText}   作成 : {b.CreatedByName}",
                body = b.Body,
                target = b.TargetText,
                isRead = b.IsRead,
                isPublished = b.IsPublished,
            };
        }
    }

    public int UnreadCount => Rows.Count(r => !r.IsRead);

    public string Summary => $"{Rows.Count} 件" + (UnreadCount > 0 ? $"   未読 {UnreadCount} 件" : "   未読はありません");

    /// <summary>選んだ掲示を既読にする (画面から非同期で呼ぶ)。失敗しても閲覧は妨げない。</summary>
    public IActionResult OnPostMarkRead(int id)
    {
        try
        {
            S.Bulletin.MarkRead(Me, id);
        }
        catch (Exception)
        {
            // 既読の記録に失敗しても閲覧は妨げない
        }
        return new NoContentResult();
    }

    public IActionResult OnPostPublish(int id)
    {
        TryRun(() => S.Bulletin.Publish(Me, id));
        return ReturnToSelf();
    }

    public IActionResult OnPostClose(int id)
    {
        TryRun(() => S.Bulletin.Close(Me, id));
        return ReturnToSelf();
    }

    public IActionResult OnPostDelete(int id)
    {
        TryRun(() => S.Bulletin.Delete(Me, id));
        return ReturnToSelf();
    }
}
