using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 出来高査定。月ごとに累計の進捗率と出来高金額を確定する。
/// 工事進行基準の工事は、確定した進捗率をもとに当期の収益と原価を計上する。
/// </summary>
public sealed class ProjectProgressView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly DataGridView _revenueGrid = Ui.Grid();
    private readonly ComboBox _project = Ui.Combo(300);
    private readonly TextBox _period = Ui.Text(90);
    private readonly Label _summary = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };

    private List<ProjectProgress> _rows = new();
    private List<ProjectRevenue> _revenues = new();

    public ProjectProgressView(Session session) : base(session)
    {
        var header = Ui.PageHeader("出来高査定",
            "月ごとに累計の出来高を査定して確定します。工事進行基準の工事は、確定した進捗率から当期の収益と原価を計上できます。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("工事"), x, 14); x += 40;
        _project.SelectedIndexChanged += (_, _) => ReloadData();
        Add(filter, _project, x, 10); x += 312;

        Add(filter, Ui.Caption("対象年月"), x, 14); x += 66;
        _period.PlaceholderText = "yyyyMM";
        _period.Text = DateTime.Today.ToString("yyyyMM");
        Add(filter, _period, x, 10); x += 102;

        var search = Ui.PrimaryButton("表示", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => ReloadData();
        filter.Controls.Add(search);

        var card = Ui.Card("出来高査定");
        card.Dock = DockStyle.Fill;
        _grid.Columns.AddRange(
            Ui.Col("Period", "対象年月", 96),
            Ui.Col("Project", "工事", 300),
            Ui.Col("Date", "査定日", 96),
            Ui.Col("Rate", "出来高率", 84, rightAlign: true),
            Ui.MoneyCol("Cumulative", "累計出来高 (税抜)", 136),
            Ui.MoneyCol("Monthly", "当月出来高", 124),
            Ui.Col("AssessedBy", "査定者", 110),
            Ui.Col("Status", "状態", 72),
            Ui.Col("Remarks", "備考", 200));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Edit(); };
        card.Controls.Add(_grid);

        var revenueCard = Ui.Card("工事進行基準の計上");
        revenueCard.Dock = DockStyle.Bottom;
        revenueCard.Height = 190;
        _revenueGrid.Columns.AddRange(
            Ui.Col("Period", "年度・期", 110),
            Ui.Col("Project", "工事", 300),
            Ui.Col("Rate", "進捗率", 84, rightAlign: true),
            Ui.MoneyCol("Revenue", "計上収益", 130),
            Ui.MoneyCol("Cost", "計上原価", 130),
            Ui.MoneyCol("Profit", "利益", 120),
            Ui.Col("Journal", "仕訳", 130),
            Ui.Col("Status", "状態", 80));
        revenueCard.Controls.Add(_revenueGrid);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("査定を作成", 110);
        newBtn.Click += (_, _) => NewProgress();

        var editBtn = Ui.NormalButton("編集", 80);
        editBtn.Click += (_, _) => Edit();

        var fixBtn = Ui.NormalButton("確定", 80);
        fixBtn.Click += (_, _) => FixProgress();

        var revenueBtn = Ui.NormalButton("収益を計上", 110);
        revenueBtn.Click += (_, _) => PostRevenue();

        var deleteBtn = Ui.NormalButton("削除", 80);
        deleteBtn.Click += (_, _) => Delete();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { newBtn, editBtn, fixBtn, revenueBtn, deleteBtn });

        _summary.Location = new Point(0, 14);
        var right = new Panel { Dock = DockStyle.Right, Width = 560, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);
        // 狭い窓 (メイン画面の最小幅) では集計を下へ回して、ボタンと重ならないようにする
        G6Layout.WrapRight(bottom, flow, right, 560, 40);

        Controls.Add(card);
        Controls.Add(bottom);
        Controls.Add(revenueCard);
        Controls.Add(filter);
        Controls.Add(header);
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    public override void ReloadData()
    {
        if (_project.Items.Count == 0)
        {
            _project.Items.Add("すべて");
            foreach (var p in Session.Projects.Search(new ProjectFilter { ActiveOnly = true }))
                _project.Items.Add(p);
            _project.SelectedIndex = 0;
        }

        var projectId = (_project.SelectedItem as Project)?.ProjectId;

        _rows = Session.ProjectBudget.ListProgress(projectId, null);
        _grid.Rows.Clear();

        foreach (var g in _rows)
        {
            var i = _grid.Rows.Add(
                g.PeriodText, $"{g.ProjectCode} {g.ProjectName}", g.AssessmentDate.ToString("yyyy/MM/dd"),
                $"{g.ProgressRate:0.##}%", g.AssessedAmount, g.MonthlyAmount,
                g.AssessedByName ?? "", g.StatusName, g.Remarks ?? "");
            _grid.Rows[i].Tag = g.ProgressId;

            _grid.Rows[i].Cells["Status"].Style.ForeColor = g.IsFixed ? Ui.Accent : Ui.Warning;
        }

        _revenues = Session.ProjectBudget.ListRevenue(projectId, null);
        _revenueGrid.Rows.Clear();

        foreach (var r in _revenues)
        {
            var i = _revenueGrid.Rows.Add(
                $"{r.FiscalYear}年度 第{r.PeriodNo}期", $"{r.ProjectCode} {r.ProjectName}",
                $"{r.RecognizedRate:0.##}%", r.RevenueAmount, r.CostAmount, r.GrossProfit,
                r.JournalNo ?? "", r.StatusName);
            _revenueGrid.Rows[i].Tag = r.ProjectRevenueId;

            if (r.GrossProfit < 0) _revenueGrid.Rows[i].Cells["Profit"].Style.ForeColor = Ui.Danger;
        }

        var fixedCount = _rows.Count(r => r.IsFixed);
        _summary.Text = $"査定 {_rows.Count} 件 (確定 {fixedCount})   "
            + $"収益計上 {_revenues.Count} 件 / {_revenues.Sum(r => r.RevenueAmount):N0} 円";
    }

    private ProjectProgress? Selected()
    {
        if (_grid.CurrentRow?.Tag is not int id)
        {
            Ui.Warn(this, "対象の査定を選択してください。");
            return null;
        }
        return _rows.FirstOrDefault(r => r.ProgressId == id);
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void NewProgress()
    {
        if (_project.SelectedItem is not Project project)
        {
            Ui.Warn(this, "対象の工事を選んでください。");
            return;
        }

        var period = _period.Text.Trim();
        if (period.Length != 6 || !int.TryParse(period, out _))
        {
            Ui.Warn(this, "対象年月を yyyyMM の形式で入力してください。");
            return;
        }

        Run(() =>
        {
            var progress = Session.ProjectBudget.CreateProgress(project.ProjectId, period);
            using var f = new ProgressEditForm(Session, project, progress);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void Edit()
    {
        if (Selected() is not { } row) return;

        if (row.IsFixed)
        {
            Ui.Warn(this, "確定した査定は編集できません。");
            return;
        }

        Run(() =>
        {
            var project = Session.Projects.Get(row.ProjectId, withJv: false);
            if (project is null) { Ui.Warn(this, "工事が見つかりません。"); return; }

            using var f = new ProgressEditForm(Session, project, row);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void FixProgress()
    {
        if (Selected() is not { } row) return;

        if (row.IsFixed) { Ui.Warn(this, "この査定は既に確定しています。"); return; }

        if (!Ui.Confirm(this,
            $"{row.PeriodText} の出来高 {row.ProgressRate:0.##}% ({row.AssessedAmount:N0} 円) を確定します。"
            + Environment.NewLine + "確定後は編集できません。よろしいですか?")) return;

        Run(() =>
        {
            Session.ProjectBudget.FixProgress(Session.CurrentUser, row.ProgressId);
            ReloadData();
        });
    }

    private void PostRevenue()
    {
        if (Selected() is not { } row) return;

        if (!row.IsFixed)
        {
            Ui.Warn(this, "確定した査定からのみ収益を計上できます。");
            return;
        }

        Run(() =>
        {
            var project = Session.Projects.Get(row.ProjectId, withJv: false);
            if (project is null) { Ui.Warn(this, "工事が見つかりません。"); return; }

            if (!project.IsPercentage)
            {
                Ui.Warn(this, "この工事は工事完成基準です。完成時に完成工事振替を行ってください。");
                return;
            }

            var period = Session.Master.FindPeriodByDate(row.AssessmentDate);
            if (period is null)
            {
                Ui.Warn(this, "査定日を含む会計期間が登録されていません。");
                return;
            }

            var revenue = Session.ProjectBudget.CalculateRevenue(
                row.ProjectId, period.FiscalYear, period.PeriodNo, row.ProgressRate);

            if (!Ui.Confirm(this,
                $"{project.ProjectCode} {project.ProjectName}" + Environment.NewLine
                + $"{period.FiscalYear}年度 第{period.PeriodNo}期 / 進捗 {row.ProgressRate:0.##}%"
                + Environment.NewLine + Environment.NewLine
                + $"　計上収益 : {revenue.RevenueAmount:N0} 円" + Environment.NewLine
                + $"　計上原価 : {revenue.CostAmount:N0} 円" + Environment.NewLine
                + $"　利益     : {revenue.RevenueAmount - revenue.CostAmount:N0} 円"
                + Environment.NewLine + Environment.NewLine
                + "この内容で仕訳を起票して転記します。よろしいですか?"))
            {
                return;
            }

            Session.ProjectBudget.PostRevenue(Session.CurrentUser, revenue, row.AssessmentDate, postJournal: true);
            ReloadData();
            Ui.Info(this, "収益と原価を計上しました。");
        });
    }

    private void Delete()
    {
        if (Selected() is not { } row) return;
        if (!Ui.Confirm(this, $"{row.PeriodText} の査定を削除します。よろしいですか?")) return;

        Run(() =>
        {
            Session.ProjectBudget.DeleteProgress(Session.CurrentUser, row.ProgressId);
            ReloadData();
        });
    }
}

/// <summary>出来高査定の入力ダイアログ。</summary>
public sealed class ProgressEditForm : Form
{
    private readonly Session _session;
    private readonly ProjectProgress _progress;

    private readonly TextBox _rate = Ui.Text(90);
    private readonly TextBox _amount = Ui.Text(140);
    private readonly DateTimePicker _date = Ui.DatePicker();
    private readonly TextBox _remarks = Ui.Text(420);
    private readonly Label _info = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    public ProgressEditForm(Session session, Project project, ProjectProgress progress)
    {
        _session = session;
        _progress = progress;

        Text = $"出来高査定 - {project.ProjectCode} {project.ProjectName}";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ClientSize = new Size(620, 320);
        BackColor = Color.White;
        Font = Ui.FontBase;

        var heading = Ui.Heading($"{progress.PeriodText} の出来高");
        heading.Location = new Point(24, 20);
        Controls.Add(heading);

        var y = 70;
        Add(Ui.Caption("査定日"), 24, y + 4);
        _date.Value = progress.AssessmentDate;
        Add(_date, 120, y);
        y += 36;

        Add(Ui.Caption("出来高率"), 24, y + 4);
        _rate.TextAlign = HorizontalAlignment.Right;
        _rate.Text = progress.ProgressRate.ToString("0.##");
        _rate.TextChanged += (_, _) => UpdateInfo(project);
        Add(_rate, 120, y);
        Add(Ui.Value("%  (累計)"), 218, y + 4);
        y += 36;

        Add(Ui.Caption("累計出来高"), 24, y + 4);
        _amount.TextAlign = HorizontalAlignment.Right;
        _amount.Text = ((long)progress.AssessedAmount).ToString("N0");
        _amount.TextChanged += (_, _) => UpdateInfo(project);
        Add(_amount, 120, y);
        Add(Ui.Value("円 (税抜)"), 270, y + 4);
        y += 32;

        _info.Location = new Point(120, y);
        Controls.Add(_info);
        y += 34;

        Add(Ui.Caption("備考"), 24, y + 4);
        _remarks.Text = progress.Remarks ?? "";
        Add(_remarks, 120, y);

        var save = Ui.PrimaryButton("保存", 110);
        save.Location = new Point(370, 256);
        save.Click += (_, _) => Save();
        Controls.Add(save);

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Location = new Point(490, 256);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);

        AcceptButton = save;
        CancelButton = cancel;

        UpdateInfo(project);
    }

    private void Add(Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        Controls.Add(child);
    }

    private void UpdateInfo(Project project)
    {
        var amount = ParseDecimal(_amount.Text);
        var monthly = amount - _progress.PreviousAmount;
        var rate = ParseDecimal(_rate.Text);
        var suggested = decimal.Round(project.ContractAmount * rate / 100m, 0, MidpointRounding.AwayFromZero);

        _info.Text = $"前回までの累計 {_progress.PreviousAmount:N0} 円 → 当月 {monthly:N0} 円"
            + Environment.NewLine
            + $"請負金額 × {rate:0.##}% = {suggested:N0} 円 (税込ベースの目安)";
        _info.ForeColor = monthly < 0 ? Ui.Danger : Ui.TextSub;
    }

    private void Save()
    {
        try
        {
            _progress.AssessmentDate = _date.Value.Date;
            _progress.ProgressRate = ParseDecimal(_rate.Text);
            _progress.AssessedAmount = ParseDecimal(_amount.Text);
            _progress.Remarks = string.IsNullOrWhiteSpace(_remarks.Text) ? null : _remarks.Text.Trim();

            Ui.Busy(this, () => _session.ProjectBudget.SaveProgress(_session.CurrentUser, _progress));

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;
}
