using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 販売計画の作成と編集。
///
/// 明細は直接入力する表にしてある。
/// 店舗 × 商品 × 月の行数は多くなるので、
/// 1 行ずつダイアログを開かせると入力にならない。
/// </summary>
public sealed class SalesPlanEditForm : Form
{
    private readonly Session _session;
    private readonly SalesPlan _plan;
    private readonly bool _isNew;

    private readonly TextBox _title = Ui.Text(360);
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly TextBox _remarks = Ui.Text(520);
    private readonly Label _planNo = Ui.Value("(保存時に採番)");
    private readonly Label _status = new() { Font = Ui.FontBold, AutoSize = true };
    private readonly Label _total = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };

    private readonly DataGridView _lines = Ui.Grid();

    private List<Store> _stores = new();
    private List<Product> _products = new();

    public SalesPlanEditForm(Session session, int? planId)
    {
        _session = session;
        _isNew = planId is null;
        _plan = planId is null
            ? new SalesPlan()
            : session.Spa.GetPlan(planId.Value) ?? throw new BusinessException("販売計画が見つかりません。");

        Text = _isNew ? "販売計画の作成" : "販売計画";
        StartPosition = FormStartPosition.CenterParent;
        Ui.ApplyIcon(this);
        Size = new Size(1180, 720);
        MinimumSize = new Size(1000, 620);
        BackColor = Ui.Surface;
        Font = Ui.FontBase;

        Controls.Add(BuildBody());
        Controls.Add(BuildBottom());
        Controls.Add(BuildHeader());
        Controls.Add(Ui.PageHeader("販売計画",
            "対象月は yyyy-MM の形で入れます。店舗を空にすると全店ぶんの計画になります。"));

        LoadMasters();
        LoadPlan();
    }

    private Panel BuildHeader()
    {
        var top = new Panel { Dock = DockStyle.Top, Height = 104, BackColor = Color.White, Padding = new Padding(14, 10, 14, 10) };
        top.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var y = 12;
        Add(top, Ui.Caption("計画番号"), 16, y + 4);
        Add(top, _planNo, 100, y + 4);
        Add(top, Ui.Caption("状態"), 280, y + 4);
        Add(top, _status, 330, y + 4);
        Add(top, Ui.Caption("合計"), 460, y + 4);
        Add(top, _total, 510, y + 4);
        y += 32;

        Add(top, Ui.Caption("名称"), 16, y + 4);
        Add(top, _title, 100, y);
        Add(top, Ui.Caption("期間"), 490, y + 4);
        Add(top, _from, 540, y);
        Add(top, Ui.Caption("〜"), 680, y + 4);
        Add(top, _to, 706, y);
        y += 32;

        Add(top, Ui.Caption("備考"), 16, y + 4);
        Add(top, _remarks, 100, y);

        return top;
    }

    private Control BuildBody()
    {
        _lines.AllowUserToAddRows = true;
        _lines.AllowUserToDeleteRows = true;
        _lines.EditMode = DataGridViewEditMode.EditOnEnter;

        var store = new DataGridViewComboBoxColumn
        {
            Name = "Store", HeaderText = "店舗 (空なら全店)", Width = 180,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };
        var product = new DataGridViewComboBoxColumn
        {
            Name = "Product", HeaderText = "商品", Width = 300,
            FlatStyle = FlatStyle.Flat, DisplayStyle = DataGridViewComboBoxDisplayStyle.Nothing,
        };

        _lines.Columns.AddRange(
            store, product,
            Ui.Col("Month", "対象月 (yyyy-MM)", 130),
            Ui.Col("Qty", "計画数", 100, rightAlign: true, format: "#,##0.###"),
            Ui.Col("Price", "計画売価", 110, rightAlign: true, format: "#,##0"),
            Ui.Col("Amount", "計画金額", 130, rightAlign: true, format: "#,##0"),
            Ui.Col("Remarks", "備考", 260));

        _lines.Columns["Amount"]!.ReadOnly = true;
        _lines.CellEndEdit += (_, e) =>
        {
            if (e.RowIndex < 0) return;
            Recalculate(e.RowIndex);
            ShowTotal();
        };

        var card = Ui.Card("明細");
        card.Dock = DockStyle.Fill;
        card.Controls.Add(_lines);
        return card;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 60, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var save = Ui.PrimaryButton("保存", 100);
        save.Click += (_, _) => Save();

        var fill = Ui.NormalButton("店舗ごとに展開", 140);
        fill.Click += (_, _) => ExpandToStores();

        var cancel = Ui.NormalButton("閉じる", 90);
        cancel.Click += (_, _) => { DialogResult = DialogResult.Cancel; Close(); };

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { save, fill, cancel });
        bottom.Controls.Add(flow);

        return bottom;
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    /*================================================================
     * 読み書き
     *==============================================================*/

    private void LoadMasters()
    {
        _stores = _session.Spa.ListStores();
        _products = _session.Product.ListProducts();

        var storeCol = (DataGridViewComboBoxColumn)_lines.Columns["Store"]!;
        storeCol.Items.Clear();
        storeCol.Items.Add("(全店)");
        foreach (var s in _stores) storeCol.Items.Add($"{s.StoreCode} {s.StoreName}");

        var productCol = (DataGridViewComboBoxColumn)_lines.Columns["Product"]!;
        productCol.Items.Clear();
        foreach (var p in _products) productCol.Items.Add($"{p.ProductCode} {p.ProductName}");
    }

    private void LoadPlan()
    {
        _planNo.Text = _plan.PlanNo.Length > 0 ? _plan.PlanNo : "(保存時に採番)";
        _status.Text = _plan.StatusName;
        _status.ForeColor = _plan.IsEditable ? Ui.TextMain : Ui.Accent;
        _title.Text = _plan.Title;
        _from.Value = _plan.PlanFrom;
        _to.Value = _plan.PlanTo;
        _remarks.Text = _plan.Remarks ?? "";

        _lines.Rows.Clear();
        foreach (var l in _plan.Lines)
        {
            var index = _lines.Rows.Add();
            var row = _lines.Rows[index];
            row.Cells["Store"].Value = l.IsAllStores ? "(全店)" : $"{l.StoreCode} {l.StoreName}";
            row.Cells["Product"].Value = $"{l.ProductCode} {l.ProductName}";
            row.Cells["Month"].Value = l.TargetMonth;
            row.Cells["Qty"].Value = l.PlanQty;
            row.Cells["Price"].Value = l.PlanPrice;
            row.Cells["Amount"].Value = l.PlanAmount;
            row.Cells["Remarks"].Value = l.Remarks ?? "";
        }

        var editable = _plan.IsEditable;
        _title.Enabled = _from.Enabled = _to.Enabled = _remarks.Enabled = editable;
        _lines.ReadOnly = !editable;
        _lines.AllowUserToAddRows = editable;
        _lines.AllowUserToDeleteRows = editable;

        ShowTotal();
    }

    private void Recalculate(int rowIndex)
    {
        var row = _lines.Rows[rowIndex];
        var qty = Dec(row.Cells["Qty"].Value);
        var price = Dec(row.Cells["Price"].Value);
        row.Cells["Amount"].Value = decimal.Round(qty * price, 0, MidpointRounding.AwayFromZero);
    }

    private void ShowTotal()
    {
        decimal qty = 0, amount = 0;
        foreach (DataGridViewRow row in _lines.Rows)
        {
            if (row.IsNewRow) continue;
            qty += Dec(row.Cells["Qty"].Value);
            amount += Dec(row.Cells["Amount"].Value);
        }

        _total.Text = $"{qty:N0} 点 / {Ui.Yen(amount)}";
    }

    private static decimal Dec(object? value) =>
        value is null ? 0 : decimal.TryParse(value.ToString(), out var v) ? v : 0;

    /// <summary>
    /// 全店の行を、店舗ごとの行へ割り振る。
    /// 均等に割って、端数は 1 店目に寄せる。
    /// 実務では店ごとに重みを付けるが、まずは均等から直すほうが早い。
    /// </summary>
    private void ExpandToStores()
    {
        if (!_plan.IsEditable) { Ui.Warn(this, "確定した計画は変更できません。"); return; }
        if (_stores.Count == 0) { Ui.Warn(this, "先に店舗を登録してください。"); return; }

        var targets = new List<(string Product, string Month, decimal Qty, decimal Price, string Remarks)>();

        foreach (DataGridViewRow row in _lines.Rows)
        {
            if (row.IsNewRow) continue;
            if ((row.Cells["Store"].Value as string ?? "(全店)") != "(全店)") continue;

            var product = row.Cells["Product"].Value as string;
            if (string.IsNullOrWhiteSpace(product)) continue;

            targets.Add((product, row.Cells["Month"].Value as string ?? "",
                         Dec(row.Cells["Qty"].Value), Dec(row.Cells["Price"].Value),
                         row.Cells["Remarks"].Value as string ?? ""));
        }

        if (targets.Count == 0)
        {
            Ui.Warn(this, "全店ぶんの行がありません。店舗を空にした行を作ってから押してください。");
            return;
        }

        if (!Ui.Confirm(this, $"全店ぶんの {targets.Count} 行を、{_stores.Count} 店舗へ均等に割り振ります。よろしいですか。"))
            return;

        // もとの全店行は消す
        for (var i = _lines.Rows.Count - 1; i >= 0; i--)
        {
            var row = _lines.Rows[i];
            if (row.IsNewRow) continue;
            if ((row.Cells["Store"].Value as string ?? "(全店)") == "(全店)") _lines.Rows.RemoveAt(i);
        }

        foreach (var t in targets)
        {
            var each = Math.Floor(t.Qty / _stores.Count);
            var rest = t.Qty - each * _stores.Count;

            for (var i = 0; i < _stores.Count; i++)
            {
                var qty = each + (i == 0 ? rest : 0);
                if (qty <= 0) continue;

                var index = _lines.Rows.Add();
                var row = _lines.Rows[index];
                row.Cells["Store"].Value = $"{_stores[i].StoreCode} {_stores[i].StoreName}";
                row.Cells["Product"].Value = t.Product;
                row.Cells["Month"].Value = t.Month;
                row.Cells["Qty"].Value = qty;
                row.Cells["Price"].Value = t.Price;
                row.Cells["Amount"].Value = decimal.Round(qty * t.Price, 0, MidpointRounding.AwayFromZero);
                row.Cells["Remarks"].Value = t.Remarks;
            }
        }

        ShowTotal();
    }

    private void Save()
    {
        _plan.Title = _title.Text.Trim();
        _plan.PlanFrom = _from.Value.Date;
        _plan.PlanTo = _to.Value.Date;
        _plan.Remarks = _remarks.Text.Trim().Length == 0 ? null : _remarks.Text.Trim();
        _plan.Lines.Clear();

        foreach (DataGridViewRow row in _lines.Rows)
        {
            if (row.IsNewRow) continue;

            var product = row.Cells["Product"].Value as string;
            if (string.IsNullOrWhiteSpace(product)) continue;

            var storeText = row.Cells["Store"].Value as string ?? "(全店)";

            _plan.Lines.Add(new SalesPlanLine
            {
                StoreCode = storeText == "(全店)" ? null : Code(storeText),
                ProductCode = Code(product),
                TargetMonth = (row.Cells["Month"].Value as string ?? "").Trim(),
                PlanQty = Dec(row.Cells["Qty"].Value),
                PlanPrice = Dec(row.Cells["Price"].Value),
                PlanAmount = Dec(row.Cells["Amount"].Value),
                Remarks = row.Cells["Remarks"].Value as string,
            });
        }

        if (_plan.Lines.Count == 0)
        {
            Ui.Warn(this, "明細を 1 行以上入力してください。");
            return;
        }

        try
        {
            Ui.Busy(this, () => _session.Spa.SavePlan(_session.CurrentUser, _plan));
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        DialogResult = DialogResult.OK;
        Close();
    }

    /// <summary>「コード 名前」の形からコードだけ取り出す。</summary>
    private static string Code(string text)
    {
        var space = text.IndexOf(' ');
        return space > 0 ? text[..space] : text;
    }
}
