using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>汎用申請の詳細表示。承認者はここから承認・差戻し・却下を行う。</summary>
public sealed class GeneralRequestDetailForm : Form
{
    private readonly Session _session;
    private readonly int _requestId;

    private GeneralRequest? _request;
    private RequestType? _type;

    private readonly Label _title = Ui.Heading("");
    private readonly Label _statusBadge = new()
    {
        Font = Ui.FontBold, AutoSize = false, Width = 110, Height = 26,
        TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.White,
    };
    private readonly Label _info = new() { Font = Ui.FontBase, AutoSize = false, Width = 900, Height = 44 };

    private readonly DataGridView _values = Ui.Grid();
    private readonly TextBox _body = new()
    {
        Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
        Font = Ui.FontBase, BorderStyle = BorderStyle.FixedSingle, Dock = DockStyle.Fill,
        BackColor = Color.White,
    };
    private readonly DataGridView _procurement = Ui.Grid();
    private readonly DataGridView _tasks = Ui.Grid();
    private readonly DataGridView _history = Ui.Grid();
    private readonly EvidencePanel _evidence;

    private readonly Button _approve;
    private readonly Button _return;
    private readonly Button _reject;

    public GeneralRequestDetailForm(Session session, int requestId)
    {
        _session = session;
        _requestId = requestId;
        _evidence = new EvidencePanel(session, EvidenceSource.GeneralRequest) { ReadOnlyMode = true };

        Text = "申請の詳細";
        Font = Ui.FontBase;
        BackColor = Ui.Surface;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MinimumSize = new Size(1060, 720);
        ClientSize = new Size(1140, 780);
        Padding = new Padding(16, 12, 16, 12);

        _approve = Ui.PrimaryButton("承認する", 110);
        _approve.Click += (_, _) => Act("APPROVE");
        _return = Ui.NormalButton("差戻し", 90);
        _return.Click += (_, _) => Act("RETURN");
        _reject = Ui.DangerButton("却下", 90);
        _reject.Click += (_, _) => Act("REJECT");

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

        _title.Location = new Point(14, 12);
        head.Controls.Add(_title);
        _statusBadge.Location = new Point(14, 46);
        head.Controls.Add(_statusBadge);
        _info.Location = new Point(136, 44);
        head.Controls.Add(_info);

        /*--- 左 : 入力項目と本文 ---*/
        var left = new Panel { Dock = DockStyle.Fill, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var valueCard = Ui.Card("入力項目");
        valueCard.Dock = DockStyle.Fill;
        _values.Columns.AddRange(
            Ui.Col("Field", "項目", 180),
            Ui.Col("Value", "内容", 460));
        valueCard.Controls.Add(_values);

        var bodyCard = Ui.Card("本文");
        bodyCard.Dock = DockStyle.Bottom;
        bodyCard.Height = 116;
        bodyCard.Margin = new Padding(0, 10, 0, 0);
        bodyCard.Controls.Add(_body);

        var procCard = Ui.Card("この申請に紐づく見積・発注");
        procCard.Dock = DockStyle.Bottom;
        procCard.Height = 202;
        _procurement.Columns.AddRange(
            Ui.Col("Kind", "区分", 58),
            Ui.Col("No", "番号", 132),
            Ui.Col("Partner", "取引先", 150),
            Ui.MoneyCol("Amount", "税込金額", 100),
            Ui.Col("Date", "日付", 86),
            Ui.Col("Status", "状態", 72),
            Ui.Col("Note", "備考", 204));
        procCard.Controls.Add(_procurement);

        left.Controls.Add(valueCard);
        left.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 10, BackColor = Ui.Surface });
        left.Controls.Add(procCard);
        left.Controls.Add(new Panel { Dock = DockStyle.Bottom, Height = 10, BackColor = Ui.Surface });
        left.Controls.Add(bodyCard);

        /*--- 右 : 承認ルート・履歴・証憑 ---*/
        var side = new Panel { Dock = DockStyle.Right, Width = 430, BackColor = Ui.Surface, Padding = new Padding(10, 10, 0, 0) };

        var taskCard = Ui.Card("承認ルート");
        taskCard.Dock = DockStyle.Top;
        // C# 版の不具合を修正: 210 / 230 では、最小の大きさのとき処理履歴のカードが見えなくなっていた
        taskCard.Height = 170;
        _tasks.Columns.AddRange(
            Ui.Col("StepNo", "段階", 44, rightAlign: true),
            Ui.Col("StepName", "承認ステップ", 120),
            Ui.Col("Approver", "承認者", 120),
            Ui.Col("Status", "状態", 80));
        taskCard.Controls.Add(_tasks);

        var evidenceCard = Ui.Card("証憑・添付資料");
        evidenceCard.Dock = DockStyle.Top;
        evidenceCard.Height = 196;
        evidenceCard.Margin = new Padding(0, 10, 0, 0);
        evidenceCard.Controls.Add(_evidence);

        var histCard = Ui.Card("処理履歴");
        histCard.Dock = DockStyle.Fill;
        histCard.Margin = new Padding(0, 10, 0, 0);
        _history.Columns.AddRange(
            Ui.Col("ActedAt", "日時", 130),
            Ui.Col("Action", "操作", 70),
            Ui.Col("Actor", "実施者", 90),
            Ui.Col("Comment", "コメント", 260));
        histCard.Controls.Add(_history);

