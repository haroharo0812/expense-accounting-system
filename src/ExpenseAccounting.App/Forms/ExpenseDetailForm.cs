using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>経費申請の詳細表示。承認者はここから承認・差戻し・却下を行う。</summary>
public sealed class ExpenseDetailForm : Form
{
    private readonly Session _session;
    private readonly int _requestId;

    private ExpenseRequest? _request;

    private readonly Label _title = Ui.Heading("");
    private readonly Label _info = new() { Font = Ui.FontBase, AutoSize = false, Width = 900, Height = 62, ForeColor = Ui.TextMain };
    private readonly Label _statusBadge = new()
    {
        Font = Ui.FontBold, AutoSize = false, Width = 120, Height = 26,
        TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.White,
    };

    private readonly DataGridView _lines = Ui.Grid();
    private readonly DataGridView _tasks = Ui.Grid();
    private readonly DataGridView _history = Ui.Grid();
    private readonly EvidencePanel _evidence;
    private readonly Label _totals = new()
    {
        Dock = DockStyle.Bottom, Height = 40, Font = Ui.FontBase, ForeColor = Ui.PrimaryDark,
        BackColor = Ui.PrimaryLight, Padding = new Padding(12, 10, 12, 8),
    };

    private readonly Button _approve;
    private readonly Button _return;
    private readonly Button _reject;
    private readonly Button _journalize;
    private readonly Button _receipt;

    public ExpenseDetailForm(Session session, int requestId)
    {
        _session = session;
        _requestId = requestId;
        _evidence = new EvidencePanel(session, EvidenceSource.ExpenseRequest) { ReadOnlyMode = true };

        Text = "経費申請の詳細";
        Font = Ui.FontBase;
        BackColor = Ui.Surface;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MinimumSize = new Size(1060, 720);
        ClientSize = new Size(1100, 760);
        Padding = new Padding(16, 12, 16, 12);

        _approve = Ui.PrimaryButton("承認する", 110);
        _approve.Click += (_, _) => Act("APPROVE");
        _return = Ui.NormalButton("差戻し", 90);
        _return.Click += (_, _) => Act("RETURN");
        _reject = Ui.DangerButton("却下", 90);
        _reject.Click += (_, _) => Act("REJECT");
        _journalize = Ui.PrimaryButton("仕訳を起票", 110);
        _journalize.Click += (_, _) => Journalize();
        _receipt = Ui.NormalButton("領収書を開く", 110);
        _receipt.Click += (_, _) => OpenReceipt();

        BuildLayout();
        Reload();
    }

