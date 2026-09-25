using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// EB 入金取込。
///
/// 銀行の入出金明細を読み込み、振込依頼人名から取引先を突き止めて入金にする。
///
///   取込   : ファイルを選ぶ → 入金の行だけを取り込み、名義で自動判定する
///   不明   : 相手の分からない行に、似ている取引先を候補として出す
///   名義   : 一度確定した名義を覚えておく一覧 (次回から自動で一致する)
/// </summary>
public sealed class EbImportView : ViewBase
{
    private readonly TabControl _tabs = new()
    {
        Dock = DockStyle.Fill, Font = Ui.FontBase, Padding = new Point(14, 5),
    };

    private readonly ComboBox _format = Ui.Combo(240);
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();

    private readonly DataGridView _imports = Ui.Grid();
    private readonly DataGridView _lines = Ui.Grid();
    private readonly DataGridView _unknown = Ui.Grid();
    private readonly DataGridView _accounts = Ui.Grid();

    private readonly Label _summary = new() { Font = Ui.FontBold, ForeColor = Ui.PrimaryDark, AutoSize = true };
    private readonly Label _lineSummary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };

    private List<EbImport> _importRows = new();
    private List<EbLine> _lineRows = new();
    private List<EbLine> _unknownRows = new();
    private List<PartnerAccount> _accountRows = new();

    public EbImportView(Session session) : base(session)
    {
        var header = Ui.PageHeader("EB 入金取込",
            "銀行の入出金明細を取り込み、振込依頼人名から取引先を突き止めて入金にします。"
            + "一度確定した名義は覚えるので、次回からは自動で一致します。");

        BuildGrids();

        AddTab("取込", BuildImportTab());
        AddTab("不明一覧", BuildUnknownTab());
        AddTab("登録済みの名義", BuildAccountTab());

        Controls.Add(_tabs);
        Controls.Add(BuildFilter());
        Controls.Add(header);

        _from.Value = DateTime.Today.AddMonths(-3);
        _to.Value = DateTime.Today;
    }

    /*================================================================
     * 組み立て
     *==============================================================*/

    private void AddTab(string title, Control content)
    {
        var page = new TabPage(title) { BackColor = Color.White, Padding = new Padding(8) };
        content.Dock = DockStyle.Fill;
        page.Controls.Add(content);
        _tabs.TabPages.Add(page);
    }

    private Panel BuildFilter()
    {
        var panel = new Panel
        {
            Dock = DockStyle.Top, Height = 58, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8),
        };
        panel.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        void Add(Control c, int width, int top = 10)
        {
            c.Location = new Point(x, top);
            panel.Controls.Add(c);
            x += width;
        }

        Add(Ui.Caption("取込形式"), 62, 14);
        Add(_format, 254);

        var import = Ui.PrimaryButton("ファイルを選んで取込", 170);
        import.Click += (_, _) => ImportFile();
        Add(import, 180, 9);

        var sample = Ui.NormalButton("見本を作る", 110);
        sample.Click += (_, _) => MakeSample();
        Add(sample, 120, 9);

        Add(Ui.Caption("取込日"), 50, 14);
        Add(_from, 138);
        Add(Ui.Value("〜"), 22, 14);
        Add(_to, 138);

        var show = Ui.NormalButton("表示", 80);
        show.Click += (_, _) => ReloadData();
        Add(show, 90, 9);

        _summary.Location = new Point(x + 14, 16);
        panel.Controls.Add(_summary);

        return panel;
    }

    private void BuildGrids()
    {
        _imports.Columns.AddRange(
            Ui.Col("ImportNo", "取込番号", 130),
            Ui.Col("ImportedAt", "取込日時", 130),
            Ui.Col("FormatName", "形式", 180),
            Ui.Col("FileName", "ファイル", 200),
            Ui.Col("SelfAccount", "入金先の口座", 220),
            Ui.Col("Count", "件数", 60, rightAlign: true),
            Ui.MoneyCol("Amount", "金額", 130),
            Ui.Col("Breakdown", "内訳", 240),
            Ui.Col("Status", "状態", 80));
        _imports.SelectionChanged += (_, _) => LoadLines();

        void SetupLineGrid(DataGridView g)
        {
            g.Columns.AddRange(
                Ui.Col("LineNo", "行", 46, rightAlign: true),
                Ui.Col("ValueDate", "勘定日", 92),
                Ui.MoneyCol("Amount", "入金額", 120),
                Ui.Col("PayerName", "振込依頼人名", 220),
                Ui.Col("RemitBank", "仕向銀行", 150),
                Ui.Col("Status", "判定", 80),
                Ui.Col("Partner", "取引先", 200),
                Ui.Col("Reason", "根拠", 280),
                Ui.Col("ReceiptNo", "入金伝票", 130));
            g.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) ConfirmSelected(g); };
        }

        SetupLineGrid(_lines);
        SetupLineGrid(_unknown);

        _accounts.Columns.AddRange(
            Ui.Col("PartnerCode", "取引先", 90),
            Ui.Col("PartnerName", "取引先名", 220),
            Ui.Col("PayerName", "振込依頼人名", 220),
            Ui.Col("Normalized", "突合に使う形", 200),
            Ui.Col("Account", "口座", 180),
            Ui.Col("Source", "出どころ", 100),
            Ui.Col("MatchCount", "一致回数", 80, rightAlign: true),
            Ui.Col("LastMatchedAt", "最後に一致", 110));
        _accounts.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) EditAccount(); };
    }

    private Control BuildImportTab()
    {
        var panel = new Panel { BackColor = Color.White };

        var top = Ui.Card("取込の履歴");
        top.Dock = DockStyle.Top;
        top.Height = 230;
        top.Controls.Add(_imports);

        var bottom = Ui.Card("明細");
        bottom.Dock = DockStyle.Fill;
        bottom.Controls.Add(_lines);

        panel.Controls.Add(bottom);
        panel.Controls.Add(BuildLineActions(_lines, withReceipt: true));
        panel.Controls.Add(top);
        return panel;
    }

    private Control BuildUnknownTab()
    {
        var panel = new Panel { BackColor = Color.White };

        var card = Ui.Card("相手の分からない入金");
        card.Dock = DockStyle.Fill;
        card.Controls.Add(_unknown);

        var note = new Label
        {
            Dock = DockStyle.Top, Height = 34, Font = Ui.FontBase, ForeColor = Ui.TextSub,
            Text = "取込をまたいで、まだ取引先の決まっていない入金を並べます。"
                 + "行を選んで [取引先を選ぶ] を押すと、似ている取引先が候補で出ます。",
        };

        panel.Controls.Add(card);
        panel.Controls.Add(BuildLineActions(_unknown, withReceipt: false));
        panel.Controls.Add(note);
        return panel;
    }

    private Control BuildAccountTab()
    {
        var panel = new Panel { BackColor = Color.White };

        var card = Ui.Card("取引先ごとの振込依頼人名");
        card.Dock = DockStyle.Fill;
        card.Controls.Add(_accounts);

        var bar = new Panel { Dock = DockStyle.Bottom, Height = 46, BackColor = Color.White, Padding = new Padding(0, 8, 0, 0) };

        var add = Ui.PrimaryButton("追加", 90);
        add.Click += (_, _) => EditAccount(isNew: true);

        var edit = Ui.NormalButton("編集", 90);
        edit.Click += (_, _) => EditAccount();

        var del = Ui.NormalButton("削除", 90);
        del.Click += (_, _) => DeleteAccount();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Color.White };
        flow.Controls.AddRange(new Control[] { add, edit, del });
        bar.Controls.Add(flow);

        var note = new Label
        {
            Dock = DockStyle.Top, Height = 34, Font = Ui.FontBase, ForeColor = Ui.TextSub,
            Text = "不明一覧で取引先を確定すると、その名義がここに自動で登録されます (出どころ = 取込で学習)。"
                 + "あらかじめ分かっている名義は、ここで先に登録しておけます。",
        };

        panel.Controls.Add(card);
        panel.Controls.Add(bar);
        panel.Controls.Add(note);
        return panel;
    }

    private Panel BuildLineActions(DataGridView grid, bool withReceipt)
    {
        var panel = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Color.White, Padding = new Padding(0, 10, 0, 0) };

        var confirm = Ui.PrimaryButton("取引先を選ぶ", 130);
        confirm.Click += (_, _) => ConfirmSelected(grid);

        var ignore = Ui.NormalButton("対象外にする", 120);
        ignore.Click += (_, _) => IgnoreSelected(grid);

        var reset = Ui.NormalButton("判定を戻す", 110);
        reset.Click += (_, _) => ResetSelected(grid);

        var controls = new List<Control> { confirm, ignore, reset };

        if (withReceipt)
        {
            var one = Ui.NormalButton("入金を作る", 110);
            one.Click += (_, _) => CreateReceipt(grid);

            var all = Ui.NormalButton("まとめて入金を作る", 160);
            all.Click += (_, _) => CreateReceipts();

            var cancel = Ui.NormalButton("入金を取り消す", 130);
            cancel.Click += (_, _) => CancelReceipt(grid);

            var open = Ui.NormalButton("入金を開く", 110);
            open.Click += (_, _) => OpenReceipt(grid);

            controls.AddRange(new Control[] { one, all, cancel, open });
        }

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Color.White };
        flow.Controls.AddRange(controls.ToArray());

        panel.Controls.Add(flow);

        if (withReceipt)
        {
            /* ボタンが 7 つ並ぶと横幅をほぼ使い切る。
               説明は右端から左へ伸ばして、ボタンに重ねない */
            _lineSummary.AutoSize = true;
            _lineSummary.Anchor = AnchorStyles.Top | AnchorStyles.Right;
            _lineSummary.TextAlign = ContentAlignment.MiddleRight;

            var right = new Panel { Dock = DockStyle.Right, Width = 360, BackColor = Color.White };

            /* 文字数で幅が変わるので、文字が変わるたびに置き直す。
               AutoSize の Width は文字を変えた直後だとまだ古いことがあるため、
               その場で測り直した幅を使う */
            void Place()
            {
                var width = _lineSummary.GetPreferredSize(Size.Empty).Width;
                _lineSummary.Location = new Point(Math.Max(0, right.Width - width), 16);
            }

            right.Resize += (_, _) => Place();
            _lineSummary.TextChanged += (_, _) => Place();

            right.Controls.Add(_lineSummary);
            Place();

            panel.Controls.Add(right);
        }

        return panel;
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    public override void ReloadData()
    {
        LoadFormats();
        LoadImports();
        LoadUnknown();
        LoadAccounts();
    }

    private void LoadFormats()
    {
        if (_format.Items.Count > 0) return;

        foreach (var f in Session.EbImport.ListFormats()) _format.Items.Add(f);
        if (_format.Items.Count > 0) _format.SelectedIndex = 0;

        _format.DisplayMember = nameof(EbFormat.FormatName);
    }

    private EbFormat? SelectedFormat => _format.SelectedItem as EbFormat;

    private void LoadImports()
    {
        _importRows = Ui.BusyResult(this,
            () => Session.EbImport.ListImports(_from.Value.Date, _to.Value.Date));

        _imports.Rows.Clear();
        foreach (var i in _importRows)
        {
            Ui.AddRow(_imports,
                i.ImportNo,
                i.ImportedAt.ToString("yyyy/MM/dd HH:mm"),
                i.FormatName,
                i.FileName,
                i.SelfAccountText,
                i.TotalCount,
                i.TotalAmount,
                $"自動 {i.AutoCount} / 確定 {i.ConfirmedCount} / 不明 {i.UnknownCount}"
                + $" / 対象外 {i.IgnoredCount} / 入金済 {i.DoneCount}",
                i.StatusName);
        }

        _summary.Text = _importRows.Count == 0
            ? "この期間の取込はありません。"
            : $"{_importRows.Count} 回 ／ {_importRows.Sum(i => i.TotalCount):N0} 件 ／ "
              + $"{_importRows.Sum(i => i.TotalAmount):N0} 円";

        if (_imports.Rows.Count > 0) _imports.Rows[0].Selected = true;
        LoadLines();
    }

    private EbImport? SelectedImport =>
        _imports.CurrentRow is { Index: >= 0 } row && row.Index < _importRows.Count
            ? _importRows[row.Index] : null;

    private void LoadLines()
    {
        _lines.Rows.Clear();
        _lineRows = new List<EbLine>();

        var imp = SelectedImport;
        if (imp is null) { _lineSummary.Text = ""; return; }

        _lineRows = Session.EbImport.ListLines(imp.ImportId);
        FillLineGrid(_lines, _lineRows);

        var canMake = _lineRows.Count(l => l.CanCreateReceipt);
        _lineSummary.Text = canMake > 0
            ? $"入金伝票を作れる行が {canMake} 件あります。"
            : "入金伝票を作れる行はありません。";
    }

    private void LoadUnknown()
    {
        _unknownRows = Session.EbImport.ListUnknown();
        FillLineGrid(_unknown, _unknownRows);
    }

    private void FillLineGrid(DataGridView grid, List<EbLine> rows)
    {
        grid.Rows.Clear();
        foreach (var l in rows)
        {
            var index = Ui.AddRow(grid,
                l.LineNo,
                l.ValueDate?.ToString("yyyy/MM/dd"),
                l.Amount,
                l.PayerName,
                l.RemitBankName,
                l.MatchStatusName,
                l.PartnerCode is null ? "" : $"{l.PartnerCode} {l.PartnerName}",
                l.MatchReason,
                l.ReceiptNo);

            /* 不明は目に付くように。対象外と入金済は落ち着いた色にする */
            grid.Rows[index].DefaultCellStyle.ForeColor = l.MatchStatus switch
            {
                EbCodes.MatchUnknown => Ui.Danger,
                EbCodes.MatchIgnored => Ui.TextSub,
                EbCodes.MatchDone => Ui.TextSub,
                _ => Ui.TextMain,
            };
        }
    }

    private void LoadAccounts()
    {
        _accountRows = Session.EbImport.ListAccounts();

        _accounts.Rows.Clear();
        foreach (var a in _accountRows)
        {
            Ui.AddRow(_accounts,
                a.PartnerCode, a.PartnerName, a.PayerName, a.NormalizedName,
                a.AccountText, a.SourceName, a.MatchCount,
                a.LastMatchedAt?.ToString("yyyy/MM/dd"));
        }
    }

    private EbLine? SelectedLine(DataGridView grid)
    {
        var rows = grid == _lines ? _lineRows : _unknownRows;
        return grid.CurrentRow is { Index: >= 0 } row && row.Index < rows.Count ? rows[row.Index] : null;
    }

    /*================================================================
     * 取込
     *==============================================================*/

    private void ImportFile()
    {
        var format = SelectedFormat;
        if (format is null) { Ui.Warn(this, "取込形式を選んでください。"); return; }

        using var dlg = new OpenFileDialog
        {
            Title = "EB データを選ぶ",
            Filter = format.IsFixedLength
                ? "EB データ (*.txt;*.dat;*.*)|*.txt;*.dat;*.*"
                : "CSV ファイル (*.csv;*.txt)|*.csv;*.txt|すべてのファイル (*.*)|*.*",
            InitialDirectory = ImportFolder(),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            var result = Ui.BusyResult(this,
                () => Session.EbImport.Import(Session.CurrentUser, dlg.FileName, format.FormatCode));

            var message = new System.Text.StringBuilder();
            message.AppendLine($"{result.ImportNo} として取り込みました。");
            message.AppendLine();
            message.AppendLine($"読んだ明細 : {result.TotalCount} 件");
            message.AppendLine($"入金として取り込んだ : {result.DepositCount} 件 / {result.TotalAmount:N0} 円");
            message.AppendLine($"  自動で取引先が決まった : {result.AutoCount} 件");
            message.AppendLine($"  相手が分からない       : {result.UnknownCount} 件");
            if (result.SkippedCount > 0) message.AppendLine($"取り込まなかった行 : {result.SkippedCount} 件");

            if (result.Warnings.Count > 0)
            {
                message.AppendLine();
                message.AppendLine("注記");
                foreach (var w in result.Warnings.Take(10)) message.AppendLine("  " + w);
                if (result.Warnings.Count > 10)
                    message.AppendLine($"  ほか {result.Warnings.Count - 10} 件");
            }

            Ui.Info(this, message.ToString());
            ReloadData();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private string ImportFolder()
    {
        var folder = Session.Master.GetConfig("EB_IMPORT_FOLDER");
        return string.IsNullOrWhiteSpace(folder) ? Session.Settings.ExportFolder : folder!;
    }

    /// <summary>
    /// 未入金の請求書から、取り込みの見本になるファイルを作る。
    /// 銀行のファイルが手元に無くても、動きを確かめられるようにするためのもの。
    /// </summary>
    private void MakeSample()
    {
        var format = SelectedFormat;
        if (format is null) { Ui.Warn(this, "取込形式を選んでください。"); return; }

        if (!Ui.Confirm(this,
            "いまの未入金の請求書から、取り込みの見本になるファイルを作ります。\n"
            + "実際の入金データではありません。動作確認のためだけに使ってください。\n\n"
            + "続けますか?")) return;

        using var dlg = new SaveFileDialog
        {
            Title = "見本の保存先",
            Filter = format.IsFixedLength ? "テキスト (*.txt)|*.txt" : "CSV ファイル (*.csv)|*.csv",
            FileName = $"EB見本_{format.FormatCode}_{DateTime.Now:yyyyMMdd}"
                       + (format.IsFixedLength ? ".txt" : ".csv"),
            InitialDirectory = ImportFolder(),
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            Ui.Busy(this, () =>
            {
                var lines = Session.EbImport.BuildSample(format);
                var encoding = Core.Services.EbFileReader.ResolveEncoding(format.FileEncoding);
                File.WriteAllLines(dlg.FileName, lines, encoding);
            });

            Ui.Info(this, $"見本を作りました。\n{dlg.FileName}\n\n"
                        + "[ファイルを選んで取込] から、このファイルを取り込んで動きを確かめられます。");
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    /*================================================================
     * 明細の操作
     *==============================================================*/

    private void ConfirmSelected(DataGridView grid)
    {
        var line = SelectedLine(grid);
        if (line is null) { Ui.Warn(this, "明細を選んでください。"); return; }

        if (line.ReceiptId is not null)
        {
            Ui.Warn(this, "入金伝票を作成済みのため、取引先を変えられません。");
            return;
        }

        using var form = new EbCandidateForm(Session, line);
        if (form.ShowDialog(this) != DialogResult.OK) return;

        try
        {
            Ui.Busy(this, () => Session.EbImport.Confirm(
                Session.CurrentUser, line.LineId, form.PartnerCode!, form.Learn));

            ReloadData();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void IgnoreSelected(DataGridView grid)
    {
        var line = SelectedLine(grid);
        if (line is null) { Ui.Warn(this, "明細を選んでください。"); return; }

        if (!Ui.Confirm(this,
            $"{line.PayerName} / {line.Amount:N0} 円 を取り込みの対象外にします。\n"
            + "自社間の移動や利息など、売掛金の入金でないものに使います。\n\nよろしいですか?")) return;

        try
        {
            Ui.Busy(this, () => Session.EbImport.Ignore(Session.CurrentUser, line.LineId));
            ReloadData();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void ResetSelected(DataGridView grid)
    {
        var line = SelectedLine(grid);
        if (line is null) { Ui.Warn(this, "明細を選んでください。"); return; }

        try
        {
            Ui.Busy(this, () => Session.EbImport.Reset(Session.CurrentUser, line.LineId));
            ReloadData();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void CreateReceipt(DataGridView grid)
    {
        var line = SelectedLine(grid);
        if (line is null) { Ui.Warn(this, "明細を選んでください。"); return; }

        try
        {
            var id = Ui.BusyResult(this, () => Session.EbImport.CreateReceipt(Session.CurrentUser, line.LineId));
            ReloadData();

            Ui.Info(this, "入金伝票を作りました (未確定)。\n"
                        + "仕訳を立てるかどうかは、入金の画面で確定するときに決めます。");
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void CreateReceipts()
    {
        var imp = SelectedImport;
        if (imp is null) { Ui.Warn(this, "取込を選んでください。"); return; }

        var count = _lineRows.Count(l => l.CanCreateReceipt);
        if (count == 0) { Ui.Warn(this, "入金伝票を作れる行がありません。"); return; }

        if (!Ui.Confirm(this, $"取引先の決まっている {count} 件から、入金伝票をまとめて作ります。\n"
                            + "伝票は未確定で作られます。よろしいですか?")) return;

        try
        {
            var (created, errors) = Ui.BusyResult(this,
                () => Session.EbImport.CreateReceipts(Session.CurrentUser, imp.ImportId));

            ReloadData();

            var message = $"{created} 件の入金伝票を作りました。";
            if (errors.Count > 0)
            {
                message += $"\n\n作れなかったもの ({errors.Count} 件)\n"
                         + string.Join("\n", errors.Take(10));
            }

            Ui.Info(this, message);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    /// <summary>
    /// 作った入金伝票を取り消して、行を「確定」に戻す。
    /// 入金の画面から消そうとすると、この行との結び付きで止まるため、ここから消す。
    /// </summary>
    private void CancelReceipt(DataGridView grid)
    {
        var line = SelectedLine(grid);
        if (line?.ReceiptId is null) { Ui.Warn(this, "入金伝票のある明細を選んでください。"); return; }

        if (!Ui.Confirm(this, $"入金伝票 {line.ReceiptNo} を取り消します。\n"
                            + "この行は「確定」に戻り、入金を作り直せます。\n\nよろしいですか?")) return;

        try
        {
            Ui.Busy(this, () => Session.EbImport.CancelReceipt(Session.CurrentUser, line.LineId));
            ReloadData();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    private void OpenReceipt(DataGridView grid)
    {
        var line = SelectedLine(grid);
        if (line?.ReceiptId is null) { Ui.Warn(this, "入金伝票のある明細を選んでください。"); return; }

        RequestNavigate(Codes.Features.ArReceipt);
    }

    /*================================================================
     * 名義
     *==============================================================*/

    private void EditAccount(bool isNew = false)
    {
        PartnerAccount? account = null;

        if (!isNew)
        {
            if (_accounts.CurrentRow is not { Index: >= 0 } row || row.Index >= _accountRows.Count)
            {
                Ui.Warn(this, "名義を選んでください。");
                return;
            }
            account = _accountRows[row.Index];
        }

        using var form = new EbAccountEditForm(Session, account);
        if (form.ShowDialog(this) != DialogResult.OK) return;

        ReloadData();
    }

    private void DeleteAccount()
    {
        if (_accounts.CurrentRow is not { Index: >= 0 } row || row.Index >= _accountRows.Count)
        {
            Ui.Warn(this, "名義を選んでください。");
            return;
        }

        var account = _accountRows[row.Index];
        if (!Ui.Confirm(this, $"{account.PartnerName} の名義「{account.PayerName}」を削除します。\nよろしいですか?"))
            return;

        try
        {
            Ui.Busy(this, () => Session.EbImport.DeleteAccount(Session.CurrentUser, account.AccountId));
            ReloadData();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }
}
