using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

/// <summary>
/// EDI 連携。取引先とのファイル連携の設定と、実行ログを 1 画面で扱う。
/// スケジュール実行はアプリ起動中の定期実行と、コンソール版 (タスクスケジューラ) の両方から行える。
/// </summary>
public sealed class EdiView : ViewBase
{
    private readonly TabControl _tabs = new()
    {
        Dock = DockStyle.Fill, Font = Ui.FontBase, Padding = new Point(14, 6),
    };

    /*--- 連携設定 ---*/
    private readonly DataGridView _interfaces = Ui.Grid();
    private readonly Label _interfaceSummary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private List<EdiInterface> _defs = new();

    /*--- 実行ログ ---*/
    private readonly DataGridView _jobs = Ui.Grid();
    private readonly ComboBox _logInterface = Ui.Combo(220);
    private readonly DateTimePicker _from = Ui.DatePicker();
    private readonly DateTimePicker _to = Ui.DatePicker();
    private readonly CheckBox _failureOnly = new() { Text = "失敗・一部エラーのみ", AutoSize = true, Font = Ui.FontBase };
    private readonly Label _logSummary = new() { Font = Ui.FontBase, ForeColor = Ui.TextSub, AutoSize = true };
    private List<EdiJobLog> _jobRows = new();

    public EdiView(Session session) : base(session)
    {
        var header = Ui.PageHeader("EDI 連携",
            "取引先とのファイル連携を設定します。ファイル形式・取得方法・レイアウト・スケジュールを定義し、取得 → 読込 → 転記まで自動で行います。失敗した場合は指定のメールアドレスへ通知します。");

        _tabs.TabPages.Add(BuildInterfaceTab());
        _tabs.TabPages.Add(BuildLogTab());
        _tabs.SelectedIndexChanged += (_, _) => { if (_tabs.SelectedIndex == 1) ReloadJobs(); };

        Controls.Add(_tabs);
        Controls.Add(header);
    }

    /*================================================================
     * 連携設定
     *==============================================================*/

