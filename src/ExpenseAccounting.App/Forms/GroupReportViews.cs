using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/*====================================================================
 * 連結精算表
 *==================================================================*/

/// <summary>
/// 連結精算表。個別合算 → 消去 → 連結 の並びで、どこで数字が動いたかが見える。
/// 会社ごとの列も出すので、どの会社の残高が効いているかも分かる。
/// </summary>
public sealed class ConsolWorksheetView : ViewBase
{
    private readonly ComboBox _package = Ui.Combo(320);
    private readonly ComboBox _statement = Ui.Combo(120);
    private readonly DataGridView _grid = Ui.Grid();
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private readonly Label _profit = new() { Font = Ui.FontBase, AutoSize = false, Width = 1200, Height = 40 };

    private List<Consolidation> _packages = new();
    private List<ConsolWorksheetRow> _rows = new();

    public ConsolWorksheetView(Session session) : base(session)
    {
        var header = Ui.PageHeader("連結精算表",
            "個別の合算 → 消去仕訳 → 連結 の順に並べます。会社ごとの残高も一緒に出します。");

        var card = Ui.Card("精算表");
        card.Dock = DockStyle.Fill;
        card.Controls.Add(_grid);

        var profitCard = Ui.Card("連結損益");
        profitCard.Dock = DockStyle.Bottom;
        profitCard.Height = 92;
        // C# 版の不具合を修正: 要約を (0, 0) に置いていて、カードの見出し「連結損益」を隠していた。
        // 見出しの下に置き、幅で折り返す (OnLayout)
        _profit.Location = new Point(14, 38);
        _profit.AutoSize = true;
        _profit.MaximumSize = new Size(1200, 0);
        _profit.SizeChanged += (_, _) => PerformLayout();
        profitCard.Controls.Add(_profit);
        _profitCard = profitCard;

        // Dock は「後から足したものが外側」になる。
        // 下端にボタン行、その上に連結損益の要約を置く。
        Controls.Add(card);
        Controls.Add(profitCard);
        Controls.Add(BuildBottom());
        Controls.Add(BuildFilter());
        Controls.Add(header);
    }

