using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 予算の登録・編集。勘定科目ごとに 12 か月分を横に並べて入力する。
/// 年額を入れて「12 か月へ均等割り」を押すと、各月へ配分する。
/// </summary>
public sealed class BudgetEditForm : Form
{
    private readonly Session _session;
    private readonly Budget _budget;

    private readonly ComboBox _year = Ui.Combo(100);
    private readonly ComboBox _dept = Ui.Combo(180);
    private readonly TextBox _title = Ui.Text(360);
    private readonly TextBox _remarks = Ui.Text(360);
    private readonly DataGridView _grid = Ui.Grid();
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<Account> _accounts = new();

    public BudgetEditForm(Session session, Budget budget)
    {
        _session = session;
        _budget = budget;

        Text = budget.BudgetId == 0 ? "予算の作成" : $"予算の編集 - {budget.Title}";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(1500, 780);
        MinimumSize = new Size(1100, 640);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        Controls.Add(BuildGrid());
        Controls.Add(BuildBottom());
        Controls.Add(BuildHeader());
        Controls.Add(Ui.PageHeader("予算",
            "勘定科目ごとに 12 か月分を入力します。年額を入れて均等割りもできます。"));

        LoadMasters();
        LoadBudget();
    }

    private Panel BuildHeader()
    {
        var top = new Panel { Dock = DockStyle.Top, Height = 84, BackColor = Color.White, Padding = new Padding(14, 10, 14, 10) };
        top.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        void Add(Control c, int x, int y)
        {
            c.Location = new Point(x, y);
            top.Controls.Add(c);
        }

        Add(Ui.Caption("年度"), 16, 14);
        Add(_year, 66, 10);
        Add(Ui.Caption("部門"), 200, 14);
        Add(_dept, 250, 10);
        Add(Ui.Caption("名称"), 460, 14);
        Add(_title, 510, 10);

        Add(Ui.Caption("備考"), 16, 48);
        Add(_remarks, 66, 44);

        return top;
    }

    private Control BuildGrid()
    {
        var card = Ui.Card("明細");
        card.Dock = DockStyle.Fill;

        var accountCol = new DataGridViewComboBoxColumn
        {
            Name = "Account", HeaderText = "勘定科目", Width = 190,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };

        var cols = new List<DataGridViewColumn> { accountCol };
        for (var i = 1; i <= 12; i++) cols.Add(Ui.Col($"M{i:00}", $"{i}月目", 92, rightAlign: true));
        cols.Add(Ui.Col("Total", "年間合計", 110, rightAlign: true));
        cols.Add(Ui.Col("Remarks", "備考", 200));

        _grid.Columns.AddRange(cols.ToArray());
        _grid.Columns["Total"]!.ReadOnly = true;
        _grid.AllowUserToAddRows = true;
        _grid.AllowUserToDeleteRows = true;
        _grid.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
        _grid.DataError += (_, e) => e.ThrowException = false;
        _grid.CellEndEdit += (_, e) => UpdateRowTotal(e.RowIndex);

        card.Controls.Add(_grid);

        var tools = new Panel { Dock = DockStyle.Bottom, Height = 42, BackColor = Color.White };

        var spread = Ui.NormalButton("年額を12か月へ均等割り", 190);
        spread.Location = new Point(6, 6);
        spread.Click += (_, _) => SpreadEvenly();
        tools.Controls.Add(spread);

        var hint = new Label
        {
            Text = "選んだ行の「年間合計」に年額を入れてから押すと、各月へ配分します。",
            Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true, Location = new Point(206, 14),
        };
        tools.Controls.Add(hint);

        card.Controls.Add(tools);
        return card;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Ui.Surface, Padding = new Padding(12, 10, 12, 0) };

        var save = Ui.PrimaryButton("保存", 110);
        save.Click += (_, _) => Save();

