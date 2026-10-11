using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 外注加工 (委託生産)。委託先へ加工を頼み、必要なら材料を支給する。
///
///   無償支給 : 材料の所有権は自社のまま。加工賃だけを払う
///   有償支給 : 材料を売り、加工後に加工賃を上乗せして買い戻す
///   支給なし : 材料も委託先が手配する
/// </summary>
public sealed class SubcontractView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly DataGridView _lines = Ui.Grid();
    private readonly ComboBox _status = Ui.Combo(120);
    private readonly CheckBox _overdueOnly = new() { Text = "納期切れだけ", Font = Ui.FontBase, AutoSize = true };
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<SubcontractOrder> _rows = new();
    private SubcontractOrder? _current;

    public SubcontractView(Session session) : base(session)
    {
        var header = Ui.PageHeader("外注加工",
            "委託先へ加工を依頼し、材料の支給と受入を管理します。有償支給と無償支給のどちらにも対応します。");

        _grid.Columns.AddRange(
            Ui.Col("No", "外注番号", 130),
            Ui.Col("Partner", "委託先", 180),
            Ui.Col("Workcenter", "作業区", 130),
            Ui.Col("Product", "品目", 200),
            Ui.Col("Process", "工程", 120),
            Ui.Col("Lot", "ロット", 120),
            Ui.Col("Qty", "委託数", 90, rightAlign: true),
            Ui.Col("Received", "受入", 90, rightAlign: true),
            Ui.Col("Defect", "不良", 80, rightAlign: true),
            Ui.Col("Supply", "支給", 90),
            Ui.MoneyCol("Fee", "加工賃", 120),
            Ui.Col("Order", "委託日", 100),
            Ui.Col("Due", "納期", 100),
            Ui.Col("Status", "状態", 80));
        _grid.SelectionChanged += (_, _) => ShowDetail();
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Edit(); };

        var card = Ui.Card("外注加工");
        card.Dock = DockStyle.Fill;
        card.Controls.Add(_grid);

        _lines.Columns.AddRange(
            Ui.Col("Product", "支給する材料", 150),
            Ui.Col("Name", "品名", 240),
            Ui.Col("Qty", "支給数量", 100, rightAlign: true),
            Ui.Col("Unit", "単位", 60),
            Ui.MoneyCol("Price", "単価", 110),
            Ui.MoneyCol("Amount", "金額", 120),
            Ui.Col("Supplied", "支給日", 100));

        var lineCard = Ui.Card("支給明細");
        lineCard.Dock = DockStyle.Bottom;
        lineCard.Height = 200;
        lineCard.Controls.Add(_lines);

        Controls.Add(card);
        Controls.Add(BuildBottom());
        Controls.Add(lineCard);
        Controls.Add(BuildFilter());
        Controls.Add(header);
    }

    private Panel BuildFilter()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface };

        var l = Ui.Caption("状態");
        l.Location = new Point(0, 14);
        panel.Controls.Add(l);

        _status.Items.AddRange(new object[] { "すべて", "作成中", "発注済", "支給済", "受入済", "完了", "取消" });
        _status.SelectedIndex = 0;
        _status.SelectedIndexChanged += (_, _) => ReloadData();
        _status.Location = new Point(40, 10);
        panel.Controls.Add(_status);

        _overdueOnly.CheckedChanged += (_, _) => ReloadData();
        _overdueOnly.Location = new Point(180, 14);
        panel.Controls.Add(_overdueOnly);

        return panel;
    }

    private Panel BuildBottom()
    {
        // 集計を最後のボタンの右に固定していたため、最小の窓で右端から切れていた。
        // ボタンと集計を折り返す列にする (並びと間隔は今までと同じ)
        var bottom = G5bLayout.WrapBar(DockStyle.Bottom, Ui.Surface, new Padding(0, 7, 0, 3));

        var add = Ui.PrimaryButton("新規作成", 100);
        add.Click += (_, _) => Edit(isNew: true);

        var edit = Ui.NormalButton("編集", 90);
        edit.Click += (_, _) => Edit();

        var place = Ui.NormalButton("発注", 90);
        place.Click += (_, _) => Place();

        var supply = Ui.NormalButton("材料を支給", 110);
        supply.Click += (_, _) => Supply();

        var receive = Ui.PrimaryButton("受入", 90);
        receive.Click += (_, _) => Receive();

        var cancel = Ui.DangerButton("取消", 90);
        cancel.Click += (_, _) => Cancel();

        foreach (var b in new[] { add, edit, place, supply, receive, cancel })
        {
            b.Margin = new Padding(0, 3, 8, 3);
            bottom.Controls.Add(b);
        }

        _summary.Margin = new Padding(12, 11, 0, 3);
        bottom.Controls.Add(_summary);
        return bottom;
    }

    public override void ReloadData()
    {
        var keep = _current?.SubcontractId;

        var filter = new SubcontractFilter
        {
            Status = _status.SelectedIndex switch
            {
                1 => Codes.SbcDraft,
                2 => Codes.SbcOrdered,
                3 => Codes.SbcSupplied,
                4 => Codes.SbcReceived,
                5 => Codes.SbcClosed,
                6 => Codes.SbcCanceled,
                _ => null,
            },
            OverdueOnly = _overdueOnly.Checked,
        };

        _rows = Session.Production.SearchSubcontracts(filter);
        _grid.Rows.Clear();

        foreach (var s in _rows)
        {
            var i = Ui.AddRow(_grid, s.SubcontractNo, s.PartnerName ?? "", s.WorkcenterName ?? "",
                s.ProductName ?? s.ProductCode, s.ProcessName ?? "", s.LotNo ?? "",
                s.OrderQty.ToString("N0"), s.ReceivedQty.ToString("N0"), s.DefectQty.ToString("N0"),
                s.SupplyTypeName, s.ProcessingFee,
                s.OrderDate.ToString("yyyy/MM/dd"), s.DueDate?.ToString("yyyy/MM/dd") ?? "",
                s.StatusName);

            _grid.Rows[i].Tag = s.SubcontractId;

            if (s.IsOverdue)
            {
                _grid.Rows[i].Cells["Due"].Style.ForeColor = Ui.Danger;
                _grid.Rows[i].Cells["Due"].Style.Font = Ui.FontBold;
            }
            if (s.DefectQty > 0) _grid.Rows[i].Cells["Defect"].Style.ForeColor = Ui.Warning;

            _grid.Rows[i].Cells["Status"].Style.ForeColor = s.Status switch
            {
                Codes.SbcReceived or Codes.SbcClosed => Ui.Accent,
                Codes.SbcCanceled => Ui.TextSub,
                Codes.SbcOrdered or Codes.SbcSupplied => Ui.Primary,
                _ => Ui.TextMain,
            };
        }

        if (keep is { } id)
        {
            foreach (DataGridViewRow row in _grid.Rows)
                if (row.Tag is int t && t == id) { row.Selected = true; break; }
        }
        else if (_grid.Rows.Count > 0)
        {
            _grid.Rows[0].Selected = true;
        }

        ShowDetail();

        var overdue = _rows.Count(s => s.IsOverdue);
        _summary.Text = $"{_rows.Count} 件 ／ 納期切れ {overdue} 件 ／ 加工賃の合計 {_rows.Sum(s => s.ProcessingFee):N0} 円";
    }

    private void ShowDetail()
    {
        _current = _grid.CurrentRow?.Tag is int id ? Session.Production.GetSubcontract(id) : null;
        _lines.Rows.Clear();
        if (_current is not { } s) return;

        foreach (var l in s.Lines)
        {
            var i = Ui.AddRow(_lines, l.ProductCode, l.ProductName ?? "",
                l.SupplyQty.ToString("N0"), l.UnitName ?? "", l.UnitPrice, l.Amount,
                l.SuppliedDate?.ToString("yyyy/MM/dd") ?? "");

            if (!l.IsSupplied) _lines.Rows[i].Cells["Supplied"].Style.ForeColor = Ui.Warning;
        }
    }

    private void Edit(bool isNew = false)
    {
        SubcontractOrder target;
        if (isNew)
        {
            target = new SubcontractOrder
            {
                DeptCode = Session.CurrentUser.DeptCode,
                OrderDate = DateTime.Today,
                DueDate = DateTime.Today.AddDays(14),
            };
        }
        else
        {
            if (_current is not { } s) { Ui.Warn(this, "外注加工を選んでください。"); return; }
            target = s;
        }

        using var f = new SubcontractEditForm(Session, target);
        if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
    }

    private void Place()
    {
        if (_current is not { } s) { Ui.Warn(this, "外注加工を選んでください。"); return; }
        if (!Ui.Confirm(this, $"{s.SubcontractNo} を {s.PartnerName} へ発注します。")) return;

        if (TryRun(() => Session.Production.PlaceSubcontract(Session.CurrentUser, s.SubcontractId)))
            ReloadData();
    }

    private void Supply()
    {
        if (_current is not { } s) { Ui.Warn(this, "外注加工を選んでください。"); return; }
        if (!s.CanSupply) { Ui.Warn(this, "発注済みで、支給のあるものだけ支給できます。"); return; }

        if (!Ui.Confirm(this, $"{s.SubcontractNo} の材料を支給します。\n" +
                              $"支給方式 : {s.SupplyTypeName}\n" +
                              "自社の在庫からその数量が減ります。")) return;

        if (TryRun(() => Session.Production.Supply(Session.CurrentUser, s.SubcontractId, DateTime.Today)))
            ReloadData();
    }

    private void Receive()
    {
        if (_current is not { } s) { Ui.Warn(this, "外注加工を選んでください。"); return; }
        if (!s.CanReceive) { Ui.Warn(this, "発注済みまたは支給済みのものだけ受け入れられます。"); return; }

        using var f = new SubcontractReceiveForm(s);
        if (f.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.Production.ReceiveSubcontract(
                Session.CurrentUser, s.SubcontractId, f.ReceivedDate, f.GoodQty, f.DefectQty, f.Note)))
        {
            ReloadData();
        }
    }

    private void Cancel()
    {
        if (_current is not { } s) { Ui.Warn(this, "外注加工を選んでください。"); return; }

        using var f = new CommentForm("外注加工の取消", "取消の理由を入力してください。", required: true, "取消");
        if (f.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.Production.CancelSubcontract(Session.CurrentUser, s.SubcontractId, f.Comment)))
            ReloadData();
    }
}