    private TabPage BuildInterfaceTab()
    {
        var page = new TabPage("連携設定") { BackColor = Ui.Surface, Padding = new Padding(10) };

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        _interfaces.Columns.AddRange(
            Ui.Col("Code", "連携コード", 120),
            Ui.Col("Name", "連携名", 200),
            Ui.Col("DataType", "データ種別", 150),
            Ui.Col("Partner", "取引先", 150),
            Ui.Col("Format", "形式", 100),
            Ui.Col("Source", "取得方法", 170),
            Ui.Col("Path", "取得元", 260),
            Ui.Col("Schedule", "スケジュール", 120),
            Ui.Col("Fields", "項目数", 66, rightAlign: true),
            Ui.Col("LastRun", "前回実行", 130),
            Ui.Col("LastStatus", "前回結果", 90),
            Ui.Col("Active", "状態", 70));
        _interfaces.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) EditInterface(); };
        card.Controls.Add(_interfaces);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var newBtn = Ui.PrimaryButton("連携を追加", 120);
        newBtn.Click += (_, _) => NewInterface();

        var editBtn = Ui.NormalButton("編集", 80);
        editBtn.Click += (_, _) => EditInterface();

        var runBtn = Ui.NormalButton("今すぐ実行", 110);
        runBtn.Click += (_, _) => RunNow();

        var runDueBtn = Ui.NormalButton("予定分をまとめて実行", 170);
        runDueBtn.Click += (_, _) => RunDue();

        var deleteBtn = Ui.NormalButton("削除", 80);
        deleteBtn.Click += (_, _) => DeleteInterface();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { newBtn, editBtn, runBtn, runDueBtn, deleteBtn });

        _interfaceSummary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 420, BackColor = Ui.Surface };
        right.Controls.Add(_interfaceSummary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);

        page.Controls.Add(card);
        page.Controls.Add(bottom);
        return page;
    }

    /*================================================================
     * 実行ログ
     *==============================================================*/

    private TabPage BuildLogTab()
    {
        var page = new TabPage("実行ログ") { BackColor = Ui.Surface, Padding = new Padding(10) };

        var filter = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Color.White, Padding = new Padding(12, 8, 12, 8) };
        filter.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawRectangle(pen, 0, 0, ((Panel)s!).Width - 1, ((Panel)s!).Height - 1);
        };

        var x = 14;
        void Add(Control c, int px, int py) { c.Location = new Point(px, py); filter.Controls.Add(c); }

        Add(Ui.Caption("連携"), x, 14); x += 40;
        Add(_logInterface, x, 10); x += 232;

        Add(Ui.Caption("実行日"), x, 14); x += 52;
        _from.Value = DateTime.Today.AddMonths(-1);
        Add(_from, x, 10); x += 138;
        Add(Ui.Value("〜"), x, 14); x += 22;
        _to.Value = DateTime.Today;
        Add(_to, x, 10); x += 142;

        Add(_failureOnly, x, 14); x += 160;

        var search = Ui.PrimaryButton("検索", 80);
        search.Location = new Point(x, 9);
        search.Click += (_, _) => ReloadJobs();
        filter.Controls.Add(search);

        var card = Ui.Card();
        card.Dock = DockStyle.Fill;
        _jobs.Columns.AddRange(
            Ui.Col("StartedAt", "実行日時", 140),
            Ui.Col("Interface", "連携", 200),
            Ui.Col("Trigger", "契機", 90),
            Ui.Col("Status", "結果", 90),
            Ui.Col("Files", "ファイル", 76, rightAlign: true),
            Ui.Col("Records", "行数", 70, rightAlign: true),
            Ui.Col("Success", "取込", 70, rightAlign: true),
            Ui.Col("Errors", "エラー", 70, rightAlign: true),
            Ui.Col("Duration", "所要", 76),
            Ui.Col("Message", "メッセージ", 330));
        _jobs.CellDoubleClick += (_, e) => { if (e.RowIndex >= 0) OpenJob(); };
        card.Controls.Add(_jobs);

        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 48, BackColor = Ui.Surface, Padding = new Padding(0, 10, 0, 0) };

        var detailBtn = Ui.PrimaryButton("詳細表示", 110);
        detailBtn.Click += (_, _) => OpenJob();

        var refreshBtn = Ui.NormalButton("再読み込み", 110);
        refreshBtn.Click += (_, _) => ReloadJobs();

        var csvBtn = Ui.NormalButton("CSV出力", 100);
        csvBtn.Click += (_, _) => ExportCsv();

        var flow = new FlowLayoutPanel { Dock = DockStyle.Left, AutoSize = true, WrapContents = false, BackColor = Ui.Surface };
        flow.Controls.AddRange(new Control[] { detailBtn, refreshBtn, csvBtn });

        _logSummary.Location = new Point(0, 16);
        var right = new Panel { Dock = DockStyle.Right, Width = 380, BackColor = Ui.Surface };
        right.Controls.Add(_logSummary);

        bottom.Controls.Add(flow);
        bottom.Controls.Add(right);

        page.Controls.Add(card);
        page.Controls.Add(bottom);
        page.Controls.Add(filter);
        return page;
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    public override void ReloadData()
    {
        ReloadInterfaces();
        if (_tabs.SelectedIndex == 1) ReloadJobs();
    }

    private void ReloadInterfaces()
    {
        _defs = Session.Edi.ListInterfaces(activeOnly: false, withFields: true);

        _interfaces.Rows.Clear();
        foreach (var d in _defs)
        {
            var i = _interfaces.Rows.Add(
                d.InterfaceCode, d.InterfaceName, d.DataTypeName, d.PartnerName ?? "(すべて)",
                $"{d.FileFormat} / {d.FileEncoding}", d.SourceTypeName,
                $"{d.SourcePath}\\{d.FilePattern}", d.ScheduleText, d.Fields.Count,
                d.LastRunAt?.ToString("yyyy/MM/dd HH:mm") ?? "", d.LastStatusName,
                d.IsActive ? "有効" : "無効");
            _interfaces.Rows[i].Tag = d.InterfaceCode;

            _interfaces.Rows[i].Cells["LastStatus"].Style.ForeColor = d.LastStatus switch
            {
                EdiCodes.StatusSuccess => Ui.Accent,
                EdiCodes.StatusPartial => Ui.Warning,
                EdiCodes.StatusFailed => Ui.Danger,
                _ => Ui.TextMain,
            };
            if (!d.IsActive) _interfaces.Rows[i].DefaultCellStyle.ForeColor = Ui.TextSub;

            // 拡張枠 (未実装の取得方法・送信) は色を落として区別する
            if (d.Unsupported() is not null)
                _interfaces.Rows[i].Cells["Source"].Style.ForeColor = Ui.Warning;
        }

        var active = _defs.Count(d => d.IsActive);
        var scheduled = _defs.Count(d => d.IsActive && d.ScheduleType != EdiCodes.ScheduleManual);
        _interfaceSummary.Text = $"{_defs.Count} 件 (有効 {active} / スケジュール実行 {scheduled})"
            + (Session.Mail.IsConfigured ? "   メール通知 : 設定済" : "   メール通知 : 未設定 (通知はログに残ります)");
        _interfaceSummary.ForeColor = Session.Mail.IsConfigured ? Ui.TextSub : Ui.Warning;

        if (_logInterface.Items.Count == 0)
        {
            _logInterface.Items.Add("すべて");
            foreach (var d in _defs) _logInterface.Items.Add(d);
            _logInterface.SelectedIndex = 0;
        }
    }

    private void ReloadJobs()
    {
        _jobRows = Session.Edi.SearchJobs(new EdiLogFilter
        {
            From = _from.Value.Date,
            To = _to.Value.Date,
            InterfaceCode = (_logInterface.SelectedItem as EdiInterface)?.InterfaceCode,
            FailureOnly = _failureOnly.Checked,
        });

        _jobs.Rows.Clear();
        foreach (var j in _jobRows)
        {
            var i = _jobs.Rows.Add(
                j.StartedAt.ToString("yyyy/MM/dd HH:mm"), j.InterfaceName ?? j.InterfaceCode,
                j.TriggeredByName, j.StatusName, j.FileCount, j.RecordCount, j.SuccessCount, j.ErrorCount,
                j.DurationText, j.Message ?? "");
            _jobs.Rows[i].Tag = j.JobLogId;

            _jobs.Rows[i].Cells["Status"].Style.ForeColor = j.Status switch
            {
                EdiCodes.StatusSuccess => Ui.Accent,
                EdiCodes.StatusPartial => Ui.Warning,
                EdiCodes.StatusFailed => Ui.Danger,
                _ => Ui.TextMain,
            };
        }

        var failed = _jobRows.Count(j => j.IsFailure);
        _logSummary.Text = $"{_jobRows.Count} 件   失敗・一部エラー {failed} 件"
            + $"   取込 {_jobRows.Sum(j => j.SuccessCount)} 件 / エラー {_jobRows.Sum(j => j.ErrorCount)} 件";
        _logSummary.ForeColor = failed > 0 ? Ui.Danger : Ui.TextSub;
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private EdiInterface? SelectedInterface()
    {
        if (_interfaces.CurrentRow?.Tag is not string code)
        {
            Ui.Warn(this, "対象の連携を選択してください。");
            return null;
        }
        return _defs.FirstOrDefault(d => d.InterfaceCode == code);
    }

    private void NewInterface()
    {
        Run(() =>
        {
            var def = new EdiInterface
            {
                Direction = EdiCodes.Inbound,
                DataType = EdiCodes.DataPurchaseOrder,
                RunAsUserId = Session.CurrentUser.UserId,
                DisplayOrder = (_defs.Count + 1) * 10,
            };

            using var f = new EdiInterfaceEditForm(Session, def, isNew: true);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadInterfaces();
        });
    }

    private void EditInterface()
    {
        if (SelectedInterface() is not { } d) return;

        Run(() =>
        {
            var full = Session.Edi.GetInterface(d.InterfaceCode);
            if (full is null) return;

            using var f = new EdiInterfaceEditForm(Session, full, isNew: false);
            if (f.ShowDialog(this) == DialogResult.OK) ReloadInterfaces();
        });
    }

    private void DeleteInterface()
    {
        if (SelectedInterface() is not { } d) return;
        if (!Ui.Confirm(this, $"{d.InterfaceCode} {d.InterfaceName}\n\nこの連携設定を削除しますか?")) return;

        if (TryRun(() => Session.Edi.DeleteInterface(Session.CurrentUser, d.InterfaceCode)))
            ReloadInterfaces();
    }

    private void RunNow()
    {
        if (SelectedInterface() is not { } d) return;

        if (d.Unsupported() is { } reason)
        {
            Ui.Warn(this, reason);
            return;
        }

        if (!Ui.Confirm(this,
            $"{d.InterfaceCode} {d.InterfaceName}\n\n"
            + $"取得元 : {d.SourcePath}\\{d.FilePattern}\n"
            + $"処理   : {d.DataTypeName}\n\n今すぐ実行しますか?"))
        {
            return;
        }

        try
        {
            var job = Ui.BusyResult(this, () => Session.Edi.RunNow(Session.CurrentUser, d.InterfaceCode));
            ShowResult(new[] { job });
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }

        ReloadInterfaces();
        if (_tabs.SelectedIndex == 1) ReloadJobs();
    }

    /// <summary>スケジュールが来ているものをまとめて実行する (アプリ起動中の手動トリガー)。</summary>
    private void RunDue()
    {
        try
        {
            var jobs = Ui.BusyResult(this, () => Session.Edi.RunDue());

            if (jobs.Count == 0)
            {
                Ui.Info(this, "実行予定の連携はありませんでした。");
                return;
            }

            ShowResult(jobs);
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }

        ReloadInterfaces();
        if (_tabs.SelectedIndex == 1) ReloadJobs();
    }

    private void ShowResult(IReadOnlyList<EdiJobLog> jobs)
    {
        var text = string.Join("\n", jobs.Select(j =>
            $"{j.InterfaceName} : {j.StatusName} / {j.Message}"));

        if (jobs.Any(j => j.IsFailure))
        {
            Ui.Warn(this, text + "\n\n詳細は「実行ログ」タブで確認できます。", "実行結果");
            _tabs.SelectedIndex = 1;
        }
        else
        {
            Ui.Info(this, text, "実行結果");
        }
    }

    private void OpenJob()
    {
        if (_jobs.CurrentRow?.Tag is not int id)
        {
            Ui.Warn(this, "対象の実行ログを選択してください。");
            return;
        }

        Run(() =>
        {
            using var f = new EdiJobDetailForm(Session, id);
            f.ShowDialog(this);
        });
    }

    private void ExportCsv()
    {
        if (_jobs.Rows.Count == 0) { Ui.Warn(this, "出力する明細がありません。"); return; }

        using var dlg = new SaveFileDialog
        {
            Title = "CSV出力",
            Filter = "CSV ファイル (*.csv)|*.csv",
            FileName = $"EDI実行ログ_{DateTime.Now:yyyyMMdd}.csv",
            InitialDirectory = Session.Settings.ExportFolder,
        };
        if (dlg.ShowDialog(this) != DialogResult.OK) return;

        if (TryRun(() => Ui.ExportGridToCsv(_jobs, dlg.FileName)))
            Ui.Info(this, $"出力しました。\n{dlg.FileName}");
    }
}
