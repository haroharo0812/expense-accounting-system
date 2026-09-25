using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Procurement;

/// <summary>
/// EDI 実行ログの詳細 (WinForms 版 EdiJobDetailForm)。取り込んだファイル・明細のエラー・失敗通知を確認する。
/// </summary>
[Feature(Codes.Features.ProcEdi)]
public sealed class EdiJobModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    public EdiJobLog J { get; private set; } = new();
    public GridModel Files { get; } = new("files") { Selectable = false };
    public GridModel Errors { get; } = new("errors") { Selectable = false };
    public GridModel Notifications { get; } = new("notifications") { SelectName = "notificationId" };

    /// <summary>通知の件名と本文 (「通知本文をコピー」用)。</summary>
    public Dictionary<string, string> NotificationBodies { get; } = new();

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Procurement/Edi?tab=log" : ReturnUrl;

    public IActionResult OnGet()
    {
        EdiJobLog? job;
        try
        {
            job = S.Edi.GetJob(Id);
        }
        catch (Exception ex)
        {
            FlashError = Describe(ex);
            return Redirect(Back);
        }

        if (job is null)
        {
            FlashWarn = "対象の実行ログが見つかりません。";
            return Redirect(Back);
        }
        J = job;

        Files.Col("Name", "ファイル名", 240).Col("Status", "結果", 80).Col("Records", "行数", 70, rightAlign: true)
             .Col("Success", "取込", 70, rightAlign: true).Col("Errors", "エラー", 70, rightAlign: true)
             .Col("Archived", "処理後の場所", 300).Col("Message", "メッセージ", 260);
        Errors.Col("File", "ファイル", 200).Col("Line", "行", 60, rightAlign: true).Col("Field", "項目", 150)
              .Col("Message", "内容", 340).Col("Raw", "元の行", 300);
        Errors.EmptyText = "エラーはありません。";

        foreach (var f in job.Files)
        {
            var row = Files.Add(null, f.FileName, f.StatusName, f.RecordCount, f.SuccessCount, f.ErrorCount,
                f.ArchivedPath ?? "", f.Message ?? "");
            row.Css("Status", f.Status switch
            {
                EdiCodes.StatusSuccess => "text-accent",
                EdiCodes.StatusPartial => "text-warning",
                _ => "text-danger",
            });

            foreach (var e in f.Errors)
                Errors.Add(null, f.FileName, e.LineNo, e.FieldName ?? "", e.Message, e.RawValue ?? "");
        }

        Notifications.Col("To", "宛先", 260).Col("Subject", "件名", 340).Col("Status", "状態", 90)
                     .Col("SentAt", "送信日時", 130).Col("Error", "エラー", 300);
        Notifications.EmptyText = "通知はありません。";
        foreach (var n in S.Edi.ListNotifications(Id))
        {
            var row = Notifications.Add(n.NotificationId, n.ToAddress, n.Subject, n.StatusName,
                n.SentAt?.ToString("yyyy/MM/dd HH:mm") ?? "", n.ErrorMessage ?? "");
            row.Css("Status", n.Status switch
            {
                EdiCodes.NotifySent => "text-accent",
                EdiCodes.NotifyFailed => "text-danger",
                _ => "text-sub",
            });
            NotificationBodies[n.NotificationId.ToString()] = $"{n.Subject}\r\n\r\n{n.Body}";
        }

        return Page();
    }

    public string SummaryText
    {
        get
        {
            var j = J;
            return $"{j.InterfaceName} ({j.InterfaceCode})     契機 : {j.TriggeredByName}"
                + (j.RunByName is null ? "" : $" / {j.RunByName}") + "\n"
                + $"{j.StartedAt:yyyy/MM/dd HH:mm:ss} 〜 {j.FinishedAt:HH:mm:ss}   ({j.DurationText})"
                + $"     ファイル {j.FileCount} / 行 {j.RecordCount} / 取込 {j.SuccessCount} / エラー {j.ErrorCount}\n"
                + (j.Message ?? "");
        }
    }

    public string BadgeClass => J.Status switch
    {
        EdiCodes.StatusSuccess => "ok",
        EdiCodes.StatusPartial => "warn",
        EdiCodes.StatusFailed => "danger",
        _ => "",
    };

    public bool MailConfigured => S.Mail.IsConfigured;

    /// <summary>通知を再送する。</summary>
    public IActionResult OnPostResend(int? notificationId)
    {
        if (notificationId is not { } nid)
        {
            FlashWarn = "再送する通知を選択してください。";
            return ReturnToSelf();
        }

        if (!S.Mail.IsConfigured)
        {
            FlashWarn = $"メール送信が設定されていません。\n{S.Mail.ConfigurationProblem}\n\n"
                + "appsettings.json の smtp セクションを設定してください。";
            return ReturnToSelf();
        }

        try
        {
            var result = S.Edi.ResendNotification(Me, nid);
            if (result.Sent) FlashInfo = "通知を再送しました。";
            else FlashWarn = "再送できませんでした。\n" + result.ErrorMessage;
        }
        catch (Exception ex)
        {
            FlashError = Describe(ex);
        }

        return ReturnToSelf();
    }
}
