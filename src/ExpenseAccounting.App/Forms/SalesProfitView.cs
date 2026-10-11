using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 粗利管理。
/// 販売見積の「予定粗利」と、そこから展開した請求 (売上) ・検収済みの発注 (原価) の
/// 「実績粗利」を並べて、見積どおりに儲かったかを確認する。
/// </summary>
public sealed class SalesProfitView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly ComboBox _status = Ui.Combo(120);
    private readonly ComboBox _partner = Ui.Combo(200);
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly CheckBox _actualOnly = new() { Text = "実績のあるものだけ", AutoSize = true, Font = Ui.FontBase };
    private readonly Label _summary = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };
    private readonly Label _note = new() { Font = Ui.FontSub, ForeColor = Ui.TextSub, AutoSize = true };

    private List<SalesProfitRow> _rows = new();

    public SalesProfitView(Session session) : base(session)
    {
        var header = Ui.PageHeader("粗利管理",
            "販売見積の予定粗利と、請求 (売上) ・検収済みの発注 (原価) から計算した実績粗利を対比します。金額はすべて税抜です。");

        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("状態"), x, 14); x += 40;
        _status.Items.AddRange(new object[] { "すべて", "受注のみ", "作成中", "提出済", "失注" });
        _status.SelectedIndex = 1;
        _status.SelectedIndexChanged += (_, _) => ReloadData();
        Add(filter, _status, x, 10); x += 132;

        Add(filter, Ui.Caption("得意先"), x, 14); x += 52;
        Add(filter, _partner, x, 10); x += 212;

        Add(filter, Ui.Caption("見積日"), x, 14); x += 52;
        _from.Value = new DateTime(DateTime.Today.Year, 1, 1);
        Add(filter, _from, x, 10); x += 138;
        Add(filter, Ui.Value("〜"), x, 14); x += 22;
        _to.Value = DateTime.Today.AddMonths(3);
        Add(filter, _to, x, 10); x += 142;

        _actualOnly.CheckedChanged += (_, _) => ReloadData();
        Add(filter, _actualOnly, x, 14); x += 160;

        var search = Ui.PrimaryButton("集計", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => ReloadData();
        filter.Controls.Add(search);

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        // 予定と実績を横に並べるため、1 列あたりの幅は詰めている
        _grid.Columns.AddRange(
            Ui.Col("QuoteNo", "見積番号", 116),
            Ui.Col("Partner", "得意先", 130),
            Ui.Col("Title", "件名", 150),
            Ui.Col("QuoteDate", "見積日", 82),
            Ui.Col("Status", "状態", 60),
            Ui.MoneyCol("PlanSales", "予定売上", 104),
            Ui.MoneyCol("PlanCost", "予定原価", 104),
            Ui.MoneyCol("PlanProfit", "予定粗利", 104),
            Ui.Col("PlanRate", "予定率", 68, rightAlign: true),
            Ui.MoneyCol("ActualSales", "実績売上", 104),
            Ui.MoneyCol("ActualCost", "実績原価", 104),
            Ui.MoneyCol("ActualProfit", "実績粗利", 104),
            Ui.Col("ActualRate", "実績率", 68, rightAlign: true),
            Ui.MoneyCol("Diff", "差異", 100),
            Ui.Col("Docs", "伝票", 88));
        card.Controls.Add(_grid);

        // C# 版の不具合を修正: 高さ 64 では長い注記が右端で切れていた。注記を折り返して 2 行まで出せるよう高さを 84 にする
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 84, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportCsv();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.Add(csvBtn);

        _summary.Location = new Point(0, 6);
        _note.Location = new Point(0, 32);
        _note.MaximumSize = new Size(700, 0);   // 折り返す
        var right = new Panel { Dock = DockStyle.Right, Width = 720, BackColor = Ui.Surface };
        right.Controls.Add(_summary);
        right.Controls.Add(_note);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);

        // 狭い窓 (メイン画面が最小のとき) でボタンと右の表示が重ならないよう、並びきらなければ 2 行にする
        G5aLayout.StackBottom(bottom, flow, right, 84, 62, 6);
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
        1 => Codes.SqAccepted,
        2 => Codes.SqDraft,
        3 => Codes.SqSubmitted,
        4 => Codes.SqLost,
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

        var all = Session.SalesQuote.ListProfit(new SalesFilter
        {
            From = _from.Value.Date,
            To = _to.Value.Date,
            Status = SelectedStatus,
            PartnerCode = (_partner.SelectedItem as Partner)?.PartnerCode,
        });

        _rows = _actualOnly.Checked ? all.Where(r => r.HasActual).ToList() : all;

        _grid.Rows.Clear();
        foreach (var r in _rows)
        {
            var docs = r.HasActual ? $"請求{r.InvoiceCount} / 発注{r.OrderCount}" : "(未展開)";

            var i = _grid.Rows.Add(
                r.QuoteNo, r.PartnerName, r.Title, r.QuoteDate.ToString("yyyy/MM/dd"), r.StatusName,
                r.PlanSalesNet, r.PlanCostNet, r.PlanGrossProfit, $"{r.PlanMarginRate:0.#}%",
                r.ActualSalesNet, r.ActualCostNet, r.ActualGrossProfit, $"{r.ActualMarginRate:0.#}%",
                r.HasActual ? r.ProfitDifference : 0m, docs);
            _grid.Rows[i].Tag = r.SalesQuotationId;

            if (!r.HasActual)
            {
                foreach (var c in new[] { "ActualSales", "ActualCost", "ActualProfit", "ActualRate", "Diff" })
                    _grid.Rows[i].Cells[c].Style.ForeColor = Ui.TextSub;
            }
            else
            {
                _grid.Rows[i].Cells["Diff"].Style.ForeColor = r.ProfitDifference switch
                {
                    < 0 => Ui.Danger,
                    > 0 => Ui.Accent,
                    _ => Ui.TextMain,
                };
            }

            if (r.PlanGrossProfit < 0) _grid.Rows[i].Cells["PlanProfit"].Style.ForeColor = Ui.Danger;
        }

        var withActual = _rows.Where(r => r.HasActual).ToList();
        var planProfit = _rows.Sum(r => r.PlanGrossProfit);
        var actualProfit = withActual.Sum(r => r.ActualGrossProfit);

        _summary.Text = $"{_rows.Count} 件   予定粗利 {planProfit:N0} 円"
            + (withActual.Count == 0 ? "" : $"   実績粗利 {actualProfit:N0} 円 ({withActual.Count} 件)");

        _note.Text = withActual.Count == 0
            ? "実績は、見積から作成した請求書と検収済みの発注から集計します。"
            : $"実績のある {withActual.Count} 件の予定粗利は {withActual.Sum(r => r.PlanGrossProfit):N0} 円 "
              + $"→ 差異 {actualProfit - withActual.Sum(r => r.PlanGrossProfit):N0} 円 "
              + "(実績原価は検収済みの発注だけを数えます。未検収の発注や、セット品・加工品の"
              + "加工費のように仕入を伴わない原価は含まれません)";
    }

    private void ExportCsv()
    {
        if (_grid.Rows.Count == 0) { Ui.Warn(this, "出力する明細がありません。"); return; }

        using var dlg = new SaveFileDialog
        {
            Title = "CSV出力",
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"粗利管理_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。{Environment.NewLine}{dlg.FileName}");
    }
}