    private Panel BuildFilter()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface };

        var l1 = Ui.Caption("連結");
        l1.Location = new Point(0, 14);
        panel.Controls.Add(l1);
        _package.Location = new Point(40, 10);
        _package.SelectedIndexChanged += (_, _) => ReloadData();
        panel.Controls.Add(_package);

        var l2 = Ui.Caption("対象");
        l2.Location = new Point(380, 14);
        panel.Controls.Add(l2);
        _statement.Items.AddRange(new object[] { "貸借対照表", "損益計算書", "すべて" });
        _statement.SelectedIndex = 2;
        _statement.SelectedIndexChanged += (_, _) => Render();
        _statement.Location = new Point(420, 10);
        panel.Controls.Add(_statement);

        return panel;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var refresh = Ui.PrimaryButton("再集計", 100);
        refresh.Click += (_, _) => ReloadData();

        var csv = Ui.NormalButton("CSV出力", 100);
        csv.Click += (_, _) => Export();

        var x = 0;
        foreach (var b in new Control[] { refresh, csv })
        {
            b.Location = new Point(x, 6);
            bottom.Controls.Add(b);
            x += b.Width + 8;
        }

        _summary.Location = new Point(x + 12, 14);
        bottom.Controls.Add(_summary);
        return bottom;
    }

    public override void ReloadData()
    {
        if (_package.Items.Count == 0)
        {
            _packages = Session.Consolidation.ListConsolidations()
                .Where(c => c.Status != Codes.CnsDraft).ToList();
            foreach (var c in _packages) _package.Items.Add($"{c.ConsolNo}  {c.PeriodText}  {c.Title}");
            if (_packages.Count > 0) _package.SelectedIndex = 0;
        }

        if (_package.SelectedIndex < 0 || _package.SelectedIndex >= _packages.Count)
        {
            _rows = new List<ConsolWorksheetRow>();
            _grid.Columns.Clear();
            _grid.Rows.Clear();
            _summary.Text = "取込が済んだ連結パッケージがありません。";
            _profit.Text = "";
            return;
        }

        var package = _packages[_package.SelectedIndex];
        _rows = Session.Consolidation.GetWorksheet(package.ConsolidationId);
        BuildColumns(package);
        Render();
        RenderProfit(package);
    }

    private List<ConsolCompany> _companies = new();

    private Panel? _profitCard;

    /// <summary>連結損益の要約は幅で折り返し、入る高さにする (C# 版の不具合を修正: 幅 1200 固定で、狭いと右端が切れていた)。</summary>
    protected override void OnLayout(LayoutEventArgs e)
    {
        if (_profitCard is not null)
        {
            var width = Math.Max(200, ClientSize.Width - Padding.Horizontal - 28);
            if (_profit.MaximumSize.Width != width) _profit.MaximumSize = new Size(width, 0);
            RowWrap.Height(_profitCard, Math.Max(92, 38 + _profit.Height + 12));
        }
        base.OnLayout(e);
    }

    private void BuildColumns(Consolidation package)
    {
        _companies = Session.Consolidation.ListConsolCompanies(package.ConsolidationId);

        _grid.Columns.Clear();
        _grid.Columns.Add(Ui.Col("Section", "区分", 140));
        _grid.Columns.Add(Ui.Col("Account", "連結科目", 200));

        // 列見出しは略称を使う。正式名称は幅に収まらず折り返して切れてしまう。
        var shortNames = Session.Companies.ListCompanies(activeOnly: false)
            .ToDictionary(c => c.CompanyCode, c => c.ShortName, StringComparer.OrdinalIgnoreCase);

        foreach (var c in _companies)
        {
            var label = shortNames.GetValueOrDefault(c.CompanyCode, c.CompanyName);
            _grid.Columns.Add(Ui.MoneyCol($"C_{c.CompanyCode}", label, 130));
        }

        _grid.Columns.Add(Ui.MoneyCol("Simple", "個別合算", 140));
        _grid.Columns.Add(Ui.MoneyCol("ElimDr", "消去 借方", 120));
        _grid.Columns.Add(Ui.MoneyCol("ElimCr", "消去 貸方", 120));
        _grid.Columns.Add(Ui.MoneyCol("Consolidated", "連結", 140));
    }

    private void Render()
    {
        _grid.Rows.Clear();
        if (_grid.Columns.Count == 0) return;

        var filter = _statement.SelectedIndex switch
        {
            0 => "BS",
            1 => "PL",
            _ => null,
        };

        var target = filter is null ? _rows : _rows.Where(r => r.StatementType == filter).ToList();

        foreach (var r in target)
        {
            var values = new List<object?> { r.SectionName, r.ConsolAccountName };
            foreach (var c in _companies) values.Add(r.ByCompany.GetValueOrDefault(c.CompanyCode));
            values.Add(r.Simple);
            values.Add(r.ElimDebit == 0 ? null : r.ElimDebit);
            values.Add(r.ElimCredit == 0 ? null : r.ElimCredit);
            values.Add(r.Consolidated);

            var i = Ui.AddRow(_grid, values.ToArray());

            if (r.ElimDebit != 0 || r.ElimCredit != 0)
            {
                _grid.Rows[i].Cells["ElimDr"].Style.ForeColor = Ui.Danger;
                _grid.Rows[i].Cells["ElimCr"].Style.ForeColor = Ui.Danger;
            }
            _grid.Rows[i].Cells["Consolidated"].Style.Font = Ui.FontBold;
        }

        var bsCount = _rows.Count(r => r.StatementType == "BS");
        var plCount = _rows.Count(r => r.StatementType == "PL");
        var elimTotal = _rows.Sum(r => r.ElimDebit);
        _summary.Text = $"科目 {target.Count} 行 (BS {bsCount} / PL {plCount}) ／ 消去の総額 {elimTotal:N0} 円";
    }

    private void RenderProfit(Consolidation package)
    {
        var s = Session.Consolidation.GetProfitSummary(package.ConsolidationId);

        _profit.Text =
            $"売上高 {s.Sales:N0}　　売上総利益 {s.GrossProfit:N0} ({s.GrossMarginRate:0.0}%)　　" +
            $"営業利益 {s.OperatingProfit:N0} ({s.OperatingMarginRate:0.0}%)　　経常利益 {s.OrdinaryProfit:N0}" +
            Environment.NewLine +
            $"税引前当期純利益 {s.PretaxProfit:N0}　　当期純利益 {s.NetProfit:N0}　　" +
            $"うち非支配株主に帰属 {s.MinorityProfit:N0}　　親会社株主に帰属する当期純利益 {s.ParentNetProfit:N0}";

        _profit.ForeColor = s.ParentNetProfit >= 0 ? Ui.TextMain : Ui.Danger;
    }

    private void Export()
    {
        if (_grid.Rows.Count == 0) { Ui.Warn(this, "出力するデータがありません。"); return; }

        using var dlg = new SaveFileDialog
        {
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"連結精算表_{DateTime.Today:yyyyMMdd}.csv",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        Run(() => Ui.ExportGridToCsv(_grid, dlg.FileName));
        Ui.Info(this, "CSV を出力しました。" + Environment.NewLine + dlg.FileName);
    }
}