        var cancel = Ui.NormalButton("閉じる", 90);
        cancel.Click += (_, _) => Close();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { save, cancel });

        _summary.Location = new Point(4, 16);
        var left = new Panel { Dock = DockStyle.Left, Width = 700, BackColor = Ui.Surface };
        left.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(left);
        return bottom;
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    private void LoadMasters()
    {
        foreach (var y in _session.Master.ListFiscalYears().Select(f => f.Year).OrderByDescending(y => y))
            _year.Items.Add(y);

        if (_year.Items.Count == 0) _year.Items.Add(DateTime.Today.Year);

        // C# 版の不具合を修正: 全社共通 (*) が選択肢に無く、全社共通の予算を開くと先頭の部門に変わり、
        // 保存するとその部門の予算になってしまっていた。全社共通も選べるようにする
        foreach (var d in _session.Master.ListDepartments(includeCommon: true)) _dept.Items.Add(d);

        // 予算に載せるのは損益に出る科目だけ (資産・負債は予算の対象にしない)
        _accounts = _session.Master.ListAccounts()
            .Where(a => a.StatementType == Codes.StPl && !a.IsControl && a.PlCategory != "SUMM")
            .ToList();

        var col = (DataGridViewComboBoxColumn)_grid.Columns["Account"]!;
        col.Items.Clear();
        foreach (var a in _accounts) col.Items.Add(Display(a));
    }

    private static string Display(Account a) => $"{a.AccountCode} {a.AccountName}";

    private void LoadBudget()
    {
        var b = _budget;

        _year.SelectedItem = _year.Items.Cast<object>().FirstOrDefault(y => (int)y == b.FiscalYear)
            ?? _year.Items[0];

        _dept.SelectedItem = _dept.Items.Cast<object>()
            .FirstOrDefault(x => x is Department d && d.DeptCode == b.DeptCode) ?? _dept.Items[0];

        _title.Text = b.Title;
        _remarks.Text = b.Remarks ?? "";

        _grid.Rows.Clear();
        foreach (var l in b.Lines)
        {
            var account = _accounts.FirstOrDefault(a => a.AccountCode == l.AccountCode);
            if (account is null) continue;

            var values = new List<object> { Display(account) };
            foreach (var m in l.Months) values.Add(m.ToString("0"));
            values.Add(l.TotalAmount.ToString("N0"));
            values.Add(l.Remarks ?? "");

            _grid.Rows.Add(values.ToArray());
        }

        if (b.BudgetId == 0 && string.IsNullOrWhiteSpace(_title.Text)) UpdateTitle();
        _year.SelectedIndexChanged += (_, _) => UpdateTitle();
        _dept.SelectedIndexChanged += (_, _) => UpdateTitle();

        UpdateSummary();
    }

    private void UpdateTitle()
    {
        if (_budget.BudgetId != 0) return;   // 既存の名称は勝手に書き換えない

        var year = _year.SelectedItem is int y ? y : DateTime.Today.Year;
        var dept = _dept.SelectedItem is Department d ? d.DeptName : "";
        _title.Text = $"{year}年度 {dept}予算";
    }

    /*================================================================
     * 入力の補助
     *==============================================================*/

    private void UpdateRowTotal(int rowIndex)
    {
        if (rowIndex < 0 || rowIndex >= _grid.Rows.Count) return;

        var row = _grid.Rows[rowIndex];
        if (row.IsNewRow) return;

        var total = 0m;
        for (var i = 1; i <= 12; i++)
            total += ParseMoney(row.Cells[$"M{i:00}"].Value);

        row.Cells["Total"].Value = total.ToString("N0");
        UpdateSummary();
    }

    private void SpreadEvenly()
    {
        if (_grid.CurrentRow is not { } row || row.IsNewRow)
        {
            Ui.Warn(this, "配分する行を選んでください。");
            return;
        }

        var annual = ParseMoney(row.Cells["Total"].Value);
        if (annual <= 0m)
        {
            Ui.Warn(this, "「年間合計」に年額を入れてから押してください。");
            return;
        }

        var line = new BudgetLine();
        line.SpreadEvenly(annual);

        for (var i = 0; i < 12; i++)
            row.Cells[$"M{i + 1:00}"].Value = line.Months[i].ToString("0");

        UpdateRowTotal(row.Index);
    }

    private static decimal ParseMoney(object? value)
    {
        var text = value?.ToString()?.Replace(",", "").Trim();
        return decimal.TryParse(text, out var d) ? d : 0m;
    }

    private void UpdateSummary()
    {
        decimal revenue = 0m, expense = 0m;

        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.IsNewRow) continue;

            var account = AccountOf(row);
            if (account is null) continue;

            var total = ParseMoney(row.Cells["Total"].Value);
            if (account.AccountType == Codes.TypeRevenue) revenue += total;
            else expense += total;
        }

        _summary.Text = $"収益 {revenue:N0} 円 − 費用 {expense:N0} 円 = 予算利益 {revenue - expense:N0} 円";
    }

    private Account? AccountOf(DataGridViewRow row)
    {
        var display = row.Cells["Account"].Value as string;
        return _accounts.FirstOrDefault(a => Display(a) == display);
    }

    /*================================================================
     * 保存
     *==============================================================*/

    private void Save()
    {
        try
        {
            var b = _budget;

            b.FiscalYear = _year.SelectedItem is int y ? y : DateTime.Today.Year;
            b.DeptCode = _dept.SelectedItem is Department d ? d.DeptCode : Codes.DeptCommon;
            b.Title = _title.Text.Trim();
            b.Remarks = _remarks.Text.Trim();
            b.Lines = ReadLines();

            var warnings = _session.Budgets.Validate(b).Where(i => !i.IsError).ToList();
            if (warnings.Count > 0 && !Ui.Confirm(this,
                string.Join(Environment.NewLine, warnings.Select(i => $"[{i.Target}] {i.Message}"))
                + Environment.NewLine + Environment.NewLine + "このまま保存しますか?"))
            {
                return;
            }

            Ui.Busy(this, () => _session.Budgets.Save(_session.CurrentUser, b));

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private List<BudgetLine> ReadLines()
    {
        var list = new List<BudgetLine>();

        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.IsNewRow) continue;

            var account = AccountOf(row);
            if (account is null) continue;

            var line = new BudgetLine
            {
                BudgetId = _budget.BudgetId,
                AccountCode = account.AccountCode,
                AccountName = account.AccountName,
                AccountType = account.AccountType,
                CostBehavior = account.CostBehavior,
                Remarks = row.Cells["Remarks"].Value?.ToString(),
            };

            for (var i = 0; i < 12; i++)
                line.Months[i] = ParseMoney(row.Cells[$"M{i + 1:00}"].Value);

            line.Recalculate();
            list.Add(line);
        }

        return list;
    }
}

