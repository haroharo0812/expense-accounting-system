using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 作業依頼の登録・編集と、対応履歴の閲覧。
/// 上半分で内容を編集し、下半分で経過 (状態・進捗・担当の変更とコメント) を追う。
/// </summary>
public sealed class TaskEditForm : Form
{
    private readonly Session _session;
    private readonly WorkTask _task;

    private readonly Label _taskNo = Ui.Value("(保存時に採番)");
    private readonly Label _status = new() { Font = Ui.FontBold, AutoSize = true };
    private readonly TextBox _title = Ui.Text(520);
    private readonly RichTextBox _description = new()
    {
        Dock = DockStyle.Fill, Font = Ui.FontBase, BorderStyle = BorderStyle.None,
    };
    private readonly ComboBox _assignee = Ui.Combo(200);
    private readonly ComboBox _requester = Ui.Combo(200);
    private readonly ComboBox _dept = Ui.Combo(160);
    private readonly ComboBox _priority = Ui.Combo(120);
    private readonly ComboBox _statusCombo = Ui.Combo(140);
    private readonly DateTimePicker _start = Ui.DatePicker();
    private readonly DateTimePicker _due = Ui.DatePicker();
    private readonly TextBox _estimated = Ui.Text(80);
    private readonly TextBox _progress = Ui.Text(70);
    private readonly ComboBox _relatedType = Ui.Combo(130);
    private readonly ComboBox _relatedItem = Ui.Combo(300);
    private readonly DataGridView _history = Ui.Grid();
    private readonly TextBox _newComment = Ui.Text(520);
    private readonly TextBox _spentHours = Ui.Text(70);

    public TaskEditForm(Session session, WorkTask task)
    {
        _session = session;
        _task = task;

        Text = task.TaskId == 0 ? "作業依頼の作成" : $"作業依頼 - {task.TaskNo}";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(1120, 800);
        MinimumSize = new Size(960, 700);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        Controls.Add(BuildDescription());
        Controls.Add(BuildBottom());
        Controls.Add(BuildHistory());
        Controls.Add(BuildHeader());
        Controls.Add(Ui.PageHeader("作業依頼",
            "担当者・期限・進捗を決めて作業を追いかけます。状態や担当を変えると履歴に残ります。"));

        LoadMasters();
        LoadTask();
    }

    private Panel BuildHeader()
    {
        var top = new Panel { Dock = DockStyle.Top, Height = 180, BackColor = Color.White, Padding = new Padding(14, 10, 14, 10) };
        top.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var y = 12;
        Add(top, Ui.Caption("番号"), 16, y + 4);
        Add(top, _taskNo, 90, y + 4);
        Add(top, Ui.Caption("状態"), 260, y + 4);
        Add(top, _status, 310, y + 4);
        Add(top, Ui.Caption("優先度"), 430, y + 4);
        _priority.FormattingEnabled = true;
        _priority.Items.AddRange(new object[] { Codes.PrioUrgent, Codes.PrioHigh, Codes.PrioNormal, Codes.PrioLow });
        _priority.Format += (s, e) => e.Value = Codes.PriorityName((string)e.ListItem!);
        Add(top, _priority, 490, y);
        Add(top, Ui.Caption("進捗"), 630, y + 4);
        _progress.TextAlign = HorizontalAlignment.Right;
        Add(top, _progress, 680, y);
        Add(top, Ui.Value("%"), 758, y + 4);
        y += 32;

        Add(top, Ui.Caption("件名"), 16, y + 4);
        Add(top, _title, 90, y);
        y += 32;

        Add(top, Ui.Caption("依頼者"), 16, y + 4);
        Add(top, _requester, 90, y);
        Add(top, Ui.Caption("担当者"), 310, y + 4);
        Add(top, _assignee, 370, y);
        Add(top, Ui.Caption("担当部門"), 590, y + 4);
        Add(top, _dept, 660, y);
        y += 32;

        Add(top, Ui.Caption("開始"), 16, y + 4);
        Add(top, _start, 90, y);
        Add(top, Ui.Caption("期限"), 240, y + 4);
        Add(top, _due, 290, y);
        Add(top, Ui.Caption("見積工数"), 440, y + 4);
        _estimated.TextAlign = HorizontalAlignment.Right;
        Add(top, _estimated, 510, y);
        Add(top, Ui.Value("時間"), 598, y + 4);
        Add(top, Ui.Caption("状態を変更"), 650, y + 4);
        _statusCombo.FormattingEnabled = true;
        _statusCombo.Items.AddRange(new object[]
        {
            Codes.WorkNew, Codes.WorkAssigned, Codes.WorkInProgress,
            Codes.WorkReview, Codes.WorkDone, Codes.WorkClosed,
        });
        _statusCombo.Format += (s, e) => e.Value = Codes.WorkTaskStatusName((string)e.ListItem!);
        Add(top, _statusCombo, 730, y);
        y += 32;

        Add(top, Ui.Caption("関連"), 16, y + 4);
        _relatedType.FormattingEnabled = true;
        _relatedType.Items.AddRange(new object[] { "(なし)", "工事", "申請", "発注", "請求", "ロット" });
        _relatedType.SelectedIndexChanged += (_, _) => LoadRelatedItems();
        Add(top, _relatedType, 90, y);
        Add(top, _relatedItem, 230, y);

        return top;
    }