/*====================================================================
 * 統合 BI
 *==================================================================*/

/// <summary>
/// グループ全社の売上・利益・予実を 1 つの画面にまとめる。
/// 連結の消去は通していないので、各社の実力をそのまま比べられる。
/// </summary>
public sealed class GroupBiView : ViewBase
{
    private readonly ComboBox _year = Ui.Combo(110);
    private readonly DataGridView _grid = Ui.Grid();
    private readonly ChartPanel _chartSales = new() { Dock = DockStyle.Fill };
    private readonly ChartPanel _chartTrend = new() { Dock = DockStyle.Fill };
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<GroupPerformanceRow> _rows = new();
    private TableLayoutPanel? _charts;

    /// <summary>低い画面では、グラフと表で高さを分け合う (C# 版の不具合を修正: グラフを 300px に固定していて、表が潰れていた)。</summary>
    protected override void OnLayout(LayoutEventArgs e)
    {
        if (_charts is not null)
        {
            var rest = ClientSize.Height - Padding.Vertical - 62 - 46 - 48;
            RowWrap.Height(_charts, RowWrap.Share(rest, 200, 300));
        }
        base.OnLayout(e);
    }

    public GroupBiView(Session session) : base(session)
    {
        var header = Ui.PageHeader("統合BI",
            "グループ各社の売上・利益・予算達成率をまとめて見ます。会社ごとに接続して読み出しています。");

        _grid.Columns.AddRange(
            Ui.Col("Code", "会社", 80),
            Ui.Col("Name", "会社名", 200),
            Ui.MoneyCol("Sales", "売上高", 140),
            Ui.MoneyCol("Cogs", "売上原価", 140),
            Ui.MoneyCol("Gross", "売上総利益", 140),
            Ui.Col("GrossRate", "粗利率", 80, rightAlign: true),
            Ui.MoneyCol("Sga", "販管費", 130),
            Ui.MoneyCol("Operating", "営業利益", 140),
            Ui.MoneyCol("Budget", "売上予算", 140),
            Ui.Col("Achieve", "達成率", 80, rightAlign: true),
            Ui.Col("Note", "メモ", 200));

        var card = Ui.Card("会社別の実績");
        card.Dock = DockStyle.Fill;
        card.Controls.Add(_grid);

        var charts = new TableLayoutPanel
        {
            Dock = DockStyle.Bottom, Height = 300, ColumnCount = 2, RowCount = 1, BackColor = Color.White,
        };
        charts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        charts.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        var c1 = Ui.Card("会社別 売上と営業利益");
        c1.Dock = DockStyle.Fill;
        c1.Controls.Add(_chartSales);

        var c2 = Ui.Card("グループ売上の推移");
        c2.Dock = DockStyle.Fill;
        c2.Controls.Add(_chartTrend);

        charts.Controls.Add(c1, 0, 0);
        charts.Controls.Add(c2, 1, 0);
        _charts = charts;

        Controls.Add(card);
        Controls.Add(BuildBottom());
        Controls.Add(charts);
        Controls.Add(BuildFilter());
        Controls.Add(header);
    }

