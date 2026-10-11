using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 作業依頼。担当者を割り当てて進捗を追う。
/// 「自分の担当」「自分が依頼したもの」を切り替えて見られる。
/// </summary>
public sealed class TaskListView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly ComboBox _scope = Ui.Combo(140);
    private readonly ComboBox _status = Ui.Combo(110);
    private readonly ComboBox _priority = Ui.Combo(90);
    private readonly TextBox _keyword = Ui.Text(130);
    private readonly CheckBox _openOnly = new() { Text = "未完了のみ", AutoSize = true, Font = Ui.FontBase, Checked = true };
    private readonly CheckBox _overdueOnly = new() { Text = "期限超過のみ", AutoSize = true, Font = Ui.FontBase };
    private readonly Label _summary = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };
    private readonly Label _workload = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };

    private List<WorkTask> _rows = new();

    public TaskListView(Session session) : base(session)
    {
        var header = Ui.PageHeader("作業依頼",
            "作業を依頼し、担当者と期限を決めて進捗を追います。状態・進捗・担当の変更はすべて履歴に残ります。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        // 最小の窓 (中の画面の幅 約 890) に収まるよう、入力欄を少し狭め、2 つのチェックを縦に並べた (C# 版の不具合を修正)
        var x = 14;
        Add(filter, Ui.Caption("表示"), x, 14); x += 40;
        _scope.Items.AddRange(new object[] { "自分の担当", "自分が依頼", "自部門", "すべて" });
        _scope.SelectedIndex = 0;
        _scope.SelectedIndexChanged += (_, _) => ReloadData();
        Add(filter, _scope, x, 10); x += 152;

        Add(filter, Ui.Caption("状態"), x, 14); x += 40;
        _status.Items.AddRange(new object[] { "すべて", "新規", "担当割当", "対応中", "確認待ち", "完了", "終了", "取消" });
        _status.SelectedIndex = 0;
        _status.SelectedIndexChanged += (_, _) => ReloadData();
        Add(filter, _status, x, 10); x += 122;

        Add(filter, Ui.Caption("優先度"), x, 14); x += 52;
        _priority.Items.AddRange(new object[] { "すべて", "緊急", "高", "通常", "低" });
        _priority.SelectedIndex = 0;
        _priority.SelectedIndexChanged += (_, _) => ReloadData();
        Add(filter, _priority, x, 10); x += 102;

        Add(filter, Ui.Caption("キーワード"), x, 14); x += 70;
        _keyword.PlaceholderText = "件名・番号";
        _keyword.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) ReloadData(); };
        Add(filter, _keyword, x, 10); x += 142;

        _openOnly.CheckedChanged += (_, _) => ReloadData();
        Add(filter, _openOnly, x, 6);

        _overdueOnly.CheckedChanged += (_, _) => ReloadData();
        Add(filter, _overdueOnly, x, 30);

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        _grid.Columns.AddRange(
            Ui.Col("TaskNo", "番号", 130),
            Ui.Col("Priority", "優先度", 66),
            Ui.Col("Title", "件名", 300),
            Ui.Col("Assignee", "担当者", 110),
            Ui.Col("Requester", "依頼者", 110),
            Ui.Col("Due", "期限", 96),
            Ui.Col("Progress", "進捗", 70, rightAlign: true),
            Ui.Col("Hours", "実績/見積", 110, rightAlign: true),
            Ui.Col("Related", "関連", 180),
            Ui.Col("Status", "状態", 84));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) OpenDetail(); };
        card.Controls.Add(_grid);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 64, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("依頼を作成", 110);
        newBtn.Click += (_, _) => NewTask();

        var openBtn = Ui.NormalButton("開く", 80);
        openBtn.Click += (_, _) => OpenDetail();

        var progressBtn = Ui.NormalButton("進捗を更新", 110);
        progressBtn.Click += (_, _) => UpdateProgress();

        var assignBtn = Ui.NormalButton("担当を変更", 110);
        assignBtn.Click += (_, _) => Assign();

        var cancelBtn = Ui.NormalButton("取消", 80);
        cancelBtn.Click += (_, _) => CancelTask();

        var deleteBtn = Ui.NormalButton("削除", 80);
        deleteBtn.Click += (_, _) => Delete();

        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportCsv();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[]
        {
            newBtn, openBtn, progressBtn, assignBtn, cancelBtn, deleteBtn, csvBtn,
        });

        _summary.Location = new Point(0, 6);
        _workload.Location = new Point(0, 32);
        var right = new Panel { Dock = DockStyle.Right, Width = 620, BackColor = Ui.Surface };
        right.Controls.Add(_summary);
        right.Controls.Add(_workload);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);
        // 狭い窓ではボタンと件数の表示が重なっていた (C# 版の不具合を修正)。並びきらなければ表示を下の行へ回す
        G7Responsive.WrapInfo(bottom, flow, right, 620, 64, 54);

        Controls.Add(card);
        Controls.Add(bottom);
        Controls.Add(filter);
        Controls.Add(header);
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    private string SelectedScopeName => _scope.SelectedIndex switch
    {
        0 => "自分が担当",
        1 => "自分が依頼",
        2 => "自部門",
        _ => "すべて",
    };

    private string? SelectedStatus => _status.SelectedIndex switch
    {
        1 => Codes.WorkNew,
        2 => Codes.WorkAssigned,
        3 => Codes.WorkInProgress,
        4 => Codes.WorkReview,
        5 => Codes.WorkDone,
        6 => Codes.WorkClosed,
        7 => Codes.WorkCanceled,
        _ => null,
    };

    private string? SelectedPriority => _priority.SelectedIndex switch
    {
        1 => Codes.PrioUrgent,
        2 => Codes.PrioHigh,
        3 => Codes.PrioNormal,
        4 => Codes.PrioLow,
        _ => null,
    };

    public override void ReloadData()
    {
        var me = Session.CurrentUser;

        var filter = new TaskFilter
        {
            Status = SelectedStatus,
            Priority = SelectedPriority,
            Keyword = _keyword.Text.Trim(),
            OpenOnly = _openOnly.Checked,
            OverdueOnly = _overdueOnly.Checked,
        };

        switch (_scope.SelectedIndex)
        {
            case 0: filter.AssigneeUserId = me.UserId; break;
            case 1: filter.RequesterUserId = me.UserId; break;
            case 2: filter.DeptCode = me.DeptCode; break;
        }

        _rows = Session.Tasks.Search(filter);

        _grid.Rows.Clear();
        foreach (var t in _rows)
        {
            var full = Session.Tasks.Get(t.TaskId);
            var related = full?.RelatedName ?? "";

            var i = _grid.Rows.Add(
                t.TaskNo, t.PriorityName, t.Title, t.AssigneeName ?? "(未割当)", t.RequesterName ?? "",
                t.DueText, $"{t.ProgressRate}%",
                $"{t.ActualHours:0.#} / {t.EstimatedHours:0.#}", related, t.StatusName);
            _grid.Rows[i].Tag = t.TaskId;

            _grid.Rows[i].Cells["Priority"].Style.ForeColor = t.Priority switch
            {
                Codes.PrioUrgent => Ui.Danger,
                Codes.PrioHigh => Ui.Warning,
                Codes.PrioLow => Ui.TextSub,
                _ => Ui.TextMain,
            };

            _grid.Rows[i].Cells["Status"].Style.ForeColor = t.Status switch
            {
                Codes.WorkDone or Codes.WorkClosed => Ui.Accent,
                Codes.WorkInProgress or Codes.WorkReview => Ui.Warning,
                Codes.WorkCanceled => Ui.TextSub,
                _ => Ui.TextMain,
            };

            if (t.IsOverdue) _grid.Rows[i].Cells["Due"].Style.ForeColor = Ui.Danger;
            if (t.AssigneeUserId is null) _grid.Rows[i].Cells["Assignee"].Style.ForeColor = Ui.Warning;
            if (t.IsOverEstimate) _grid.Rows[i].Cells["Hours"].Style.ForeColor = Ui.Warning;
        }

        var open = _rows.Count(r => r.IsOpen);
        var overdue = _rows.Count(r => r.IsOverdue);

        _summary.Text = _rows.Count == 0
            ? SelectedScopeName + " の作業依頼はありません"
            : $"{_rows.Count} 件   未完了 {open} 件" + (overdue > 0 ? $" / 期限超過 {overdue} 件" : "");
        _summary.ForeColor = overdue > 0 ? Ui.Danger : Ui.PrimaryDark;

        var workload = Session.Tasks.WorkloadSummary();
        _workload.Text = workload.Count == 0
            ? "未完了の作業はありません。"
            : "担当者ごとの未完了 : " + string.Join(" / ", workload.Take(6)
                .Select(w => $"{w.UserName} {w.Open}件" + (w.Overdue > 0 ? $"(超過{w.Overdue})" : "")));
    }

    private WorkTask? Selected()
    {
        if (_grid.CurrentRow?.Tag is not int id)
        {
            Ui.Warn(this, "対象の作業依頼を選択してください。");
            return null;
        }
        return _rows.FirstOrDefault(r => r.TaskId == id);
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void NewTask()
    {
        Run(() =>
        {
            using var f = new TaskEditForm(Session, TaskService.CreateNew(Session.CurrentUser));
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void OpenDetail()
    {
        if (Selected() is not { } row) return;

        Run(() =>
        {
            var task = Session.Tasks.Get(row.TaskId);
            if (task is null) { Ui.Warn(this, "作業依頼が見つかりません。"); return; }

            using var f = new TaskEditForm(Session, task);
            f.ShowDialog(this);
            ReloadData();
        });
    }

    private void UpdateProgress()
    {
        if (Selected() is not { } row) return;

        using var dlg = new TaskProgressForm(Session, row);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        Run(() =>
        {
            Session.Tasks.UpdateProgress(Session.CurrentUser, row.TaskId,
                dlg.NewStatus, dlg.NewProgress, dlg.SpentHours, dlg.Comment);
            ReloadData();
        });
    }

    private void Assign()
    {
        if (Selected() is not { } row) return;

        var users = Session.Master.ListUsers();

        using var dlg = new Form
        {
            Text = "担当者の変更",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            ClientSize = new Size(520, 220),
            BackColor = Color.White,
            Font = Ui.FontBase,
        };
        Ui.ApplyIcon(dlg);

        var heading = Ui.Heading($"{row.TaskNo} {row.Title}");
        heading.Location = new Point(24, 20);
        dlg.Controls.Add(heading);

        var label = Ui.Caption("担当者");
        label.Location = new Point(24, 84);
        dlg.Controls.Add(label);

        var combo = Ui.Combo(300);
        combo.Location = new Point(100, 80);
        foreach (var u in users) combo.Items.Add(u);
        foreach (var item in combo.Items)
            if (item is User u && u.UserId == row.AssigneeUserId) combo.SelectedItem = item;
        if (combo.SelectedIndex < 0 && combo.Items.Count > 0) combo.SelectedIndex = 0;
        dlg.Controls.Add(combo);

        var commentLabel = Ui.Caption("コメント");
        commentLabel.Location = new Point(24, 124);
        dlg.Controls.Add(commentLabel);

        var comment = Ui.Text(300);
        comment.Location = new Point(100, 120);
        dlg.Controls.Add(comment);

        var ok = Ui.PrimaryButton("変更", 110);
        ok.Location = new Point(280, 166);
        ok.DialogResult = DialogResult.OK;
        dlg.Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Location = new Point(398, 166);
        cancel.DialogResult = DialogResult.Cancel;
        dlg.Controls.Add(cancel);

        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;
        if (combo.SelectedItem is not User assignee) return;

        Run(() =>
        {
            Session.Tasks.Assign(Session.CurrentUser, row.TaskId, assignee.UserId,
                string.IsNullOrWhiteSpace(comment.Text) ? null : comment.Text.Trim());
            ReloadData();
        });
    }

    private void CancelTask()
    {
        if (Selected() is not { } row) return;
        if (!Ui.Confirm(this, $"{row.TaskNo} {row.Title} を取り消します。よろしいですか?")) return;

        Run(() =>
        {
            Session.Tasks.Cancel(Session.CurrentUser, row.TaskId, "画面から取消");
            ReloadData();
        });
    }

    private void Delete()
    {
        if (Selected() is not { } row) return;
        if (!Ui.Confirm(this, $"{row.TaskNo} {row.Title} を削除します。履歴も消えます。よろしいですか?")) return;

        Run(() =>
        {
            Session.Tasks.Delete(Session.CurrentUser, row.TaskId);
            ReloadData();
        });
    }

    private void ExportCsv()
    {
        if (_grid.Rows.Count == 0) { Ui.Warn(this, "出力する明細がありません。"); return; }

        using var dlg = new SaveFileDialog
        {
            Title = "CSV出力",
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"作業依頼_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。{Environment.NewLine}{dlg.FileName}");
    }
}

/// <summary>進捗更新の入力ダイアログ。</summary>
public sealed class TaskProgressForm : Form
{
    private readonly ComboBox _status = Ui.Combo(180);
    private readonly TrackBar _progress = new() { Minimum = 0, Maximum = 100, TickFrequency = 10, Width = 300 };
    private readonly Label _progressLabel = new() { Font = Ui.FontBold, AutoSize = true };
    private readonly TextBox _hours = Ui.Text(90);
    private readonly TextBox _comment = Ui.Text(380);

    public string NewStatus { get; private set; } = Codes.WorkInProgress;
    public int NewProgress { get; private set; }
    public decimal SpentHours { get; private set; }
    public string? Comment { get; private set; }

    public TaskProgressForm(Session session, WorkTask task)
    {
        Text = "進捗の更新";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ClientSize = new Size(620, 320);
        BackColor = Color.White;
        Font = Ui.FontBase;

        var heading = Ui.Heading($"{task.TaskNo} {task.Title}");
        heading.Location = new Point(24, 20);
        Controls.Add(heading);

        var info = new Label
        {
            Text = $"担当 {task.AssigneeName ?? "(未割当)"}   期限 {task.DueText}   "
                 + $"工数 実績 {task.ActualHours:0.#}h / 見積 {task.EstimatedHours:0.#}h",
            Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true, Location = new Point(24, 58),
        };
        Controls.Add(info);

        var y = 96;
        Add(Ui.Caption("状態"), 24, y + 4);
        _status.FormattingEnabled = true;
        _status.Items.AddRange(new object[]
        {
            Codes.WorkNew, Codes.WorkAssigned, Codes.WorkInProgress,
            Codes.WorkReview, Codes.WorkDone, Codes.WorkClosed,
        });
        _status.Format += (s, e) => e.Value = Codes.WorkTaskStatusName((string)e.ListItem!);
        _status.SelectedItem = task.Status == Codes.WorkNew ? Codes.WorkInProgress : task.Status;
        if (_status.SelectedIndex < 0) _status.SelectedIndex = 2;
        _status.SelectedIndexChanged += (_, _) => SyncProgressWithStatus();
        Add(_status, 110, y);
        y += 38;

        Add(Ui.Caption("進捗"), 24, y + 8);
        _progress.Value = task.ProgressRate;
        _progress.Location = new Point(110, y);
        _progress.ValueChanged += (_, _) => _progressLabel.Text = $"{_progress.Value} %";
        Controls.Add(_progress);
        _progressLabel.Text = $"{task.ProgressRate} %";
        _progressLabel.Location = new Point(424, y + 8);
        Controls.Add(_progressLabel);
        y += 54;

        Add(Ui.Caption("作業時間"), 24, y + 4);
        _hours.TextAlign = HorizontalAlignment.Right;
        _hours.Text = "0";
        Add(_hours, 110, y);
        Add(Ui.Value("時間  (この対応でかかった分を足します)"), 210, y + 4);
        y += 38;

        Add(Ui.Caption("コメント"), 24, y + 4);
        Add(_comment, 110, y);

        var ok = Ui.PrimaryButton("更新", 110);
        ok.Location = new Point(378, 264);
        ok.Click += (_, _) =>
        {
            NewStatus = _status.SelectedItem as string ?? Codes.WorkInProgress;
            NewProgress = _progress.Value;
            SpentHours = decimal.TryParse(_hours.Text.Trim(), out var h) ? h : 0m;
            Comment = string.IsNullOrWhiteSpace(_comment.Text) ? null : _comment.Text.Trim();
            DialogResult = DialogResult.OK;
            Close();
        };
        Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Location = new Point(496, 264);
        cancel.DialogResult = DialogResult.Cancel;
        Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;
    }

    private void Add(Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        Controls.Add(child);
    }

    /// <summary>完了・終了を選んだら進捗を 100% に合わせる。</summary>
    private void SyncProgressWithStatus()
    {
        if (_status.SelectedItem as string is Codes.WorkDone or Codes.WorkClosed)
        {
            _progress.Value = 100;
        }
    }
}