    private Control BuildDescription()
    {
        var card = Ui.Card("内容");
        card.Dock = DockStyle.Fill;
        card.Controls.Add(_description);
        return card;
    }

    private Panel BuildHistory()
    {
        var card = Ui.Card("対応履歴");
        card.Dock = DockStyle.Bottom;
        card.Height = 250;

        _history.Columns.AddRange(
            Ui.Col("At", "日時", 130),
            Ui.Col("User", "記録者", 110),
            Ui.Col("Change", "変更内容", 300),
            Ui.Col("Hours", "作業時間", 84, rightAlign: true),
            Ui.Col("Comment", "コメント", 420));
        card.Controls.Add(_history);

        var input = new Panel { Dock = DockStyle.Bottom, Height = 44, BackColor = Color.White };
        var label = Ui.Caption("コメント");
        label.Location = new Point(6, 14);
        input.Controls.Add(label);

        _newComment.Location = new Point(76, 10);
        input.Controls.Add(_newComment);

        var hoursLabel = Ui.Caption("作業時間");
        hoursLabel.Location = new Point(610, 14);
        input.Controls.Add(hoursLabel);

        _spentHours.Location = new Point(680, 10);
        _spentHours.TextAlign = HorizontalAlignment.Right;
        _spentHours.Text = "0";
        input.Controls.Add(_spentHours);

        var add = Ui.NormalButton("履歴に追加", 120);
        add.Location = new Point(766, 8);
        add.Click += (_, _) => AddComment();
        input.Controls.Add(add);

        card.Controls.Add(input);
        return card;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Ui.Surface, Padding = new Padding(12, 10, 12, 0) };

        var save = Ui.PrimaryButton("保存", 110);
        save.Click += (_, _) => Save();

