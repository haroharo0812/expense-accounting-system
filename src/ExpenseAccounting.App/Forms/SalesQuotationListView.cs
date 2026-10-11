using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 販売見積。得意先向けの見積を作り、粗利を確認したうえで受注・失注を記録する。
/// 受注した見積からは、仕入先ごとの発注と請求書を作れる。
/// </summary>
public sealed class SalesQuotationListView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly ComboBox _status = Ui.Combo(120);
    private readonly ComboBox _partner = Ui.Combo(200);
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly TextBox _keyword = Ui.Text(170);
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<SalesQuotation> _rows = new();

    public SalesQuotationListView(Session session) : base(session)
    {
        var header = Ui.PageHeader("販売見積",
            "得意先に出す見積です。明細ごとに売価と仕入原価を持たせ、粗利を見ながら金額を決められます。受注すると発注・請求へ展開できます。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("状態"), x, 14); x += 40;
        _status.Items.AddRange(new object[] { "すべて", "作成中", "提出済", "受注", "失注", "期限切れ", "取消" });
        _status.SelectedIndex = 0;
        Add(filter, _status, x, 10); x += 132;

        Add(filter, Ui.Caption("得意先"), x, 14); x += 52;
        Add(filter, _partner, x, 10); x += 212;

        Add(filter, Ui.Caption("見積日"), x, 14); x += 52;
        _from.Value = new DateTime(DateTime.Today.Year, 1, 1);
        Add(filter, _from, x, 10); x += 138;
        Add(filter, Ui.Value("〜"), x, 14); x += 22;
        _to.Value = DateTime.Today.AddMonths(3);
        Add(filter, _to, x, 10); x += 142;

        Add(filter, Ui.Caption("キーワード"), x, 14); x += 70;
        _keyword.PlaceholderText = "件名・見積番号";
        _keyword.KeyDown += (_, e) => { if (e.KeyCode == Keys.Enter) ReloadData(); };
        Add(filter, _keyword, x, 10); x += 180;

        var search = Ui.PrimaryButton("検索", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => ReloadData();
        filter.Controls.Add(search);

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        _grid.Columns.AddRange(
            Ui.Col("QuoteNo", "見積番号", 128),
            Ui.Col("Partner", "得意先", 170),
            Ui.Col("Title", "件名", 210),
            Ui.Col("QuoteDate", "見積日", 88),
            Ui.Col("Expiry", "有効期限", 88),
            Ui.MoneyCol("Amount", "売価 (税込)", 118),
            Ui.MoneyCol("Cost", "原価 (税込)", 118),
            Ui.MoneyCol("Profit", "粗利 (税抜)", 112),
            Ui.Col("Rate", "粗利率", 66, rightAlign: true),
            Ui.Col("Dept", "部門", 92),
            Ui.Col("Status", "状態", 72));
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) Edit(); };
        card.Controls.Add(_grid);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("見積を作成", 110);
        newBtn.Click += (_, _) => NewQuote();

        var editBtn = Ui.NormalButton("開く", 80);
        editBtn.Click += (_, _) => Edit();

        var copyBtn = Ui.NormalButton("複製", 80);
        copyBtn.Click += (_, _) => Copy();

        var cancelBtn = Ui.NormalButton("取消", 80);
        cancelBtn.Click += (_, _) => Cancel();

        var deleteBtn = Ui.NormalButton("削除", 80);
        deleteBtn.Click += (_, _) => Delete();

        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportCsv();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { newBtn, editBtn, copyBtn, cancelBtn, deleteBtn, csvBtn });

        _summary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 480, BackColor = Ui.Surface };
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
        1 => Codes.SqDraft,
        2 => Codes.SqSubmitted,
        3 => Codes.SqAccepted,
        4 => Codes.SqLost,
        5 => Codes.SqExpired,
        6 => Codes.SqCanceled,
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

        _rows = Session.SalesQuote.Search(new SalesFilter
        {
            From = _from.Value.Date,
            To = _to.Value.Date,
            Status = SelectedStatus,
            PartnerCode = (_partner.SelectedItem as Partner)?.PartnerCode,
            Keyword = _keyword.Text.Trim(),
        });

        _grid.Rows.Clear();
        foreach (var q in _rows)
        {
            var i = _grid.Rows.Add(
                q.QuoteNo, q.PartnerName ?? "", q.Title, q.QuoteDate.ToString("yyyy/MM/dd"),
                q.ExpiryDate?.ToString("yyyy/MM/dd") ?? "",
                q.Amount, q.CostAmount, q.GrossProfit, $"{q.MarginRate:0.#}%",
                q.DeptName ?? "", q.StatusName);
            _grid.Rows[i].Tag = q.SalesQuotationId;

            _grid.Rows[i].Cells["Status"].Style.ForeColor = q.Status switch
            {
                Codes.SqAccepted => Ui.Accent,
                Codes.SqSubmitted => Ui.Warning,
                Codes.SqLost or Codes.SqCanceled or Codes.SqExpired => Ui.TextSub,
                _ => Ui.TextMain,
            };
            if (q.GrossProfit < 0) _grid.Rows[i].Cells["Profit"].Style.ForeColor = Ui.Danger;
            if (q.IsExpired) _grid.Rows[i].Cells["Expiry"].Style.ForeColor = Ui.Danger;
        }

        var accepted = _rows.Where(r => r.Status == Codes.SqAccepted).ToList();
        _summary.Text = $"{_rows.Count} 件   受注 {accepted.Count} 件 / 売価 {accepted.Sum(r => r.Amount):N0} 円"
            + $" / 粗利 {accepted.Sum(r => r.GrossProfit):N0} 円";
    }

    private SalesQuotation? Selected()
    {
        if (_grid.CurrentRow?.Tag is not int id)
        {
            Ui.Warn(this, "対象の見積を選択してください。");
            return null;
        }
        return _rows.FirstOrDefault(r => r.SalesQuotationId == id);
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private void NewQuote()
    {
        Run(() =>
        {
            var q = Session.SalesQuote.CreateNew(Session.CurrentUser);
            using var f = new SalesQuotationEditForm(Session, q, readOnly: false);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void Edit()
    {
        if (Selected() is not { } row) return;

        Run(() =>
        {
            var q = Session.SalesQuote.Get(row.SalesQuotationId);
            if (q is null) { Ui.Warn(this, "見積が見つかりません。"); return; }

            using var f = new SalesQuotationEditForm(Session, q, readOnly: !q.IsEditable);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void Copy()
    {
        if (Selected() is not { } row) return;

        Run(() =>
        {
            var src = Session.SalesQuote.Get(row.SalesQuotationId);
            if (src is null) { Ui.Warn(this, "見積が見つかりません。"); return; }

            src.SalesQuotationId = 0;
            src.QuoteNo = "";
            src.Status = Codes.SqDraft;
            src.QuoteDate = DateTime.Today;
            src.ExpiryDate = DateTime.Today.AddDays(30);
            src.DecidedAt = null;
            src.DecidedByUserId = null;
            src.ResultReason = null;
            src.RowVer = null;
            foreach (var l in src.Lines) { l.SalesQuotationLineId = 0; l.SalesQuotationId = 0; }

            using var f = new SalesQuotationEditForm(Session, src, readOnly: false);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void Cancel()
    {
        if (Selected() is not { } row) return;

        var reason = Ui.Confirm(this, $"{row.QuoteNo} を取り消します。よろしいですか?") ? "画面から取消" : null;
        if (reason is null) return;

        Run(() =>
        {
            Session.SalesQuote.Cancel(Session.CurrentUser, row.SalesQuotationId, reason);
            ReloadData();
        });
    }

    private void Delete()
    {
        if (Selected() is not { } row) return;
        if (!Ui.Confirm(this, $"{row.QuoteNo} を削除します。よろしいですか?")) return;

        Run(() =>
        {
            Session.SalesQuote.Delete(Session.CurrentUser, row.SalesQuotationId);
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
            FileName = $"販売見積_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。{Environment.NewLine}{dlg.FileName}");
    }
}
