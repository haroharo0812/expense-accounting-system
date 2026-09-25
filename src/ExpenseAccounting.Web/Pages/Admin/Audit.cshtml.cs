using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Admin;

/// <summary>
/// 監査ログ (WinForms 版 AuditLogView)。
/// ログイン・承認・仕訳・締めなどの操作履歴を、期間・イベント・ログインID で絞って見る。表示は最新 2,000 件まで。
/// </summary>
[Feature(Codes.Features.Audit)]
public sealed class AuditModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }
    [BindProperty(SupportsGet = true)] public string? EventType { get; set; }
    [BindProperty(SupportsGet = true)] public string? LoginId { get; set; }

    public GridModel Grid { get; } = new() { Selectable = false };
    public List<string> EventTypes { get; private set; } = new();
    public int Count { get; private set; }

    public void OnGet() => Load();

    private void Load()
    {
        From ??= DateTime.Today.AddDays(-30);
        To ??= DateTime.Today;

        EventTypes = S.Audit.ListEventTypes();

        var logs = S.Audit.Search(From.Value.Date, To.Value.Date,
            string.IsNullOrEmpty(EventType) ? null : EventType, LoginId?.Trim() ?? "");

        Grid.Col("LoggedAt", "日時", 140).Col("LoginId", "ログインID", 110).Col("EventType", "イベント", 200)
            .Col("Target", "対象", 180).Col("Detail", "内容", 560);

        foreach (var l in logs)
        {
            var target = string.IsNullOrEmpty(l.TargetType) ? "" : $"{l.TargetType} {l.TargetId}";
            var row = Grid.Add(null, l.LoggedAt.ToString("yyyy/MM/dd HH:mm:ss"), l.LoginId ?? "",
                l.EventType, target, l.Detail ?? "");

            if (l.EventType.Contains("FAILED") || l.EventType.Contains("LOCKED"))
                row.RowClass = "text-danger";
            else if (l.EventType.Contains("REVERSED") || l.EventType.Contains("REOPENED") || l.EventType.Contains("DELETED"))
                row.RowClass = "text-warning";
        }

        Count = logs.Count;
    }

    public IActionResult OnGetCsv()
    {
        Load();
        if (Grid.Rows.Count == 0)
        {
            FlashWarn = "出力する内容がありません。";
            return ReturnToSelf();
        }
        return Csv(Grid, "監査ログ");
    }
}
