using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 工数入力。日々の作業時間を工事ごとに登録し、月末にまとめて労務費へ振り替える。
/// 一覧の下の行で直接追加できるようにして、毎日の入力を軽くしている。
/// </summary>
public sealed class ProjectLaborView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly ComboBox _project = Ui.Combo(280);
    private readonly ComboBox _user = Ui.Combo(160);
    private readonly Label _summary = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };
    private readonly Label _pending = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    /*--- 入力欄 ---*/
    private readonly ComboBox _inProject = Ui.Combo(280);
    private readonly ComboBox _inUser = Ui.Combo(160);
    private readonly DateTimePicker _inDate = Ui.DatePicker();
    private readonly TextBox _inHours = Ui.Text(70);
    private readonly TextBox _inRate = Ui.Text(90);
    private readonly TextBox _inType = Ui.Text(110);
    private readonly TextBox _inDescription = Ui.Text(260);

    private List<ProjectLabor> _rows = new();
    private List<Project> _projects = new();

    public ProjectLaborView(Session session) : base(session)
    {
        var header = Ui.PageHeader("工数入力",
            "工事ごとの作業時間を登録します。時間単価を掛けた金額が労務費になり、月末の振替で工事原価に乗ります。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("作業日"), x, 14); x += 52;
        _from.Value = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        Add(filter, _from, x, 10); x += 138;
        Add(filter, Ui.Value("〜"), x, 14); x += 22;
        _to.Value = DateTime.Today.AddMonths(1);
        Add(filter, _to, x, 10); x += 142;

        var projectCaption = Ui.Caption("工事");
        Add(filter, projectCaption, x, 14); x += 40;
        Add(filter, _project, x, 10); x += 292;

        var userCaption = Ui.Caption("作業者");
        Add(filter, userCaption, x, 14); x += 52;
        Add(filter, _user, x, 10); x += 172;

        var search = Ui.PrimaryButton("検索", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => ReloadData();
        filter.Controls.Add(search);

        // 狭い窓では「工事」から後ろを 2 段目へ回す
        G6Layout.WrapRow(filter, new Control[] { projectCaption, _project, userCaption, _user, search }, 14, 40);

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        _grid.Columns.AddRange(
            Ui.Col("Date", "作業日", 96),
            Ui.Col("User", "作業者", 120),
            Ui.Col("Project", "工事", 300),
            Ui.Col("Hours", "時間", 70, rightAlign: true),
            Ui.MoneyCol("Rate", "時間単価", 100),
            Ui.MoneyCol("Amount", "労務費", 110),
            Ui.Col("Type", "作業区分", 100),
            Ui.Col("Description", "作業内容", 260),
            Ui.Col("Transferred", "振替", 70));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) EditSelected(); };
        card.Controls.Add(_grid);

        var input = BuildInput();
        var bottom = BuildBottom();

        Controls.Add(card);
        Controls.Add(bottom);
        Controls.Add(input);
        Controls.Add(filter);
        Controls.Add(header);
    }

    private Panel BuildInput()
    {
        var panel = new Panel { Dock = DockStyle.Bottom, Height = 96, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        panel.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var y = 10;
        Add(panel, Ui.Caption("工事"), 14, y + 4);
        Add(panel, _inProject, 70, y);
        Add(panel, Ui.Caption("作業者"), 370, y + 4);
        Add(panel, _inUser, 430, y);
        Add(panel, Ui.Caption("作業日"), 610, y + 4);
        Add(panel, _inDate, 670, y);
        y += 32;

        Add(panel, Ui.Caption("時間"), 14, y + 4);
        _inHours.TextAlign = HorizontalAlignment.Right;
        Add(panel, _inHours, 70, y);
        Add(panel, Ui.Caption("時間単価"), 160, y + 4);
        _inRate.TextAlign = HorizontalAlignment.Right;
        Add(panel, _inRate, 230, y);
        Add(panel, Ui.Caption("作業区分"), 340, y + 4);
        Add(panel, _inType, 410, y);
        Add(panel, Ui.Caption("作業内容"), 540, y + 4);
        Add(panel, _inDescription, 610, y);

        var add = Ui.PrimaryButton("登録 (F5)", 110);
        add.Location = new Point(890, y - 2);
        add.Click += (_, _) => AddLabor();
        panel.Controls.Add(add);

        var clear = Ui.NormalButton("クリア", 90);
        clear.Location = new Point(1008, y - 2);
        clear.Click += (_, _) => ClearInput();
        panel.Controls.Add(clear);

        // 狭い窓では「登録」「クリア」を作業内容の下の段へ回す
        G6Layout.WrapRow(panel, new Control[] { add, clear }, 610, 36);

        return panel;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 64, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var deleteBtn = Ui.NormalButton("削除", 90);
        deleteBtn.Click += (_, _) => DeleteSelected();

        var transferBtn = Ui.NormalButton("労務費を振替", 130);
        transferBtn.Click += (_, _) => Transfer();

        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportCsv();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { deleteBtn, transferBtn, csvBtn });

        _summary.Location = new Point(0, 6);
        _pending.Location = new Point(0, 32);
        var right = new Panel { Dock = DockStyle.Right, Width = 640, BackColor = Ui.Surface };
        right.Controls.Add(_summary);
        right.Controls.Add(_pending);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);
        // 狭い窓 (メイン画面の最小幅) では集計を下へ回して、ボタンと重ならないようにする
        G6Layout.WrapRight(bottom, flow, right, 640, 56);
        return bottom;
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (keyData == Keys.F5) { AddLabor(); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    public override void ReloadData()
    {
        if (_project.Items.Count == 0)
        {
            _projects = Session.Projects.ListOpenProjects();

            _project.Items.Add("すべて");
            foreach (var p in _projects) _project.Items.Add(p);
            _project.SelectedIndex = 0;

            foreach (var p in _projects) _inProject.Items.Add(p);
            if (_inProject.Items.Count > 0) _inProject.SelectedIndex = 0;

            _user.Items.Add("すべて");
            foreach (var u in Session.Master.ListUsers())
            {
                _user.Items.Add(u);
                _inUser.Items.Add(u);
            }
            _user.SelectedIndex = 0;

            foreach (var item in _inUser.Items)
                if (item is User u && u.UserId == Session.CurrentUser.UserId) _inUser.SelectedItem = item;

            _inDate.Value = DateTime.Today;
            _inRate.Text = ((long)Session.ProjectLabor.DefaultHourlyRate()).ToString("N0");
            _inHours.Text = "8";
        }

        _rows = Session.ProjectLabor.Search(
            _from.Value.Date, _to.Value.Date,
            (_project.SelectedItem as Project)?.ProjectId,
            (_user.SelectedItem as User)?.UserId);

        _grid.Rows.Clear();
        foreach (var l in _rows)
        {
            var i = _grid.Rows.Add(
                l.WorkDate.ToString("yyyy/MM/dd"), l.UserName ?? "",
                $"{l.ProjectCode} {l.ProjectName}", l.Hours, l.HourlyRate, l.Amount,
                l.WorkType ?? "", l.Description ?? "", l.IsTransferred ? "振替済" : "");
            _grid.Rows[i].Tag = l.LaborId;

            if (l.IsTransferred) _grid.Rows[i].Cells["Transferred"].Style.ForeColor = Ui.Accent;
        }

        var hours = _rows.Sum(r => r.Hours);
        var amount = _rows.Sum(r => r.Amount);
        _summary.Text = $"{_rows.Count} 件   {hours:0.##} 時間 / {amount:N0} 円";

        var period = _to.Value.ToString("yyyyMM");
        var pending = Session.ProjectLabor.PendingTransfers(period);
        _pending.Text = pending.Count == 0
            ? $"{period[..4]}年{period[4..]}月 : 未振替の工数はありません。"
            : $"{period[..4]}年{period[4..]}月 : 未振替 {pending.Count} 工事 / "
              + $"{pending.Sum(p => p.Hours):0.##} 時間 / {pending.Sum(p => p.Amount):N0} 円";
    }

    private ProjectLabor? Selected()
    {
        if (_grid.CurrentRow?.Tag is not int id)
        {
            Ui.Warn(this, "対象の工数を選択してください。");
            return null;
        }
        return _rows.FirstOrDefault(r => r.LaborId == id);
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void AddLabor()
    {
        if (_inProject.SelectedItem is not Project project)
        {
            Ui.Warn(this, "工事を選択してください。原価を計上できる工事 (受注・施工中) だけが表示されます。");
            return;
        }

        if (_inUser.SelectedItem is not User user)
        {
            Ui.Warn(this, "作業者を選択してください。");
            return;
        }

        Run(() =>
        {
            var labor = new ProjectLabor
            {
                ProjectId = project.ProjectId,
                UserId = user.UserId,
                WorkDate = _inDate.Value.Date,
                Hours = ParseDecimal(_inHours.Text),
                HourlyRate = ParseDecimal(_inRate.Text),
                WorkType = Blank(_inType.Text),
                Description = Blank(_inDescription.Text),
            };

            var issues = Session.ProjectLabor.Validate(labor);
            if (issues.Any(i => i.IsError))
            {
                Ui.Warn(this, string.Join(Environment.NewLine,
                    issues.Where(i => i.IsError).Select(i => $"[{i.Target}] {i.Message}")));
                return;
            }

            var warnings = issues.Where(i => !i.IsError).ToList();
            if (warnings.Count > 0 && !Ui.Confirm(this,
                string.Join(Environment.NewLine, warnings.Select(i => $"[{i.Target}] {i.Message}"))
                + Environment.NewLine + Environment.NewLine + "このまま登録しますか?"))
            {
                return;
            }

            Session.ProjectLabor.Save(Session.CurrentUser, labor);

            // 続けて入力しやすいよう、日付だけ翌日に進める
            _inDate.Value = _inDate.Value.AddDays(1) > DateTime.Today.AddMonths(1)
                ? _inDate.Value : _inDate.Value.AddDays(1);
            _inDescription.Clear();

            ReloadData();
        });
    }

    private void ClearInput()
    {
        _inHours.Text = "8";
        _inType.Clear();
        _inDescription.Clear();
        _inDate.Value = DateTime.Today;
    }

    private void EditSelected()
    {
        if (Selected() is not { } row) return;

        if (row.IsTransferred)
        {
            Ui.Warn(this, "労務費として振替済みの工数は編集できません。");
            return;
        }

        // 入力欄に写して、削除 → 再登録の形で直す
        foreach (var item in _inProject.Items)
            if (item is Project p && p.ProjectId == row.ProjectId) _inProject.SelectedItem = item;
        foreach (var item in _inUser.Items)
            if (item is User u && u.UserId == row.UserId) _inUser.SelectedItem = item;

        _inDate.Value = row.WorkDate;
        _inHours.Text = row.Hours.ToString("0.##");
        _inRate.Text = ((long)row.HourlyRate).ToString("N0");
        _inType.Text = row.WorkType ?? "";
        _inDescription.Text = row.Description ?? "";

        if (Ui.Confirm(this, "この工数を入力欄に写しました。元の行を削除して入力し直しますか?"))
        {
            Run(() =>
            {
                Session.ProjectLabor.Delete(Session.CurrentUser, row.LaborId);
                ReloadData();
            });
        }
    }

    private void DeleteSelected()
    {
        if (Selected() is not { } row) return;
        if (!Ui.Confirm(this,
            $"{row.WorkDate:yyyy/MM/dd} {row.UserName} {row.Hours:0.##}時間 を削除します。よろしいですか?")) return;

        Run(() =>
        {
            Session.ProjectLabor.Delete(Session.CurrentUser, row.LaborId);
            ReloadData();
        });
    }

    private void Transfer()
    {
        var period = _to.Value.ToString("yyyyMM");
        var pending = Session.ProjectLabor.PendingTransfers(period);

        if (pending.Count == 0)
        {
            Ui.Warn(this, $"{period[..4]}年{period[4..]}月 に振り替える工数がありません。");
            return;
        }

        var detail = string.Join(Environment.NewLine,
            pending.Select(p => $"　{p.ProjectCode} {p.ProjectName} : {p.Hours:0.##}時間 / {p.Amount:N0}円"));

        if (!Ui.Confirm(this,
            $"{period[..4]}年{period[4..]}月 の工数を労務費として振り替えます。" + Environment.NewLine + Environment.NewLine
            + detail + Environment.NewLine + Environment.NewLine
            + $"合計 {pending.Sum(p => p.Amount):N0} 円" + Environment.NewLine
            + "借) 未成工事支出金 / 貸) 給料手当 の仕訳を起票して転記します。よろしいですか?"))
        {
            return;
        }

        Run(() =>
        {
            Session.ProjectLabor.TransferLabor(Session.CurrentUser, period,
                new DateTime(int.Parse(period[..4]), int.Parse(period[4..]), 1).AddMonths(1).AddDays(-1),
                postJournal: true);
            ReloadData();
            Ui.Info(this, "労務費を振り替えました。");
        });
    }

    private void ExportCsv()
    {
        if (_grid.Rows.Count == 0) { Ui.Warn(this, "出力する明細がありません。"); return; }

        using var dlg = new SaveFileDialog
        {
            Title = "CSV出力",
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"工数_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。{Environment.NewLine}{dlg.FileName}");
    }

    private static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
