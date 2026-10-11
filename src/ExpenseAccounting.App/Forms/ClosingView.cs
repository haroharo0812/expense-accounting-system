using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App.Forms;

/// <summary>月次締め・決算確定・期首残高。</summary>
public sealed class ClosingView : ViewBase
{
    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Font = Ui.FontBase };

    /*--- 月次 ---*/
    private readonly ComboBox _year = Ui.Combo(120);
    private readonly DataGridView _periods = Ui.Grid();
    private readonly DataGridView _checks = Ui.Grid();

    /*--- 決算 ---*/
    private readonly ComboBox _closeYear = Ui.Combo(120);
    private readonly DataGridView _yearChecks = Ui.Grid();
    private readonly Label _yearInfo = new()
    {
        Font = Ui.FontBase, ForeColor = Ui.TextMain, AutoSize = false,
        // 説明は 4 行。高さ 60 では 4 行目が欠けていたので、上の欄 (高さ 120) に収まる 70 にする
        Width = 900, Height = 70,
    };

    /*--- 期首残高 ---*/
    private readonly ComboBox _obYear = Ui.Combo(120);
    private readonly DataGridView _opening = Ui.Grid();
    private readonly Label _obSummary = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };

    public ClosingView(Session session) : base(session)
    {
        var header = Ui.PageHeader("月次締め・決算",
            "月次締めを行うと、その月の仕訳は登録・変更できなくなります。決算確定では損益振替と次年度への繰越を行います。");

        _tabs.TabPages.Add(BuildMonthlyTab());
        _tabs.TabPages.Add(BuildYearTab());
        _tabs.TabPages.Add(BuildOpeningTab());

        Controls.Add(_tabs);
        Controls.Add(header);
    }

    /*================================================================
     * 月次締めタブ
     *==============================================================*/

    private TabPage BuildMonthlyTab()
    {
        var page = new TabPage("月次締め") { BackColor = Ui.Surface, Padding = new Padding(10) };

        var top = new Panel { Dock = DockStyle.Top, Height = 50, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        top.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };
        var cap = Ui.Caption("会計年度");
        cap.Location = new Point(14, 14);
        top.Controls.Add(cap);
        _year.Location = new Point(80, 10);
        _year.SelectedIndexChanged += (_, _) => LoadPeriods();
        top.Controls.Add(_year);

        var split = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = Ui.Surface,
            Padding = new Padding(0, 8, 0, 0),
        };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 48));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 52));

        var periodCard = Ui.Card("会計期間");
        periodCard.Dock = DockStyle.Fill;
        periodCard.Margin = new Padding(0, 0, 10, 0);
        _periods.Columns.AddRange(
            Ui.Col("PeriodNo", "期間", 60, rightAlign: true),
            Ui.Col("Range", "対象期間", 200),
            Ui.Col("Status", "状態", 90),
            Ui.Col("ClosedAt", "締め日時", 140));
        _periods.SelectionChanged += (_, _) => RunChecks();
        periodCard.Controls.Add(_periods);

        var checkCard = Ui.Card("締め前チェック");
        checkCard.Dock = DockStyle.Fill;
        _checks.Columns.AddRange(
            Ui.Col("Level", "区分", 70),
            Ui.Col("Title", "項目", 160),
            Ui.Col("Detail", "内容", 460));
        checkCard.Controls.Add(_checks);

        split.Controls.Add(periodCard, 0, 0);
        split.Controls.Add(checkCard, 1, 0);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var closeBtn = Ui.PrimaryButton("この期間を締める", 150);
        closeBtn.Click += (_, _) => CloseMonthly();

        var reopenBtn = Ui.NormalButton("締めを解除", 110);
        reopenBtn.Click += (_, _) => ReopenMonthly();

        var recheckBtn = Ui.NormalButton("再チェック", 110);
        recheckBtn.Click += (_, _) => RunChecks();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { closeBtn, reopenBtn, recheckBtn });
        bottom.Controls.Add(flow);

        page.Controls.Add(split);
        page.Controls.Add(bottom);
        page.Controls.Add(top);
        return page;
    }

    /*================================================================
     * 決算タブ
     *==============================================================*/

    private TabPage BuildYearTab()
    {
        var page = new TabPage("決算確定") { BackColor = Ui.Surface, Padding = new Padding(10) };

        var top = new Panel { Dock = DockStyle.Top, Height = 120, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        top.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var cap = Ui.Caption("対象年度");
        cap.Location = new Point(14, 14);
        top.Controls.Add(cap);
        _closeYear.Location = new Point(80, 10);
        _closeYear.SelectedIndexChanged += (_, _) => RunYearChecks();
        top.Controls.Add(_closeYear);

        _yearInfo.Location = new Point(14, 46);
        _yearInfo.Text =
            "決算確定では次の処理を行います。\n" +
            "  1. 損益振替仕訳 (収益・費用 → 損益 → 繰越利益剰余金) を作成し転記します。\n" +
            "  2. 次年度を作成し、貸借対照表科目の残高を次年度の期首残高として繰り越します。\n" +
            "  3. 会計年度を「決算済」にします。以後、その年度の仕訳は登録・変更できません。";
        top.Controls.Add(_yearInfo);

        var card = Ui.Card("決算前チェック");
        card.Dock = DockStyle.Fill;
        card.Margin = new Padding(0, 8, 0, 0);
        _yearChecks.Columns.AddRange(
            Ui.Col("Level", "区分", 70),
            Ui.Col("Title", "項目", 180),
            Ui.Col("Detail", "内容", 700));
        card.Controls.Add(_yearChecks);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var closeBtn = Ui.DangerButton("決算を確定する", 150);
        closeBtn.Click += (_, _) => CloseFiscalYear();

        var recheckBtn = Ui.NormalButton("再チェック", 110);
        recheckBtn.Click += (_, _) => RunYearChecks();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { closeBtn, recheckBtn });
        bottom.Controls.Add(flow);

        page.Controls.Add(card);
        page.Controls.Add(bottom);
        page.Controls.Add(top);
        return page;
    }

    /*================================================================
     * 期首残高タブ
     *==============================================================*/

    private TabPage BuildOpeningTab()
    {
        var page = new TabPage("期首残高") { BackColor = Ui.Surface, Padding = new Padding(10) };

        var top = new Panel { Dock = DockStyle.Top, Height = 50, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        top.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };
        var cap = Ui.Caption("会計年度");
        cap.Location = new Point(14, 14);
        top.Controls.Add(cap);
        _obYear.Location = new Point(80, 10);
        _obYear.SelectedIndexChanged += (_, _) => LoadOpening();
        top.Controls.Add(_obYear);

        _obSummary.Location = new Point(240, 16);
        top.Controls.Add(_obSummary);

        var card = Ui.Card("期首残高 (前期繰越)");
        card.Dock = DockStyle.Fill;
        card.Margin = new Padding(0, 8, 0, 0);
        _opening.Columns.AddRange(
            Ui.Col("AccountCode", "コード", 80),
            Ui.Col("AccountName", "勘定科目", 220),
            Ui.Col("DeptCode", "部門", 100),
            Ui.MoneyCol("Debit", "借方", 150),
            Ui.MoneyCol("Credit", "貸方", 150));
        card.Controls.Add(_opening);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };
        var csv = Ui.NormalButton("CSV出力", 100);
        csv.Click += (_, _) =>
        {
            if (_opening.Rows.Count == 0) { Ui.Warn(this, "出力する内容がありません。"); return; }
            using var dlg = new SaveFileDialog
            {
                Title = "CSV出力",
                Filter = "CSV ファイル (*.csv)|*.csv",
                FileName = $"期首残高_{DateTime.Now:yyyyMMdd}.csv",
                InitialDirectory = Session.Settings.ExportFolder,
            };
            if (dlg.ShowDialog(this) != DialogResult.OK) return;
            if (TryRun(() => Ui.ExportGridToCsv(_opening, dlg.FileName)))
                Ui.Info(this, $"出力しました。\n{dlg.FileName}");
        };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.Add(csv);
        bottom.Controls.Add(flow);

        page.Controls.Add(card);
        page.Controls.Add(bottom);
        page.Controls.Add(top);
        return page;
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    public override void ReloadData()
    {
        var years = Session.Master.ListFiscalYears();

        FillYearCombo(_year, years);
        FillYearCombo(_closeYear, years);
        FillYearCombo(_obYear, years);

        LoadPeriods();
        RunYearChecks();
        LoadOpening();
    }

    private void FillYearCombo(ComboBox combo, List<FiscalYear> years)
    {
        var selected = (combo.SelectedItem as FiscalYear)?.Year ?? Session.CurrentFiscalYear;

        combo.Items.Clear();
        foreach (var fy in years) combo.Items.Add(fy);
        combo.DisplayMember = nameof(FiscalYear.Year);

        var idx = years.FindIndex(f => f.Year == selected);
        if (combo.Items.Count > 0)
            combo.SelectedIndex = idx >= 0 ? idx : combo.Items.Count - 1;
    }

    private void LoadPeriods()
    {
        if (_year.SelectedItem is not FiscalYear fy) return;

        var periods = Session.Master.ListPeriods(fy.Year);

        _periods.Rows.Clear();
        foreach (var p in periods)
        {
            var i = _periods.Rows.Add(
                p.PeriodNo == 13 ? "決算" : p.PeriodNo.ToString(),
                $"{p.StartDate:yyyy/MM/dd} 〜 {p.EndDate:yyyy/MM/dd}",
                p.IsClosed ? "締め済み" : "オープン",
                p.ClosedAt?.ToString("yyyy/MM/dd HH:mm") ?? "");
            _periods.Rows[i].Tag = p;
            _periods.Rows[i].Cells["Status"].Style.ForeColor = p.IsClosed ? Ui.TextSub : Ui.Accent;
        }

        // 最初のオープン期間を選択する
        foreach (DataGridViewRow row in _periods.Rows)
        {
            if (row.Tag is FiscalPeriod p && !p.IsClosed && p.PeriodNo <= 12)
            {
                _periods.CurrentCell = row.Cells[0];
                break;
            }
        }

        RunChecks();
    }

    private void RunChecks()
    {
        _checks.Rows.Clear();
        if (_year.SelectedItem is not FiscalYear fy) return;
        if (_periods.CurrentRow?.Tag is not FiscalPeriod period) return;

        List<ClosingCheck> checks;
        try
        {
            checks = Session.Closing.CheckMonthlyClosing(fy.Year, period.PeriodNo);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        foreach (var c in checks)
        {
            var i = _checks.Rows.Add(c.Level, c.Title, c.Detail);
            _checks.Rows[i].DefaultCellStyle.ForeColor = c.IsBlocking ? Ui.Danger : Ui.TextMain;
        }

        if (checks.Count == 0)
            _checks.Rows.Add("確認", "問題なし", "締め処理を実行できます。");
    }

    private void CloseMonthly()
    {
        if (_year.SelectedItem is not FiscalYear fy) return;
        if (_periods.CurrentRow?.Tag is not FiscalPeriod period)
        {
            Ui.Warn(this, "締める会計期間を選択してください。");
            return;
        }

        if (!Ui.Confirm(this,
            $"{period.DisplayName} を締めます。\n\n" +
            "締めた後は、この期間の日付で仕訳を登録・変更できなくなります。\n" +
            "よろしいですか?", "月次締め")) return;

        if (!TryRun(() => Session.Closing.CloseMonthly(Session.CurrentUser, fy.Year, period.PeriodNo))) return;

        Ui.Info(this, $"{period.DisplayName} を締めました。");
        LoadPeriods();
    }

    private void ReopenMonthly()
    {
        if (_year.SelectedItem is not FiscalYear fy) return;
        if (_periods.CurrentRow?.Tag is not FiscalPeriod period)
        {
            Ui.Warn(this, "対象の会計期間を選択してください。");
            return;
        }

        if (!period.IsClosed)
        {
            Ui.Warn(this, "この期間は締められていません。");
            return;
        }

        using var dlg = new CommentForm("締め解除",
            $"{period.DisplayName} の締めを解除します。\n\n解除の理由を入力してください。(監査ログに記録されます)",
            required: true, okText: "解除する");
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (!TryRun(() => Session.Closing.ReopenMonthly(Session.CurrentUser, fy.Year, period.PeriodNo, dlg.Comment))) return;

        Ui.Info(this, $"{period.DisplayName} の締めを解除しました。");
        LoadPeriods();
    }

    /*================================================================
     * 決算
     *==============================================================*/

    private void RunYearChecks()
    {
        _yearChecks.Rows.Clear();
        if (_closeYear.SelectedItem is not FiscalYear fy) return;

        List<ClosingCheck> checks;
        try
        {
            checks = Session.Closing.CheckYearClosing(fy.Year);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        foreach (var c in checks)
        {
            var i = _yearChecks.Rows.Add(c.Level, c.Title, c.Detail);
            _yearChecks.Rows[i].DefaultCellStyle.ForeColor = c.IsBlocking ? Ui.Danger : Ui.TextMain;
        }
    }

    private void CloseFiscalYear()
    {
        if (_closeYear.SelectedItem is not FiscalYear fy) return;

        var blocking = Session.Closing.CheckYearClosing(fy.Year).Where(c => c.IsBlocking).ToList();
        if (blocking.Count > 0)
        {
            Ui.Warn(this, "決算を確定できません。\n\n" +
                string.Join("\n", blocking.Select(c => $"・{c.Title} : {c.Detail}")));
            return;
        }

        var netIncome = Session.Report.GetNetIncome(fy.Year, 13);

        if (!Ui.Confirm(this,
            $"{fy.Year}年度 ({fy.StartDate:yyyy/MM/dd} 〜 {fy.EndDate:yyyy/MM/dd}) の決算を確定します。\n\n" +
            $"当期純利益 : {Ui.Yen(netIncome)} 円\n\n" +
            "・損益振替仕訳を作成して転記します\n" +
            $"・{fy.Year + 1}年度の期首残高を作成します\n" +
            "・この年度の仕訳は以後変更できなくなります\n\n" +
            "実行してよろしいですか?", "決算確定")) return;

        (int TransferJournalId, int NextFiscalYear) result = (0, 0);
        if (!TryRun(() => result = Session.Closing.CloseFiscalYear(Session.CurrentUser, fy.Year))) return;

        Session.ReloadConfig();

        Ui.Info(this,
            $"{fy.Year}年度の決算を確定しました。\n\n" +
            $"損益振替仕訳ID : {result.TransferJournalId}\n" +
            $"次年度 : {result.NextFiscalYear}年度 (期首残高を作成しました)");

        ReloadData();
    }

    private void LoadOpening()
    {
        _opening.Rows.Clear();
        if (_obYear.SelectedItem is not FiscalYear fy) return;

        List<OpeningBalance> rows;
        try
        {
            rows = Session.Closing.GetOpeningBalances(fy.Year);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            return;
        }

        foreach (var b in rows)
            _opening.Rows.Add(b.AccountCode, b.AccountName ?? "", b.DeptCode, b.DebitAmount, b.CreditAmount);

        var dr = rows.Sum(b => b.DebitAmount);
        var cr = rows.Sum(b => b.CreditAmount);

        if (rows.Count > 0)
        {
            var i = _opening.Rows.Add("", "合計", "", dr, cr);
            _opening.Rows[i].DefaultCellStyle.Font = Ui.FontBold;
            _opening.Rows[i].DefaultCellStyle.BackColor = Ui.PrimaryLight;
            _opening.Rows[i].DefaultCellStyle.SelectionBackColor = Ui.PrimaryLight;
        }

        _obSummary.Text = dr == cr
            ? $"貸借一致  {dr:N0} 円   ({rows.Count} 件)"
            : $"※ 貸借不一致  借方 {dr:N0} 円 / 貸方 {cr:N0} 円";
        _obSummary.ForeColor = dr == cr ? Ui.Accent : Ui.Danger;
    }
}
