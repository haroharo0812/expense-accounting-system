using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>EDI 実行ログの詳細。取り込んだファイル・明細のエラー・失敗通知を確認する。</summary>
public sealed class EdiJobDetailForm : Form
{
    private readonly Session _session;
    private readonly int _jobLogId;

    private readonly Label _summary = new() { Font = Ui.FontBase, AutoSize = false, Width = 900, Height = 60 };
    private readonly Label _statusBadge = new()
    {
        Font = Ui.FontBold, AutoSize = false, Width = 110, Height = 26,
        TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.White,
    };

    private readonly DataGridView _files = Ui.Grid();
    private readonly DataGridView _errors = Ui.Grid();
    private readonly DataGridView _notifications = Ui.Grid();

    private EdiJobLog? _job;

    public EdiJobDetailForm(Session session, int jobLogId)
    {
        _session = session;
        _jobLogId = jobLogId;

        Text = "EDI 実行ログの詳細";
        Font = Ui.FontBase;
        BackColor = Ui.Surface;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        ClientSize = new Size(1060, 720);
        MinimumSize = new Size(900, 640);
        Padding = new Padding(14, 12, 14, 12);

        BuildLayout();
        Reload();
    }

    private void BuildLayout()
    {
        var head = new Panel { Dock = DockStyle.Top, Height = 104, BackColor = Color.White, Padding = new Padding(14, 12, 14, 8) };
        head.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };
        _statusBadge.Location = new Point(14, 14);
        head.Controls.Add(_statusBadge);
        _summary.Location = new Point(136, 12);
        head.Controls.Add(_summary);