    private Panel BuildFilter()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface };
        var l = Ui.Caption("年度");
        l.Location = new Point(0, 14);
        panel.Controls.Add(l);
        _year.Location = new Point(40, 10);
        _year.SelectedIndexChanged += (_, _) => ReloadData();
        panel.Controls.Add(_year);
        return panel;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };
        var refresh = Ui.PrimaryButton("再集計", 100);
        refresh.Location = new Point(0, 6);
        refresh.Click += (_, _) => ReloadData();
        bottom.Controls.Add(refresh);

        _summary.Location = new Point(120, 14);
        bottom.Controls.Add(_summary);
        return bottom;
    }

    public override void ReloadData()
    {
        if (_year.Items.Count == 0)
        {
            var current = Session.CurrentFiscalYear;
            for (var y = current + 1; y >= current - 4; y--) _year.Items.Add($"{y}年度");
            _year.SelectedIndex = 1;
        }

        var year = ParseYear();
        _rows = Session.GroupBi.GetPerformance(year);
        _grid.Rows.Clear();

        foreach (var r in _rows)
        {
            var i = Ui.AddRow(_grid, r.CompanyCode, r.CompanyName, r.Sales, r.CostOfSales,
                r.GrossProfit, $"{r.GrossMarginRate:0.0}%", r.Sga, r.OperatingProfit,
                r.BudgetSales, r.BudgetSales == 0 ? "" : $"{r.SalesAchievementRate:0.0}%",
                r.Error ?? "");

            if (r.Error is not null) _grid.Rows[i].DefaultCellStyle.ForeColor = Ui.Danger;
            else if (r.OperatingProfit < 0) _grid.Rows[i].Cells["Operating"].Style.ForeColor = Ui.Danger;

            if (r.BudgetSales > 0 && r.SalesAchievementRate < 90)
                _grid.Rows[i].Cells["Achieve"].Style.ForeColor = Ui.Warning;
        }

        var ok = _rows.Where(r => r.Error is null).ToList();
        if (ok.Count > 0)
        {
            var i = Ui.AddRow(_grid, "", "グループ合計",
                ok.Sum(r => r.Sales), ok.Sum(r => r.CostOfSales), ok.Sum(r => r.GrossProfit),
                "", ok.Sum(r => r.Sga), ok.Sum(r => r.OperatingProfit),
                ok.Sum(r => r.BudgetSales), "", "");
            _grid.Rows[i].DefaultCellStyle.Font = Ui.FontBold;
            _grid.Rows[i].DefaultCellStyle.BackColor = Ui.PrimaryLight;
        }

        RenderCharts(year);

        var failed = _rows.Count(r => r.Error is not null);
        _summary.Text = $"{year}年度 ／ 対象 {_rows.Count} 社" +
                        (failed > 0 ? $" (うち {failed} 社は読めませんでした)" : "") +
                        $" ／ グループ売上 {ok.Sum(r => r.Sales):N0} 円";
    }

    private int ParseYear()
    {
        var text = _year.SelectedItem?.ToString() ?? "";
        return int.TryParse(text.Replace("年度", ""), out var y) ? y : Session.CurrentFiscalYear;
    }

    private void RenderCharts(int year)
    {
        var ok = _rows.Where(r => r.Error is null).ToList();

        _chartSales.Kind = ChartKind.Bar;
        _chartSales.SetData(
            ok.Select(r => r.CompanyName),
            new ChartSeries("売上高", ChartPanel.PaletteAt(0), ok.Select(r => r.Sales)),
            new ChartSeries("営業利益", ChartPanel.PaletteAt(2), ok.Select(r => r.OperatingProfit)));

        var trend = Session.GroupBi.GetMonthlyTrend(year);
        _chartTrend.Kind = ChartKind.Line;
        _chartTrend.SetData(
            trend.Select(t => t.Label),
            // C# 版の不具合を修正: 種類を Line にしても系列が AsLine でないと棒で描かれていた。線として描く
            new ChartSeries("グループ売上", ChartPanel.PaletteAt(0), trend.Select(t => t.TotalSales)) { AsLine = true },
            new ChartSeries("グループ利益", ChartPanel.PaletteAt(2), trend.Select(t => t.TotalProfit)) { AsLine = true });
    }
}

