using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 製造ロットの発行と進行。
/// 新規のときは製品と数量から標準工順・構成品を写し、
/// 発行後は材料の払出・工程の完了・完成入庫をこの画面から行う。
/// </summary>
public sealed class LotEditForm : Form
{
    private readonly Session _session;
    private int _lotId;

    private readonly ComboBox _product = Ui.Combo(300);
    private readonly ComboBox _dept = Ui.Combo(180);
    private readonly TextBox _qty = Ui.Text(100);
    private readonly DateTimePicker _planDate = Ui.DatePicker();
    private readonly TextBox _remarks = Ui.Text(420);
    private readonly Label _lotNo = Ui.Value("(保存時に採番)");
    private readonly Label _status = new() { Font = Ui.FontBold, AutoSize = true };
    private readonly Label _cost = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };

    private readonly DataGridView _processes = Ui.Grid();
    private readonly DataGridView _materials = Ui.Grid();

    private Lot? _lot;

    public LotEditForm(Session session, int? lotId)
    {
        _session = session;
        _lotId = lotId ?? 0;

        Text = lotId is null ? "製造ロットの発行" : "製造ロット";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(1180, 780);
        MinimumSize = new Size(1000, 680);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        Controls.Add(BuildBody());
        Controls.Add(BuildBottom());
        Controls.Add(BuildHeader());
        Controls.Add(Ui.PageHeader("製造ロット",
            "材料の払出と工程の完了で原価が積み上がります。すべての工程が終わったら完成入庫を行ってください。"));

        LoadMasters();
        LoadLot();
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
        Add(top, Ui.Caption("ロット番号"), 16, y + 4);
        Add(top, _lotNo, 100, y + 4);
        Add(top, Ui.Caption("状態"), 280, y + 4);
        Add(top, _status, 330, y + 4);
        Add(top, Ui.Caption("製造予定日"), 460, y + 4);
        Add(top, _planDate, 540, y);
        y += 32;

        Add(top, Ui.Caption("製品"), 16, y + 4);
        _product.SelectedIndexChanged += (_, _) => RebuildFromProduct();
        Add(top, _product, 100, y);
        Add(top, Ui.Caption("計画数量"), 420, y + 4);
        _qty.TextAlign = HorizontalAlignment.Right;
        _qty.Text = "1";
        _qty.TextChanged += (_, _) => RebuildFromProduct();
        Add(top, _qty, 490, y);
        Add(top, Ui.Caption("部門"), 610, y + 4);
        Add(top, _dept, 660, y);
        y += 32;

        Add(top, Ui.Caption("備考"), 16, y + 4);
        Add(top, _remarks, 100, y);

        return top;
    }

    private Control BuildBody()
    {
        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Ui.Surface,
        };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52f));
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48f));

        var processCard = Ui.Card("工程");
        processCard.Dock = DockStyle.Fill;
        _processes.Columns.AddRange(
            Ui.Col("No", "順", 44, rightAlign: true),
            Ui.Col("Process", "工程", 130),
            Ui.Col("Plan", "標準時間", 88, rightAlign: true),
            Ui.Col("Actual", "実績時間", 88, rightAlign: true),
            Ui.MoneyCol("Labor", "労務費", 104),
            Ui.MoneyCol("Overhead", "製造経費", 104),
            Ui.Col("Worker", "作業者", 100),
            Ui.Col("Output", "完了時の状態", 100),
            Ui.Col("Status", "状態", 72));
        _processes.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) CompleteProcess(); };
        processCard.Controls.Add(_processes);

        var materialCard = Ui.Card("材料");
        materialCard.Dock = DockStyle.Fill;
        _materials.Columns.AddRange(
            Ui.Col("No", "順", 44, rightAlign: true),
            Ui.Col("Product", "材料", 200),
            Ui.Col("Qty", "数量", 80, rightAlign: true),
            Ui.Col("Unit", "単位", 60),
            Ui.MoneyCol("UnitCost", "払出単価", 110),
            Ui.MoneyCol("Amount", "金額", 110),
            Ui.Col("Issued", "払出日", 96));
        materialCard.Controls.Add(_materials);

        layout.Controls.Add(processCard, 0, 0);
        layout.Controls.Add(materialCard, 1, 0);
        return layout;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 92, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var save = Ui.PrimaryButton("保存", 100);
        save.Click += (_, _) => Save();

        var release = Ui.NormalButton("製造指示", 100);
        release.Click += (_, _) => Release();

        var issue = Ui.NormalButton("材料を払い出す", 140);
        issue.Click += (_, _) => IssueMaterials();

        var complete = Ui.NormalButton("工程を完了", 110);
        complete.Click += (_, _) => CompleteProcess();

        var finish = Ui.NormalButton("完成入庫", 100);
        finish.Click += (_, _) => CompleteLot();

        var close = Ui.NormalButton("閉じる", 90);
        close.Click += (_, _) => { DialogResult = DialogResult.OK; Close(); };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { save, release, issue, complete, finish, close });
        bottom.Controls.Add(flow);

        // C# 版の不具合を修正: 幅 620 では既定の画面幅 (1180) でボタンの列と重なり「完成入庫」「閉じる」が隠れていた。
        // ボタンの右に収まる幅にし、原価の文字が長いときは折り返す。
        _cost.Location = new Point(0, 16);
        _cost.MaximumSize = new Size(470, 0);
        var right = new Panel { Dock = DockStyle.Right, Width = 480, BackColor = Ui.Surface };
        right.Controls.Add(_cost);
        bottom.Controls.Add(right);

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
        foreach (var p in _session.Product.ListProducts()) _product.Items.Add(p);
        foreach (var d in _session.Master.ListDepartments()) _dept.Items.Add(d);

        foreach (var item in _dept.Items)
            if (item is Department d && d.DeptCode == _session.CurrentUser.DeptCode) _dept.SelectedItem = item;

        if (_dept.SelectedIndex < 0 && _dept.Items.Count > 0) _dept.SelectedIndex = 0;
        _planDate.Value = DateTime.Today;
    }

    private void LoadLot()
    {
        if (_lotId == 0)
        {
            if (_product.Items.Count > 0) _product.SelectedIndex = 0;
            _status.Text = "新規";
            _status.ForeColor = Ui.TextMain;
            return;
        }

        _lot = _session.Manufacturing.GetLot(_lotId);
        if (_lot is null)
        {
            Ui.Warn(this, "ロットが見つかりません。");
            Close();
            return;
        }

        Text = $"製造ロット - {_lot.LotNo}";
        _lotNo.Text = _lot.LotNo;
        _status.Text = _lot.StatusName;
        _status.ForeColor = _lot.Status switch
        {
            Codes.LotFinished => Ui.Accent,
            Codes.LotWip or Codes.LotSemi => Ui.Warning,
            Codes.LotCanceled => Ui.TextSub,
            _ => Ui.TextMain,
        };

        foreach (var item in _product.Items)
            if (item is Product p && p.ProductCode == _lot.ProductCode) _product.SelectedItem = item;
        foreach (var item in _dept.Items)
            if (item is Department d && d.DeptCode == _lot.DeptCode) _dept.SelectedItem = item;

        _qty.Text = _lot.PlannedQty.ToString("0.##");
        _planDate.Value = _lot.PlanDate;
        _remarks.Text = _lot.Remarks ?? "";

        var editable = _lot.IsEditable;
        _product.Enabled = editable;
        _qty.ReadOnly = !editable;
        _dept.Enabled = editable;
        _planDate.Enabled = editable;

        BindGrids();
    }

    private void BindGrids()
    {
        _processes.Rows.Clear();
        _materials.Rows.Clear();

        if (_lot is null) return;

        foreach (var p in _lot.Processes)
        {
            var i = _processes.Rows.Add(
                p.LineNo, p.ProcessName ?? p.ProcessCode, p.PlanHours, p.ActualHours,
                p.LaborCost, p.OverheadCost, p.UserName ?? "", p.OutputStateName, p.StatusName);
            _processes.Rows[i].Tag = p.LotProcessId;

            _processes.Rows[i].Cells["Status"].Style.ForeColor = p.Status switch
            {
                Codes.ProcDone => Ui.Accent,
                Codes.ProcRunning => Ui.Warning,
                _ => Ui.TextMain,
            };
            if (p.Status == Codes.ProcDone && p.HourDifference > 0)
                _processes.Rows[i].Cells["Actual"].Style.ForeColor = Ui.Warning;
        }

        foreach (var m in _lot.Materials)
        {
            var i = _materials.Rows.Add(
                m.LineNo, $"{m.ProductCode} {m.ProductName}", m.Quantity, m.UnitName ?? "",
                m.UnitCost, m.Amount, m.IssuedDate?.ToString("yyyy/MM/dd") ?? "");
            _materials.Rows[i].Tag = m.LotMaterialId;

            if (!m.IsIssued) _materials.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
        }

        UpdateCost();
    }

    private void UpdateCost()
    {
        if (_lot is null)
        {
            _cost.Text = "";
            return;
        }

        _cost.Text = $"材料費 {_lot.MaterialCost:N0} + 労務費 {_lot.LaborCost:N0} + 製造経費 {_lot.OverheadCost:N0}"
            + $" = 原価 {_lot.TotalCost:N0} 円"
            + (_lot.CompletedQty > 0 ? $"   完成単価 {_lot.UnitCost:N2} 円" : "");
    }

    /// <summary>製品や数量を変えたとき、標準工順と構成品を組み直す (新規のときだけ)。</summary>
    private void RebuildFromProduct()
    {
        if (_lotId != 0 || _product.SelectedItem is not Product product) return;

        var qty = ParseDecimal(_qty.Text);
        if (qty <= 0m) return;

        try
        {
            var dept = (_dept.SelectedItem as Department)?.DeptCode ?? _session.CurrentUser.DeptCode;
            _lot = _session.Manufacturing.BuildLot(product.ProductCode, qty, dept, _planDate.Value.Date);
            BindGrids();
        }
        catch (Exception)
        {
            // 組み立てられない製品 (構成も工順も無い) は空のままにする
            _lot = null;
            _processes.Rows.Clear();
            _materials.Rows.Clear();
        }
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void Save()
    {
        try
        {
            if (_product.SelectedItem is not Product product)
            {
                Ui.Warn(this, "製品を選択してください。");
                return;
            }

            var dept = (_dept.SelectedItem as Department)?.DeptCode ?? _session.CurrentUser.DeptCode;
            var qty = ParseDecimal(_qty.Text);

            if (_lotId == 0)
            {
                _lot ??= _session.Manufacturing.BuildLot(product.ProductCode, qty, dept, _planDate.Value.Date);

                if (_lot.Processes.Count == 0)
                {
                    Ui.Warn(this, "この製品には標準工順が登録されていません。工程マスタで登録してください。");
                    return;
                }
            }

            if (_lot is null) return;

            _lot.ProductCode = product.ProductCode;
            _lot.DeptCode = dept;
            _lot.PlannedQty = qty;
            _lot.PlanDate = _planDate.Value.Date;
            _lot.Remarks = string.IsNullOrWhiteSpace(_remarks.Text) ? null : _remarks.Text.Trim();

            Ui.Busy(this, () => _lotId = _session.Manufacturing.SaveLot(_session.CurrentUser, _lot));

            LoadLot();
            Ui.Info(this, $"保存しました。ロット番号 : {_lot?.LotNo}");
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void Release()
    {
        if (_lotId == 0) { Ui.Warn(this, "先に保存してください。"); return; }

        if (!Ui.Confirm(this, "製造指示を出します。よろしいですか?")) return;

        Run(() =>
        {
            _session.Manufacturing.ReleaseLot(_session.CurrentUser, _lotId);
            LoadLot();
        });
    }

    private void IssueMaterials()
    {
        if (_lotId == 0) { Ui.Warn(this, "先に保存してください。"); return; }

        var pending = _lot?.Materials.Where(m => !m.IsIssued).ToList() ?? new List<LotMaterial>();
        if (pending.Count == 0)
        {
            Ui.Warn(this, "払い出す材料がありません。");
            return;
        }

        var detail = string.Join(Environment.NewLine,
            pending.Select(m => $"　{m.ProductCode} {m.ProductName} : {m.Quantity:N2} {m.UnitName}"));

        if (!Ui.Confirm(this,
            "次の材料を在庫から払い出します。" + Environment.NewLine + Environment.NewLine + detail
            + Environment.NewLine + Environment.NewLine
            + "払出単価は在庫の移動平均単価を使います。よろしいですか?")) return;

        Run(() =>
        {
            _session.Manufacturing.IssueMaterials(_session.CurrentUser, _lotId, DateTime.Today);
            LoadLot();
            Ui.Info(this, "材料を払い出しました。");
        });
    }

    private void CompleteProcess()
    {
        if (_lotId == 0) { Ui.Warn(this, "先に保存してください。"); return; }

        if (_processes.CurrentRow?.Tag is not int lotProcessId)
        {
            Ui.Warn(this, "完了する工程を選択してください。");
            return;
        }

        var process = _lot?.Processes.FirstOrDefault(p => p.LotProcessId == lotProcessId);
        if (process is null) return;

        if (process.Status == Codes.ProcDone)
        {
            Ui.Warn(this, "この工程は既に完了しています。");
            return;
        }

        using var dlg = new ProcessCompleteForm(_session, process);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        Run(() =>
        {
            _session.Manufacturing.CompleteProcess(_session.CurrentUser, lotProcessId,
                dlg.ActualHours, dlg.WorkerUserId, dlg.Remarks);
            LoadLot();
        });
    }

    private void CompleteLot()
    {
        if (_lotId == 0) { Ui.Warn(this, "先に保存してください。"); return; }
        if (_lot is null) return;

        var remaining = _lot.Processes.Count(p => p.Status is Codes.ProcWaiting or Codes.ProcRunning);
        if (remaining > 0)
        {
            Ui.Warn(this, $"未完了の工程が {remaining} 件あります。先に工程を完了してください。");
            return;
        }

        var input = Prompt("完成数量を入力してください", _lot.PlannedQty.ToString("0.##"));
        if (input is null) return;

        var completed = ParseDecimal(input);
        if (completed <= 0m)
        {
            Ui.Warn(this, "完成数量は 0 より大きい値にしてください。");
            return;
        }

        var defect = _lot.PlannedQty - completed;
        if (defect < 0m) defect = 0m;

        if (!Ui.Confirm(this,
            $"完成数量 {completed:N2} / 不良 {defect:N2}" + Environment.NewLine
            + $"原価 {_lot.TotalCost:N0} 円 → 完成単価 {(completed > 0 ? _lot.TotalCost / completed : 0m):N2} 円"
            + Environment.NewLine + Environment.NewLine
            + "製品在庫へ受け入れ、仕掛品から製品への振替仕訳を起票します。よろしいですか?")) return;

        Run(() =>
        {
            _session.Manufacturing.CompleteLot(_session.CurrentUser, _lotId, completed, defect,
                DateTime.Today, postJournal: true);
            LoadLot();
            Ui.Info(this, "完成入庫しました。");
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

    private string? Prompt(string message, string initial)
    {
        using var dlg = new Form
        {
            Text = "入力",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            Size = new Size(460, 180),
            BackColor = Ui.Surface,
            Font = Ui.FontBase,
        };
        Ui.ApplyIcon(dlg);

        var label = new Label { Text = message, AutoSize = true, Location = new Point(16, 16), Font = Ui.FontBase };
        var text = Ui.Text(400);
        text.Location = new Point(16, 46);
        text.Text = initial;
        text.TextAlign = HorizontalAlignment.Right;

        var ok = Ui.PrimaryButton("OK", 100);
        ok.Location = new Point(212, 92);
        ok.DialogResult = DialogResult.OK;

        var cancel = Ui.NormalButton("キャンセル", 100);
        cancel.Location = new Point(320, 92);
        cancel.DialogResult = DialogResult.Cancel;

        dlg.Controls.AddRange(new Control[] { label, text, ok, cancel });
        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;

        return dlg.ShowDialog(this) == DialogResult.OK ? text.Text.Trim() : null;
    }

    private static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;
}

/// <summary>工程完了の入力ダイアログ。</summary>
public sealed class ProcessCompleteForm : Form
{
    private readonly TextBox _hours = Ui.Text(100);
    private readonly ComboBox _worker = Ui.Combo(200);
    private readonly TextBox _remarks = Ui.Text(320);
    private readonly Label _info = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    public decimal ActualHours { get; private set; }
    public int? WorkerUserId { get; private set; }
    public string? Remarks { get; private set; }

    public ProcessCompleteForm(Session session, LotProcess process)
    {
        Text = "工程の完了";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ClientSize = new Size(560, 260);
        BackColor = Color.White;
        Font = Ui.FontBase;

        var heading = Ui.Heading($"{process.LineNo}. {process.ProcessName}");
        heading.Location = new Point(24, 20);
        Controls.Add(heading);

        var y = 72;
        Add(Ui.Caption("実績時間"), 24, y + 4);
        _hours.TextAlign = HorizontalAlignment.Right;
        _hours.Text = process.PlanHours.ToString("0.##");
        _hours.TextChanged += (_, _) => UpdateInfo(session, process);
        Add(_hours, 110, y);
        Add(Ui.Value($"時間  (標準 {process.PlanHours:0.##} 時間)"), 220, y + 4);
        y += 34;

        Add(Ui.Caption("作業者"), 24, y + 4);
        _worker.Items.Add("(未指定)");
        foreach (var u in session.Master.ListUsers()) _worker.Items.Add(u);
        _worker.SelectedIndex = 0;
        foreach (var item in _worker.Items)
            if (item is Core.Models.User u && u.UserId == session.CurrentUser.UserId) _worker.SelectedItem = item;
        Add(_worker, 110, y);
        y += 34;

        _info.Location = new Point(110, y);
        Controls.Add(_info);
        y += 30;

        Add(Ui.Caption("備考"), 24, y + 4);
        Add(_remarks, 110, y);

        var ok = Ui.PrimaryButton("完了", 110);
        ok.Location = new Point(310, 200);
        ok.Click += (_, _) =>
        {
            ActualHours = ParseDecimal(_hours.Text);
            WorkerUserId = (_worker.SelectedItem as Core.Models.User)?.UserId;
            Remarks = string.IsNullOrWhiteSpace(_remarks.Text) ? null : _remarks.Text.Trim();
            DialogResult = DialogResult.OK;
            Close();
        };
        Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Location = new Point(430, 200);
        cancel.DialogResult = DialogResult.Cancel;
        Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;

        UpdateInfo(session, process);
    }

    private void Add(Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        Controls.Add(child);
    }

    private void UpdateInfo(Session session, LotProcess process)
    {
        var hours = ParseDecimal(_hours.Text);
        var master = session.Manufacturing.GetProcess(process.ProcessCode);

        if (master is null)
        {
            _info.Text = "";
            return;
        }

        var labor = decimal.Round(hours * master.HourlyRate, 0, MidpointRounding.AwayFromZero);
        var overhead = decimal.Round(hours * master.OverheadRate, 0, MidpointRounding.AwayFromZero);

        _info.Text = $"労務費 {labor:N0} 円 (賃率 {master.HourlyRate:N0}/時) + "
            + $"製造経費 {overhead:N0} 円 = {labor + overhead:N0} 円";
        _info.ForeColor = hours > process.PlanHours ? Ui.Warning : Ui.TextSub;
    }

    private static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;
}
