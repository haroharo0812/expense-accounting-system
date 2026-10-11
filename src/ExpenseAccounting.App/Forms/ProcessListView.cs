using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 工程マスタ。工程ごとの賃率・製造経費率と、製品ごとの標準工順を登録する。
/// </summary>
public sealed class ProcessListView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly DataGridView _routeGrid = Ui.Grid();
    private readonly ComboBox _product = Ui.Combo(300);
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<Process> _rows = new();

    public ProcessListView(Session session) : base(session)
    {
        var header = Ui.PageHeader("工程マスタ",
            "製造の工程と、1 時間あたりの賃率・製造経費率を登録します。製品ごとの標準工順もここで設定します。");

        var card = Ui.Card("工程");
        card.Dock = DockStyle.Fill;
        _grid.Columns.AddRange(
            Ui.Col("Code", "工程コード", 110),
            Ui.Col("Name", "工程名", 200),
            Ui.Col("Dept", "担当部門", 130),
            Ui.MoneyCol("Rate", "賃率 (円/時)", 120),
            Ui.MoneyCol("Overhead", "製造経費率 (円/時)", 140),
            Ui.MoneyCol("Total", "合計 (円/時)", 120),
            Ui.Col("Output", "完了時の状態", 110),
            Ui.Col("Description", "説明", 280),
            Ui.Col("Active", "状態", 64));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Edit(); };
        card.Controls.Add(_grid);

        var routeCard = Ui.Card("製品ごとの標準工順");
        routeCard.Dock = DockStyle.Bottom;
        routeCard.Height = 240;

        var routeHeader = new Panel { Dock = DockStyle.Top, Height = 40, BackColor = Color.White };
        var label = Ui.Caption("製品");
        label.Location = new Point(8, 12);
        routeHeader.Controls.Add(label);
        _product.Location = new Point(50, 8);
        _product.SelectedIndexChanged += (_, _) => ReloadRoute();
        routeHeader.Controls.Add(_product);

        var saveRoute = Ui.NormalButton("工順を保存", 120);
        saveRoute.Location = new Point(370, 7);
        saveRoute.Click += (_, _) => SaveRoute();
        routeHeader.Controls.Add(saveRoute);

        var processCol = new DataGridViewComboBoxColumn
        {
            Name = "Process", HeaderText = "工程", Width = 200,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };

        _routeGrid.Columns.AddRange(
            Ui.Col("No", "順", 44, rightAlign: true),
            processCol,
            Ui.Col("Hours", "標準時間 (1個あたり)", 150, rightAlign: true),
            Ui.Col("Remarks", "備考", 300));
        _routeGrid.Columns["No"]!.ReadOnly = true;
        _routeGrid.AllowUserToAddRows = true;
        _routeGrid.AllowUserToDeleteRows = true;
        _routeGrid.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;
        _routeGrid.DataError += (_, e) => e.ThrowException = false;

        routeCard.Controls.Add(_routeGrid);
        routeCard.Controls.Add(routeHeader);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("工程を登録", 110);
        newBtn.Click += (_, _) => NewProcess();

        var editBtn = Ui.NormalButton("編集", 80);
        editBtn.Click += (_, _) => Edit();

        var deleteBtn = Ui.NormalButton("削除", 80);
        deleteBtn.Click += (_, _) => Delete();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { newBtn, editBtn, deleteBtn });

        _summary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 400, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);

        // 狭い窓 (メイン画面が最小のとき) でボタンと右の表示が重ならないよう、並びきらなければ 2 行にする
        G5aLayout.StackBottom(bottom, flow, right, 48, 26, 16);

        Controls.Add(card);
        Controls.Add(bottom);
        Controls.Add(routeCard);
        Controls.Add(header);
    }

    public override void ReloadData()
    {
        _rows = Session.Manufacturing.ListProcesses(activeOnly: false);

        _grid.Rows.Clear();
        foreach (var p in _rows)
        {
            var i = _grid.Rows.Add(
                p.ProcessCode, p.ProcessName, p.DeptName ?? "", p.HourlyRate, p.OverheadRate,
                p.TotalRate, p.OutputStateName, p.Description ?? "", p.IsActive ? "有効" : "無効");
            _grid.Rows[i].Tag = p.ProcessCode;

            if (!p.IsActive) _grid.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
        }

        if (_product.Items.Count == 0)
        {
            foreach (var p in Session.Product.ListProducts()) _product.Items.Add(p);

            var routeCol = (DataGridViewComboBoxColumn)_routeGrid.Columns["Process"]!;
            routeCol.Items.Clear();
            foreach (var p in _rows.Where(p => p.IsActive))
                routeCol.Items.Add(p.ProcessCode + " " + p.ProcessName);

            if (_product.Items.Count > 0) _product.SelectedIndex = 0;
        }

        _summary.Text = $"{_rows.Count} 工程   平均加工費 "
            + $"{(_rows.Count == 0 ? 0 : _rows.Average(p => p.TotalRate)):N0} 円/時";

        ReloadRoute();
    }

    private void ReloadRoute()
    {
        _routeGrid.Rows.Clear();
        if (_product.SelectedItem is not Product product) return;

        foreach (var r in Session.Manufacturing.ListProductProcesses(product.ProductCode))
        {
            _routeGrid.Rows.Add(r.LineNo, r.ProcessCode + " " + r.ProcessName,
                r.StandardHours, r.Remarks ?? "");
        }
    }

    private Process? Selected()
    {
        if (_grid.CurrentRow?.Tag is not string code)
        {
            Ui.Warn(this, "対象の工程を選択してください。");
            return null;
        }
        return _rows.FirstOrDefault(p => p.ProcessCode == code);
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void NewProcess()
    {
        Run(() =>
        {
            using var f = new ProcessEditForm(Session, new Process(), isNew: true);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void Edit()
    {
        if (Selected() is not { } row) return;

        Run(() =>
        {
            using var f = new ProcessEditForm(Session, row, isNew: false);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void Delete()
    {
        if (Selected() is not { } row) return;
        if (!Ui.Confirm(this, $"{row.ProcessCode} {row.ProcessName} を削除します。よろしいですか?")) return;

        Run(() =>
        {
            Session.Manufacturing.DeleteProcess(Session.CurrentUser, row.ProcessCode);
            ReloadData();
        });
    }

    private void SaveRoute()
    {
        if (_product.SelectedItem is not Product product)
        {
            Ui.Warn(this, "製品を選んでください。");
            return;
        }

        Run(() =>
        {
            var list = new List<ProductProcess>();

            foreach (DataGridViewRow r in _routeGrid.Rows)
            {
                if (r.IsNewRow) continue;

                var display = r.Cells["Process"].Value as string;
                if (string.IsNullOrWhiteSpace(display)) continue;

                list.Add(new ProductProcess
                {
                    ProductCode = product.ProductCode,
                    ProcessCode = display.Split(' ')[0],
                    StandardHours = ParseDecimal(r.Cells["Hours"].Value?.ToString()),
                    Remarks = string.IsNullOrWhiteSpace(r.Cells["Remarks"].Value?.ToString())
                        ? null : r.Cells["Remarks"].Value!.ToString()!.Trim(),
                });
            }

            Session.Manufacturing.SaveProductProcesses(Session.CurrentUser, product.ProductCode, list);
            ReloadRoute();
            Ui.Info(this, $"{product.ProductName} の標準工順を保存しました ({list.Count} 工程)。");
        });
    }

    private static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;
}

/// <summary>工程マスタの入力ダイアログ。</summary>
public sealed class ProcessEditForm : Form
{
    private readonly Session _session;
    private readonly Process _process;
    private readonly bool _isNew;

    private readonly TextBox _code = Ui.Text(140);
    private readonly TextBox _name = Ui.Text(260);
    private readonly ComboBox _dept = Ui.Combo(180);
    private readonly TextBox _rate = Ui.Text(120);
    private readonly TextBox _overhead = Ui.Text(120);
    private readonly ComboBox _output = Ui.Combo(160);
    private readonly TextBox _description = Ui.Text(380);
    private readonly TextBox _order = Ui.Text(80);
    private readonly CheckBox _active = new() { Text = "有効", AutoSize = true, Font = Ui.FontBase, Checked = true };
    private readonly Label _info = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    public ProcessEditForm(Session session, Process process, bool isNew)
    {
        _session = session;
        _process = process;
        _isNew = isNew;

        Text = isNew ? "工程の登録" : $"工程の編集 - {process.ProcessName}";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ClientSize = new Size(640, 400);
        BackColor = Color.White;
        Font = Ui.FontBase;

        var heading = Ui.Heading(isNew ? "工程の登録" : "工程の編集");
        heading.Location = new Point(24, 20);
        Controls.Add(heading);

        var y = 70;
        Add(Ui.Caption("工程コード"), 24, y + 4);
        _code.Enabled = isNew;
        _code.Text = process.ProcessCode;
        Add(_code, 130, y);
        Add(_active, 300, y + 4);
        y += 34;

        Add(Ui.Caption("工程名"), 24, y + 4);
        _name.Text = process.ProcessName;
        Add(_name, 130, y);
        y += 34;

        Add(Ui.Caption("担当部門"), 24, y + 4);
        _dept.Items.Add("(未指定)");
        foreach (var d in session.Master.ListDepartments()) _dept.Items.Add(d);
        _dept.SelectedIndex = 0;
        foreach (var item in _dept.Items)
            if (item is Department d && d.DeptCode == process.DeptCode) _dept.SelectedItem = item;
        Add(_dept, 130, y);
        y += 34;

        Add(Ui.Caption("賃率"), 24, y + 4);
        _rate.TextAlign = HorizontalAlignment.Right;
        _rate.Text = ((long)process.HourlyRate).ToString("N0");
        _rate.TextChanged += (_, _) => UpdateInfo();
        Add(_rate, 130, y);
        Add(Ui.Value("円/時"), 258, y + 4);

        Add(Ui.Caption("製造経費率"), 320, y + 4);
        _overhead.TextAlign = HorizontalAlignment.Right;
        _overhead.Text = ((long)process.OverheadRate).ToString("N0");
        _overhead.TextChanged += (_, _) => UpdateInfo();
        Add(_overhead, 410, y);
        Add(Ui.Value("円/時"), 538, y + 4);
        y += 30;

        _info.Location = new Point(130, y);
        Controls.Add(_info);
        y += 30;

        Add(Ui.Caption("完了時の状態"), 24, y + 4);
        _output.FormattingEnabled = true;
        _output.Items.AddRange(new object[] { Codes.StockWip, Codes.StockSemi, Codes.StockFinished });
        _output.Format += (s, e) => e.Value = Codes.StockStateName((string)e.ListItem!);
        _output.SelectedItem = process.OutputState;
        if (_output.SelectedIndex < 0) _output.SelectedIndex = 0;
        Add(_output, 130, y);

        Add(Ui.Caption("表示順"), 320, y + 4);
        _order.TextAlign = HorizontalAlignment.Right;
        _order.Text = process.DisplayOrder.ToString();
        Add(_order, 390, y);
        y += 34;

        Add(Ui.Caption("説明"), 24, y + 4);
        _description.Text = process.Description ?? "";
        Add(_description, 130, y);

        _active.Checked = process.IsActive;

        var save = Ui.PrimaryButton("保存", 110);
        save.Location = new Point(400, 340);
        save.Click += (_, _) => Save();
        Controls.Add(save);

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Location = new Point(518, 340);
        cancel.DialogResult = DialogResult.Cancel;
        Controls.Add(cancel);

        AcceptButton = save;
        CancelButton = cancel;

        UpdateInfo();
    }

    private void Add(Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        Controls.Add(child);
    }

    private void UpdateInfo()
    {
        var rate = ParseDecimal(_rate.Text);
        var overhead = ParseDecimal(_overhead.Text);
        _info.Text = $"1 時間あたりの加工費 {rate + overhead:N0} 円 (賃率 + 製造経費率)";
    }

    private void Save()
    {
        try
        {
            _process.ProcessCode = _code.Text.Trim();
            _process.ProcessName = _name.Text.Trim();
            _process.DeptCode = (_dept.SelectedItem as Department)?.DeptCode;
            _process.HourlyRate = ParseDecimal(_rate.Text);
            _process.OverheadRate = ParseDecimal(_overhead.Text);
            _process.OutputState = _output.SelectedItem as string ?? Codes.StockWip;
            _process.Description = string.IsNullOrWhiteSpace(_description.Text) ? null : _description.Text.Trim();
            _process.DisplayOrder = int.TryParse(_order.Text, out var o) && o > 0 ? o : 100;
            _process.IsActive = _active.Checked;

            Ui.Busy(this, () => _session.Manufacturing.SaveProcess(_session.CurrentUser, _process, _isNew));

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
