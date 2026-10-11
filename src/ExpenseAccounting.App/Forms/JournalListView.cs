using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

public sealed class JournalListView : ViewBase
{
    private readonly DataGridView _grid = Ui.Grid();
    private readonly DataGridView _detail = Ui.Grid();
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly ComboBox _status = Ui.Combo(120);
    private readonly ComboBox _type = Ui.Combo(130);
    private readonly TextBox _keyword = Ui.Text(180);
    private readonly Label _summary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<Journal> _rows = new();

    public JournalListView(Session session) : base(session)
    {
        var header = Ui.PageHeader("仕訳一覧・入力", "仕訳の登録・修正・転記・取消を行います。転記済みの仕訳は取消 (赤伝) でのみ訂正できます。");

        /*--- 検索条件 ---*/
        var filter = new Panel { Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        Add(filter, Ui.Caption("計上日"), x, 14); x += 52;
        _from.Value = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(-3);
        Add(filter, _from, x, 10); x += 138;
        Add(filter, Ui.Value("〜"), x, 14); x += 22;
        _to.Value = DateTime.Today;
        Add(filter, _to, x, 10); x += 146;

        Add(filter, Ui.Caption("状態"), x, 14); x += 40;
        _status.Items.AddRange(new object[] { "すべて", "未転記", "転記済", "取消済" });
        _status.SelectedIndex = 0;
        Add(filter, _status, x, 10); x += 132;

        Add(filter, Ui.Caption("種別"), x, 14); x += 40;
        _type.Items.AddRange(new object[] { "すべて", "通常仕訳", "経費精算", "支払", "決算整理", "損益振替", "次期繰越" });
        _type.SelectedIndex = 0;
        Add(filter, _type, x, 10); x += 142;

        var kwCaption = Ui.Caption("キーワード");
        var kwX = x;
        Add(filter, kwCaption, x, 14); x += 70;
        _keyword.PlaceholderText = "摘要・仕訳番号";
        Add(filter, _keyword, x, 10); x += 190;

        var search = Ui.PrimaryButton("検索", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => ReloadData();
        filter.Controls.Add(search);

        // 幅が足りないときは、キーワードと検索ボタンを 2 段目へ (今までは 1 段のまま右が切れていた)
        var oneRowWidth = x + 80 + 14;
        filter.Resize += (_, _) =>
        {
            var two = filter.Width < oneRowWidth;
            kwCaption.Location = new Point(two ? 14 : kwX, two ? 48 : 14);
            _keyword.Location = new Point(two ? 14 + 70 : kwX + 70, two ? 44 : 10);
            search.Location = new Point(two ? 14 + 260 : kwX + 260, two ? 43 : 9);
            filter.Height = two ? 92 : 58;
        };

        /*--- 一覧 ---*/
        var split = new SplitContainer
        {
            Dock = DockStyle.Fill,
            Orientation = Orientation.Horizontal,
            SplitterDistance = 340,
            BackColor = Ui.Surface,
            SplitterWidth = 8,
        };
        G1bLayoutFit.FitSplitter(split, 340, 150);

        var listCard = Ui.Card("仕訳");
        listCard.Dock = DockStyle.Fill;
        _grid.Columns.AddRange(
            Ui.Col("JournalNo", "仕訳番号", 140),
            Ui.Col("JournalDate", "計上日", 90),
            Ui.Col("Period", "会計期間", 90),
            Ui.Col("Type", "種別", 90),
            Ui.Col("Description", "摘要", 340),
            Ui.MoneyCol("TotalDebit", "借方合計"),
            Ui.MoneyCol("TotalCredit", "貸方合計"),
            Ui.Col("Status", "状態", 80),
            Ui.Col("CreatedBy", "作成者", 100));
        _grid.SelectionChanged += (_, _) => ShowDetail();
        _grid.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) OpenJournal(); };
        listCard.Controls.Add(_grid);

        var detailCard = Ui.Card("仕訳明細");
        detailCard.Dock = DockStyle.Fill;
        _detail.Columns.AddRange(
            Ui.Col("LineNo", "No", 40, rightAlign: true),
            Ui.Col("DrCr", "貸借", 60),
            Ui.Col("Account", "勘定科目", 190),
            Ui.Col("Dept", "部門", 110),
            Ui.Col("Partner", "取引先", 150),
            Ui.MoneyCol("Debit", "借方金額"),
            Ui.MoneyCol("Credit", "貸方金額"),
            Ui.Col("Tax", "税区分", 110),
            Ui.MoneyCol("TaxAmount", "うち消費税", 100),
            Ui.Col("Description", "摘要", 260));
        detailCard.Controls.Add(_detail);

        split.Panel1.Controls.Add(listCard);
        split.Panel2.Controls.Add(detailCard);

        /*--- 操作 ---*/
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("新規仕訳", 110);
        newBtn.Click += (_, _) => NewJournal();

        var newVoucherBtn = Ui.PrimaryButton("新規 振替伝票", 130);
        newVoucherBtn.Click += (_, _) => NewVoucher();

        var openBtn = Ui.NormalButton("開く", 80);
        openBtn.Click += (_, _) => OpenJournal();

        var voucherBtn = Ui.NormalButton("伝票形式で開く", 130);
        voucherBtn.Click += (_, _) => OpenAsVoucher();

        var postBtn = Ui.NormalButton("転記", 80);
        postBtn.Click += (_, _) => PostSelected();

        var postAllBtn = Ui.NormalButton("未転記を一括転記", 140);
        postAllBtn.Click += (_, _) => PostAllDrafts();

        var reverseBtn = Ui.NormalButton("取消 (赤伝)", 110);
        reverseBtn.Click += (_, _) => Reverse();

        var deleteBtn = Ui.NormalButton("削除", 80);
        deleteBtn.Click += (_, _) => Delete();

        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportCsv();

        // 幅が足りないときはボタンを折り返す (今までは 1 行で右の集計欄に重なっていた)
        var flow = new FlowLayoutPanel { BackColor = Ui.Surface };
        G1bLayoutFit.WrapButtons(bottom, flow, 48, 10);
        flow.Controls.AddRange(new Control[]
        {
            newBtn, newVoucherBtn, openBtn, voucherBtn, postBtn, postAllBtn, reverseBtn, deleteBtn, csvBtn,
        });
        flow.Controls.AddRange(ReportOutput.Buttons(
            this, Session, _grid, ReportCatalog.JournalList,
            () => "仕訳一覧",
            () => $"{_from.Value:yyyy/MM/dd} 〜 {_to.Value:yyyy/MM/dd}　{_status.Text}　{_type.Text}"));

        _summary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 320, BackColor = Ui.Surface };
        right.Controls.Add(_summary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);