/// <summary>外注加工の登録・編集。</summary>
public sealed class SubcontractEditForm : Form
{
    private readonly Session _session;
    private readonly SubcontractOrder _order;

    private readonly CodePickerBox _partner = new() { Width = 260, PlaceholderText = "委託先", AllowEmpty = false };
    private readonly ComboBox _workcenter = Ui.Combo(220);
    private readonly CodePickerBox _dept = new() { Width = 200, PlaceholderText = "部門", AllowEmpty = false };
    private readonly ComboBox _product = Ui.Combo(320);
    private readonly ComboBox _process = Ui.Combo(200);
    private readonly ComboBox _lot = Ui.Combo(220);
    private readonly NumericUpDown _qty = new() { Width = 120, DecimalPlaces = 2, Maximum = 9999999, Minimum = 0.01m, Value = 1, Font = Ui.FontNumber };
    private readonly DateTimePicker _orderDate = Ui.DatePicker(140);
    private readonly DateTimePicker _due = Ui.DatePicker(140);
    private readonly ComboBox _supply = Ui.Combo(160);
    private readonly NumericUpDown _fee = new() { Width = 160, Maximum = 999999999m, ThousandsSeparator = true, Font = Ui.FontNumber };
    private readonly TextBox _remarks = Ui.Text(420);
    private readonly DataGridView _grid = Ui.Grid();
    private readonly Label _supplyTotal = new() { Font = Ui.FontBase, AutoSize = true };

