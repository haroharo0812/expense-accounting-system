using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 工事原価管理。実行予算と実際原価を対比し、共通費の配賦もここから実行する。
/// </summary>
public sealed class ProjectCostView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly DataGridView _allocGrid = Ui.Grid();
    private readonly ComboBox _status = Ui.Combo(120);
    private readonly ComboBox _rule = Ui.Combo(240);
    private readonly TextBox _period = Ui.Text(90);
    private readonly Label _summary = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };
    private readonly Label _note = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };

    private List<ProjectCostRow> _rows = new();
    private List<Allocation> _allocations = new();

    public ProjectCostView(Session session) : base(session)
    {
        var header = Ui.PageHeader("工事原価管理",
            "実行予算と実際原価を対比します。現場共通費などの配賦もこの画面から実行します。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("状態"), x, 14); x += 40;
        _status.Items.AddRange(new object[] { "すべて", "施工中", "受注", "完成", "精算済" });
        _status.SelectedIndex = 1;
        _status.SelectedIndexChanged += (_, _) => ReloadData();
        Add(filter, _status, x, 10); x += 132;

        Add(filter, Ui.Caption("配賦基準"), x, 14); x += 66;
        _rule.FormattingEnabled = true;
        Add(filter, _rule, x, 10); x += 252;

        var periodCaption = Ui.Caption("対象年月");
        Add(filter, periodCaption, x, 14); x += 66;
        _period.PlaceholderText = "yyyyMM";
        _period.Text = DateTime.Today.ToString("yyyyMM");
        Add(filter, _period, x, 10); x += 102;

        var calc = Ui.NormalButton("配賦を試算", 110);
        calc.Location = new Point(x, 9);
        calc.Click += (_, _) => PreviewAllocation();
        filter.Controls.Add(calc); x += 122;

        var exec = Ui.PrimaryButton("配賦を実行", 110);
        exec.Location = new Point(x, 9);
        exec.Click += (_, _) => ExecuteAllocation();
        filter.Controls.Add(exec);

        // 狭い窓では「対象年月」から後ろを 2 段目へ回す
        G6Layout.WrapRow(filter, new Control[] { periodCaption, _period, calc, exec }, 14, 40);

        var card = Ui.Card("工事別の予算と実績");
        card.Dock = DockStyle.Fill;
        _grid.Columns.AddRange(
            Ui.Col("Code", "工事番号", 110),
            Ui.Col("Name", "工事名", 240),
            Ui.Col("Partner", "発注者", 150),
            Ui.MoneyCol("Contract", "請負金額", 126),
            Ui.MoneyCol("Budget", "実行予算 (税抜)", 130),
            Ui.MoneyCol("Actual", "実際原価 (税抜)", 130),
            Ui.Col("CostRate", "消化率", 74, rightAlign: true),
            Ui.MoneyCol("Remaining", "予算残", 120),
            Ui.Col("Progress", "出来高", 74, rightAlign: true),
            Ui.Col("Hours", "工数", 78, rightAlign: true),
            Ui.Col("Status", "状態", 70));
        card.Controls.Add(_grid);

        var allocCard = Ui.Card("配賦の内訳・履歴");
        allocCard.Dock = DockStyle.Bottom;
        allocCard.Height = 200;
        _allocGrid.Columns.AddRange(
            Ui.Col("Period", "対象年月", 96),
            Ui.Col("Rule", "配賦基準", 180),
            Ui.Col("Project", "工事", 280),
            Ui.Col("Basis", "基準値", 110, rightAlign: true),
            Ui.Col("Ratio", "比率", 80, rightAlign: true),
            Ui.MoneyCol("Amount", "配賦額", 120),
            Ui.Col("Journal", "仕訳", 130),
            Ui.Col("Status", "状態", 80));
        allocCard.Controls.Add(_allocGrid);

        // 低い窓では配賦の表を低くして、上の工事の表が潰れないようにする (広い窓では今までと同じ 200)
        Layout += (_, _) =>
        {
            var inner = DisplayRectangle.Height;
            if (inner <= 0) return;
            var h = Math.Min(200, Math.Max(110, inner / 4));
            if (allocCard.Height != h) allocCard.Height = h;
        };

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 64, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var historyBtn = Ui.NormalButton("配賦履歴", 100);
        historyBtn.Click += (_, _) => ShowHistory();

        var cancelBtn = Ui.NormalButton("配賦を取消", 110);
        cancelBtn.Click += (_, _) => CancelAllocation();

        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportCsv();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { historyBtn, cancelBtn, csvBtn });

        _summary.Location = new Point(0, 6);
        _note.Location = new Point(0, 32);
        var right = new Panel { Dock = DockStyle.Right, Width = 700, BackColor = Ui.Surface };
        right.Controls.Add(_summary);
        right.Controls.Add(_note);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);
        // 狭い窓 (メイン画面の最小幅) では集計を下へ回して、ボタンと重ならないようにする
        G6Layout.WrapRight(bottom, flow, right, 700, 56);

        Controls.Add(card);
        Controls.Add(bottom);
        Controls.Add(allocCard);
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
        1 => Codes.PjActive,
        2 => Codes.PjOrdered,
        3 => Codes.PjDone,
        4 => Codes.PjClosed,
        _ => null,
    };

    public override void ReloadData()
    {
        if (_rule.Items.Count == 0)
        {
            foreach (var r in Session.Allocation.ListRules()) _rule.Items.Add(r);
            if (_rule.Items.Count > 0) _rule.SelectedIndex = 0;
        }

        _rows = Session.Projects.ListCost(new ProjectFilter { Status = SelectedStatus });

        _grid.Rows.Clear();
        foreach (var r in _rows)
        {
            var i = _grid.Rows.Add(
                r.ProjectCode, r.ProjectName, r.PartnerName, r.ContractAmount,
                r.BudgetAmount, r.ActualCost, $"{r.CostRate:0.#}%", r.BudgetRemaining,
                $"{r.ProgressRate:0.#}%", $"{r.LaborHours:0.#}h", r.StatusName);
            _grid.Rows[i].Tag = r.ProjectId;

            if (r.IsOverBudget)
            {
                _grid.Rows[i].Cells["Remaining"].Style.ForeColor = Ui.Danger;
                _grid.Rows[i].Cells["CostRate"].Style.ForeColor = Ui.Danger;
            }
            else if (r.CostRate >= 80m)
            {
                _grid.Rows[i].Cells["CostRate"].Style.ForeColor = Ui.Warning;
            }
        }

        ShowHistory();

        var over = _rows.Count(r => r.IsOverBudget);
        _summary.Text = $"{_rows.Count} 件   実行予算 {_rows.Sum(r => r.BudgetAmount):N0} 円 / "
            + $"実際原価 {_rows.Sum(r => r.ActualCost):N0} 円";
        _note.Text = over > 0
            ? $"予算を超過している工事が {over} 件あります。"
            : "実際原価は、工事に紐づけた仕訳のうち原価科目 (未成工事支出金・完成工事原価) の金額です。";
        _note.ForeColor = over > 0 ? Ui.Danger : Ui.TextSub;
    }

    /*================================================================
     * 配賦
     *==============================================================*/

    private void PreviewAllocation()
    {
        if (_rule.SelectedItem is not AllocationRule rule)
        {
            Ui.Warn(this, "配賦基準を選んでください。");
            return;
        }

        Run(() =>
        {
            var allocation = Session.Allocation.Calculate(rule.RuleCode, _period.Text.Trim());

            _allocGrid.Rows.Clear();
            foreach (var line in allocation.Lines)
            {
                _allocGrid.Rows.Add(
                    allocation.PeriodText, rule.RuleName, $"{line.ProjectCode} {line.ProjectName}",
                    line.BasisValue.ToString("N0"), $"{line.RatioPercent:0.##}%", line.Amount,
                    "", "試算");
            }

            _summary.Text = $"配賦の試算 : {rule.RuleName} ({allocation.PeriodText})   "
                + $"配賦元 {allocation.SourceAmount:N0} 円 → {allocation.Lines.Count} 件";
            _note.Text = allocation.SourceAmount <= 0m
                ? $"配賦元の {rule.SourceAccountName} に、この月の発生額がありません。"
                : $"基準 : {rule.BasisName} / 配賦先 : {rule.TargetAccountName}";
            _note.ForeColor = allocation.SourceAmount <= 0m ? Ui.Warning : Ui.TextSub;
        });
    }

    private void ExecuteAllocation()
    {
        if (_rule.SelectedItem is not AllocationRule rule)
        {
            Ui.Warn(this, "配賦基準を選んでください。");
            return;
        }

        Run(() =>
        {
            var allocation = Session.Allocation.Calculate(rule.RuleCode, _period.Text.Trim());

            if (allocation.SourceAmount <= 0m)
            {
                Ui.Warn(this, $"配賦元の {rule.SourceAccountName} に、この月の発生額がありません。");
                return;
            }

            if (allocation.Lines.Count == 0)
            {
                Ui.Warn(this, "配賦先の工事がありません。");
                return;
            }

            var detail = string.Join(Environment.NewLine, allocation.Lines
                .OrderByDescending(l => l.Amount)
                .Take(8)
                .Select(l => $"　{l.ProjectCode} : {l.Amount:N0} 円 ({l.RatioPercent:0.##}%)"));

            if (!Ui.Confirm(this,
                $"{rule.RuleName} ({allocation.PeriodText})" + Environment.NewLine
                + $"配賦元 {rule.SourceAccountName} : {allocation.SourceAmount:N0} 円"
                + Environment.NewLine + Environment.NewLine + detail
                + (allocation.Lines.Count > 8 ? Environment.NewLine + $"　ほか {allocation.Lines.Count - 8} 件" : "")
                + Environment.NewLine + Environment.NewLine
                + "この内容で仕訳を起票して転記します。よろしいですか?"))
            {
                return;
            }

            var date = new DateTime(
                int.Parse(allocation.PeriodYm[..4]), int.Parse(allocation.PeriodYm[4..]), 1)
                .AddMonths(1).AddDays(-1);

            Session.Allocation.Execute(Session.CurrentUser, allocation, date, postJournal: true);
            ReloadData();
            Ui.Info(this, "配賦を実行しました。");
        });
    }

    private void ShowHistory()
    {
        _allocations = Session.Allocation.ListHistory(null);

        _allocGrid.Rows.Clear();
        foreach (var a in _allocations)
        {
            foreach (var line in Session.Allocation.ListLines(a.AllocationId))
            {
                var i = _allocGrid.Rows.Add(
                    a.PeriodText, a.RuleName ?? a.RuleCode, $"{line.ProjectCode} {line.ProjectName}",
                    line.BasisValue.ToString("N0"), $"{line.RatioPercent:0.##}%", line.Amount,
                    a.JournalNo ?? "", a.StatusName);
                _allocGrid.Rows[i].Tag = a.AllocationId;

                if (a.Status == Codes.AllocCanceled)
                    _allocGrid.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
            }
        }
    }

    private void CancelAllocation()
    {
        if (_allocGrid.CurrentRow?.Tag is not int allocationId)
        {
            Ui.Warn(this, "取り消す配賦を、下の一覧から選択してください。");
            return;
        }

        var allocation = _allocations.FirstOrDefault(a => a.AllocationId == allocationId);
        if (allocation is null) return;

        if (allocation.Status == Codes.AllocCanceled)
        {
            Ui.Warn(this, "この配賦は既に取り消されています。");
            return;
        }

        if (!Ui.Confirm(this,
            $"{allocation.RuleName} ({allocation.PeriodText}) の配賦を取り消します。"
            + Environment.NewLine + "赤伝を起票して打ち消します。よろしいですか?")) return;

        Run(() =>
        {
            Session.Allocation.Cancel(Session.CurrentUser, allocationId, "画面から取消");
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
            FileName = $"工事原価_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。{Environment.NewLine}{dlg.FileName}");
    }
}
