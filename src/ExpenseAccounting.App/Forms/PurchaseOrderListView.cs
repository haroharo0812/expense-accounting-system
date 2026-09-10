using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 発注の一覧。発注確定 → 検収 と進め、検収の時点で費用計上の仕訳と債務を作る。
/// 作成した債務はそのまま「債務・支払管理」に現れる。
/// </summary>
public sealed class PurchaseOrderListView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly ComboBox _status = Ui.Combo(130);
    private readonly ComboBox _partner = Ui.Combo(200);
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly TextBox _keyword = Ui.Text(180);
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<PurchaseOrder> _rows = new();

    public PurchaseOrderListView(Session session) : base(session)
    {
        var header = Ui.PageHeader("発注管理",
            "承認済みの申請と採用した見積をもとに発注し、検収した時点で費用を計上します。検収で作られた債務は支払管理に引き継がれます。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("状態"), x, 14); x += 40;
        _status.Items.AddRange(new object[] { "すべて", "未発注", "発注済", "検収済", "取消" });
        _status.SelectedIndex = 0;
        Add(filter, _status, x, 10); x += 142;

        Add(filter, Ui.Caption("発注先"), x, 14); x += 52;
        Add(filter, _partner, x, 10); x += 212;

        Add(filter, Ui.Caption("発注日"), x, 14); x += 52;
        _from.Value = new DateTime(DateTime.Today.Year, 1, 1);
        Add(filter, _from, x, 10); x += 138;
        Add(filter, Ui.Value("〜"), x, 14); x += 22;
        _to.Value = DateTime.Today.AddMonths(3);
        Add(filter, _to, x, 10); x += 142;

        Add(filter, Ui.Caption("キーワード"), x, 14); x += 70;
        _keyword.PlaceholderText = "件名・発注番号";
        Add(filter, _keyword, x, 10); x += 190;

        var search = Ui.PrimaryButton("検索", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => ReloadData();
        filter.Controls.Add(search);

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        _grid.Columns.AddRange(
            Ui.Col("OrderNo", "発注番号", 118),
            Ui.Col("Partner", "発注先", 145),
            Ui.Col("Title", "件名", 190),
            Ui.Col("OrderDate", "発注日", 88),
            Ui.Col("Delivery", "納期", 88),
            Ui.MoneyCol("Amount", "税込金額", 110),
            Ui.Col("Dept", "負担部門", 92),
            Ui.Col("Request", "根拠の申請", 118),
            Ui.Col("Quotation", "見積", 118),
            Ui.Col("Received", "検収日", 88),
            Ui.Col("Journal", "仕訳", 128),
            Ui.Col("Status", "状態", 70));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Edit(); };
        card.Controls.Add(_grid);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("発注を作成", 110);
        newBtn.Click += (_, _) => NewOrder();

        var editBtn = Ui.NormalButton("編集", 80);
        editBtn.Click += (_, _) => Edit();

        var placeBtn = Ui.NormalButton("発注確定", 100);
        placeBtn.Click += (_, _) => Place();

        var withdrawBtn = Ui.NormalButton("発注を戻す", 110);
        withdrawBtn.Click += (_, _) => Withdraw();

        var receiveBtn = Ui.NormalButton("検収", 80);
        receiveBtn.Click += (_, _) => Receive();

        var cancelReceiptBtn = Ui.NormalButton("検収取消", 100);
        cancelReceiptBtn.Click += (_, _) => CancelReceipt();

        var cancelBtn = Ui.NormalButton("発注取消", 100);
        cancelBtn.Click += (_, _) => CancelOrder();

        var deleteBtn = Ui.NormalButton("削除", 80);
        deleteBtn.Click += (_, _) => Delete();

        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportCsv();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[]
        {
            newBtn, editBtn, placeBtn, withdrawBtn, receiveBtn, cancelReceiptBtn, cancelBtn, deleteBtn, csvBtn,
        });

        _summary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 330, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);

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
        1 => Codes.PoDraft,
        2 => Codes.PoOrdered,
        3 => Codes.PoReceived,
        4 => Codes.PoCanceled,
        _ => null,
    };

    public override void ReloadData()
    {
        if (_partner.Items.Count == 0)
        {
            _partner.Items.Add("すべて");
            foreach (var p in Session.Master.ListPartners()) _partner.Items.Add(p);
            _partner.SelectedIndex = 0;
        }

        _rows = Session.Order.Search(new ProcurementFilter
        {
            From = _from.Value.Date,
            To = _to.Value.Date,
            Status = SelectedStatus,
            PartnerCode = (_partner.SelectedItem as Partner)?.PartnerCode,
            Keyword = _keyword.Text.Trim(),
        });

        _grid.Rows.Clear();
        foreach (var o in _rows)
        {
            var i = _grid.Rows.Add(
                o.OrderNo, o.PartnerName ?? "", o.Title, o.OrderDate.ToString("yyyy/MM/dd"),
                o.DeliveryDate?.ToString("yyyy/MM/dd") ?? "", o.Amount, o.DeptName ?? "",
                o.RequestNo ?? "", o.QuotationNo ?? "",
                o.ReceivedDate?.ToString("yyyy/MM/dd") ?? "", o.JournalNo ?? "", o.StatusName);
            _grid.Rows[i].Tag = o.PurchaseOrderId;

            _grid.Rows[i].Cells["Status"].Style.ForeColor = o.Status switch
            {
                Codes.PoOrdered => Ui.Warning,
                Codes.PoReceived => Ui.Accent,
                Codes.PoCanceled => Ui.TextSub,
                _ => Ui.TextMain,
            };
        }

        var open = _rows.Where(o => o.Status == Codes.PoOrdered).ToList();
        _summary.Text = $"{_rows.Count} 件   未検収 {open.Count} 件 / {open.Sum(o => o.Amount):N0} 円";
    }

    private PurchaseOrder? Selected()
    {
        if (_grid.CurrentRow?.Tag is not int id)
        {
            Ui.Warn(this, "対象の発注を選択してください。");
            return null;
        }
        return _rows.FirstOrDefault(o => o.PurchaseOrderId == id);
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void NewOrder()
    {
        Run(() =>
        {
            var user = Session.CurrentUser;
            var order = new PurchaseOrder
            {
                DeptCode = user.DeptCode,
                DeptName = user.DeptName,
                OrderDate = DateTime.Today,
                Status = Codes.PoDraft,
            };

            using var f = new PurchaseOrderEditForm(Session, order);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void Edit()
    {
        if (Selected() is not { } o) return;

        if (!o.IsEditable)
        {
            Ui.Warn(this, $"ステータスが「{o.StatusName}」の発注は編集できません。"
                + (o.Status == Codes.PoOrdered ? "\n内容を直すには、先に「発注を戻す」を実行してください。" : ""));
            return;
        }

        Run(() =>
        {
            var full = Session.Order.Get(o.PurchaseOrderId);
            if (full is null) return;

            using var f = new PurchaseOrderEditForm(Session, full);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void Place()
    {
        if (Selected() is not { } o) return;

        var message = $"{o.OrderNo} {o.PartnerName} {o.Amount:N0} 円\n\nこの内容で発注を確定しますか?";
        if (o.RequestNo is null)
            message += $"\n\n※ 根拠の申請に紐づいていません ({Session.Order.RequestRequiredAmount:N0} 円以上は紐づけが必要です)。";

        if (!Ui.Confirm(this, message)) return;

        if (TryRun(() => Session.Order.PlaceOrder(Session.CurrentUser, o.PurchaseOrderId)))
        {
            Ui.Info(this, "発注を確定しました。納品後に「検収」を実行すると費用が計上されます。");
            ReloadData();
        }
    }

    private void Withdraw()
    {
        if (Selected() is not { } o) return;

        using var dlg = new CommentForm("発注確定の取消",
            $"{o.OrderNo} {o.PartnerName}\n\n発注確定を取り消して「未発注」に戻します。理由を入力してください。", required: true);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.Order.WithdrawOrder(Session.CurrentUser, o.PurchaseOrderId, dlg.Comment)))
            ReloadData();
    }

    private void Receive()
    {
        if (Selected() is not { } o) return;

        if (!o.CanReceive)
        {
            Ui.Warn(this, $"ステータスが「{o.StatusName}」の発注は検収できません。発注確定してから検収してください。");
            return;
        }

        Run(() =>
        {
            var full = Session.Order.Get(o.PurchaseOrderId);
            if (full is null) return;

            using var f = new ReceiveOrderForm(Session, full);
            if (f.ShowDialog(this) == DialogResult.OK)
            {
                Ui.Info(this, "検収しました。費用の仕訳と債務を作成しました。\n支払は「債務・支払管理」から行います。");
                ReloadData();
            }
        });
    }

    private void CancelReceipt()
    {
        if (Selected() is not { } o) return;

        using var dlg = new CommentForm("検収の取消",
            $"{o.OrderNo} {o.PartnerName}\n\n検収を取り消します。仕訳が転記済みの場合は赤伝を作成し、未払の債務は取り消します。\n"
            + "理由を入力してください。", required: true);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.Order.CancelReceipt(Session.CurrentUser, o.PurchaseOrderId, dlg.Comment)))
        {
            Ui.Info(this, "検収を取り消しました。");
            ReloadData();
        }
    }

    private void CancelOrder()
    {
        if (Selected() is not { } o) return;

        using var dlg = new CommentForm("発注の取消",
            $"{o.OrderNo} {o.PartnerName}\n\nこの発注を取り消します。理由を入力してください。", required: true);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.Order.Cancel(Session.CurrentUser, o.PurchaseOrderId, dlg.Comment)))
            ReloadData();
    }

    private void Delete()
    {
        if (Selected() is not { } o) return;
        if (!Ui.Confirm(this, $"{o.OrderNo} {o.PartnerName}\n\nこの発注を削除しますか? 元に戻せません。")) return;

        if (TryRun(() => Session.Order.Delete(Session.CurrentUser, o.PurchaseOrderId)))
            ReloadData();
    }

    private void ExportCsv()
    {
        if (_grid.Rows.Count == 0) { Ui.Warn(this, "出力する明細がありません。"); return; }

        using var dlg = new SaveFileDialog
        {
            Title = "CSV出力",
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"発注一覧_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。\n{dlg.FileName}");
    }
}