    private List<Product> _products = new();
    private List<Workcenter> _workcenters = new();
    private List<Core.Models.Process> _processes = new();
    private List<Lot> _lots = new();

    private static readonly string[] SupplyTypes = { Codes.SupplyFree, Codes.SupplyPaid, Codes.SupplyNone };

    public SubcontractEditForm(Session session, SubcontractOrder order)
    {
        _session = session;
        _order = order;

        Text = order.SubcontractId > 0 ? $"外注加工 - {order.SubcontractNo}" : "外注加工の新規作成";
        Font = Ui.FontBase;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        ClientSize = new Size(1000, 640);
        BackColor = Color.White;

        Controls.Add(BuildGrid());
        Controls.Add(BuildBottom());
        Controls.Add(BuildHeaderPanel());

        Load += (_, _) => Fill();
    }

    private Panel BuildHeaderPanel()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 190, BackColor = Color.White, Padding = new Padding(16, 12, 16, 8) };

        var y = 8;
        void Row(params (string Caption, Control Control)[] items)
        {
            var x = 16;
            foreach (var (caption, control) in items)
            {
                var l = Ui.Caption(caption);
                l.Location = new Point(x, y + 4);
                panel.Controls.Add(l);
                x += 80;
                control.Location = new Point(x, y);
                panel.Controls.Add(control);
                x += control.Width + 24;
            }
            y += 32;
        }

        Row(("委託先", _partner), ("作業区", _workcenter));
        Row(("部門", _dept), ("委託日", _orderDate), ("納期", _due));
        Row(("品目", _product), ("工程", _process));
        Row(("ロット", _lot), ("委託数量", _qty));
        Row(("支給方式", _supply), ("加工賃(税込)", _fee));
        Row(("備考", _remarks));

        _supply.SelectedIndexChanged += (_, _) => UpdateSupplyState();
        return panel;
    }

    private Control BuildGrid()
    {
        var card = Ui.Card("支給する材料");
        card.Dock = DockStyle.Fill;

        _grid.AllowUserToAddRows = true;
        _grid.ReadOnly = false;
        _grid.EditMode = DataGridViewEditMode.EditOnEnter;

        var product = new DataGridViewComboBoxColumn
        {
            Name = "Product", HeaderText = "材料", Width = 320, FlatStyle = FlatStyle.Flat,
        };
        _grid.Columns.Add(product);
        _grid.Columns.Add(Ui.Col("Qty", "支給数量", 110, rightAlign: true));
        _grid.Columns.Add(Ui.MoneyCol("Price", "単価 (有償のみ)", 140));
        _grid.Columns.Add(Ui.Col("Remarks", "備考", 260));

        _grid.CellValueChanged += (_, _) => UpdateSupplyTotal();
        _grid.CurrentCellDirtyStateChanged += (_, _) =>
        {
            if (_grid.IsCurrentCellDirty) _grid.CommitEdit(DataGridViewDataErrorContexts.Commit);
        };

        card.Controls.Add(_grid);
        return card;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 64, BackColor = Ui.Surface, Padding = new Padding(16, 10, 16, 10) };

        _supplyTotal.Location = new Point(16, 16);
        bottom.Controls.Add(_supplyTotal);

        var delRow = Ui.NormalButton("行を削除", 100);
        delRow.Location = new Point(400, 14);
        delRow.Click += (_, _) =>
        {
            if (_grid.CurrentRow is { IsNewRow: false } row) _grid.Rows.Remove(row);
            UpdateSupplyTotal();
        };
        bottom.Controls.Add(delRow);

        var ok = Ui.PrimaryButton("保存", 110);
        ok.Location = new Point(ClientSize.Width - 256, 14);
        ok.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        ok.Click += (_, _) => Save();
        bottom.Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Location = new Point(ClientSize.Width - 140, 14);
        cancel.Anchor = AnchorStyles.Bottom | AnchorStyles.Right;
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        bottom.Controls.Add(cancel);

        CancelButton = cancel;
        return bottom;
    }

    private void Fill()
    {
        _partner.SetSource(_session.Master.ListPartners().Select(CodeItem.From));
        _dept.SetSource(_session.Master.ListDepartments().Select(CodeItem.From));

        _products = _session.Product.ListProducts();
        _workcenters = _session.Production.ListWorkcenters().Where(w => w.IsSubcontract).ToList();
        _processes = _session.Manufacturing.ListProcesses();
        _lots = _session.Manufacturing.SearchLots(new ManufacturingFilter());

        _workcenter.Items.Add("(指定しない)");
        foreach (var w in _workcenters) _workcenter.Items.Add(w.Display);

        _product.Items.Clear();
        foreach (var p in _products) _product.Items.Add($"{p.ProductCode}  {p.ProductName}");

        _process.Items.Add("(工程を指定しない)");
        foreach (var p in _processes) _process.Items.Add($"{p.ProcessCode}  {p.ProcessName}");

        _lot.Items.Add("(ロットに紐づけない)");
        foreach (var l in _lots) _lot.Items.Add($"{l.LotNo}  {l.ProductName}");

        foreach (var s in SupplyTypes) _supply.Items.Add(Codes.SupplyTypeName(s));

        ((DataGridViewComboBoxColumn)_grid.Columns["Product"]!).DataSource =
            _products.Select(p => $"{p.ProductCode}  {p.ProductName}").ToArray();

        /*--- 値を入れる ---*/
        _partner.SelectByCode(_order.PartnerCode);
        _dept.SelectByCode(string.IsNullOrWhiteSpace(_order.DeptCode)
            ? _session.CurrentUser.DeptCode : _order.DeptCode);
        _orderDate.Value = _order.OrderDate;
        if (_order.DueDate is { } d) _due.Value = d;
        _qty.Value = Math.Clamp(_order.OrderQty == 0 ? 1 : _order.OrderQty, 0.01m, _qty.Maximum);
        _fee.Value = Math.Clamp(_order.ProcessingFee, 0, _fee.Maximum);
        _remarks.Text = _order.Remarks ?? "";

        var wi = _workcenters.FindIndex(w => w.WorkcenterCode == _order.WorkcenterCode);
        _workcenter.SelectedIndex = wi >= 0 ? wi + 1 : 0;

        var pi = _products.FindIndex(p => p.ProductCode == _order.ProductCode);
        _product.SelectedIndex = pi >= 0 ? pi : (_products.Count > 0 ? 0 : -1);

        var ci = _processes.FindIndex(p => p.ProcessCode == _order.ProcessCode);
        _process.SelectedIndex = ci >= 0 ? ci + 1 : 0;

        var li = _lots.FindIndex(l => l.LotId == _order.LotId);
        _lot.SelectedIndex = li >= 0 ? li + 1 : 0;

        _supply.SelectedIndex = Math.Max(0, Array.IndexOf(SupplyTypes, _order.SupplyType));

        foreach (var l in _order.Lines)
        {
            var p = _products.FirstOrDefault(x => x.ProductCode == l.ProductCode);
            Ui.AddRow(_grid, p is null ? null : $"{p.ProductCode}  {p.ProductName}",
                l.SupplyQty.ToString("0.##"), l.UnitPrice, l.Remarks);
        }

        UpdateSupplyState();
        UpdateSupplyTotal();
    }

    private void UpdateSupplyState()
    {
        var type = SupplyTypes[Math.Max(0, _supply.SelectedIndex)];
        _grid.Enabled = type != Codes.SupplyNone;
        _grid.Columns["Price"]!.ReadOnly = type != Codes.SupplyPaid;
        UpdateSupplyTotal();
    }

    private void UpdateSupplyTotal()
    {
        decimal total = 0;
        foreach (DataGridViewRow row in _grid.Rows)
        {
            if (row.IsNewRow) continue;
            decimal.TryParse(row.Cells["Qty"].Value?.ToString(), out var qty);
            decimal.TryParse(row.Cells["Price"].Value?.ToString(), out var price);
            total += Math.Round(qty * price, 0, MidpointRounding.AwayFromZero);
        }

        var type = SupplyTypes[Math.Max(0, _supply.SelectedIndex)];
        _supplyTotal.Text = type switch
        {
            Codes.SupplyPaid => $"有償支給額 {total:N0} 円　＋　加工賃 {_fee.Value:N0} 円　＝　買戻し額 {total + _fee.Value:N0} 円",
            Codes.SupplyFree => "無償支給 : 材料の所有権は自社のまま。加工賃だけを支払います。",
            _ => "支給なし : 材料も委託先が手配します。",
        };
    }

    private void Save()
    {
        try
        {
            if (_product.SelectedIndex < 0) { Ui.Warn(this, "品目を選んでください。"); return; }

            _order.PartnerCode = _partner.SelectedCode ?? "";
            _order.DeptCode = _dept.SelectedCode ?? "";
            _order.WorkcenterCode = _workcenter.SelectedIndex > 0
                ? _workcenters[_workcenter.SelectedIndex - 1].WorkcenterCode : null;
            _order.ProductCode = _products[_product.SelectedIndex].ProductCode;
            _order.ProcessCode = _process.SelectedIndex > 0
                ? _processes[_process.SelectedIndex - 1].ProcessCode : null;
            _order.LotId = _lot.SelectedIndex > 0 ? _lots[_lot.SelectedIndex - 1].LotId : null;
            _order.OrderQty = _qty.Value;
            _order.OrderDate = _orderDate.Value.Date;
            _order.DueDate = _due.Value.Date;
            _order.SupplyType = SupplyTypes[Math.Max(0, _supply.SelectedIndex)];
            _order.ProcessingFee = _fee.Value;
            _order.Remarks = string.IsNullOrWhiteSpace(_remarks.Text) ? null : _remarks.Text.Trim();

            _order.Lines.Clear();
            if (_order.SupplyType != Codes.SupplyNone)
            {
                var no = 0;
                foreach (DataGridViewRow row in _grid.Rows)
                {
                    if (row.IsNewRow) continue;
                    var text = row.Cells["Product"].Value as string;
                    if (string.IsNullOrWhiteSpace(text)) continue;
                    if (!decimal.TryParse(row.Cells["Qty"].Value?.ToString(), out var qty) || qty <= 0) continue;
                    decimal.TryParse(row.Cells["Price"].Value?.ToString(), out var price);

                    no++;
                    _order.Lines.Add(new SubcontractLine
                    {
                        LineNo = no,
                        ProductCode = text.Split("  ")[0],
                        SupplyQty = qty,
                        UnitPrice = _order.SupplyType == Codes.SupplyPaid ? price : 0m,
                        Remarks = row.Cells["Remarks"].Value?.ToString(),
                    });
                }
            }

            _session.Production.SaveSubcontract(_session.CurrentUser, _order);
            DialogResult = DialogResult.OK;
            Close();
        }
        catch (BusinessException ex)
        {
            Ui.Warn(this, ex.Message);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }
}