        Controls.Add(split);
        Controls.Add(bottom);
        Controls.Add(filter);
        Controls.Add(header);

        _grid.MultiSelect = true;
    }

    private static void Add(Control parent, Control child, int x, int y)
    {
        child.Location = new Point(x, y);
        parent.Controls.Add(child);
    }

    public override void ReloadData()
    {
        var status = _status.SelectedIndex switch
        {
            1 => Codes.JnlDraft,
            2 => Codes.JnlPosted,
            3 => Codes.JnlReversed,
            _ => null,
        };

        var type = _type.SelectedIndex switch
        {
            1 => Codes.JnlNormal,
            2 => Codes.JnlExpense,
            3 => Codes.JnlPayment,
            4 => Codes.JnlAdjust,
            5 => Codes.JnlTransfer,
            6 => Codes.JnlCarry,
            _ => null,
        };

        _rows = Session.Journal.Search(_from.Value.Date, _to.Value.Date, status, type, _keyword.Text.Trim());

        _grid.Rows.Clear();
        foreach (var j in _rows)
        {
            var period = j.PeriodNo == 13 ? $"{j.FiscalYear}年度決算" : $"{j.FiscalYear}/第{j.PeriodNo}";
            var i = _grid.Rows.Add(
                j.JournalNo, j.JournalDate.ToString("yyyy/MM/dd"), period, j.TypeName,
                j.Description, j.TotalDebit, j.TotalCredit, j.StatusName, j.CreatedByName ?? "");
            _grid.Rows[i].Tag = j.JournalId;

            _grid.Rows[i].Cells["Status"].Style.ForeColor = j.Status switch
            {
                Codes.JnlPosted => Ui.Accent,
                Codes.JnlReversed => Ui.Danger,
                _ => Ui.Warning,
            };
        }

        var draftCount = _rows.Count(r => r.Status == Codes.JnlDraft);
        _summary.Text = $"{_rows.Count} 件   未転記 {draftCount} 件   借方計 {_rows.Sum(r => r.TotalDebit):N0} 円";

        ShowDetail();
    }

    private Journal? SelectedJournal()
    {
        if (_grid.CurrentRow?.Tag is not int id) return null;
        return _rows.FirstOrDefault(j => j.JournalId == id);
    }

    private void ShowDetail()
    {
        _detail.Rows.Clear();
        if (SelectedJournal() is not { } j) return;

        try
        {
            var full = Session.Journal.Get(j.JournalId);
            if (full is null) return;

            foreach (var l in full.Lines)
            {
                _detail.Rows.Add(
                    l.LineNo, l.DrCrName, $"{l.AccountCode} {l.AccountName}",
                    l.DeptName ?? l.DeptCode, l.PartnerName ?? "",
                    l.DebitAmount, l.CreditAmount, l.TaxCode ?? "", l.TaxAmount, l.Description ?? "");
            }
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void NewJournal()
    {
        var j = new Journal
        {
            JournalDate = DateTime.Today,
            JournalType = Codes.JnlNormal,
            Status = Codes.JnlDraft,
        };

        using var f = new JournalEditForm(Session, j, readOnly: false);
        if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
    }

    /// <summary>振替伝票形式で新規起票する。</summary>
    private void NewVoucher()
    {
        var j = new Journal
        {
            JournalDate = DateTime.Today,
            JournalType = Codes.JnlNormal,
            Status = Codes.JnlDraft,
        };

        using var f = new VoucherEntryForm(Session, j, readOnly: false);
        if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
    }

    /// <summary>選択中の仕訳を振替伝票形式で開く。</summary>
    private void OpenAsVoucher()
    {
        if (SelectedJournal() is not { } sel)
        {
            Ui.Warn(this, "対象の仕訳を選択してください。");
            return;
        }

        Run(() =>
        {
            var full = Session.Journal.Get(sel.JournalId);
            if (full is null) return;

            using var f = new VoucherEntryForm(Session, full, readOnly: !full.IsEditable);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void OpenJournal()
    {
        if (SelectedJournal() is not { } sel)
        {
            Ui.Warn(this, "対象の仕訳を選択してください。");
            return;
        }

        Run(() =>
        {
            var full = Session.Journal.Get(sel.JournalId);
            if (full is null) return;

            using var f = new JournalEditForm(Session, full, readOnly: !full.IsEditable);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadData();
        });
    }

    private void PostSelected()
    {
        var ids = _grid.SelectedRows.Cast<DataGridViewRow>().Select(r => r.Tag).OfType<int>().ToList();
        if (ids.Count == 0)
        {
            Ui.Warn(this, "転記する仕訳を選択してください。");
            return;
        }

        var targets = _rows.Where(r => ids.Contains(r.JournalId) && r.Status == Codes.JnlDraft).ToList();
        if (targets.Count == 0)
        {
            Ui.Warn(this, "選択された仕訳に未転記のものがありません。");
            return;
        }

        if (!Ui.Confirm(this, $"{targets.Count} 件の仕訳を転記します。\n転記後は修正できません。よろしいですか?")) return;

        (List<int> Posted, List<string> Errors) result = (new(), new());
        Ui.Busy(this, () => result = Session.Journal.PostMany(Session.CurrentUser, targets.Select(t => t.JournalId)));

        ReloadData();

        if (result.Errors.Count == 0) Ui.Info(this, $"{result.Posted.Count} 件を転記しました。");
        else Ui.Warn(this, $"{result.Posted.Count} 件を転記しました。\n\n次は転記できませんでした。\n" + string.Join("\n", result.Errors));
    }

    private void PostAllDrafts()
    {
        var drafts = _rows.Where(r => r.Status == Codes.JnlDraft).ToList();
        if (drafts.Count == 0)
        {
            Ui.Info(this, "未転記の仕訳はありません。");
            return;
        }

        if (!Ui.Confirm(this,
            $"検索結果に含まれる未転記の仕訳 {drafts.Count} 件 (借方計 {drafts.Sum(d => d.TotalDebit):N0} 円) を転記します。\nよろしいですか?")) return;

        (List<int> Posted, List<string> Errors) result = (new(), new());
        Ui.Busy(this, () => result = Session.Journal.PostMany(Session.CurrentUser, drafts.Select(d => d.JournalId)));

        ReloadData();

        if (result.Errors.Count == 0) Ui.Info(this, $"{result.Posted.Count} 件を転記しました。");
        else Ui.Warn(this, $"{result.Posted.Count} 件を転記しました。\n\n次は転記できませんでした。\n" + string.Join("\n", result.Errors));
    }

    private void Reverse()
    {
        if (SelectedJournal() is not { } sel)
        {
            Ui.Warn(this, "対象の仕訳を選択してください。");
            return;
        }

        if (sel.Status != Codes.JnlPosted)
        {
            Ui.Warn(this, "転記済みの仕訳のみ取消できます。未転記の場合は修正または削除してください。");
            return;
        }

        using var dlg = new CommentForm("仕訳の取消 (赤伝)",
            $"{sel.JournalNo} {sel.Description}\n\n貸借を反転した取消仕訳を作成して転記します。理由を入力してください。",
            required: true, okText: "取消する");
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Session.Journal.Reverse(Session.CurrentUser, sel.JournalId, DateTime.Today, dlg.Comment)))
        {
            Ui.Info(this, "取消仕訳を作成しました。");
            ReloadData();
        }
    }

    private void Delete()
    {
        if (SelectedJournal() is not { } sel)
        {
            Ui.Warn(this, "対象の仕訳を選択してください。");
            return;
        }

        if (!Ui.Confirm(this, $"{sel.JournalNo} {sel.Description}\n\nこの仕訳を削除しますか? 元に戻せません。")) return;

        if (TryRun(() => Session.Journal.Delete(Session.CurrentUser, sel.JournalId)))
            ReloadData();
    }

    private void ExportCsv()
    {
        if (_grid.Rows.Count == 0) { Ui.Warn(this, "出力する仕訳がありません。"); return; }

        using var dlg = new SaveFileDialog
        {
            Title = "CSV出力",
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"仕訳一覧_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_grid, dlg.FileName)))
            Ui.Info(this, $"出力しました。\n{dlg.FileName}");
    }
}
