using System.Net;
using System.Net.Mail;
using ExpenseAccounting.Core.Data;

namespace ExpenseAccounting.Core.Services;

/// <summary>メール送信の結果。</summary>
public sealed record MailResult(bool Sent, string? ErrorMessage)
{
    public static MailResult Ok() => new(true, null);
    public static MailResult Skipped(string reason) => new(false, reason);
    public static MailResult Failed(string message) => new(false, message);
}

/// <summary>
/// SMTP によるメール送信。EDI 連携の失敗通知に使う。
///
/// 設定が未完了の場合や送信に失敗した場合でも例外は投げず、結果を返すだけにしている。
/// 通知が届かないことで取込処理そのものが止まらないようにするため。
/// </summary>
public sealed class MailNotifier
{
    private readonly SmtpSettings _settings;

    public MailNotifier(AppSettings settings)
    {
        _settings = settings.Smtp ?? new SmtpSettings();
    }

    public bool IsConfigured => _settings.IsConfigured;

    public string? ConfigurationProblem => _settings.Describe();

    /// <summary>個別の宛先が空のときに使う既定の宛先。</summary>
    public IEnumerable<string> DefaultRecipients =>
        Split(_settings.DefaultNotifyTo);

    public static IEnumerable<string> Split(string? addresses) =>
        (addresses ?? "").Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>メールを送る。設定が未完了なら送信せずにその理由を返す。</summary>
    public MailResult Send(IEnumerable<string> to, string subject, string body)
    {
        var recipients = to.Where(a => !string.IsNullOrWhiteSpace(a)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();

        if (recipients.Count == 0)
            return MailResult.Skipped("通知先のメールアドレスが設定されていません。");

        if (!IsConfigured)
            return MailResult.Skipped(ConfigurationProblem ?? "メール送信の設定が未完了です。");

        try
        {
            using var message = new MailMessage
            {
                From = new MailAddress(_settings.FromAddress, _settings.FromName),
                Subject = subject,
                Body = body,
                IsBodyHtml = false,
            };
            foreach (var address in recipients) message.To.Add(address);

            using var client = new SmtpClient(_settings.Host, _settings.Port)
            {
                EnableSsl = _settings.UseSsl,
                Timeout = Math.Max(5, _settings.TimeoutSeconds) * 1000,
                DeliveryMethod = SmtpDeliveryMethod.Network,
            };

            if (!string.IsNullOrWhiteSpace(_settings.UserName))
            {
                client.UseDefaultCredentials = false;
                client.Credentials = new NetworkCredential(_settings.UserName, _settings.Password);
            }

            client.Send(message);
            return MailResult.Ok();
        }
        catch (SmtpException ex)
        {
            return MailResult.Failed($"SMTP エラー ({ex.StatusCode}) : {ex.Message}");
        }
        catch (Exception ex)
        {
            return MailResult.Failed($"{ex.GetType().Name} : {ex.Message}");
        }
    }
}