/*====================================================================
 * 連結税務 (グループ通算の試算)
 *==================================================================*/

/// <summary>
/// グループ通算の試算。黒字会社の所得と赤字会社の欠損を通算して、
/// 通算しない場合との税額の差を出す。
/// </summary>
public sealed class GroupTaxView : ViewBase
{
    private readonly ComboBox _year = Ui.Combo(110);
    private readonly NumericUpDown _rate = new() { Width = 90, DecimalPlaces = 1, Maximum = 60, Minimum = 0, Value = 23.2m, Font = Ui.FontBase };
    private readonly DataGridView _grid = Ui.Grid();
    private readonly Label _summary = new() { Font = Ui.FontBase, AutoSize = false, Width = 1200, Height = 56 };
    private readonly Label _note = new()
    {
        Font = Ui.FontSub, ForeColor = Ui.Warning, AutoSize = false, Width = 1200, Height = 32,
        Text = "この画面はグループ通算の効果を掴むための試算です。通算前の欠損金の切捨てや投資簿価修正などは反映していません。"
             + "申告に使う前に、税理士または顧問先の確認を受けてください。",
    };

    private GroupTaxResult? _result;
    private Panel? _noteCard;

    /// <summary>注記は画面の幅で折り返す (C# 版の不具合を修正: 幅 1200 固定で、狭いと右端が切れていた)。</summary>
    protected override void OnLayout(LayoutEventArgs e)
    {
        if (_noteCard is not null)
        {
            var width = Math.Min(1200, ClientSize.Width - Padding.Horizontal - 10);
            RowWrap.Width(_note, Math.Max(100, width));
            RowWrap.Width(_summary, Math.Max(100, Math.Min(1200, ClientSize.Width - Padding.Horizontal - 28)));
        }
        base.OnLayout(e);
    }

    public GroupTaxView(Session session) : base(session)
    {
        var header = Ui.PageHeader("連結税務",
            "グループ通算を前提に、各社の所得と欠損を通算した場合の税額を試算します。");

        _grid.Columns.AddRange(
            Ui.Col("Code", "会社", 80),
            Ui.Col("Name", "会社名", 220),
            Ui.MoneyCol("Pretax", "税引前利益", 150),
            Ui.MoneyCol("Income", "所得金額", 150),
            Ui.MoneyCol("Alloc", "通算した損金", 150),
            Ui.MoneyCol("Adjusted", "通算後の所得", 150),
            Ui.MoneyCol("Tax", "法人税 (試算)", 150),
            Ui.MoneyCol("Carried", "繰越欠損金", 140),
            Ui.Col("Note", "メモ", 200));

        var card = Ui.Card("会社別の所得と税額");
        card.Dock = DockStyle.Fill;
        card.Controls.Add(_grid);

        var sumCard = Ui.Card("通算の効果");
        sumCard.Dock = DockStyle.Bottom;
        sumCard.Height = 110;
        // C# 版の不具合を修正: 説明を (0, 0) に置いていて、カードの見出し「通算の効果」を隠していた。見出しの下に置く
        _summary.Location = new Point(14, 40);
        sumCard.Controls.Add(_summary);

        var noteCard = new Panel { Dock = DockStyle.Bottom, Height = 36, BackColor = Ui.Surface };
        noteCard.Controls.Add(_note);
        _noteCard = noteCard;

        Controls.Add(card);
        Controls.Add(BuildBottom());
        Controls.Add(noteCard);
        Controls.Add(sumCard);
        Controls.Add(BuildFilter());
        Controls.Add(header);
    }

