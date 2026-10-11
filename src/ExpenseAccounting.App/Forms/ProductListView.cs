using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 商品マスタ。
/// 単品・セット品・加工品を登録し、商品ごとに複数の仕入先を持たせる。
/// セット品と加工品の原価は構成品の積み上げで求める。
/// </summary>
public sealed class ProductListView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly ComboBox _type = Ui.Combo(120);
    private readonly TextBox _keyword = Ui.Text(200);
    private readonly CheckBox _includeInactive = new() { Text = "無効も表示", AutoSize = true, Font = Ui.FontBase };
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<Product> _rows = new();

    public ProductListView(Session session) : base(session)
    {
        var header = Ui.PageHeader("商品マスタ",
            "販売する商品を登録します。1 つの商品に複数の仕入先を持たせられ、セット品・加工品は構成品から原価を積み上げます。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("種別"), x, 14); x += 40;
        _type.Items.AddRange(new object[] { "すべて", "単品", "セット品", "加工品" });
        _type.SelectedIndex = 0;
        _type.SelectedIndexChanged += (_, _) => ReloadData();
        Add(filter, _type, x, 10); x += 132;

        Add(filter, Ui.Caption("キーワード"), x, 14); x += 70;
        _keyword.PlaceholderText = "商品コード・名称・型番";
        _keyword.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) ReloadData(); };
        Add(filter, _keyword, x, 10); x += 212;

        Add(filter, _includeInactive, x, 14); x += 110;

        var search = Ui.PrimaryButton("検索", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => ReloadData();
        filter.Controls.Add(search);

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        _grid.Columns.AddRange(
            Ui.Col("Code", "商品コード", 110),
            Ui.Col("Name", "商品名", 220),
            Ui.Col("Type", "種別", 80),
            Ui.Col("Category", "分類", 100),
            Ui.Col("Spec", "規格・型番", 160),
            Ui.Col("Unit", "単位", 54),
            Ui.MoneyCol("Price", "標準売価 (税込)", 122),
            Ui.MoneyCol("Cost", "標準原価 (税込)", 122),
            Ui.MoneyCol("Margin", "粗利", 100),
            Ui.Col("MarginRate", "粗利率", 70, rightAlign: true),
            Ui.Col("Suppliers", "仕入先", 180),
            Ui.Col("Active", "状態", 60));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Edit(); };
        card.Controls.Add(_grid);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("商品を登録", 110);
        newBtn.Click += (_, _) => NewProduct();

        var editBtn = Ui.NormalButton("編集", 80);
        editBtn.Click += (_, _) => Edit();

        var copyBtn = Ui.NormalButton("複製", 80);
        copyBtn.Click += (_, _) => Copy();

        var costBtn = Ui.NormalButton("原価の内訳", 110);
        costBtn.Click += (_, _) => ShowCost();

        var refreshBtn = Ui.NormalButton("原価を再計算", 120);
        refreshBtn.Click += (_, _) => RefreshCosts();

        var deleteBtn = Ui.NormalButton("削除", 80);
        deleteBtn.Click += (_, _) => Delete();

        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportCsv();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { newBtn, editBtn, copyBtn, costBtn, refreshBtn, deleteBtn, csvBtn });

        _summary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 320, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);

        // 狭い窓 (メイン画面が最小のとき) でボタンと右の表示が重ならないよう、並びきらなければ 2 行にする
        G5aLayout.StackBottom(bottom, flow, right, 48, 26, 16);
        // 検索条件が右端に収まらないときは 2 行目へ回す
        G5aLayout.WrapFilter(filter);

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

    private string? SelectedType => _type.SelectedIndex switch
    {
        1 => Codes.ProductSingle,
        2 => Codes.ProductSet,
        3 => Codes.ProductProcessed,
        _ => null,
    };

    public override void ReloadData()
    {
        var all = Session.Product.SearchProducts(_keyword.Text.Trim(), activeOnly: !_includeInactive.Checked);
        _rows = SelectedType is { } t ? all.Where(p => p.ProductType == t).ToList() : all;

        var suppliers = _rows.ToDictionary(
            p => p.ProductCode,
            p => Session.Product.ListSuppliers(p.ProductCode),
            StringComparer.OrdinalIgnoreCase);

        _grid.Rows.Clear();
        foreach (var p in _rows)
        {
            var sup = suppliers[p.ProductCode];
            var supplierText = sup.Count switch
            {
                0 => "(未登録)",
                1 => sup[0].PartnerName ?? sup[0].PartnerCode,
                _ => $"{sup[0].PartnerName ?? sup[0].PartnerCode} 他 {sup.Count - 1} 社",
            };

            var i = _grid.Rows.Add(
                p.ProductCode, p.ProductName, p.TypeName, p.CategoryName ?? "", p.Spec ?? "",
                p.UnitName ?? "", p.StandardPrice, p.StandardCost, p.StandardMargin,
                $"{p.StandardMarginRate:0.#}%", supplierText, p.IsActive ? "有効" : "無効");
            _grid.Rows[i].Tag = p.ProductCode;

            if (!p.IsActive) _grid.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
            if (p.StandardPrice > 0 && p.StandardMargin < 0)
                _grid.Rows[i].Cells["Margin"].Style.ForeColor = Ui.Danger;
            if (sup.Count == 0 && p.ProductType == Codes.ProductSingle)
                _grid.Rows[i].Cells["Suppliers"].Style.ForeColor = Ui.Warning;
        }

        var composite = _rows.Count(p => p.IsComposite);
        _summary.Text = $"{_rows.Count} 件   (単品 {_rows.Count - composite} / セット品・加工品 {composite})";
    }

    private Product? Selected()
    {
        if (_grid.CurrentRow?.Tag is not string code)
        {
            Ui.Warn(this, "対象の商品を選択してください。");
            return null;
        }
        return _rows.FirstOrDefault(p => p.ProductCode == code);
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void NewProduct()
    {
        Run(() =>
        {
            var p = Session.Product.CreateNew();
            using var f = new ProductEditForm(Session, p, isNew: true);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void Edit()
    {
        if (Selected() is not { } row) return;

        Run(() =>
        {
            var p = Session.Product.Get(row.ProductCode);
            if (p is null) { Ui.Warn(this, "商品が見つかりません。"); return; }

            using var f = new ProductEditForm(Session, p, isNew: false);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void Copy()
    {
        if (Selected() is not { } row) return;

        Run(() =>
        {
            var src = Session.Product.Get(row.ProductCode);
            if (src is null) { Ui.Warn(this, "商品が見つかりません。"); return; }

            src.ProductCode = "";
            src.ProductName = src.ProductName + " (複製)";
            src.RowVer = null;
            foreach (var s in src.Suppliers) s.ProductSupplierId = 0;
            foreach (var c in src.Components) c.ComponentId = 0;

            using var f = new ProductEditForm(Session, src, isNew: true);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void ShowCost()
    {
        if (Selected() is not { } row) return;

        Run(() =>
        {
            var cost = Session.Product.CalculateCost(row.ProductCode);

            var lines = new List<string>
            {
                $"{cost.ProductCode} {cost.ProductName} ({cost.TypeName})",
                "",
            };

            if (cost.ProductType == Codes.ProductSingle)
            {
                lines.Add($"標準原価 : {cost.OwnCost:N0} 円");
            }
            else
            {
                foreach (var c in cost.Components)
                    lines.Add($"　{c.ChildProductName} × {c.Quantity:0.###} × {c.UnitCost:N0} 円 = {c.Amount:N0} 円");

                if (cost.Components.Count == 0)
                    lines.Add("　(構成品が未登録のため、標準原価の入力値を使います)");

                lines.Add($"　構成品の合計 : {cost.ComponentCost:N0} 円");
                lines.Add($"　加工費       : {cost.ProcessingCost:N0} 円");
            }

            lines.Add("");
            lines.Add($"原価合計 : {cost.TotalCost:N0} 円");
            lines.Add($"標準売価 : {row.StandardPrice:N0} 円");
            lines.Add($"粗利     : {row.StandardPrice - cost.TotalCost:N0} 円");

            Ui.Info(this, string.Join(Environment.NewLine, lines), "原価の内訳");
        });
    }

    private void RefreshCosts()
    {
        if (!Ui.Confirm(this,
            "セット品・加工品の標準原価を、構成品の積み上げ結果で更新します。よろしいですか?")) return;

        Run(() =>
        {
            var n = Session.Product.RefreshCompositeCosts(Session.CurrentUser);
            ReloadData();
            Ui.Info(this, n == 0 ? "更新の必要な商品はありませんでした。" : $"{n} 件の原価を更新しました。");
        });
    }

    private void Delete()
    {
        if (Selected() is not { } row) return;
        if (!Ui.Confirm(this, $"{row.ProductCode} {row.ProductName} を削除します。よろしいですか?")) return;

        Run(() =>
        {
            Session.Product.Delete(Session.CurrentUser, row.ProductCode);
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
            FileName = $"商品マスタ_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。{Environment.NewLine}{dlg.FileName}");
    }
}
