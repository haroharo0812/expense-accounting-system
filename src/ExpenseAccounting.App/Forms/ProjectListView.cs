using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 工事マスタ。工事の登録と、実行予算・JV・完成工事振替の入口。
/// </summary>
public sealed class ProjectListView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly ComboBox _status = Ui.Combo(120);
    private readonly ComboBox _partner = Ui.Combo(200);
    private readonly TextBox _keyword = Ui.Text(180);
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<Project> _rows = new();

    public ProjectListView(Session session) : base(session)
    {
        var header = Ui.PageHeader("工事マスタ",
            "工事を登録し、実行予算・JV の構成を設定します。原価は発注・経費・工数・配賦から工事別に集まります。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("状態"), x, 14); x += 40;
        _status.Items.AddRange(new object[] { "すべて", "計画", "受注", "施工中", "完成", "精算済", "中止" });
        _status.SelectedIndex = 0;
        _status.SelectedIndexChanged += (_, _) => ReloadData();
        Add(filter, _status, x, 10); x += 132;

        Add(filter, Ui.Caption("発注者"), x, 14); x += 52;
        Add(filter, _partner, x, 10); x += 212;

        Add(filter, Ui.Caption("キーワード"), x, 14); x += 70;
        _keyword.PlaceholderText = "工事名・工事番号";
        _keyword.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) ReloadData(); };
        Add(filter, _keyword, x, 10); x += 192;

        var search = Ui.PrimaryButton("検索", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => ReloadData();
        filter.Controls.Add(search);

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        _grid.Columns.AddRange(
            Ui.Col("Code", "工事番号", 110),
            Ui.Col("Name", "工事名", 240),
            Ui.Col("Partner", "発注者", 160),
            Ui.MoneyCol("Contract", "請負金額 (税込)", 128),
            Ui.Col("Method", "収益認識", 100),
            Ui.Col("Period", "工期", 176),
            Ui.Col("Manager", "工事責任者", 110),
            Ui.Col("Jv", "JV", 90),
            Ui.Col("Status", "状態", 70));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Edit(); };
        card.Controls.Add(_grid);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("工事を登録", 110);
        newBtn.Click += (_, _) => NewProject();

        var editBtn = Ui.NormalButton("編集", 80);
        editBtn.Click += (_, _) => Edit();

        var budgetBtn = Ui.NormalButton("実行予算", 100);
        budgetBtn.Click += (_, _) => OpenBudget();

        var statusBtn = Ui.NormalButton("状態を変更", 110);
        statusBtn.Click += (_, _) => ChangeStatus();

        var completeBtn = Ui.NormalButton("完成工事振替", 130);
        completeBtn.Click += (_, _) => Complete();

        var deleteBtn = Ui.NormalButton("削除", 80);
        deleteBtn.Click += (_, _) => Delete();

        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportCsv();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[]
        {
            newBtn, editBtn, budgetBtn, statusBtn, completeBtn, deleteBtn, csvBtn,
        });

        _summary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 400, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);
        // 狭い窓 (メイン画面の最小幅) では集計を下へ回して、ボタンと重ならないようにする
        G6Layout.WrapRight(bottom, flow, right, 400, 40);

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

    private string? SelectedStatus => _status.SelectedIndex switch
    {
        1 => Codes.PjPlanned,
        2 => Codes.PjOrdered,
        3 => Codes.PjActive,
        4 => Codes.PjDone,
        5 => Codes.PjClosed,
        6 => Codes.PjCanceled,
        _ => null,
    };

    public override void ReloadData()
    {
        if (_partner.Items.Count == 0)
        {
            _partner.Items.Add("すべて");
            foreach (var p in Session.Master.ListPartners()) _partner.Items.Add(p);
            _partner.SelectedIndex = 0;
        }

        _rows = Session.Projects.Search(new ProjectFilter
        {
            Status = SelectedStatus,
            PartnerCode = (_partner.SelectedItem as Partner)?.PartnerCode,
            Keyword = _keyword.Text.Trim(),
        });

        _grid.Rows.Clear();
        foreach (var p in _rows)
        {
            var period = p.StartDate is null && p.EndDate is null
                ? ""
                : $"{p.StartDate:yyyy/MM/dd} 〜 {p.EndDate:yyyy/MM/dd}";

            var jv = p.IsJv ? $"JV {p.JvShareRate:0.##}%" : "";

            var i = _grid.Rows.Add(
                p.ProjectCode, p.ProjectName, p.PartnerName ?? "", p.ContractAmount,
                p.RecognitionName, period, p.ManagerName ?? "", jv, p.StatusName);
            _grid.Rows[i].Tag = p.ProjectId;

            _grid.Rows[i].Cells["Status"].Style.ForeColor = p.Status switch
            {
                Codes.PjActive => Ui.Warning,
                Codes.PjDone or Codes.PjClosed => Ui.Accent,
                Codes.PjCanceled => Ui.TextSub,
                _ => Ui.TextMain,
            };
            if (p.IsJv) _grid.Rows[i].Cells["Jv"].Style.ForeColor = Ui.Primary;
            if (!p.IsActive) _grid.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
        }

        var active = _rows.Where(r => r.Status is Codes.PjOrdered or Codes.PjActive).ToList();
        _summary.Text = $"{_rows.Count} 件   施工中・受注 {active.Count} 件 / 請負 {active.Sum(r => r.ContractAmount):N0} 円";
    }

    private Project? Selected()
    {
        if (_grid.CurrentRow?.Tag is not int id)
        {
            Ui.Warn(this, "対象の工事を選択してください。");
            return null;
        }
        return _rows.FirstOrDefault(r => r.ProjectId == id);
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void NewProject()
    {
        Run(() =>
        {
            var p = Session.Projects.CreateNew(Session.CurrentUser);
            using var f = new ProjectEditForm(Session, p, isNew: true);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void Edit()
    {
        if (Selected() is not { } row) return;

        Run(() =>
        {
            var p = Session.Projects.Get(row.ProjectId);
            if (p is null) { Ui.Warn(this, "工事が見つかりません。"); return; }

            using var f = new ProjectEditForm(Session, p, isNew: false);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void OpenBudget()
    {
        if (Selected() is not { } row) return;

        Run(() =>
        {
            using var f = new ProjectBudgetForm(Session, row.ProjectId);
            f.ShowDialog(this);
            ReloadData();
        });
    }

    private void ChangeStatus()
    {
        if (Selected() is not { } row) return;

        var next = row.Status switch
        {
            Codes.PjPlanned => Codes.PjOrdered,
            Codes.PjOrdered => Codes.PjActive,
            Codes.PjDone => Codes.PjClosed,
            _ => null,
        };

        if (next is null)
        {
            Ui.Warn(this, row.Status == Codes.PjActive
                ? "施工中の工事は「完成工事振替」で完成にします。"
                : $"「{row.StatusName}」からは状態を進められません。");
            return;
        }

        if (!Ui.Confirm(this,
            $"{row.ProjectCode} {row.ProjectName}" + Environment.NewLine
            + $"「{row.StatusName}」→「{Codes.ProjectStatusName(next)}」に変更します。よろしいですか?")) return;

        Run(() =>
        {
            Session.Projects.ChangeStatus(Session.CurrentUser, row.ProjectId, next, null);
            ReloadData();
        });
    }

    private void Complete()
    {
        if (Selected() is not { } row) return;

        if (row.Status == Codes.PjDone)
        {
            if (!Ui.Confirm(this,
                $"{row.ProjectCode} は完成済みです。完成工事振替を取り消しますか?")) return;

            Run(() =>
            {
                Session.Projects.CancelCompletion(Session.CurrentUser, row.ProjectId, "画面から取消");
                ReloadData();
                Ui.Info(this, "完成工事振替を取り消しました。");
            });
            return;
        }

        Run(() =>
        {
            var cost = Session.Projects.GetCost(row.ProjectId);

            if (!Ui.Confirm(this,
                $"{row.ProjectCode} {row.ProjectName} を完成にします。" + Environment.NewLine + Environment.NewLine
                + $"　実行予算 : {cost?.BudgetAmount:N0} 円" + Environment.NewLine
                + $"　実際原価 : {cost?.ActualCost:N0} 円" + Environment.NewLine + Environment.NewLine
                + "未成工事支出金の残高を完成工事原価へ振り替え、仕訳を転記します。よろしいですか?"))
            {
                return;
            }

            Session.Projects.CompleteProject(Session.CurrentUser, row.ProjectId, DateTime.Today, postJournal: true);
            ReloadData();
            Ui.Info(this, "完成工事振替を行いました。");
        });
    }

    private void Delete()
    {
        if (Selected() is not { } row) return;
        if (!Ui.Confirm(this, $"{row.ProjectCode} {row.ProjectName} を削除します。よろしいですか?")) return;

        Run(() =>
        {
            Session.Projects.Delete(Session.CurrentUser, row.ProjectId);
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
            FileName = $"工事一覧_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。{Environment.NewLine}{dlg.FileName}");
    }
}