/// <summary>外注加工の受入。</summary>
public sealed class SubcontractReceiveForm : Form
{
    private readonly DateTimePicker _date = Ui.DatePicker(150);
    private readonly NumericUpDown _good = new() { Width = 140, DecimalPlaces = 2, Maximum = 9999999, Font = Ui.FontNumber };
    private readonly NumericUpDown _defect = new() { Width = 140, DecimalPlaces = 2, Maximum = 9999999, Font = Ui.FontNumber };
    private readonly TextBox _note = Ui.Text(360);
    private readonly Label _info = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = false, Width = 480, Height = 34 };

    public DateTime ReceivedDate => _date.Value.Date;
    public decimal GoodQty => _good.Value;
    public decimal DefectQty => _defect.Value;
    public string? Note => string.IsNullOrWhiteSpace(_note.Text) ? null : _note.Text.Trim();

    public SubcontractReceiveForm(SubcontractOrder s)
    {
        Text = "外注加工の受入";
        Font = Ui.FontBase;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        MaximizeBox = false;
        MinimizeBox = false;
        ClientSize = new Size(600, 300);
        BackColor = Color.White;

        var head = new Label
        {
            Text = $"{s.SubcontractNo}　{s.PartnerName}　{s.ProductName}　委託 {s.OrderQty:N0}",
            Font = Ui.FontBold, AutoSize = true, Location = new Point(24, 20),
        };
        Controls.Add(head);

        _date.Value = DateTime.Today;
        _good.Value = Math.Clamp(s.RemainingQty, 0, _good.Maximum);

        var y = 56;
        void Row(string caption, Control c)
        {
            var l = Ui.Caption(caption);
            l.Location = new Point(24, y + 4);
            Controls.Add(l);
            c.Location = new Point(150, y);
            Controls.Add(c);
            y += c.Height + 16;
        }

        Row("受入日", _date);
        Row("良品数", _good);
        Row("不良数", _defect);
        Row("メモ", _note);

        _info.Location = new Point(150, y);
        _info.Text = s.SupplyType == Codes.SupplyPaid
            ? "有償支給のため、受入時の原価は「支給額 + 加工賃」になります。"
            : "受入れた良品を、加工賃と支給した材料の原価で在庫に入れます。";
        Controls.Add(_info);

        var ok = Ui.PrimaryButton("受入", 110);
        ok.Location = new Point(ClientSize.Width - 240, ClientSize.Height - 48);
        ok.Click += (_, _) =>
        {
            if (_good.Value + _defect.Value <= 0) { Ui.Warn(this, "良品数か不良数を入力してください。"); return; }
            DialogResult = DialogResult.OK;
            Close();
        };
        Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Location = new Point(ClientSize.Width - 124, ClientSize.Height - 48);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };
        Controls.Add(cancel);

        AcceptButton = ok;
        CancelButton = cancel;
    }
}