/// <summary>既存の予算から、年度を変えて複製する。</summary>
public sealed class BudgetCopyForm : Form
{
    private readonly Session _session;
    private readonly Budget _source;
    private readonly ComboBox _year = Ui.Combo(100);
    private readonly NumericUpDown _rate = new()
    {
        Width = 90, Font = Ui.FontBase, DecimalPlaces = 1, Minimum = -90, Maximum = 200,
        TextAlign = HorizontalAlignment.Right,
    };

    public int NewFiscalYear { get; private set; }

    public BudgetCopyForm(Session session, Budget source)
    {
        _session = session;
        _source = source;

        Text = "予算の複製";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(560, 270);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        var card = Ui.Card("複製");
        card.Dock = DockStyle.Fill;

        var panel = new Panel { Dock = DockStyle.Fill, BackColor = Color.White };
        var y = 14;

        void Row(params Control[] items)
        {
            var x = 12;
            foreach (var c in items)
            {
                c.Location = new Point(x, c is Label ? y + 4 : y);
                panel.Controls.Add(c);
                x += c.Width + 10;
            }
            y += 34;
        }

        Row(Ui.Caption("複製元"), Ui.Value($"{source.Title} ({source.Lines.Count} 科目)"));
        Row(Ui.Caption("作成する年度"), _year);
        Row(Ui.Caption("増減率"), _rate, Ui.Value("%"));

        var hint = new Label
        {
            Text = "月ごとの形 (季節性) はそのままに、金額だけを増減させます。",
            Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true, Location = new Point(12, y + 4),
        };
        panel.Controls.Add(hint);

        card.Controls.Add(panel);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 56, BackColor = Ui.Surface, Padding = new Padding(12, 10, 12, 0) };
        var ok = Ui.PrimaryButton("作成", 110);
        ok.Click += (_, _) => Copy();
        var cancel = Ui.NormalButton("閉じる", 90);
        cancel.Click += (_, _) => Close();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Right, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { ok, cancel });
        bottom.Controls.Add(flow);

        Controls.Add(card);
        Controls.Add(bottom);
        Controls.Add(Ui.PageHeader("予算の複製", "前年度の予算をもとに、次年度の予算を作ります。"));

        foreach (var fy in session.Master.ListFiscalYears().Select(f => f.Year).OrderByDescending(v => v))
            _year.Items.Add(fy);

        _year.SelectedItem = _year.Items.Cast<object>().FirstOrDefault(v => (int)v == source.FiscalYear + 1)
            ?? _year.Items.Cast<object>().FirstOrDefault();
    }

    private void Copy()
    {
        try
        {
            if (_year.SelectedItem is not int year)
            {
                Ui.Warn(this, "作成する年度を選んでください。");
                return;
            }

            NewFiscalYear = year;

            Ui.Busy(this, () => _session.Budgets.CopyFrom(
                _session.CurrentUser, _source.BudgetId, year, _rate.Value));

            DialogResult = DialogResult.OK;
            Close();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }
}
