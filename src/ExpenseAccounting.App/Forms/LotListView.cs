using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 製造ロット。ロットを発行し、材料の払出・工程の進行・完成入庫まで進める。
/// </summary>
public sealed class LotListView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly ComboBox _status = Ui.Combo(130);
    private readonly ComboBox _product = Ui.Combo(240);
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<Lot> _rows = new();

    public LotListView(Session session) : base(session)
    {
        var header = Ui.PageHeader("製造ロット",
            "ロット単位で製造を管理します。材料を払い出し、工程を進めるたびに原価が積み上がり、完成すると製品在庫に入ります。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("状態"), x, 14); x += 40;
        _status.Items.AddRange(new object[] { "すべて", "計画", "製造指示済", "仕掛", "半製品", "製品", "中止" });
        _status.SelectedIndex = 0;
        _status.SelectedIndexChanged += (_, _) => ReloadData();
        Add(filter, _status, x, 10); x += 142;

        Add(filter, Ui.Caption("製品"), x, 14); x += 40;
        Add(filter, _product, x, 10); x += 252;

        Add(filter, Ui.Caption("製造予定日"), x, 14); x += 78;
        _from.Value = new DateTime(DateTime.Today.Year, 1, 1);
        Add(filter, _from, x, 10); x += 138;
        Add(filter, Ui.Value("〜"), x, 14); x += 22;
        _to.Value = DateTime.Today.AddMonths(3);
        Add(filter, _to, x, 10); x += 142;

        var search = Ui.PrimaryButton("検索", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => ReloadData();
        filter.Controls.Add(search);

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        _grid.Columns.AddRange(
            Ui.Col("LotNo", "ロット番号", 140),
            Ui.Col("Product", "製品", 240),
            Ui.Col("PlanDate", "製造予定日", 100),
            Ui.Col("Planned", "計画数", 80, rightAlign: true),
            Ui.Col("Completed", "完成数", 80, rightAlign: true),
            Ui.Col("Process", "工程", 80, rightAlign: true),
            Ui.MoneyCol("Material", "材料費", 110),
            Ui.MoneyCol("Labor", "労務費", 110),
            Ui.MoneyCol("Overhead", "製造経費", 110),
            Ui.MoneyCol("Total", "原価合計", 118),
            Ui.MoneyCol("Unit", "完成単価", 110),
            Ui.Col("Status", "状態", 84));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) OpenDetail(); };
        card.Controls.Add(_grid);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("ロットを発行", 120);
        newBtn.Click += (_, _) => NewLot();

        var openBtn = Ui.NormalButton("開く", 80);
        openBtn.Click += (_, _) => OpenDetail();

        var releaseBtn = Ui.NormalButton("製造指示", 100);
        releaseBtn.Click += (_, _) => Release();

        var cancelBtn = Ui.NormalButton("中止", 80);
        cancelBtn.Click += (_, _) => CancelLot();

        var deleteBtn = Ui.NormalButton("削除", 80);
        deleteBtn.Click += (_, _) => Delete();

        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportCsv();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { newBtn, openBtn, releaseBtn, cancelBtn, deleteBtn, csvBtn });

        _summary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 460, BackColor = Ui.Surface };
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

    private string? SelectedStatus => _status.SelectedIndex switch
    {
        1 => Codes.LotPlanned,
        2 => Codes.LotReleased,
        3 => Codes.LotWip,
        4 => Codes.LotSemi,
        5 => Codes.LotFinished,
        6 => Codes.LotCanceled,
        _ => null,
    };

    public override void ReloadData()
    {
        if (_product.Items.Count == 0)
        {
            _product.Items.Add("すべて");
            foreach (var p in Session.Product.ListProducts()) _product.Items.Add(p);
            _product.SelectedIndex = 0;
        }

        _rows = Session.Manufacturing.SearchLots(new ManufacturingFilter
        {
            From = _from.Value.Date,
            To = _to.Value.Date,
            Status = SelectedStatus,
            ProductCode = (_product.SelectedItem as Product)?.ProductCode,
        });

        _grid.Rows.Clear();
        foreach (var lot in _rows)
        {
            var full = Session.Manufacturing.GetLot(lot.LotId);
            var progress = full?.ProcessProgress ?? "-";

            var i = _grid.Rows.Add(
                lot.LotNo, $"{lot.ProductCode} {lot.ProductName}", lot.PlanDate.ToString("yyyy/MM/dd"),
                lot.PlannedQty, lot.CompletedQty, progress,
                lot.MaterialCost, lot.LaborCost, lot.OverheadCost, lot.TotalCost, lot.UnitCost,
                lot.StatusName);
            _grid.Rows[i].Tag = lot.LotId;

            _grid.Rows[i].Cells["Status"].Style.ForeColor = lot.Status switch
            {
                Codes.LotFinished => Ui.Accent,
                Codes.LotWip or Codes.LotSemi => Ui.Warning,
                Codes.LotCanceled => Ui.TextSub,
                _ => Ui.TextMain,
            };
        }

        var running = _rows.Where(r => r.IsRunning).ToList();
        var finished = _rows.Where(r => r.IsFinished).ToList();
        _summary.Text = $"{_rows.Count} 件   仕掛 {running.Count} 件 / {running.Sum(r => r.TotalCost):N0} 円   "
            + $"完成 {finished.Count} 件 / {finished.Sum(r => r.TotalCost):N0} 円";
    }

    private Lot? Selected()
    {
        if (_grid.CurrentRow?.Tag is not int id)
        {
            Ui.Warn(this, "対象のロットを選択してください。");
            return null;
        }
        return _rows.FirstOrDefault(r => r.LotId == id);
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void NewLot()
    {
        Run(() =>
        {
            using var f = new LotEditForm(Session, null);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void OpenDetail()
    {
        if (Selected() is not { } row) return;

        Run(() =>
        {
            using var f = new LotEditForm(Session, row.LotId);
            f.ShowDialog(this);
            ReloadData();
        });
    }

    private void Release()
    {
        if (Selected() is not { } row) return;

        if (!Ui.Confirm(this, $"{row.LotNo} の製造指示を出します。よろしいですか?")) return;

        Run(() =>
        {
            Session.Manufacturing.ReleaseLot(Session.CurrentUser, row.LotId);
            ReloadData();
        });
    }

    private void CancelLot()
    {
        if (Selected() is not { } row) return;
        if (!Ui.Confirm(this, $"{row.LotNo} を中止します。よろしいですか?")) return;

        Run(() =>
        {
            Session.Manufacturing.CancelLot(Session.CurrentUser, row.LotId, "画面から中止");
            ReloadData();
        });
    }

    private void Delete()
    {
        if (Selected() is not { } row) return;
        if (!Ui.Confirm(this, $"{row.LotNo} を削除します。よろしいですか?")) return;

        Run(() =>
        {
            Session.Manufacturing.DeleteLot(Session.CurrentUser, row.LotId);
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
            FileName = $"製造ロット_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。{Environment.NewLine}{dlg.FileName}");
    }
}