    private Panel BuildFilter()
    {
        var panel = new Panel { Dock = DockStyle.Top, Height = 46, BackColor = Ui.Surface };

        var l1 = Ui.Caption("年度");
        l1.Location = new Point(0, 14);
        panel.Controls.Add(l1);
        _year.Location = new Point(40, 10);
        _year.SelectedIndexChanged += (_, _) => ReloadData();
        panel.Controls.Add(_year);

        var l2 = Ui.Caption("法人税率 (%)");
        l2.Location = new Point(180, 14);
        panel.Controls.Add(l2);
        _rate.Location = new Point(270, 10);
        _rate.ValueChanged += (_, _) => ReloadData();
        panel.Controls.Add(_rate);

        return panel;
    }

    private Panel BuildBottom()
    {
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };
        var refresh = Ui.PrimaryButton("再計算", 100);
        refresh.Location = new Point(0, 6);
        refresh.Click += (_, _) => ReloadData();
        bottom.Controls.Add(refresh);

        var csv = Ui.NormalButton("CSV出力", 100);
        csv.Location = new Point(108, 6);
        csv.Click += (_, _) => Export();
        bottom.Controls.Add(csv);

        return bottom;
    }

    public override void ReloadData()
    {
        if (_year.Items.Count == 0)
        {
            var current = Session.CurrentFiscalYear;
            for (var y = current + 1; y >= current - 4; y--) _year.Items.Add($"{y}年度");
            _year.SelectedIndex = 1;
        }

        var text = _year.SelectedItem?.ToString() ?? "";
        var year = int.TryParse(text.Replace("年度", ""), out var v) ? v : Session.CurrentFiscalYear;

        _result = Session.GroupBi.CalculateGroupTax(year, _rate.Value);
        _grid.Rows.Clear();

        foreach (var r in _result.Rows)
        {
            var i = Ui.AddRow(_grid, r.CompanyCode, r.CompanyName, r.PretaxProfit, r.TaxableIncome,
                r.AllocatedLoss, r.AdjustedIncome, r.CorporateTax, r.CarriedLoss, r.Error ?? "");

            if (r.Error is not null) _grid.Rows[i].DefaultCellStyle.ForeColor = Ui.Danger;
            else if (r.IsLoss) _grid.Rows[i].Cells["Income"].Style.ForeColor = Ui.Danger;
        }

        var total = Ui.AddRow(_grid, "", "合計",
            _result.Rows.Sum(r => r.PretaxProfit), _result.Rows.Sum(r => r.TaxableIncome),
            _result.Rows.Sum(r => r.AllocatedLoss), _result.TotalAdjustedIncome,
            _result.TotalTax, _result.Rows.Sum(r => r.CarriedLoss), "");
        _grid.Rows[total].DefaultCellStyle.Font = Ui.FontBold;
        _grid.Rows[total].DefaultCellStyle.BackColor = Ui.PrimaryLight;

        _summary.Text =
            $"黒字会社の所得合計 {_result.TotalProfitIncome:N0} 円　／　赤字会社の欠損合計 {_result.TotalLossIncome:N0} 円" +
            Environment.NewLine +
            $"通算しない場合の税額 {_result.TaxWithoutGrouping:N0} 円　→　通算した場合 {_result.TotalTax:N0} 円" +
            Environment.NewLine +
            $"差額 (通算による軽減額) {_result.TaxSaving:N0} 円";
        _summary.ForeColor = _result.TaxSaving > 0 ? Ui.Accent : Ui.TextMain;
    }

    private void Export()
    {
        if (_grid.Rows.Count == 0) { Ui.Warn(this, "出力するデータがありません。"); return; }

        using var dlg = new SaveFileDialog
        {
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"連結税務試算_{DateTime.Today:yyyyMMdd}.csv",
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        Run(() => Ui.ExportGridToCsv(_grid, dlg.FileName));
        Ui.Info(this, "CSV を出力しました。" + Environment.NewLine + dlg.FileName);
    }
}