        /*--- 中央 : ファイル / エラー ---*/
        var center = new Panel { Dock = DockStyle.Fill, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var errorCard = Ui.Card("明細のエラー");
        errorCard.Dock = DockStyle.Fill;
        _errors.Columns.AddRange(
            Ui.Col("File", "ファイル", 200),
            Ui.Col("Line", "行", 60, rightAlign: true),
            Ui.Col("Field", "項目", 150),
            Ui.Col("Message", "内容", 340),
            Ui.Col("Raw", "元の行", 300));
        errorCard.Controls.Add(_errors);

        var fileCard = Ui.Card("取り込んだファイル");
        fileCard.Dock = DockStyle.Top;
        fileCard.Height = 190;
        _files.Columns.AddRange(
            Ui.Col("Name", "ファイル名", 240),
            Ui.Col("Status", "結果", 80),
            Ui.Col("Records", "行数", 70, rightAlign: true),
            Ui.Col("Success", "取込", 70, rightAlign: true),
            Ui.Col("Errors", "エラー", 70, rightAlign: true),
            Ui.Col("Archived", "処理後の場所", 300),
            Ui.Col("Message", "メッセージ", 260));
        fileCard.Controls.Add(_files);

        var notifyCard = Ui.Card("失敗通知");
        notifyCard.Dock = DockStyle.Bottom;
        notifyCard.Height = 160;
        _notifications.Columns.AddRange(
            Ui.Col("To", "宛先", 260),
            Ui.Col("Subject", "件名", 340),
            Ui.Col("Status", "状態", 90),
            Ui.Col("SentAt", "送信日時", 130),
            Ui.Col("Error", "エラー", 300));
        notifyCard.Controls.Add(_notifications);

        center.Controls.Add(errorCard);
        center.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10, BackColor = Ui.Surface });
        center.Controls.Add(fileCard);
        center.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 10, BackColor = Ui.Surface });
        center.Controls.Add(notifyCard);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Ui.Surface, Padding = new Padding(0, 12, 0, 0) };

        var resend = Ui.NormalButton("通知を再送", 120);
        resend.Click += (_, _) => Resend();

        var copy = Ui.NormalButton("通知本文をコピー", 150);
        copy.Click += (_, _) => CopyBody();

        var close = Ui.NormalButton("閉じる", 90);
        close.Click += (_, _) => Close();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { copy, resend, close });
        bottom.Controls.Add(flow);

        Controls.Add(center);
        Controls.Add(bottom);
        Controls.Add(head);
    }

    private void Reload()
    {
        try
        {
            _job = _session.Edi.GetJob(_jobLogId);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        if (_job is null)
        {
            Ui.Warn(this, "対象の実行ログが見つかりません。");
            Close();
            return;
        }

        var j = _job;
        Text = $"EDI 実行ログ - {j.InterfaceName} ({j.StartedAt:yyyy/MM/dd HH:mm})";

        _statusBadge.Text = j.StatusName;
        _statusBadge.BackColor = j.Status switch
        {
            EdiCodes.StatusSuccess => Ui.Accent,
            EdiCodes.StatusPartial => Ui.Warning,
            EdiCodes.StatusFailed => Ui.Danger,
            _ => Ui.TextSub,
        };

        _summary.Text =
            $"{j.InterfaceName} ({j.InterfaceCode})     契機 : {j.TriggeredByName}"
            + (j.RunByName is null ? "" : $" / {j.RunByName}") + "\r\n"
            + $"{j.StartedAt:yyyy/MM/dd HH:mm:ss} 〜 {j.FinishedAt:HH:mm:ss}   ({j.DurationText})"
            + $"     ファイル {j.FileCount} / 行 {j.RecordCount} / 取込 {j.SuccessCount} / エラー {j.ErrorCount}\r\n"
            + (j.Message ?? "");

        _files.Rows.Clear();
        _errors.Rows.Clear();

        foreach (var f in j.Files)
        {
            var i = _files.Rows.Add(f.FileName, f.StatusName, f.RecordCount, f.SuccessCount, f.ErrorCount,
                f.ArchivedPath ?? "", f.Message ?? "");
            _files.Rows[i].Cells["Status"].Style.ForeColor = f.Status switch
            {
                EdiCodes.StatusSuccess => Ui.Accent,
                EdiCodes.StatusPartial => Ui.Warning,
                _ => Ui.Danger,
            };

            foreach (var e in f.Errors)
                _errors.Rows.Add(f.FileName, e.LineNo, e.FieldName ?? "", e.Message, e.RawValue ?? "");
        }

        _notifications.Rows.Clear();
        foreach (var n in _session.Edi.ListNotifications(_jobLogId))
        {
            var i = _notifications.Rows.Add(n.ToAddress, n.Subject, n.StatusName,
                n.SentAt?.ToString("yyyy/MM/dd HH:mm") ?? "", n.ErrorMessage ?? "");
            _notifications.Rows[i].Tag = n.NotificationId;
            _notifications.Rows[i].Cells["Status"].Style.ForeColor = n.Status switch
            {
                EdiCodes.NotifySent => Ui.Accent,
                EdiCodes.NotifyFailed => Ui.Danger,
                _ => Ui.TextSub,
            };
        }
    }

    private void Resend()
    {
        if (_notifications.CurrentRow?.Tag is not int id)
        {
            Ui.Warn(this, "再送する通知を選択してください。");
            return;
        }

        if (!_session.Mail.IsConfigured)
        {
            Ui.Warn(this, $"メール送信が設定されていません。\n{_session.Mail.ConfigurationProblem}\n\n"
                + "appsettings.json の smtp セクションを設定してください。");
            return;
        }

        try
        {
            var result = Ui.BusyResult(this, () => _session.Edi.ResendNotification(_session.CurrentUser, id));
            if (result.Sent) Ui.Info(this, "通知を再送しました。");
            else Ui.Warn(this, "再送できませんでした。\n" + result.ErrorMessage);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }

        Reload();
    }

    /// <summary>メールが送れない環境でも内容を渡せるように、本文をクリップボードへ。</summary>
    private void CopyBody()
    {
        if (_notifications.CurrentRow?.Tag is not int id)
        {
            Ui.Warn(this, "コピーする通知を選択してください。");
            return;
        }

        var n = _session.Edi.ListNotifications(_jobLogId).FirstOrDefault(x => x.NotificationId == id);
        if (n is null) return;

        Clipboard.SetText($"{n.Subject}\r\n\r\n{n.Body}");
        Ui.Info(this, "通知の件名と本文をクリップボードにコピーしました。");
    }
}