        var close = Ui.NormalButton("閉じる", 90);
        close.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { save, close });
        bottom.Controls.Add(flow);
        return bottom;
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    private void LoadMasters()
    {
        _assignee.Items.Add("(未割当)");
        foreach (var u in _session.Master.ListUsers())
        {
            _assignee.Items.Add(u);
            _requester.Items.Add(u);
        }

        _dept.Items.Add("(指定なし)");
        foreach (var d in _session.Master.ListDepartments()) _dept.Items.Add(d);
    }

    private void LoadTask()
    {
        _taskNo.Text = string.IsNullOrEmpty(_task.TaskNo) ? "(保存時に採番)" : _task.TaskNo;
        _status.Text = _task.StatusName;
        _status.ForeColor = _task.Status switch
        {
            Codes.WorkDone or Codes.WorkClosed => Ui.Accent,
            Codes.WorkInProgress or Codes.WorkReview => Ui.Warning,
            Codes.WorkCanceled => Ui.TextSub,
            _ => Ui.TextMain,
        };

        _title.Text = _task.Title;
        _description.Text = _task.Description ?? "";
        _priority.SelectedItem = _task.Priority;
        if (_priority.SelectedIndex < 0) _priority.SelectedIndex = 2;
        _statusCombo.SelectedItem = _task.Status;
        if (_statusCombo.SelectedIndex < 0) _statusCombo.SelectedIndex = 0;
        _progress.Text = _task.ProgressRate.ToString();
        _estimated.Text = _task.EstimatedHours.ToString("0.##");
        _start.Value = _task.StartDate ?? DateTime.Today;
        _due.Value = _task.DueDate ?? DateTime.Today.AddDays(7);

        _assignee.SelectedIndex = 0;
        foreach (var item in _assignee.Items)
            if (item is User u && u.UserId == _task.AssigneeUserId) _assignee.SelectedItem = item;

        foreach (var item in _requester.Items)
            if (item is User u && u.UserId == _task.RequesterUserId) _requester.SelectedItem = item;
        if (_requester.SelectedIndex < 0 && _requester.Items.Count > 0) _requester.SelectedIndex = 0;

        _dept.SelectedIndex = 0;
        foreach (var item in _dept.Items)
            if (item is Department d && d.DeptCode == _task.DeptCode) _dept.SelectedItem = item;

        _relatedType.SelectedIndex = _task.RelatedType?.ToUpperInvariant() switch
        {
            "PROJECT" => 1,
            "REQUEST" => 2,
            "ORDER" => 3,
            "INVOICE" => 4,
            "LOT" => 5,
            _ => 0,
        };

        LoadRelatedItems();
        LoadHistory();
    }

    private void LoadRelatedItems()
    {
        _relatedItem.Items.Clear();
        _relatedItem.Enabled = _relatedType.SelectedIndex > 0;
        if (!_relatedItem.Enabled) return;

        switch (_relatedType.SelectedIndex)
        {
            case 1:
                foreach (var p in _session.Projects.Search(new ProjectFilter { ActiveOnly = true }))
                    _relatedItem.Items.Add(new RelatedItem(p.ProjectId, $"{p.ProjectCode} {p.ProjectName}"));
                break;
            case 2:
                foreach (var r in _session.General.Search(new GeneralRequestFilter()))
                    _relatedItem.Items.Add(new RelatedItem(r.RequestId, $"{r.RequestNo} {r.Title}"));
                break;
            case 3:
                foreach (var o in _session.Order.Search(new ProcurementFilter()))
                    _relatedItem.Items.Add(new RelatedItem(o.PurchaseOrderId, $"{o.OrderNo} {o.Title}"));
                break;
            case 4:
                foreach (var i in _session.Invoice.Search(new BillingFilter()))
                    _relatedItem.Items.Add(new RelatedItem(i.InvoiceId, $"{i.InvoiceNo} {i.Title}"));
                break;
            case 5:
                foreach (var l in _session.Manufacturing.SearchLots(new ManufacturingFilter()))
                    _relatedItem.Items.Add(new RelatedItem(l.LotId, $"{l.LotNo} {l.ProductName}"));
                break;
        }

        foreach (var item in _relatedItem.Items)
            if (item is RelatedItem r && r.Id == _task.RelatedId) _relatedItem.SelectedItem = item;
    }

    private void LoadHistory()
    {
        _history.Rows.Clear();
        if (_task.TaskId == 0) return;

        foreach (var c in _session.Tasks.ListComments(_task.TaskId))
        {
            var i = _history.Rows.Add(
                c.CreatedAt.ToString("MM/dd HH:mm"), c.CreatedByName ?? "",
                c.ChangeText, c.SpentHours > 0m ? $"{c.SpentHours:0.##}h" : "", c.Comment ?? "");

            if (c.HasChange) _history.Rows[i].Cells["Change"].Style.ForeColor = Ui.Primary;
        }

        if (_history.Rows.Count > 0)
            _history.FirstDisplayedScrollingRowIndex = _history.Rows.Count - 1;
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void Save()
    {
        try
        {
            if (_requester.SelectedItem is not User requester)
            {
                Ui.Warn(this, "依頼者を選択してください。");
                return;
            }

            _task.Title = _title.Text.Trim();
            _task.Description = string.IsNullOrWhiteSpace(_description.Text) ? null : _description.Text.Trim();
            _task.Priority = _priority.SelectedItem as string ?? Codes.PrioNormal;
            _task.Status = _statusCombo.SelectedItem as string ?? Codes.WorkNew;
            _task.ProgressRate = int.TryParse(_progress.Text.Trim(), out var p) ? p : 0;
            _task.RequesterUserId = requester.UserId;
            _task.AssigneeUserId = (_assignee.SelectedItem as User)?.UserId;
            _task.DeptCode = (_dept.SelectedItem as Department)?.DeptCode;
            _task.StartDate = _start.Value.Date;
            _task.DueDate = _due.Value.Date;
            _task.EstimatedHours = decimal.TryParse(_estimated.Text.Trim(), out var est) ? est : 0m;

            _task.RelatedType = _relatedType.SelectedIndex switch
            {
                1 => "PROJECT",
                2 => "REQUEST",
                3 => "ORDER",
                4 => "INVOICE",
                5 => "LOT",
                _ => null,
            };
            _task.RelatedId = (_relatedItem.SelectedItem as RelatedItem)?.Id;

            if (_task.Status is Codes.WorkDone or Codes.WorkClosed)
            {
                _task.ProgressRate = 100;
                _task.DoneDate ??= DateTime.Today;
            }

            var issues = _session.Tasks.Validate(_task);
            if (issues.Any(i => i.IsError))
            {
                Ui.Warn(this, string.Join(Environment.NewLine,
                    issues.Where(i => i.IsError).Select(i => $"[{i.Target}] {i.Message}")));
                return;
            }

            var warnings = issues.Where(i => !i.IsError).ToList();
            if (warnings.Count > 0 && !Ui.Confirm(this,
                string.Join(Environment.NewLine, warnings.Select(i => $"[{i.Target}] {i.Message}"))
                + Environment.NewLine + Environment.NewLine + "このまま保存しますか?"))
            {
                return;
            }

            Ui.Busy(this, () => _session.Tasks.Save(_session.CurrentUser, _task));

            var saved = _session.Tasks.Get(_task.TaskId);
            if (saved is not null)
            {
                _task.TaskNo = saved.TaskNo;
                _task.RowVer = saved.RowVer;
                _task.ActualHours = saved.ActualHours;
            }

            LoadTask();
            Ui.Info(this, $"保存しました。番号 : {_task.TaskNo}");
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void AddComment()
    {
        if (_task.TaskId == 0)
        {
            Ui.Warn(this, "先に保存してください。");
            return;
        }

        try
        {
            var hours = decimal.TryParse(_spentHours.Text.Trim(), out var h) ? h : 0m;

            Ui.Busy(this, () => _session.Tasks.AddComment(
                _session.CurrentUser, _task.TaskId, _newComment.Text.Trim(), hours));

            _newComment.Clear();
            _spentHours.Text = "0";

            var saved = _session.Tasks.Get(_task.TaskId);
            if (saved is not null) _task.ActualHours = saved.ActualHours;

            LoadHistory();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    /// <summary>関連伝票の候補 (コンボに詰める値)。</summary>
    private sealed record RelatedItem(int Id, string Name)
    {
        public override string ToString() => Name;
    }
}
