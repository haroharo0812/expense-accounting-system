using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 在庫管理。材料・仕掛品・半製品・製品の在庫と入出庫の履歴を見る。
/// 棚卸の調整もこの画面から行う。
/// </summary>
public sealed class InventoryView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly DataGridView _moveGrid = Ui.Grid();
    private readonly ComboBox _state = Ui.Combo(130);
    private readonly TextBox _keyword = Ui.Text(200);
    private readonly Label _summary = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };

    private List<InventoryItem> _rows = new();

    public InventoryView(Session session) : base(session)
    {
        var header = Ui.PageHeader("在庫管理",
            "商品と状態 (材料・仕掛品・半製品・製品) ごとの在庫です。評価は移動平均で、入出庫はすべて履歴に残ります。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("状態"), x, 14); x += 40;
        _state.Items.AddRange(new object[] { "すべて", "材料", "仕掛品", "半製品", "製品" });
        _state.SelectedIndex = 0;
        _state.SelectedIndexChanged += (_, _) => ReloadData();
        Add(filter, _state, x, 10); x += 142;

        Add(filter, Ui.Caption("キーワード"), x, 14); x += 70;
        _keyword.PlaceholderText = "商品コード・商品名";
        _keyword.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) ReloadData(); };
        Add(filter, _keyword, x, 10); x += 212;

        var search = Ui.PrimaryButton("検索", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => ReloadData();
        filter.Controls.Add(search);

        var card = Ui.Card("在庫");
        card.Dock = DockStyle.Fill;
        _grid.Columns.AddRange(
            Ui.Col("Code", "商品コード", 120),
            Ui.Col("Name", "商品名", 280),
            Ui.Col("State", "状態", 90),
            Ui.Col("Qty", "数量", 100, rightAlign: true),
            Ui.Col("Unit", "単位", 64),
            Ui.MoneyCol("UnitCost", "移動平均単価", 130),
            Ui.MoneyCol("Amount", "評価額", 140),
            Ui.Col("Updated", "最終更新", 110));
        _grid.SelectionChanged += (_, _) => ReloadMoves();
        card.Controls.Add(_grid);

        var moveCard = Ui.Card("入出庫の履歴");
        moveCard.Dock = DockStyle.Bottom;
        moveCard.Height = 220;
        _moveGrid.Columns.AddRange(
            Ui.Col("Date", "日付", 96),
            Ui.Col("Type", "区分", 80),
            Ui.Col("State", "状態", 84),
            Ui.Col("Qty", "数量", 90, rightAlign: true),
            Ui.MoneyCol("UnitCost", "単価", 110),
            Ui.MoneyCol("Amount", "金額", 120),
            Ui.Col("Balance", "残高", 90, rightAlign: true),
            Ui.Col("Source", "参照", 110),
            Ui.Col("Description", "摘要", 260),
            Ui.Col("User", "登録者", 100));
        moveCard.Controls.Add(_moveGrid);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var receiveBtn = Ui.PrimaryButton("入庫", 90);
        receiveBtn.Click += (_, _) => Receive();

        var adjustBtn = Ui.NormalButton("棚卸調整", 100);
        adjustBtn.Click += (_, _) => Adjust();

        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportCsv();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { receiveBtn, adjustBtn, csvBtn });

        _summary.Location = new Point(0, 14);
        var right = new Panel { Dock = DockStyle.Right, Width = 720, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);

        // 狭い窓 (メイン画面が最小のとき) でボタンと右の表示が重ならないよう、並びきらなければ 2 行にする
        G5aLayout.StackBottom(bottom, flow, right, 48, 26, 14);
        // 検索条件が右端に収まらないときは 2 行目へ回す
        G5aLayout.WrapFilter(filter);

        Controls.Add(card);
        Controls.Add(bottom);
        Controls.Add(moveCard);
        Controls.Add(filter);
        Controls.Add(header);
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    private string? SelectedState => _state.SelectedIndex switch
    {
        1 => Codes.StockMaterial,
        2 => Codes.StockWip,
        3 => Codes.StockSemi,
        4 => Codes.StockFinished,
        _ => null,
    };

    public override void ReloadData()
    {
        _rows = Session.Inventory.ListStock(new ManufacturingFilter
        {
            StockState = SelectedState,
            Keyword = _keyword.Text.Trim(),
        });

        _grid.Rows.Clear();
        foreach (var s in _rows)
        {
            var i = _grid.Rows.Add(
                s.ProductCode, s.ProductName ?? "", s.StockStateName, s.Quantity, s.UnitName ?? "",
                s.UnitCost, s.Amount, s.UpdatedAt.ToString("yyyy/MM/dd"));
            _grid.Rows[i].Tag = s;

            if (s.Quantity <= 0m) _grid.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
        }

        var summary = Session.Inventory.Summary();
        _summary.Text = summary.Count == 0
            ? "在庫はありません。"
            : string.Join("   ", summary.Select(s =>
                $"{Codes.StockStateName(s.StockState)} {s.Amount:N0} 円"))
              + $"   合計 {summary.Sum(s => s.Amount):N0} 円";

        ReloadMoves();
    }

    private void ReloadMoves()
    {
        var item = _grid.CurrentRow?.Tag as InventoryItem;

        var moves = Session.Inventory.ListMoves(new ManufacturingFilter
        {
            ProductCode = item?.ProductCode,
            StockState = item?.StockState,
        });

        _moveGrid.Rows.Clear();
        foreach (var m in moves.Take(200))
        {
            var source = m.SourceType is null ? "" : $"{m.SourceType} {m.SourceId}";

            var i = _moveGrid.Rows.Add(
                m.MoveDate.ToString("yyyy/MM/dd"), m.MoveTypeName, m.StockStateName,
                m.Quantity, m.UnitCost, m.Amount, m.BalanceQty, source,
                m.Description ?? "", m.CreatedByName ?? "");

            _moveGrid.Rows[i].Cells["Type"].Style.ForeColor = m.MoveType switch
            {
                Codes.MoveIn => Ui.Accent,
                Codes.MoveOut => Ui.Warning,
                _ => Ui.TextMain,
            };
        }
    }

    private InventoryItem? Selected()
    {
        if (_grid.CurrentRow?.Tag is not InventoryItem item)
        {
            Ui.Warn(this, "対象の在庫を選択してください。");
            return null;
        }
        return item;
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void Receive()
    {
        Run(() =>
        {
            using var f = new InventoryReceiveForm(Session);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void Adjust()
    {
        if (Selected() is not { } item) return;

        using var dlg = new Form
        {
            Text = "棚卸調整",
            StartPosition = FormStartPosition.CenterParent,
            FormBorderStyle = FormBorderStyle.FixedDialog,
            MinimizeBox = false,
            MaximizeBox = false,
            ClientSize = new Size(520, 240),
            BackColor = Color.White,
            Font = Ui.FontBase,
        };
        Ui.ApplyIcon(dlg);

        var heading = Ui.Heading($"{item.ProductName} ({item.StockStateName})");
        heading.Location = new Point(24, 20);
        dlg.Controls.Add(heading);

        var current = new Label
        {
            Text = $"帳簿数量 {item.Quantity:N2} / 単価 {item.UnitCost:N2} 円",
            Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true, Location = new Point(24, 62),
        };
        dlg.Controls.Add(current);

        var qtyLabel = Ui.Caption("実地数量");
        qtyLabel.Location = new Point(24, 106);
        dlg.Controls.Add(qtyLabel);

        var qty = Ui.Text(120);
        qty.Location = new Point(110, 102);
        qty.TextAlign = HorizontalAlignment.Right;
        qty.Text = item.Quantity.ToString("0.##");
        dlg.Controls.Add(qty);

        var reasonLabel = Ui.Caption("理由");
        reasonLabel.Location = new Point(24, 146);
        dlg.Controls.Add(reasonLabel);

        var reason = Ui.Text(360);
        reason.Location = new Point(110, 142);
        reason.Text = "棚卸";
        dlg.Controls.Add(reason);

        var ok = Ui.PrimaryButton("調整する", 110);
        ok.Location = new Point(280, 188);
        ok.DialogResult = DialogResult.OK;
        dlg.Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Location = new Point(398, 188);
        cancel.DialogResult = DialogResult.Cancel;
        dlg.Controls.Add(cancel);

        dlg.AcceptButton = ok;
        dlg.CancelButton = cancel;

        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        Run(() =>
        {
            Session.Inventory.Adjust(Session.CurrentUser, item.ProductCode, item.StockState,
                ParseDecimal(qty.Text), DateTime.Today, reason.Text);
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
            FileName = $"在庫_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。{Environment.NewLine}{dlg.FileName}");
    }

    private static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;
}

/// <summary>在庫の入庫入力。仕入や期首の受け入れに使う。</summary>
public sealed class InventoryReceiveForm : Form
{
    private readonly Session _session;
    private readonly ComboBox _product = Ui.Combo(320);
    private readonly ComboBox _state = Ui.Combo(140);
    private readonly TextBox _qty = Ui.Text(120);
    private readonly TextBox _unitCost = Ui.Text(140);
    private readonly DateTimePicker _date = Ui.DatePicker();
    private readonly TextBox _description = Ui.Text(360);
    private readonly Label _info = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    public InventoryReceiveForm(Session session)
    {
        _session = session;

        Text = "入庫";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MinimizeBox = false;
        MaximizeBox = false;
        ClientSize = new Size(620, 320);
        BackColor = Color.White;
        Font = Ui.FontBase;

        var heading = Ui.Heading("在庫の入庫");
        heading.Location = new Point(24, 20);
        Controls.Add(heading);

        var y = 70;
        Add(Ui.Caption("商品"), 24, y + 4);
        foreach (var p in session.Product.ListProducts()) _product.Items.Add(p);
        if (_product.Items.Count > 0) _product.SelectedIndex = 0;
        Add(_product, 110, y);
        y += 34;

        Add(Ui.Caption("状態"), 24, y + 4);
        _state.FormattingEnabled = true;
        _state.Items.AddRange(new object[]
        {
            Codes.StockMaterial, Codes.StockSemi, Codes.StockFinished,
        });
        _state.Format += (s, e) => e.Value = Codes.StockStateName((string)e.ListItem!);
        _state.SelectedIndex = 0;
        Add(_state, 110, y);
        Add(Ui.Caption("入庫日"), 300, y + 4);
        _date.Value = DateTime.Today;
        Add(_date, 360, y);
        y += 34;

        Add(Ui.Caption("数量"), 24, y + 4);
        _qty.TextAlign = HorizontalAlignment.Right;
        _qty.Text = "1";
        _qty.TextChanged += (_, _) => UpdateInfo();
        Add(_qty, 110, y);
        Add(Ui.Caption("単価 (税抜)"), 260, y + 4);
        _unitCost.TextAlign = HorizontalAlignment.Right;
        _unitCost.TextChanged += (_, _) => UpdateInfo();
        Add(_unitCost, 350, y);
        y += 30;

        _info.Location = new Point(110, y);
        Controls.Add(_info);
        y += 30;

        Add(Ui.Caption("摘要"), 24, y + 4);
        _description.Text = "仕入";
        Add(_description, 110, y);

        var ok = Ui.PrimaryButton("入庫する", 110);
        ok.Location = new Point(370, 258);
        ok.Click += (_, _) => Save();
        Controls.Add(ok);

        var cancel = Ui.NormalButton("キャンセル", 110);
        cancel.Location = new Point(490, 258);
        cancel.DialogResult = DialogResult.Cancel;
        Controls.Add(cancel);

        AcceptButton = ok;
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
        var qty = ParseDecimal(_qty.Text);
        var cost = ParseDecimal(_unitCost.Text);
        _info.Text = $"入庫額 {qty * cost:N0} 円";
    }

    private void Save()
    {
        try
        {
            if (_product.SelectedItem is not Product product)
            {
                Ui.Warn(this, "商品を選択してください。");
                return;
            }

            Ui.Busy(this, () => _session.Inventory.Receive(
                _session.CurrentUser, product.ProductCode,
                _state.SelectedItem as string ?? Codes.StockMaterial,
                ParseDecimal(_qty.Text), ParseDecimal(_unitCost.Text),
                _date.Value.Date, "MANUAL", null,
                string.IsNullOrWhiteSpace(_description.Text) ? null : _description.Text.Trim()));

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
