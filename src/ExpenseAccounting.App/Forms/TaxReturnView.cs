using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 税務申告。消費税額試算表・消費税申告書・法人税申告書を 1 画面で扱う。
/// 計算はいつでもやり直せ、提出した内容は「確定」として保存する。
/// </summary>
public sealed class TaxReturnView : ViewBase
{
    private readonly TabControl _tabs = new()
    {
        Dock = DockStyle.Fill, Font = Ui.FontBase, Padding = new Point(14, 6),
    };

    private readonly ComboBox _year = Ui.Combo(140);

    /*--- 消費税額試算表 ---*/
    private readonly DataGridView _ctaxTrial = Ui.Grid();
    private readonly ComboBox _fromPeriod = Ui.Combo(120);
    private readonly ComboBox _toPeriod = Ui.Combo(120);
    private readonly Label _ctaxTrialSummary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    /*--- 消費税申告書 ---*/
    private readonly ComboBox _method = Ui.Combo(150);
    private readonly ComboBox _category = Ui.Combo(230);
    private readonly DataGridView _ctaxReturn = Ui.Grid();
    private readonly Label _ctaxSummary = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };
    private readonly Label _ctaxStatus = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private ConsumptionTaxReturn? _ctax;

    /*--- 法人税申告書 ---*/
    private readonly DataGridView _schedule4 = new();
    private readonly DataGridView _corpTax = Ui.Grid();
    private readonly Label _corpSummary = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };
    private readonly Label _corpStatus = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private CorporateTaxReturn? _corp;

    private bool _loading;

    public TaxReturnView(Session session) : base(session)
    {
        var header = Ui.PageHeader("税務申告",
            "会計データから消費税と法人税の申告内容を組み立てます。計算はいつでもやり直せ、提出した内容は確定として保存できます。");

        var bar = new Panel { Dock = DockStyle.Top, Height = 50, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        bar.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };
        Add(bar, Ui.Caption("会計年度"), 14, 12);
        Add(bar, _year, 78, 8);
        /* 年度の ToString (「2026年度 (2026/04/01〜2027/03/31)」) は幅 140 では途中で切れていたので、「2026年度」と出す */
        _year.FormattingEnabled = true;
        _year.Format += (_, e) => { if (e.ListItem is FiscalYear fy) e.Value = $"{fy.Year}年度"; };
        _year.SelectedIndexChanged += (_, _) => { if (!_loading) ReloadCurrentTab(); };

        _tabs.TabPages.Add(BuildTrialTab());
        _tabs.TabPages.Add(BuildConsumptionTab());
        _tabs.TabPages.Add(BuildCorporateTab());
        _tabs.SelectedIndexChanged += (_, _) => ReloadCurrentTab();

        Controls.Add(_tabs);
        Controls.Add(bar);
        Controls.Add(header);
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    /*================================================================
     * 消費税額試算表
     *==============================================================*/

    private TabPage BuildTrialTab()
    {
        var page = new TabPage("消費税額試算表") { BackColor = Ui.Surface, Padding = new Padding(10) };

        var filter = new Panel { Dock = DockStyle.Top, Height = 50, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        Add(filter, Ui.Caption("期間"), 14, 12);
        Add(filter, _fromPeriod, 52, 8);
        Add(filter, Ui.Value("〜"), 182, 12);
        Add(filter, _toPeriod, 204, 8);

        var search = Ui.PrimaryButton("集計", 80);
        search.Location = new Point(340, 7);
        search.Click += (_, _) => ReloadTrial();
        filter.Controls.Add(search);

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        _ctaxTrial.Columns.AddRange(
            Ui.Col("Code", "税区分", 90),
            Ui.Col("Name", "名称", 190),
            Ui.Col("Type", "種別", 90),
            Ui.Col("Rate", "税率", 70, rightAlign: true),
            Ui.MoneyCol("Net", "課税標準額 (税抜)", 150),
            Ui.MoneyCol("Tax", "消費税額 (帳簿)", 140),
            Ui.MoneyCol("Theoretical", "理論値", 130),
            Ui.MoneyCol("Diff", "差額", 110),
            Ui.MoneyCol("Gross", "税込", 140),
            Ui.Col("Count", "明細数", 80, rightAlign: true));
        card.Controls.Add(_ctaxTrial);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };
        var csv = Ui.NormalButton("CSV出力", 100);
        csv.Click += (_, _) => ExportCsv(_ctaxTrial, "消費税額試算表");
        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.Add(csv);

        _ctaxTrialSummary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 560, BackColor = Ui.Surface };
        right.Controls.Add(_ctaxTrialSummary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);
        /* 幅が足りないときは集計の文字をボタンの下の行へ回す (今まではボタンと重なっていた) */
        G2Layout.WrapBottom(bottom, flow, right, 34);

        page.Controls.Add(card);
        page.Controls.Add(bottom);
        page.Controls.Add(filter);
        return page;
    }

    private void ReloadTrial()
    {
        if (SelectedYear is not { } year) return;

        Run(() =>
        {
            var tb = Session.TaxReturn.GetTrialBalance(year, SelectedPeriod(_fromPeriod, 1), SelectedPeriod(_toPeriod, 13));

            _ctaxTrial.Rows.Clear();
            foreach (var r in tb.Rows)
            {
                var i = _ctaxTrial.Rows.Add(
                    r.TaxCode, r.TaxName, r.TaxTypeName, $"{r.TaxRate * 100:0.#}%",
                    r.NetAmount, r.TaxAmount, r.TheoreticalTax, r.Difference, r.GrossAmount, r.LineCount);

                if (r.LineCount == 0) _ctaxTrial.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
                if (r.Difference != 0m) _ctaxTrial.Rows[i].Cells["Diff"].Style.ForeColor = Ui.Warning;
            }

            _ctaxTrialSummary.Text =
                $"課税売上 {tb.TaxableSalesNet:N0} 円 (消費税 {tb.TaxableSalesTax:N0} 円)"
                + $"   課税仕入 {tb.TaxablePurchaseNet:N0} 円 (消費税 {tb.TaxablePurchaseTax:N0} 円)"
                + $"   非課税売上 {tb.ExemptSales:N0} 円   免税売上 {tb.ExportSales:N0} 円";
        });
    }

    /*================================================================
     * 消費税申告書
     *==============================================================*/

    private TabPage BuildConsumptionTab()
    {
        var page = new TabPage("消費税申告書") { BackColor = Ui.Surface, Padding = new Padding(10) };

        var filter = new Panel { Dock = DockStyle.Top, Height = 50, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        Add(filter, Ui.Caption("課税方式"), 14, 12);
        _method.Items.AddRange(new object[] { TaxCodes.MethodGeneral, TaxCodes.MethodSimple });
        _method.FormattingEnabled = true;
        _method.Format += (s, e) => e.Value = TaxCodes.MethodName((string)e.ListItem!);
        Add(filter, _method, 82, 8);

        Add(filter, Ui.Caption("事業区分"), 246, 12);
        _category.FormattingEnabled = true;
        for (var i = 1; i <= 6; i++) _category.Items.Add(i);
        _category.Format += (s, e) => e.Value = TaxCodes.SimpleCategoryName((int)e.ListItem!);
        Add(filter, _category, 312, 8);

        var calc = Ui.PrimaryButton("計算", 80);
        calc.Location = new Point(560, 7);
        calc.Click += (_, _) => ReloadConsumption();
        filter.Controls.Add(calc);

        _method.SelectedIndexChanged += (_, _) =>
        {
            _category.Enabled = (_method.SelectedItem as string) == TaxCodes.MethodSimple;
            if (!_loading) ReloadConsumption();
        };

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        _ctaxReturn.Columns.AddRange(
            Ui.Col("Box", "欄", 60),
            Ui.Col("Item", "項目", 480),
            Ui.MoneyCol("Amount", "金額", 160),
            Ui.Col("Remarks", "備考", 400));
        card.Controls.Add(_ctaxReturn);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 72, BackColor = Ui.Surface, Padding = new Padding(0, 8, 0, 0) };

        var save = Ui.NormalButton("試算として保存", 140);
        save.Click += (_, _) => SaveConsumption(fix: false);
        var fix = Ui.PrimaryButton("確定する", 120);
        fix.Click += (_, _) => SaveConsumption(fix: true);
        var unfix = Ui.NormalButton("確定を解除", 120);
        unfix.Click += (_, _) => Unfix(TaxCodes.ReturnConsumption);
        var csv = Ui.NormalButton("CSV出力", 100);
        csv.Click += (_, _) => ExportCsv(_ctaxReturn, "消費税申告書");

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { save, fix, unfix, csv });

        _ctaxSummary.Location = new Point(0, 4);
        _ctaxStatus.Location = new Point(0, 28);
        var right = new Panel { Dock = DockStyle.Right, Width = 560, BackColor = Ui.Surface };
        right.Controls.Add(_ctaxSummary);
        right.Controls.Add(_ctaxStatus);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);
        /* 幅が足りないときは集計の文字をボタンの下の行へ回す (今まではボタンと重なっていた) */
        G2Layout.WrapBottom(bottom, flow, right, 50);

        page.Controls.Add(card);
        page.Controls.Add(bottom);
        page.Controls.Add(filter);
        return page;
    }

    private void ReloadConsumption()
    {
        if (SelectedYear is not { } year) return;

        Run(() =>
        {
            _ctax = Session.TaxReturn.CalculateConsumptionTax(year,
                _method.SelectedItem as string,
                _category.SelectedItem is int c ? c : null);

            _ctaxReturn.Rows.Clear();
            foreach (var l in _ctax.Lines)
            {
                var i = _ctaxReturn.Rows.Add(l.BoxNo ?? "", l.ItemName, l.Amount, l.Remarks ?? "");
                if (l.IsTotal) _ctaxReturn.Rows[i].DefaultCellStyle.Font = Ui.FontBold;
                if (l.Category == "REF") _ctaxReturn.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;
            }

            _ctaxSummary.Text =
                $"納付税額 {_ctax.TotalTaxDue:N0} 円   (国税 {_ctax.NationalTaxDue:N0} 円 / 地方 {_ctax.LocalTaxDue:N0} 円)";

            var saved = Session.TaxReturn.GetReturn(year, TaxCodes.ReturnConsumption);
            _ctaxStatus.Text = saved is null
                ? "保存されていません"
                : $"{saved.StatusName}   {saved.MethodName}   納付税額 {saved.TotalTax:N0} 円"
                  + (saved.FixedAt is { } f ? $"   確定 {f:yyyy/MM/dd HH:mm} ({saved.FixedByName})" : "");
            _ctaxStatus.ForeColor = saved?.IsFixed == true ? Ui.Accent : Ui.TextSub;
        });
    }

    private void SaveConsumption(bool fix)
    {
        if (_ctax is null) { Ui.Warn(this, "先に計算してください。"); return; }

        if (fix && !Ui.Confirm(this,
            $"{_ctax.FiscalYear} 年度の消費税申告書を確定します。\n\n"
            + $"納付税額 {_ctax.TotalTaxDue:N0} 円 ({_ctax.MethodName})\n\n"
            + "確定すると上書きできなくなります (確定解除は可能です)。よろしいですか?"))
        {
            return;
        }

        using var dlg = fix ? null : new CommentForm("試算の保存", "メモ (任意)", required: false);
        var remarks = dlg is null ? null : dlg.ShowDialog(this) == DialogResult.OK ? dlg.Comment : null;
        if (dlg is not null && string.IsNullOrEmpty(remarks) && dlg.DialogResult != DialogResult.OK) return;

        if (TryRun(() => Session.TaxReturn.SaveConsumptionTaxReturn(Session.CurrentUser, _ctax, fix, remarks)))
        {
            Ui.Info(this, fix ? "確定しました。" : "保存しました。");
            ReloadConsumption();
        }
    }

    /*================================================================
     * 法人税申告書
     *==============================================================*/

    private TabPage BuildCorporateTab()
    {
        var page = new TabPage("法人税申告書") { BackColor = Ui.Surface, Padding = new Padding(10) };

        var card = Ui.Card("別表四 (所得の金額の計算に関する明細書)");
        card.Dock = DockStyle.Fill;

        _schedule4.Dock = DockStyle.Fill;
        _schedule4.Font = Ui.FontBase;
        _schedule4.BackgroundColor = Color.White;
        _schedule4.BorderStyle = BorderStyle.None;
        _schedule4.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        _schedule4.AllowUserToAddRows = false;
        _schedule4.AllowUserToDeleteRows = false;
        _schedule4.AllowUserToResizeRows = false;
        _schedule4.RowHeadersVisible = false;
        _schedule4.SelectionMode = DataGridViewSelectionMode.CellSelect;
        _schedule4.MultiSelect = false;
        _schedule4.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.None;
        _schedule4.ColumnHeadersHeight = 32;
        _schedule4.EnableHeadersVisualStyles = false;
        _schedule4.ColumnHeadersDefaultCellStyle.BackColor = Ui.PrimaryLight;
        _schedule4.ColumnHeadersDefaultCellStyle.ForeColor = Ui.PrimaryDark;
        _schedule4.ColumnHeadersDefaultCellStyle.Font = Ui.FontBold;
        _schedule4.GridColor = Ui.Border;
        _schedule4.RowTemplate.Height = 26;
        _schedule4.EditMode = DataGridViewEditMode.EditOnKeystrokeOrF2;

        var box = ReadOnly("Box", "欄", 54);
        var item = ReadOnly("Item", "区分", 320);
        var amount = new DataGridViewTextBoxColumn { Name = "Amount", HeaderText = "金額", Width = 140 };
        amount.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        amount.DefaultCellStyle.Font = Ui.FontNumber;
        amount.DefaultCellStyle.Format = "#,##0";
        var suggested = ReadOnly("Suggested", "帳簿の参考値", 130);
        suggested.DefaultCellStyle.Alignment = DataGridViewContentAlignment.MiddleRight;
        suggested.DefaultCellStyle.Font = Ui.FontNumber;
        suggested.DefaultCellStyle.Format = "#,##0";
        var disposition = ReadOnly("Disposition", "処分", 90);
        var remarks = ReadOnly("Remarks", "説明", 420);

        _schedule4.Columns.AddRange(box, item, amount, suggested, disposition, remarks);
        _schedule4.CellEndEdit += (_, _) => RecalculateSchedule4();
        _schedule4.DataError += (_, e) => e.ThrowException = false;

        card.Controls.Add(_schedule4);

        var calcCard = Ui.Card("税額計算");
        calcCard.Dock = DockStyle.Bottom;
        // 税額計算は 6 行 + ヘッダー。行が途中で切れないだけの高さを確保する
        calcCard.Height = 252;
        _corpTax.Columns.AddRange(
            Ui.Col("Box", "欄", 54),
            Ui.Col("Item", "項目", 460),
            Ui.MoneyCol("Amount", "金額", 150),
            Ui.Col("Remarks", "備考", 300));
        calcCard.Controls.Add(_corpTax);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 72, BackColor = Ui.Surface, Padding = new Padding(0, 8, 0, 0) };

        var recalc = Ui.NormalButton("再計算", 100);
        recalc.Click += (_, _) => ReloadCorporate();
        var saveAdj = Ui.NormalButton("加算・減算を保存", 150);
        saveAdj.Click += (_, _) => SaveAdjustments();
        var save = Ui.NormalButton("試算として保存", 140);
        save.Click += (_, _) => SaveCorporate(fix: false);
        var fix = Ui.PrimaryButton("確定する", 120);
        fix.Click += (_, _) => SaveCorporate(fix: true);
        var unfix = Ui.NormalButton("確定を解除", 120);
        unfix.Click += (_, _) => Unfix(TaxCodes.ReturnCorporate);
        var csv = Ui.NormalButton("CSV出力", 100);
        csv.Click += (_, _) => ExportCsv(_schedule4, "法人税申告書_別表四");

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { recalc, saveAdj, save, fix, unfix, csv });

        _corpSummary.Location = new Point(0, 4);
        _corpStatus.Location = new Point(0, 28);
        var right = new Panel { Dock = DockStyle.Right, Width = 520, BackColor = Ui.Surface };
        right.Controls.Add(_corpSummary);
        right.Controls.Add(_corpStatus);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);
        /* 幅が足りないときは集計の文字をボタンの下の行へ回す (今まではボタンと重なっていた) */
        G2Layout.WrapBottom(bottom, flow, right, 50);

        page.Controls.Add(card);
        page.Controls.Add(bottom);
        page.Controls.Add(calcCard);

        /* 税額計算は高さ 252 固定だったため、画面が低いと別表四が見えなくなっていた。
           低いときは別表四と半分ずつにする (最大 252、最小 120) */
        void FitCalc()
        {
            var available = page.ClientSize.Height - page.Padding.Vertical - bottom.Height;
            var h = Math.Min(252, Math.Max(120, available / 2));
            if (calcCard.Height != h) calcCard.Height = h;
        }
        page.Resize += (_, _) => FitCalc();
        bottom.Resize += (_, _) => FitCalc();
        return page;
    }

    private static DataGridViewTextBoxColumn ReadOnly(string name, string header, int width)
    {
        var c = new DataGridViewTextBoxColumn { Name = name, HeaderText = header, Width = width, ReadOnly = true };
        c.DefaultCellStyle.BackColor = Ui.GridAlt;
        return c;
    }

    private void ReloadCorporate()
    {
        if (SelectedYear is not { } year) return;

        Run(() =>
        {
            _corp = Session.TaxReturn.CalculateCorporateTax(year);
            RenderSchedule4(_corp);
            RenderCorporateTax(_corp);

            var saved = Session.TaxReturn.GetReturn(year, TaxCodes.ReturnCorporate);
            _corpStatus.Text = saved is null
                ? "保存されていません"
                : $"{saved.StatusName}   納付税額 {saved.TotalTax:N0} 円"
                  + (saved.FixedAt is { } f ? $"   確定 {f:yyyy/MM/dd HH:mm} ({saved.FixedByName})" : "");
            _corpStatus.ForeColor = saved?.IsFixed == true ? Ui.Accent : Ui.TextSub;
        });
    }

    private void RenderSchedule4(CorporateTaxReturn corp)
    {
        _loading = true;
        try
        {
            _schedule4.Rows.Clear();
            foreach (var r in corp.Schedule4)
            {
                var i = _schedule4.Rows.Add(r.BoxNo ?? "", r.ItemName, r.Amount,
                    r.SuggestedAmount ?? (object)"", r.DispositionName, r.Remarks ?? "");
                _schedule4.Rows[i].Tag = r.AdjustItemCode;

                _schedule4.Rows[i].Cells["Amount"].ReadOnly = !r.IsEditable;
                if (!r.IsEditable)
                {
                    _schedule4.Rows[i].Cells["Amount"].Style.BackColor = Ui.GridAlt;
                    _schedule4.Rows[i].DefaultCellStyle.Font = Ui.FontBold;
                }
                else
                {
                    _schedule4.Rows[i].Cells["Amount"].Style.BackColor = Color.White;
                }
            }
        }
        finally
        {
            _loading = false;
        }
    }

    private void RenderCorporateTax(CorporateTaxReturn corp)
    {
        _corpTax.Rows.Clear();
        foreach (var l in corp.TaxCalculation)
        {
            var i = _corpTax.Rows.Add(l.BoxNo ?? "", l.ItemName, l.Amount, l.Remarks ?? "");
            if (l.IsTotal) _corpTax.Rows[i].DefaultCellStyle.Font = Ui.FontBold;
            if (l.Category == "NOTE") _corpTax.Rows[i].DefaultCellStyle.ForeColor = Ui.Warning;
        }

        _corpSummary.Text =
            $"所得金額 {corp.RoundedIncome:N0} 円   納付税額 {corp.TotalTaxDue:N0} 円"
            + $"   (法人税 {corp.CorporateTax:N0} / 地方法人税 {corp.LocalCorporateTax:N0})";
    }

    /// <summary>画面で入力した加算・減算額から、所得金額と税額を計算し直す。</summary>
    private void RecalculateSchedule4()
    {
        if (_loading || _corp is null) return;

        foreach (DataGridViewRow row in _schedule4.Rows)
        {
            if (row.Tag is not string code) continue;

            var target = _corp.Schedule4.FirstOrDefault(r => r.AdjustItemCode == code);
            if (target is null) continue;

            target.Amount = ParseDecimal(row.Cells["Amount"].Value);
        }

        Run(() =>
        {
            // 所得金額と税額は、入力された加算・減算をそのまま反映して計算し直す
            var amounts = _corp.Schedule4
                .Where(r => r.AdjustItemCode is not null)
                .Select(r => (r.AdjustItemCode!, r.Amount))
                .ToList();

            var preview = Session.TaxReturn.CalculateCorporateTax(_corp.FiscalYear);
            foreach (var (code, amount) in amounts)
            {
                var row = preview.Schedule4.FirstOrDefault(r => r.AdjustItemCode == code);
                if (row is not null) row.Amount = amount;
            }

            RecomputeTotals(preview);
            _corp = preview;

            RenderSchedule4(preview);
            RenderCorporateTax(preview);
        });
    }

    /// <summary>加算・減算の合計と所得金額・税額を、画面の入力値から求め直す。</summary>
    private static void RecomputeTotals(CorporateTaxReturn corp)
    {
        corp.TotalAdditions = corp.Schedule4.Where(r => r.AdjustType == TaxCodes.AdjustAdd).Sum(r => r.Amount);
        corp.TotalSubtractions = corp.Schedule4.Where(r => r.AdjustType == TaxCodes.AdjustSubtract).Sum(r => r.Amount);
        corp.TaxableIncome = corp.NetIncome + corp.TotalAdditions - corp.TotalSubtractions;

        foreach (var r in corp.Schedule4)
        {
            if (r.BoxNo == "11") r.Amount = corp.TotalAdditions;
            if (r.BoxNo == "21") r.Amount = corp.TotalSubtractions;
            if (r.BoxNo == "52") r.Amount = corp.TaxableIncome;
        }

        corp.RoundedIncome = corp.TaxableIncome <= 0m ? 0m
            : Core.Services.TaxReturnService.FloorTo(corp.TaxableIncome, 1000m);

        const decimal LowBracketLimit = 8_000_000m;
        var lowBase = corp.IsSmallCompany ? Math.Min(corp.RoundedIncome, LowBracketLimit) : 0m;
        var highBase = corp.RoundedIncome - lowBase;

        corp.LowBracketTax = Math.Floor(lowBase * corp.LowRate / 100m);
        corp.HighBracketTax = Math.Floor(highBase * corp.HighRate / 100m);
        corp.CorporateTax = Core.Services.TaxReturnService.FloorTo(corp.LowBracketTax + corp.HighBracketTax, 100m);
        corp.LocalCorporateTax = Core.Services.TaxReturnService.FloorTo(corp.CorporateTax * corp.LocalRate / 100m, 100m);
        corp.TotalTaxDue = corp.CorporateTax + corp.LocalCorporateTax;

        corp.TaxCalculation.Clear();
        corp.TaxCalculation.Add(new TaxReturnLine("1", "所得金額 (千円未満切捨)", corp.RoundedIncome, isTotal: true));
        if (corp.IsSmallCompany)
        {
            corp.TaxCalculation.Add(new TaxReturnLine(null,
                $"　年800万円以下の部分 {lowBase:N0} 円 × {corp.LowRate:0.#}%", corp.LowBracketTax));
            corp.TaxCalculation.Add(new TaxReturnLine(null,
                $"　年800万円超の部分 {highBase:N0} 円 × {corp.HighRate:0.#}%", corp.HighBracketTax));
        }
        else
        {
            corp.TaxCalculation.Add(new TaxReturnLine(null,
                $"　所得金額 {corp.RoundedIncome:N0} 円 × {corp.HighRate:0.#}%", corp.HighBracketTax));
        }
        corp.TaxCalculation.Add(new TaxReturnLine("2", "法人税額 (百円未満切捨)", corp.CorporateTax, isTotal: true));
        corp.TaxCalculation.Add(new TaxReturnLine("3",
            $"地方法人税額 (法人税額 × {corp.LocalRate:0.#}%)", corp.LocalCorporateTax, isTotal: true));
        corp.TaxCalculation.Add(new TaxReturnLine("4", "納付すべき法人税等の合計", corp.TotalTaxDue, isTotal: true));
    }

    private void SaveAdjustments()
    {
        if (_corp is null) { Ui.Warn(this, "先に計算してください。"); return; }

        var values = _corp.Schedule4
            .Where(r => r.AdjustItemCode is not null)
            .Select(r => (r.AdjustItemCode!, r.Amount))
            .ToList();

        if (TryRun(() => Session.TaxReturn.SaveAdjustments(Session.CurrentUser, _corp.FiscalYear, values)))
        {
            Ui.Info(this, "別表四の加算・減算を保存しました。");
            ReloadCorporate();
        }
    }

    private void SaveCorporate(bool fix)
    {
        if (_corp is null) { Ui.Warn(this, "先に計算してください。"); return; }

        if (fix && !Ui.Confirm(this,
            $"{_corp.FiscalYear} 年度の法人税申告書を確定します。\n\n"
            + $"所得金額 {_corp.RoundedIncome:N0} 円 / 納付税額 {_corp.TotalTaxDue:N0} 円\n\n"
            + "確定すると上書きできなくなります (確定解除は可能です)。よろしいですか?"))
        {
            return;
        }

        if (TryRun(() =>
        {
            var values = _corp.Schedule4
                .Where(r => r.AdjustItemCode is not null)
                .Select(r => (r.AdjustItemCode!, r.Amount))
                .ToList();
            Session.TaxReturn.SaveAdjustments(Session.CurrentUser, _corp.FiscalYear, values);
            Session.TaxReturn.SaveCorporateTaxReturn(Session.CurrentUser, _corp, fix, null);
        }))
        {
            Ui.Info(this, fix ? "確定しました。" : "保存しました。");
            ReloadCorporate();
        }
    }

    private void Unfix(string returnType)
    {
        if (SelectedYear is not { } year) return;

        using var dlg = new CommentForm("確定の解除",
            $"{year} 年度の{TaxCodes.ReturnTypeName(returnType)}の確定を解除します。理由を入力してください。", required: true);
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.TaxReturn.UnfixReturn(Session.CurrentUser, year, returnType, dlg.Comment)))
        {
            Ui.Info(this, "確定を解除しました。");
            ReloadCurrentTab();
        }
    }

    /*================================================================
     * 共通
     *==============================================================*/

    private int? SelectedYear => _year.SelectedItem is FiscalYear y ? y.Year : null;

    private static int SelectedPeriod(ComboBox combo, int fallback) =>
        combo.SelectedItem is int p ? p : fallback;

    public override void ReloadData()
    {
        if (_year.Items.Count == 0)
        {
            _loading = true;
            try
            {
                foreach (var y in Session.Master.ListFiscalYears()) _year.Items.Add(y);
                if (_year.Items.Count > 0) _year.SelectedIndex = _year.Items.Count - 1;

                for (var i = 1; i <= 13; i++) { _fromPeriod.Items.Add(i); _toPeriod.Items.Add(i); }
                _fromPeriod.FormattingEnabled = true;
                _toPeriod.FormattingEnabled = true;
                _fromPeriod.Format += (s, e) => e.Value = PeriodName((int)e.ListItem!);
                _toPeriod.Format += (s, e) => e.Value = PeriodName((int)e.ListItem!);
                _fromPeriod.SelectedIndex = 0;
                _toPeriod.SelectedIndex = 12;

                var config = Session.Master.LoadConfig();
                _method.SelectedItem = config.TryGetValue("CTAX_METHOD", out var m) ? m : TaxCodes.MethodGeneral;
                if (_method.SelectedIndex < 0) _method.SelectedIndex = 0;

                var cat = config.TryGetValue("CTAX_SIMPLE_CATEGORY", out var c) && int.TryParse(c, out var ci) ? ci : 5;
                _category.SelectedItem = cat;
                if (_category.SelectedIndex < 0) _category.SelectedIndex = 4;
                _category.Enabled = (_method.SelectedItem as string) == TaxCodes.MethodSimple;
            }
            finally
            {
                _loading = false;
            }
        }

        ReloadCurrentTab();
    }

    private static string PeriodName(int p) => p == 13 ? "決算整理" : $"第{p}期間";

    private void ReloadCurrentTab()
    {
        switch (_tabs.SelectedIndex)
        {
            case 0: ReloadTrial(); break;
            case 1: ReloadConsumption(); break;
            case 2: ReloadCorporate(); break;
        }
    }

    private void ExportCsv(DataGridView grid, string name)
    {
        if (grid.Rows.Count == 0) { Ui.Warn(this, "出力する明細がありません。"); return; }

        using var dlg = new SaveFileDialog
        {
            Title = "CSV出力",
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"{name}_{SelectedYear}_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。\n{dlg.FileName}");
    }

    private static decimal ParseDecimal(object? value)
    {
        if (value is decimal d) return d;
        var s = value?.ToString()?.Replace(",", "").Trim();
        return decimal.TryParse(s, out var parsed) ? parsed : 0m;
    }
}