        side.Controls.Add(histCard);
        side.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10, BackColor = Ui.Surface });
        side.Controls.Add(evidenceCard);
        side.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 10, BackColor = Ui.Surface });
        side.Controls.Add(taskCard);

        var center = new Panel { Dock = DockStyle.Fill, BackColor = Ui.Surface };
        center.Controls.Add(left);
        center.Controls.Add(side);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 52, BackColor = Ui.Surface, Padding = new Padding(0, 12, 0, 0) };
        var close = Ui.NormalButton("閉じる", 90);
        close.Click += (_, _) => Close();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { _return, _reject, _approve, close });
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
            _request = _session.General.Get(_requestId);
            if (_request is not null) _type = _session.General.GetType(_request.RequestTypeCode);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        if (_request is null || _type is null)
        {
            Ui.Warn(this, "対象の申請が見つかりません。");
            Close();
            return;
        }

        var r = _request;
        Text = $"申請の詳細 - {r.RequestNo}";
        _title.Text = $"{r.RequestNo}   {_type.TypeName}   {r.Title}";

        _statusBadge.Text = r.StatusName;
        _statusBadge.BackColor = r.Status switch
        {
            Codes.ReqReturned => Ui.Warning,
            Codes.ReqRejected or Codes.ReqCanceled => Ui.Danger,
            Codes.ReqApproved => Ui.Accent,
            Codes.ReqPending => Ui.Primary,
            _ => Ui.TextSub,
        };

        _info.Text =
            $"申請者 : {r.ApplicantName} ({r.DeptName})     申請日 : {r.RequestDate:yyyy/MM/dd}" +
            (_type.HasAmount ? $"     {_type.AmountCaption} : {r.Amount:N0} 円" : "") + "\r\n" +
            $"申請日時 : {r.SubmittedAt:yyyy/MM/dd HH:mm}     完了日時 : {(r.CompletedAt is null ? "-" : r.CompletedAt.Value.ToString("yyyy/MM/dd HH:mm"))}     " +
            $"備考 : {r.Remarks}";

        _values.Rows.Clear();
        foreach (var f in _type.Fields.OrderBy(x => x.DisplayOrder))
        {
            r.Values.TryGetValue(f.FieldNo, out var v);
            var i = _values.Rows.Add(f.FieldName, v ?? "");
            if (f.IsRequired) _values.Rows[i].Cells["Field"].Style.Font = Ui.FontBold;
        }

        _body.Text = r.Body ?? "";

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

        _history.Rows.Clear();
        foreach (var h in _session.General.GetHistory(r.RequestId))
            _history.Rows.Add(h.ActedAt.ToString("yyyy/MM/dd HH:mm"), h.ActionName, h.ActorName ?? "", h.Comment ?? "");

        _evidence.Bind(r.RequestId);
        LoadProcurement(r.RequestId);

        UpdateButtons();
    }

    /// <summary>この申請に紐づく見積と発注をまとめて表示する。</summary>
    private void LoadProcurement(int requestId)
    {
        _procurement.Rows.Clear();

        foreach (var q in _session.Quotation.ListByRequest(requestId))
        {
            var i = _procurement.Rows.Add("見積", q.QuotationNo, q.PartnerName ?? "", q.Amount,
                q.QuotationDate.ToString("yyyy/MM/dd"), q.StatusName,
                q.DecisionReason ?? q.ValidUntilText);
            if (q.IsAdopted)
            {
                _procurement.Rows[i].DefaultCellStyle.Font = Ui.FontBold;
                _procurement.Rows[i].Cells["Status"].Style.ForeColor = Ui.Accent;
            }
        }

        foreach (var o in _session.Order.ListByRequest(requestId))
        {
            var i = _procurement.Rows.Add("発注", o.OrderNo, o.PartnerName ?? "", o.Amount,
                o.OrderDate.ToString("yyyy/MM/dd"), o.StatusName,
                o.ReceivedDate is { } d ? $"検収 {d:yyyy/MM/dd}  仕訳 {o.JournalNo}" : o.Remarks ?? "");
            _procurement.Rows[i].Cells["Kind"].Style.ForeColor = Ui.Primary;
            _procurement.Rows[i].Cells["Status"].Style.ForeColor = o.Status switch
            {
                Codes.PoReceived => Ui.Accent,
                Codes.PoOrdered => Ui.Warning,
                Codes.PoCanceled => Ui.TextSub,
                _ => Ui.TextMain,
            };
        }
    }

    private void UpdateButtons()
    {
        var r = _request!;
        var user = _session.CurrentUser;

        var canApprove = r.Status == Codes.ReqPending
            && r.ApplicantUserId != user.UserId
            && r.Tasks.Any(t => t.StepNo == r.CurrentStepNo
                                && t.Status == Codes.TaskWaiting
                                && Core.Services.ApprovalRouteBuilder.CanAct(user, t.ApproverType, t.ApproverRole, t.ApproverUserId));

        _approve.Visible = canApprove;
        _return.Visible = canApprove;
        _reject.Visible = canApprove;
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void Act(string action)
    {
        var r = _request!;

        var (title, message, required, okText) = action switch
        {
            "APPROVE" => ("申請の承認", $"{r.RequestNo} {r.Title}\n\nこの申請を承認します。", false, "承認する"),
            "RETURN" => ("申請の差戻し", $"{r.RequestNo} {r.Title}\n\n申請者が修正できる状態に戻します。理由を入力してください。", true, "差戻す"),
            _ => ("申請の却下", $"{r.RequestNo} {r.Title}\n\n却下するとワークフローは終了します。理由を入力してください。", true, "却下する"),
        };

        using var dlg = new CommentForm(title, message, required, okText);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            Ui.Busy(this, () =>
            {
                switch (action)
                {
                    case "APPROVE": _session.General.Approve(_session.CurrentUser, r.RequestId, dlg.Comment); break;
                    case "RETURN": _session.General.Return(_session.CurrentUser, r.RequestId, dlg.Comment); break;
                    default: _session.General.Reject(_session.CurrentUser, r.RequestId, dlg.Comment); break;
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
}
