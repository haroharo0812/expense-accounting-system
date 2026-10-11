namespace ExpenseAccounting.App.Forms;

public sealed class AuditLogView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly ComboBox _eventType = Ui.Combo(220);
    private readonly TextBox _loginId = Ui.Text(140);
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    public AuditLogView(Session session) : base(session)
    {
        var header = Ui.PageHeader("監査ログ",
            "ログイン・承認・仕訳・締めなどの操作履歴です。表示は最新2,000件までです。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("期間"), x, 14); x += 40;
        _from.Value = DateTime.Today.AddDays(-30);
        Add(filter, _from, x, 10); x += 138;
        Add(filter, Ui.Value("〜"), x, 14); x += 22;
        _to.Value = DateTime.Today;
        Add(filter, _to, x, 10); x += 146;

        Add(filter, Ui.Caption("イベント"), x, 14); x += 62;
        Add(filter, _eventType, x, 10); x += 232;

        var loginCaption = Ui.Caption("ログインID");
        var loginX = x;
        Add(filter, loginCaption, x, 14); x += 70;
        Add(filter, _loginId, x, 10); x += 152;

        var search = Ui.PrimaryButton("検索", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => Build();
        filter.Controls.Add(search);

        /* 狭い画面では [検索] が右にはみ出して押せなかった。
           1 段に収まらないときは、ログインID と [検索] を 2 段目に移す */
        var oneRowWidth = x + search.Width + 14;
        _relayouts.Add(width =>
        {
            var one = width >= oneRowWidth;
            var lx = one ? loginX : 14;
            var dy = one ? 0 : 38;
            loginCaption.Location = new Point(lx, 14 + dy);
            _loginId.Location = new Point(lx + 70, 10 + dy);
            search.Location = new Point(lx + 222, 9 + dy);
            filter.Height = one ? 58 : 96;
        });

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        _grid.Columns.AddRange(
            Ui.Col("LoggedAt", "日時", 140),
            Ui.Col("LoginId", "ログインID", 110),
            Ui.Col("EventType", "イベント", 200),
            Ui.Col("Target", "対象", 180),
            Ui.Col("Detail", "内容", 560));
        card.Controls.Add(_grid);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };
        var csv = Ui.NormalButton("CSV出力", 100);
        csv.Click += (_, _) => ExportCsv();
        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.Add(csv);

        _summary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 260, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);

        Controls.Add(card);
        Controls.Add(bottom);
        Controls.Add(filter);
        Controls.Add(header);

        Resize += (_, _) => Relayout();
    }


    /*--- 幅・高さに合わせた組み替え ---*/

    private readonly List<Action<int>> _relayouts = new();

    /// <summary>
    /// 幅・高さに合わせて組み替える。
    /// C# 版の不具合を修正: 以前は狭い画面 (メイン画面の最小 1180×720) で、右の集計が最後のボタンに重なり、
    /// 下の一覧が見えなくなっていた。
    /// </summary>
    private void Relayout()
    {
        var w = ClientSize.Width - Padding.Horizontal;
        var h = ClientSize.Height - Padding.Vertical;
        if (w <= 0 || h <= 0) return;
        foreach (var r in _relayouts) r(w);

    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    public override void ReloadData()
    {
        if (_eventType.Items.Count == 0)
        {
            _eventType.Items.Add("(すべて)");
            foreach (var t in Session.Audit.ListEventTypes()) _eventType.Items.Add(t);
            _eventType.SelectedIndex = 0;
        }

        Build();
    }

    private void Build()
    {
        var eventType = _eventType.SelectedIndex > 0 ? _eventType.SelectedItem?.ToString() : null;

        var logs = Session.Audit.Search(_from.Value.Date, _to.Value.Date, eventType, _loginId.Text.Trim());

        _grid.Rows.Clear();
        foreach (var l in logs)
        {
            var target = string.IsNullOrEmpty(l.TargetType) ? "" : $"{l.TargetType} {l.TargetId}";
            var i = _grid.Rows.Add(l.LoggedAt.ToString("yyyy/MM/dd HH:mm:ss"), l.LoginId ?? "",
                l.EventType, target, l.Detail ?? "");

            if (l.EventType.Contains("FAILED") || l.EventType.Contains("LOCKED"))
                _grid.Rows[i].DefaultCellStyle.ForeColor = Ui.Danger;
            else if (l.EventType.Contains("REVERSED") || l.EventType.Contains("REOPENED") || l.EventType.Contains("DELETED"))
                _grid.Rows[i].DefaultCellStyle.ForeColor = Ui.Warning;
        }

        _summary.Text = $"{logs.Count} 件";
    }

    private void ExportCsv()
    {
        if (_grid.Rows.Count == 0) { Ui.Warn(this, "出力する内容がありません。"); return; }

        using var dlg = new SaveFileDialog
        {
            Title = "CSV出力",
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"監査ログ_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。\n{dlg.FileName}");
    }
}
