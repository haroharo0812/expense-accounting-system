using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 見積の一覧。申請ごとに相見積を並べて比較し、1件を採用する。
/// 採用した見積からは、そのまま発注を作成できる。
/// </summary>
public sealed class QuotationListView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly ComboBox _status = Ui.Combo(130);
    private readonly ComboBox _partner = Ui.Combo(200);
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly TextBox _keyword = Ui.Text(180);
    private readonly CheckBox _mine = new() { Text = "自分が登録したもののみ", AutoSize = true, Font = Ui.FontBase };
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<Quotation> _rows = new();

    public QuotationListView(Session session) : base(session)
    {
        var header = Ui.PageHeader("見積管理",
            "購買・稟議などの申請に紐づけて相見積を登録し、比較したうえで採用します。採用した見積から発注を作成できます。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("状態"), x, 14); x += 40;
        _status.Items.AddRange(new object[] { "すべて", "下書き", "入手済", "採用", "不採用" });
        _status.SelectedIndex = 0;
        Add(filter, _status, x, 10); x += 142;

        Add(filter, Ui.Caption("取引先"), x, 14); x += 52;
        Add(filter, _partner, x, 10); x += 212;

        Add(filter, Ui.Caption("見積日"), x, 14); x += 52;
        _from.Value = new DateTime(DateTime.Today.Year, 1, 1);
        Add(filter, _from, x, 10); x += 138;
        Add(filter, Ui.Value("〜"), x, 14); x += 22;
        _to.Value = DateTime.Today.AddMonths(3);
        Add(filter, _to, x, 10); x += 142;

        Add(filter, Ui.Caption("キーワード"), x, 14); x += 70;
        _keyword.PlaceholderText = "件名・見積番号";
        Add(filter, _keyword, x, 10); x += 190;

        Add(filter, _mine, x, 14); x += 170;

        var search = Ui.PrimaryButton("検索", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => ReloadData();
        filter.Controls.Add(search);

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        _grid.Columns.AddRange(
            Ui.Col("QuotationNo", "見積番号", 130),
            Ui.Col("Partner", "取引先", 170),
            Ui.Col("Title", "件名", 240),
            Ui.Col("Date", "見積日", 90),
            Ui.Col("Valid", "有効期限", 130),
            Ui.MoneyCol("Amount", "税込金額", 120),
            Ui.MoneyCol("Net", "税抜", 110),
            Ui.Col("Delivery", "納期", 70),
            Ui.Col("Request", "紐づく申請", 130),
            Ui.Col("Status", "状態", 80));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Edit(); };
        card.Controls.Add(_grid);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("見積を登録", 110);
        newBtn.Click += (_, _) => NewQuotation();

        var editBtn = Ui.NormalButton("編集", 80);
        editBtn.Click += (_, _) => Edit();

        var compareBtn = Ui.NormalButton("申請内で比較", 120);
        compareBtn.Click += (_, _) => Compare();

        var adoptBtn = Ui.NormalButton("採用", 80);
        adoptBtn.Click += (_, _) => Adopt();

        var rejectBtn = Ui.NormalButton("不採用", 90);
        rejectBtn.Click += (_, _) => Reject();

        var resetBtn = Ui.NormalButton("判断を取消", 110);
        resetBtn.Click += (_, _) => ResetDecision();

        var orderBtn = Ui.NormalButton("発注を作成", 110);
        orderBtn.Click += (_, _) => CreateOrder();

        var deleteBtn = Ui.NormalButton("削除", 80);
        deleteBtn.Click += (_, _) => Delete();

        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportCsv();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[]
        {
            newBtn, editBtn, compareBtn, adoptBtn, rejectBtn, resetBtn, orderBtn, deleteBtn, csvBtn,
        });

        _summary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 300, BackColor = Ui.Surface };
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
        1 => Codes.QuoDraft,
        2 => Codes.QuoReceived,
        3 => Codes.QuoAdopted,
        4 => Codes.QuoRejected,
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

        _rows = Session.Quotation.Search(new ProcurementFilter
        {
            From = _from.Value.Date,
            To = _to.Value.Date,
            Status = SelectedStatus,
            PartnerCode = (_partner.SelectedItem as Partner)?.PartnerCode,
            Keyword = _keyword.Text.Trim(),
            CreatedByUserId = _mine.Checked ? Session.CurrentUser.UserId : null,
        });

        Render(_rows);
        _summary.Text = $"{_rows.Count} 件   採用 {_rows.Count(r => r.IsAdopted)} 件";
    }

    private void Render(List<Quotation> rows)
    {
        _grid.Rows.Clear();
        foreach (var q in rows)
        {
            var i = _grid.Rows.Add(
                q.QuotationNo, q.PartnerName ?? "", q.Title, q.QuotationDate.ToString("yyyy/MM/dd"),
                q.ValidUntilText, q.Amount, q.NetAmount, q.DeliveryText,
                q.RequestNo ?? "", q.StatusName);
            _grid.Rows[i].Tag = q.QuotationId;

            _grid.Rows[i].Cells["Status"].Style.ForeColor = q.Status switch
            {
                Codes.QuoAdopted => Ui.Accent,
                Codes.QuoRejected => Ui.TextSub,
                _ => Ui.TextMain,
            };
            if (q.IsAdopted) _grid.Rows[i].DefaultCellStyle.Font = Ui.FontBold;
            if (q.IsExpired && !q.IsAdopted) _grid.Rows[i].Cells["Valid"].Style.ForeColor = Ui.Danger;
        }
    }

    private Quotation? Selected()
    {
        if (_grid.CurrentRow?.Tag is not int id)
        {
            Ui.Warn(this, "対象の見積を選択してください。");
            return null;
        }
        return _rows.FirstOrDefault(q => q.QuotationId == id);
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void NewQuotation()
    {
        Run(() =>
        {
            var q = new Quotation { QuotationDate = DateTime.Today, Status = Codes.QuoReceived };
            using var f = new QuotationEditForm(Session, q);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void Edit()
    {
        if (Selected() is not { } q) return;

        if (!q.IsEditable)
        {
            Ui.Warn(this, $"ステータスが「{q.StatusName}」の見積は編集できません。先に判断を取り消してください。");
            return;
        }

        Run(() =>
        {
            var full = Session.Quotation.Get(q.QuotationId);
            if (full is null) return;

            using var f = new QuotationEditForm(Session, full);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    /// <summary>同じ申請に紐づく見積だけを抜き出して並べる。</summary>
    private void Compare()
    {
        if (Selected() is not { } q) return;

        if (q.RequestId is not { } reqId)
        {
            Ui.Warn(this, "この見積は申請に紐づいていません。比較するには申請に紐づけてください。");
            return;
        }

        Run(() =>
        {
            var list = Session.Quotation.ListByRequest(reqId);
            _rows = list;
            Render(list);

            var cheapest = list.Where(x => x.Status != Codes.QuoRejected).OrderBy(x => x.Amount).FirstOrDefault();
            _summary.Text = $"申請 {q.RequestNo} の見積 {list.Count} 件"
                + (cheapest is null ? "" : $"   最安 {cheapest.PartnerName} {cheapest.Amount:N0} 円");
        });
    }

    private void Adopt()
    {
        if (Selected() is not { } q) return;

        var message = $"{q.QuotationNo} {q.PartnerName} {q.Amount:N0} 円\n\n";
        if (q.RequestId is not null)
            message += "この見積を採用します。同じ申請の他の見積は不採用になります。\n\n";
        if (q.IsExpired)
            message += "※ 有効期限を過ぎています。採用する理由を入力してください。\n\n";
        message += "採用の理由 (任意)";

        using var dlg = new CommentForm("見積の採用", message, required: q.IsExpired);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.Quotation.Adopt(Session.CurrentUser, q.QuotationId, dlg.Comment)))
        {
            Ui.Info(this, "採用しました。「発注を作成」から発注に進めます。");
            ReloadData();
        }
    }

    private void Reject()
    {
        if (Selected() is not { } q) return;

        using var dlg = new CommentForm("見積の不採用",
            $"{q.QuotationNo} {q.PartnerName} {q.Amount:N0} 円\n\n不採用の理由を入力してください。", required: true);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.Quotation.Reject(Session.CurrentUser, q.QuotationId, dlg.Comment)))
            ReloadData();
    }

    private void ResetDecision()
    {
        if (Selected() is not { } q) return;
        if (!Ui.Confirm(this, $"{q.QuotationNo}\n\n採用・不採用の判断を取り消して「入手済」に戻しますか?")) return;

        if (TryRun(() => Session.Quotation.ResetDecision(Session.CurrentUser, q.QuotationId)))
            ReloadData();
    }

    private void CreateOrder()
    {
        if (Selected() is not { } q) return;

        if (!q.IsAdopted)
        {
            Ui.Warn(this, "採用した見積からのみ発注を作成できます。先に「採用」を実行してください。");
            return;
        }

        Run(() =>
        {
            var order = Session.Order.CreateFromQuotation(Session.CurrentUser, q.QuotationId, DefaultExpenseAccount());

            using var f = new PurchaseOrderEditForm(Session, order);
            if (f.ShowDialog(this) == DialogResult.OK)
            {
                Ui.Info(this, "発注を作成しました。発注管理の画面で確定・検収を行います。");
                RequestNavigate(Codes.Features.ProcOrder);
            }
        });
    }

    /// <summary>発注明細の計上科目の初期値 (消耗品費があればそれ、なければ最初の費用科目)。</summary>
    private string DefaultExpenseAccount()
    {
        var accounts = Session.Master.ListAccounts();
        var candidate = accounts.FirstOrDefault(a => a.AccountCode == "6250")
            ?? accounts.FirstOrDefault(a => a.AccountType == Codes.TypeExpense && !a.IsControl);
        return candidate?.AccountCode ?? "";
    }

    private void Delete()
    {
        if (Selected() is not { } q) return;
        if (!Ui.Confirm(this, $"{q.QuotationNo} {q.PartnerName}\n\nこの見積を削除しますか? 元に戻せません。")) return;

        if (TryRun(() => Session.Quotation.Delete(Session.CurrentUser, q.QuotationId)))
            ReloadData();
    }

    private void ExportCsv()
    {
        if (_grid.Rows.Count == 0) { Ui.Warn(this, "出力する明細がありません。"); return; }

        using var dlg = new SaveFileDialog
        {
            Title = "CSV出力",
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"見積一覧_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。\n{dlg.FileName}");
    }
}
