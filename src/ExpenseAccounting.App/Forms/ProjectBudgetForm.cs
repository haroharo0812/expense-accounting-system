using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 実行予算。版を選んで内容を編集し、確定すると有効な版になる。
/// 原価区分ごとの小計と、請負金額に対する見込み利益をその場で表示する。
/// </summary>
public sealed class ProjectBudgetForm : Form
{
    private readonly Session _session;
    private readonly int _projectId;

    private readonly ComboBox _versions = Ui.Combo(260);
    private readonly TextBox _title = Ui.Text(300);
    private readonly DateTimePicker _date = Ui.DatePicker();
    private readonly TextBox _remarks = Ui.Text(420);
    private readonly Label _status = new() { Font = Ui.FontBold, AutoSize = true };
    private readonly DataGridView _grid = Ui.Grid();
    private readonly Label _totals = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };
    private readonly Label _profit = new() { Font = Ui.FontBase, AutoSize = true };

    private Project? _project;
    private ProjectBudget _budget = new();
    private List<ProjectBudget> _all = new();
    private bool _loading;

    public ProjectBudgetForm(Session session, int projectId)
    {
        _session = session;
        _projectId = projectId;

        Text = "実行予算";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(1160, 720);
        MinimumSize = new Size(980, 620);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        Controls.Add(BuildGrid());
        Controls.Add(BuildBottom());
        Controls.Add(BuildHeader());
        Controls.Add(Ui.PageHeader("実行予算",
            "着工前に原価区分ごとの予算を組みます。変更するときは新しい版を作り、確定すると有効な版になります。"));

        LoadProject();
    }

    private Panel BuildHeader()
    {
        var top = new Panel { Dock = DockStyle.Top, Height = 108, BackColor = Color.White, Padding = new Padding(14, 10, 14, 10) };
        top.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var y = 12;
        Add(top, Ui.Caption("版"), 16, y + 4);
        _versions.FormattingEnabled = true;
        _versions.SelectedIndexChanged += (_, _) => { if (!_loading) LoadSelectedVersion(); };
        Add(top, _versions, 90, y);
        Add(top, Ui.Caption("状態"), 380, y + 4);
        Add(top, _status, 430, y + 4);
        Add(top, Ui.Caption("予算日"), 560, y + 4);
        Add(top, _date, 620, y);
        y += 32;

        Add(top, Ui.Caption("件名"), 16, y + 4);
        Add(top, _title, 90, y);
        Add(top, Ui.Caption("備考"), 420, y + 4);
        Add(top, _remarks, 470, y);

        return top;
    }

    private Panel BuildGrid()
    {
        var card = Ui.Card("予算明細");
        card.Dock = DockStyle.Fill;

        var categoryCol = new DataGridViewComboBoxColumn
        {
            Name = "Category", HeaderText = "原価区分", Width = 110,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        categoryCol.Items.AddRange(new object[]
        {
            Codes.CostCategoryName(Codes.CostMaterial),
            Codes.CostCategoryName(Codes.CostLabor),
            Codes.CostCategoryName(Codes.CostSubcon),
            Codes.CostCategoryName(Codes.CostExpense),
        });

        _grid.Columns.AddRange(
            categoryCol,
            Ui.Col("Item", "名称", 260),
            Ui.Col("Spec", "規格・仕様", 200),
            Ui.Col("Qty", "数量", 80, rightAlign: true),
            Ui.Col("Unit", "単位", 64),
            Ui.MoneyCol("Price", "単価", 120),
            Ui.MoneyCol("Amount", "金額", 130),
            Ui.Col("Remarks", "備考", 200));

        _grid.Columns["Amount"]!.ReadOnly = true;
        _grid.AllowUserToAddRows = true;
        _grid.AllowUserToDeleteRows = true;
        _grid.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
        _grid.DataError += (_, e) => e.ThrowException = false;
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };
        _grid.CellValueChanged += (_, e) =>
        {
            if (_loading || e.RowIndex < 0) return;
            RecalculateRow(e.RowIndex);
            UpdateTotals();
        };

        card.Controls.Add(_grid);
        return card;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 92, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newVersion = Ui.NormalButton("新しい版を作る", 140);
        newVersion.Click += (_, _) => NewVersion();

        var save = Ui.PrimaryButton("保存", 100);
        save.Click += (_, _) => Save();

        var fix = Ui.NormalButton("確定して有効化", 140);
        fix.Click += (_, _) => Fix();

        var delete = Ui.NormalButton("削除", 90);
        delete.Click += (_, _) => Delete();

        var close = Ui.NormalButton("閉じる", 90);
        close.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { newVersion, save, fix, delete, close });
        bottom.Controls.Add(flow);

        _totals.Location = new Point(0, 8);
        _profit.Location = new Point(0, 34);
        var right = new Panel { Dock = DockStyle.Right, Width = 660, BackColor = Ui.Surface };
        right.Controls.Add(_totals);
        right.Controls.Add(_profit);
        bottom.Controls.Add(right);

        // C# 版の不具合を修正: 右の合計 (幅 660) がボタンの並びに重なり「閉じる」が隠れていた。
        // 両方が収まらない幅では、合計をボタンの下の段へ回す。
        G6Layout.WrapRight(bottom, flow, right, 660, 60);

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

    private void LoadProject()
    {
        _project = _session.Projects.Get(_projectId, withJv: false);
        if (_project is null)
        {
            Ui.Warn(this, "工事が見つかりません。");
            Close();
            return;
        }

        Text = $"実行予算 - {_project.ProjectCode} {_project.ProjectName}";
        ReloadVersions();
    }

    private void ReloadVersions()
    {
        _loading = true;
        _all = _session.ProjectBudget.ListBudgets(_projectId);

        _versions.Items.Clear();
        foreach (var b in _all)
        {
            _versions.Items.Add($"第{b.Version}版 {b.Title}"
                + (b.IsCurrent ? " (有効)" : b.IsFixed ? " (確定)" : " (作成中)"));
        }

        _loading = false;

        if (_all.Count == 0)
        {
            NewVersion();
            return;
        }

        var currentIndex = _all.FindIndex(b => b.IsCurrent);
        _versions.SelectedIndex = currentIndex >= 0 ? currentIndex : 0;
    }

    private void LoadSelectedVersion()
    {
        if (_versions.SelectedIndex < 0 || _versions.SelectedIndex >= _all.Count) return;

        var budget = _session.ProjectBudget.GetBudget(_all[_versions.SelectedIndex].BudgetId);
        if (budget is null) return;

        _budget = budget;
        BindBudget();
    }

    private void BindBudget()
    {
        _loading = true;

        _title.Text = _budget.Title;
        _date.Value = _budget.BudgetDate;
        _remarks.Text = _budget.Remarks ?? "";
        _status.Text = _budget.IsCurrent ? "有効" : _budget.StatusName;
        _status.ForeColor = _budget.IsCurrent ? Ui.Accent : _budget.IsFixed ? Ui.Primary : Ui.Warning;

        var editable = !_budget.IsFixed;
        _title.ReadOnly = !editable;
        _date.Enabled = editable;
        _remarks.ReadOnly = !editable;
        _grid.ReadOnly = !editable;
        _grid.AllowUserToAddRows = editable;
        _grid.AllowUserToDeleteRows = editable;

        _grid.Rows.Clear();
        foreach (var l in _budget.Lines)
        {
            _grid.Rows.Add(
                Codes.CostCategoryName(l.CostCategory), l.ItemName, l.Spec ?? "",
                l.Quantity, l.UnitName ?? "", l.UnitPrice, l.Amount, l.Remarks ?? "");
        }

        _loading = false;
        UpdateTotals();
    }

    private void NewVersion()
    {
        _budget = _session.ProjectBudget.CreateNextVersion(_projectId);
        BindBudget();
        _status.Text = "新しい版 (未保存)";
        _status.ForeColor = Ui.Warning;
    }

    /*================================================================
     * 計算
     *==============================================================*/

    private void RecalculateRow(int rowIndex)
    {
        var row = _grid.Rows[rowIndex];
        if (row.IsNewRow) return;

        var qty = ParseDecimal(row.Cells["Qty"].Value?.ToString());
        var price = ParseDecimal(row.Cells["Price"].Value?.ToString());
        row.Cells["Amount"].Value = Math.Round(qty * price, 0, MidpointRounding.AwayFromZero);
    }

    private void UpdateTotals()
    {
        var byCategory = new Dictionary<string, decimal>();
        decimal total = 0m;

        foreach (DataGridViewRow r in _grid.Rows)
        {
            if (r.IsNewRow) continue;

            var amount = r.Cells["Amount"].Value as decimal? ?? 0m;
            var category = r.Cells["Category"].Value?.ToString() ?? "";

            byCategory[category] = byCategory.GetValueOrDefault(category) + amount;
            total += amount;
        }

        var parts = new[] { Codes.CostMaterial, Codes.CostLabor, Codes.CostSubcon, Codes.CostExpense }
            .Select(c => Codes.CostCategoryName(c))
            .Where(name => byCategory.ContainsKey(name))
            .Select(name => $"{name} {byCategory[name]:N0}");

        _totals.Text = $"予算合計 {total:N0} 円 (税込)   " + string.Join(" / ", parts);

        var contract = _project?.ContractAmount ?? 0m;
        var profit = contract - total;
        var rate = contract == 0m ? 0m : Math.Round(profit * 100m / contract, 1, MidpointRounding.AwayFromZero);

        _profit.Text = contract == 0m
            ? "請負金額が未登録のため、見込み利益は計算できません。"
            : $"請負金額 {contract:N0} 円 − 予算 {total:N0} 円 = 見込み利益 {profit:N0} 円 ({rate:0.#}%)";
        _profit.ForeColor = profit < 0 ? Ui.Danger : Ui.TextSub;
    }

    private static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;

    private static string CategoryCode(string? displayName) => displayName switch
    {
        "材料費" => Codes.CostMaterial,
        "労務費" => Codes.CostLabor,
        "外注費" => Codes.CostSubcon,
        "経費" => Codes.CostExpense,
        _ => Codes.CostMaterial,
    };

    /*================================================================
     * 操作
     *==============================================================*/

    private void Save()
    {
        try
        {
            if (_budget.IsFixed)
            {
                Ui.Warn(this, "確定した版は編集できません。「新しい版を作る」を押してください。");
                return;
            }

            _budget.ProjectId = _projectId;
            _budget.Title = _title.Text.Trim();
            _budget.BudgetDate = _date.Value.Date;
            _budget.Remarks = string.IsNullOrWhiteSpace(_remarks.Text) ? null : _remarks.Text.Trim();

            _budget.Lines.Clear();
            foreach (DataGridViewRow r in _grid.Rows)
            {
                if (r.IsNewRow) continue;

                var item = r.Cells["Item"].Value?.ToString()?.Trim();
                if (string.IsNullOrWhiteSpace(item)) continue;

                _budget.Lines.Add(new ProjectBudgetLine
                {
                    CostCategory = CategoryCode(r.Cells["Category"].Value?.ToString()),
                    ItemName = item,
                    Spec = Blank(r.Cells["Spec"].Value?.ToString()),
                    Quantity = ParseDecimal(r.Cells["Qty"].Value?.ToString()) is var q && q > 0 ? q : 1m,
                    UnitName = Blank(r.Cells["Unit"].Value?.ToString()),
                    UnitPrice = ParseDecimal(r.Cells["Price"].Value?.ToString()),
                    Remarks = Blank(r.Cells["Remarks"].Value?.ToString()),
                });
            }

            var issues = _session.ProjectBudget.ValidateBudget(_budget);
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

            Ui.Busy(this, () => _session.ProjectBudget.SaveBudget(_session.CurrentUser, _budget));
            ReloadVersions();
            Ui.Info(this, "保存しました。");
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void Fix()
    {
        if (_budget.BudgetId == 0)
        {
            Ui.Warn(this, "先に保存してください。");
            return;
        }

        if (!Ui.Confirm(this,
            $"第{_budget.Version}版 を確定し、有効な実行予算にします。" + Environment.NewLine
            + "確定した版は編集できなくなります。よろしいですか?")) return;

        Run(() =>
        {
            _session.ProjectBudget.FixBudget(_session.CurrentUser, _budget.BudgetId);
            ReloadVersions();
        });
    }

    private void Delete()
    {
        if (_budget.BudgetId == 0) { Ui.Warn(this, "保存されていない版です。"); return; }
        if (!Ui.Confirm(this, $"第{_budget.Version}版 を削除します。よろしいですか?")) return;

        Run(() =>
        {
            _session.ProjectBudget.DeleteBudget(_session.CurrentUser, _budget.BudgetId);
            ReloadVersions();
        });
    }

    private void Run(Action action)
    {
        try
        {
            Ui.Busy(this, action);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