    private void BuildLayout()
    {
        /*--- ヘッダ ---*/
        var head = new Panel { Dock = DockStyle.Top, Height = 120, BackColor = Color.White, Padding = new Padding(14, 12, 14, 8) };
        head.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        _title.Location = new Point(14, 12);
        head.Controls.Add(_title);

        _statusBadge.Location = new Point(14, 46);
        head.Controls.Add(_statusBadge);

        _info.Location = new Point(146, 44);
        head.Controls.Add(_info);

        /*--- 明細 ---*/
        var lineCard = Ui.Card("経費明細");
        lineCard.Dock = DockStyle.Fill;
        lineCard.Margin = new Padding(0, 10, 0, 0);

        _lines.Columns.AddRange(
            Ui.Col("LineNo", "No", 40, rightAlign: true),
            Ui.Col("ExpenseDate", "発生日", 90),
            Ui.Col("Category", "費目", 120),
            Ui.Col("Account", "勘定科目", 130),
            Ui.Col("Dept", "部門", 80),
            Ui.Col("Partner", "取引先", 120),
            Ui.Col("Description", "摘要", 200),
            Ui.Col("Attendees", "参加者", 140),
            Ui.MoneyCol("Amount", "税込金額"),
            Ui.MoneyCol("TaxAmount", "消費税", 80),
            Ui.MoneyCol("Charge", "費用計上額"),
            Ui.Col("Receipt", "領収書", 60),
            Ui.Col("Invoice", "適格", 50));
        lineCard.Controls.Add(_lines);
        lineCard.Controls.Add(_totals);

        /*--- 承認状況・履歴 ---*/
        var side = new Panel { Dock = DockStyle.Right, Width = 460, BackColor = Ui.Surface, Padding = new Padding(10, 10, 0, 0) };

        var taskCard = Ui.Card("承認ルート");
        taskCard.Dock = DockStyle.Top;
        // C# 版の不具合を修正: 240 / 220 では、最小の大きさのとき処理履歴のカードが見えなくなっていた
        taskCard.Height = 170;
        _tasks.Columns.AddRange(
            Ui.Col("StepNo", "段階", 44, rightAlign: true),
            Ui.Col("StepName", "承認ステップ", 110),
            Ui.Col("Approver", "承認者", 110),
            Ui.Col("Status", "状態", 80));
        taskCard.Controls.Add(_tasks);

        var evidenceCard = Ui.Card("証憑");
        evidenceCard.Dock = DockStyle.Top;
        evidenceCard.Height = 196;
        evidenceCard.Margin = new Padding(0, 10, 0, 0);
        evidenceCard.Controls.Add(_evidence);

        var histCard = Ui.Card("処理履歴");
        histCard.Dock = DockStyle.Fill;
        histCard.Margin = new Padding(0, 10, 0, 0);
        _history.Columns.AddRange(
            Ui.Col("ActedAt", "日時", 130),
            Ui.Col("Action", "操作", 80),
            Ui.Col("Actor", "実施者", 90),
            Ui.Col("Comment", "コメント", 240));
        histCard.Controls.Add(_history);

        side.Controls.Add(histCard);
        side.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10, BackColor = Ui.Surface });
        side.Controls.Add(evidenceCard);
        side.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10, BackColor = Ui.Surface });
        side.Controls.Add(taskCard);

        var center = new Panel { Dock = DockStyle.Fill, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };
        center.Controls.Add(lineCard);
        center.Controls.Add(side);

        /*--- ボタン ---*/
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Ui.Surface, Padding = new Padding(0, 12, 0, 0) };

        var close = Ui.NormalButton("閉じる", 90);
        close.Click += (_, _) => Close();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface, FlowDirection = FlowDirection.LeftToRight };
        flow.Controls.AddRange(new Control[] { _receipt, _journalize, _return, _reject, _approve, close });
        bottom.Controls.Add(flow);

        Controls.Add(center);
        Controls.Add(bottom);
        Controls.Add(head);
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    private void Reload()
    {
        try
        {
            _request = _session.Expense.Get(_requestId);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        if (_request is null)
        {
            Ui.Warn(this, "対象の申請が見つかりません。");
            Close();
            return;
        }

        var r = _request;
        Text = $"経費申請の詳細 - {r.RequestNo}";
        _title.Text = $"{r.RequestNo}   {r.Title}";

        _statusBadge.Text = r.StatusName;
        _statusBadge.BackColor = r.Status switch
        {
            Codes.ReqReturned => Ui.Warning,
            Codes.ReqRejected or Codes.ReqCanceled => Ui.Danger,
            Codes.ReqPaid or Codes.ReqJournalized => Ui.Accent,
            Codes.ReqPending => Ui.Primary,
            _ => Ui.TextSub,
        };

        var advance = r.PaymentMethod == Codes.PayAdvance
            ? $"    仮払金額 {r.AdvanceAmount:N0} 円 ({(r.AdvanceDifference >= 0 ? $"追加支給 {r.AdvanceDifference:N0} 円" : $"返金 {-r.AdvanceDifference:N0} 円")})"
            : "";

        _info.Text =
            $"申請者 : {r.ApplicantName} ({r.DeptName})     申請日 : {r.RequestDate:yyyy/MM/dd}     " +
            $"支払方法 : {r.PaymentMethodName}{(r.PartnerName is null ? "" : $" / {r.PartnerName}")}{advance}\r\n" +
            $"申請日時 : {r.SubmittedAt:yyyy/MM/dd HH:mm}     完了日時 : {(r.CompletedAt is null ? "-" : r.CompletedAt.Value.ToString("yyyy/MM/dd HH:mm"))}     " +
            $"仕訳 : {(r.JournalNo ?? "未起票")}\r\n" +
            $"備考 : {r.Remarks}";

        /*--- 明細 ---*/
        _lines.Rows.Clear();
        foreach (var l in r.Lines)
        {
            var i = _lines.Rows.Add(
                l.LineNo, l.ExpenseDate.ToString("yyyy/MM/dd"), l.CategoryName ?? "",
                $"{l.AccountCode} {l.AccountName}", l.DeptName ?? "", l.PartnerName ?? "",
                l.Description, l.Attendees ?? "", l.Amount, l.TaxAmount, l.ExpenseChargeAmount,
                l.HasReceipt ? "あり" : "なし", l.HasInvoiceReg ? "○" : "−");
            _lines.Rows[i].Tag = l;

            if (!l.HasReceipt) _lines.Rows[i].Cells["Receipt"].Style.ForeColor = Ui.Warning;
            if (l.NonDeductibleTax > 0) _lines.Rows[i].Cells["Invoice"].Style.ForeColor = Ui.Warning;
        }

        var nonDeductible = r.Lines.Sum(l => l.NonDeductibleTax);
        _totals.Text =
            $"税込合計 {r.TotalAmount:N0} 円    費用計上額 {r.TotalNet:N0} 円    控除対象消費税 {r.TotalTax:N0} 円" +
            (nonDeductible > 0 ? $"\r\n控除対象外消費税 {nonDeductible:N0} 円 (費用算入)" : "");
        // C# 版の不具合を修正: 1 行に並べていたため、画面が最小の大きさのとき控除対象外消費税が切れていた。2 行に分ける。
        _totals.Height = nonDeductible > 0 ? 58 : 40;

        /*--- 承認ルート ---*/
        _tasks.Rows.Clear();
        foreach (var t in r.Tasks)
        {
            var i = _tasks.Rows.Add(t.StepNo, t.StepName, t.ActedByName ?? t.ApproverDisplay, t.StatusName);
            _tasks.Rows[i].DefaultCellStyle.ForeColor = t.Status switch
            {
                Codes.TaskApproved => Ui.Accent,
                Codes.TaskRejected => Ui.Danger,
                Codes.TaskReturned => Ui.Warning,
                Codes.TaskWaiting when t.StepNo == r.CurrentStepNo => Ui.Primary,
                _ => Ui.TextSub,
            };
            if (t.Status == Codes.TaskWaiting && t.StepNo == r.CurrentStepNo)
                _tasks.Rows[i].DefaultCellStyle.Font = Ui.FontBold;
        }

        /*--- 履歴 ---*/
        _history.Rows.Clear();
        foreach (var h in _session.Expense.GetHistory(r.RequestId))
            _history.Rows.Add(h.ActedAt.ToString("yyyy/MM/dd HH:mm"), h.ActionName, h.ActorName ?? "", h.Comment ?? "");

        _evidence.Bind(r.RequestId);

        UpdateButtons();
    }

    private void UpdateButtons()
    {
        var r = _request!;
        var user = _session.CurrentUser;

        var canApprove = r.Status == Codes.ReqPending
            && r.ApplicantUserId != user.UserId
            && r.Tasks.Any(t => t.StepNo == r.CurrentStepNo
                                && t.Status == Codes.TaskWaiting
                                && (user.IsAdmin
                                    || t.ApproverUserId == user.UserId
                                    || (t.ApproverType == Codes.ApproverRole && t.ApproverRole == user.RoleCode)));

        _approve.Visible = canApprove;
        _return.Visible = canApprove;
        _reject.Visible = canApprove;

        _journalize.Visible = user.IsAccountingStaff && r.Status == Codes.ReqApproved;
        _receipt.Enabled = r.Lines.Any(l => !string.IsNullOrEmpty(l.ReceiptFileName));
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void Act(string action)
    {
        var r = _request!;

        var (title, message, required, okText) = action switch
        {
            "APPROVE" => ("申請の承認", $"{r.RequestNo} {r.Title}\n合計 {r.TotalAmount:N0} 円\n\nこの申請を承認します。", false, "承認する"),
            "RETURN"  => ("申請の差戻し", $"{r.RequestNo} {r.Title}\n\n申請者が修正できる状態に戻します。理由を入力してください。", true, "差戻す"),
            _         => ("申請の却下", $"{r.RequestNo} {r.Title}\n\n却下するとワークフローは終了します。理由を入力してください。", true, "却下する"),
        };

        using var dlg = new CommentForm(title, message, required, okText);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            Ui.Busy(this, () =>
            {
                switch (action)
                {
                    case "APPROVE": _session.Expense.Approve(_session.CurrentUser, r.RequestId, dlg.Comment); break;
                    case "RETURN": _session.Expense.Return(_session.CurrentUser, r.RequestId, dlg.Comment); break;
                    default: _session.Expense.Reject(_session.CurrentUser, r.RequestId, dlg.Comment); break;
                }
            });
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        Ui.Info(this, action switch
        {
            "APPROVE" => "承認しました。",
            "RETURN" => "差戻しました。",
            _ => "却下しました。",
        });

        Reload();
    }

    private void Journalize()
    {
        var r = _request!;

        using var preview = new JournalPreviewForm(_session, r.RequestId);
        if (preview.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            Ui.Busy(this, () => _session.ExpenseJournal.Journalize(_session.CurrentUser, r.RequestId, preview.JournalDate));
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        Ui.Info(this, "仕訳を起票しました。仕訳一覧から内容を確認して転記してください。");
        Reload();
    }

    private void OpenReceipt()
    {
        var line = _lines.CurrentRow?.Tag as ExpenseLine
            ?? _request!.Lines.FirstOrDefault(l => !string.IsNullOrEmpty(l.ReceiptFileName));

        if (line is null || string.IsNullOrEmpty(line.ReceiptFileName))
        {
            Ui.Warn(this, "この明細には領収書ファイルが登録されていません。");
            return;
        }

        var path = Path.Combine(_session.Settings.ReceiptFolder, line.ReceiptFileName);
        if (!File.Exists(path))
        {
            Ui.Warn(this, $"領収書ファイルが見つかりません。\n{path}");
            return;
        }

        try
        {
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }
}
