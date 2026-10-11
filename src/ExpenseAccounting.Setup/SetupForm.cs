using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using ExpenseAccounting.Setup.Engine;

namespace ExpenseAccounting.Setup;

/// <summary>
/// インストールのウィザード。
///   ようこそ → 設定 → 環境の確認 → インストール → 完了
/// 実際の処理は <see cref="SetupEngine"/> がバックグラウンドで行い、この画面は進み具合を出すだけ。
/// </summary>
internal sealed class SetupForm : Form
{
    /*--- 色 (アプリ本体と同じ紺系) ---*/
    private static readonly Color Navy = Color.FromArgb(16, 37, 61);
    private static readonly Color NavyLight = Color.FromArgb(23, 78, 128);
    private static readonly Color Accent = Color.FromArgb(0, 150, 130);
    private static readonly Color TextMain = Color.FromArgb(32, 38, 46);
    private static readonly Color TextSub = Color.FromArgb(104, 112, 122);
    private static readonly Color Danger = Color.FromArgb(178, 40, 40);
    private static readonly Color Warn = Color.FromArgb(184, 118, 0);
    private static readonly Color Ok = Color.FromArgb(0, 128, 96);
    private static readonly Color Line = Color.FromArgb(222, 227, 234);

    private static readonly Font FontBase = new Font("Yu Gothic UI", 9.5f);
    private static readonly Font FontBold = new Font("Yu Gothic UI", 9.5f, FontStyle.Bold);
    private static readonly Font FontTitle = new Font("Yu Gothic UI", 15f, FontStyle.Bold);
    private static readonly Font FontSub = new Font("Yu Gothic UI", 9f);

    private static readonly string[] StepNames = { "ようこそ", "入れるもの", "設定", "環境の確認", "インストール", "完了" };

    private const int PageWelcome = 0, PageComponents = 1, PageSettings = 2, PageChecks = 3, PageInstall = 4, PageFinish = 5;

    private readonly SetupOptions _options;
    private readonly Panel[] _pages = new Panel[6];
    private readonly Panel _side = new Panel { Dock = DockStyle.Left, Width = 220 };
    private readonly Label _title = new Label { AutoSize = false, Font = FontTitle, ForeColor = NavyLight, Height = 34, Dock = DockStyle.Top };
    private readonly Label _subtitle = new Label { AutoSize = false, Font = FontBase, ForeColor = TextSub, Height = 40, Dock = DockStyle.Top };
    private readonly Button _back = MakeButton("< 戻る", false);
    private readonly Button _next = MakeButton("次へ >", true);
    private readonly Button _cancel = MakeButton("キャンセル", false);
    private int _page;

    /*--- 設定 ---*/
    private readonly TextBox _dir = new TextBox { Font = FontBase };
    private readonly TextBox _server = new TextBox { Font = FontBase };
    private readonly CheckBox _demo = MakeCheck("デモデータ (3 社ぶんの申請・購買・販売・仕訳・工事・製造など) を投入する");
    private readonly CheckBox _desktop = MakeCheck("デスクトップにショートカットを作る");
    private readonly CheckBox _startMenu = MakeCheck("スタートメニューに登録する");
    private readonly CheckBox _installSql = MakeCheck("SQL Server が無ければ SQL Server 2022 Express を導入する (無償・管理者の確認あり)");
    private readonly CheckBox _reinit = MakeCheck("作成済みのデータベースを作り直す (既存のデータはすべて消えます)");

    /*--- 入れるもの ---*/
    private readonly CheckBox _forms = MakeCheck("Windows フォーム版 (必須)");
    private readonly CheckBox _aspnet = MakeCheck("ASP.NET 版");
    private readonly CheckBox _react = MakeCheck("ブラウザ版 (React + Node.js)");
    private readonly CheckBox _odbc = MakeCheck("ODBC Driver for SQL Server が無ければ導入する (winget・管理者の確認あり)");

    /*--- 環境の確認 ---*/
    private readonly TableLayoutPanel _checks = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 3 };
    private bool _checksBlocking;

    /*--- インストール ---*/
    private readonly ProgressBar _bar = new ProgressBar { Dock = DockStyle.Top, Height = 18, Maximum = 100 };
    private readonly Label _step = new Label { Dock = DockStyle.Top, Height = 30, Font = FontBold, ForeColor = TextMain, TextAlign = ContentAlignment.MiddleLeft };
    private readonly TextBox _log = new TextBox
    {
        Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical,
        Font = new Font("Consolas", 9f), BackColor = Color.FromArgb(248, 249, 251), BorderStyle = BorderStyle.FixedSingle,
    };
    private CancellationTokenSource? _cts;
    private bool _running;
    private SetupOutcome _outcome;

    /*--- 完了 ---*/
    private readonly Label _resultTitle = new Label { Dock = DockStyle.Top, Height = 34, Font = new Font("Yu Gothic UI", 13f, FontStyle.Bold) };
    private readonly Label _resultBody = new Label { Dock = DockStyle.Top, Height = 270, Font = FontBase, ForeColor = TextMain };
    private readonly CheckBox _launch = MakeCheck("今すぐ起動する");

    public SetupForm(SetupOptions options)
    {
        _options = options;

        Text = SetupEngine.AppName + " セットアップ";
        Font = FontBase;
        BackColor = Color.White;
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        AutoScaleDimensions = new SizeF(96f, 96f);
        ClientSize = new Size(820, 580);
        try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { /* 既定のまま */ }

        BuildSide();
        var body = new Panel { Dock = DockStyle.Fill, Padding = new Padding(28, 22, 28, 0), BackColor = Color.White };
        var content = new Panel { Dock = DockStyle.Fill, Padding = new Padding(0, 6, 0, 0) };

        _pages[PageWelcome] = BuildWelcome();
        _pages[PageComponents] = BuildComponents();
        _pages[PageSettings] = BuildSettings();
        _pages[PageChecks] = BuildChecks();
        _pages[PageInstall] = BuildProgress();
        _pages[PageFinish] = BuildFinish();
        foreach (var p in _pages)
        {
            p.Dock = DockStyle.Fill;
            p.Visible = false;
            content.Controls.Add(p);
        }

        body.Controls.Add(content);
        body.Controls.Add(_subtitle);
        body.Controls.Add(_title);

        Controls.Add(body);
        Controls.Add(BuildButtons());
        Controls.Add(_side);

        _back.Click += (_, _) => Go(_page - 1);
        _next.Click += (_, _) => Next();
        _cancel.Click += (_, _) => Close();
        AcceptButton = _next;

        ShowPage(PageWelcome);
    }

    /*================================================================
     * 部品
     *==============================================================*/

    private static Button MakeButton(string text, bool primary)
    {
        var b = new Button
        {
            Text = text,
            Width = 112,
            Height = 34,
            FlatStyle = FlatStyle.Flat,
            Font = FontBase,
            BackColor = primary ? NavyLight : Color.White,
            ForeColor = primary ? Color.White : TextMain,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
        };
        b.FlatAppearance.BorderColor = primary ? NavyLight : Color.FromArgb(200, 206, 214);
        return b;
    }

    private static CheckBox MakeCheck(string text) => new CheckBox
    {
        Text = text,
        AutoSize = true,
        Font = FontBase,
        ForeColor = TextMain,
        Margin = new Padding(0, 4, 0, 4),
    };

    private static Label Para(string text, int height, Color? color = null, Font? font = null) => new Label
    {
        Text = text,
        Dock = DockStyle.Top,
        Height = height,
        Font = font ?? FontBase,
        ForeColor = color ?? TextMain,
    };

    private void BuildSide()
    {
        _side.Paint += (_, e) =>
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            var r = _side.ClientRectangle;
            using (var bg = new LinearGradientBrush(r, Navy, NavyLight, LinearGradientMode.Vertical))
                g.FillRectangle(bg, r);

            // ロゴ
            var logo = new Rectangle(24, 28, 40, 40);
            using (var lp = RoundRect(logo, 12))
            using (var lb = new SolidBrush(Accent))
                g.FillPath(lb, lp);
            using (var check = new Pen(Color.White, 3.2f) { StartCap = LineCap.Round, EndCap = LineCap.Round, LineJoin = LineJoin.Round })
                g.DrawLines(check, new[] { new Point(34, 48), new Point(41, 55), new Point(55, 40) });

            using (var tf = new Font("Yu Gothic UI", 11.5f, FontStyle.Bold))
                g.DrawString("ワークフロー型\n基幹システム", tf, Brushes.White, 22, 80);
            using (var vb = new SolidBrush(Color.FromArgb(170, 195, 222)))
                g.DrawString("セットアップ  v" + SetupEngine.Version, FontSub, vb, 24, 128);

            // 手順の一覧
            var y = 186;
            for (var i = 0; i < StepNames.Length; i++)
            {
                var done = i < _page;
                var current = i == _page;
                var circle = new Rectangle(26, y, 24, 24);
                using (var cb = new SolidBrush(current ? Color.White : done ? Accent : Color.FromArgb(60, 255, 255, 255)))
                    g.FillEllipse(cb, circle);
                using (var nf = new Font("Segoe UI", 8.5f, FontStyle.Bold))
                using (var nb = new SolidBrush(current ? NavyLight : Color.White))
                using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(done ? "✓" : (i + 1).ToString(), nf, nb, circle, fmt);

                using (var tb = new SolidBrush(current ? Color.White : Color.FromArgb(done ? 210 : 150, 220, 232, 245)))
                    g.DrawString(StepNames[i], current ? FontBold : FontBase, tb, 60, y + 2);

                if (i < StepNames.Length - 1)
                {
                    using var lp = new Pen(Color.FromArgb(70, 255, 255, 255), 2);
                    g.DrawLine(lp, 38, y + 28, 38, y + 44);
                }
                y += 48;
            }
        };
    }

    private Control BuildButtons()
    {
        var bar = new Panel { Dock = DockStyle.Bottom, Height = 62, BackColor = Color.White };
        bar.Paint += (_, e) =>
        {
            using var pen = new Pen(Line);
            e.Graphics.DrawLine(pen, 0, 0, bar.Width, 0);
        };
        bar.Controls.Add(_back);
        bar.Controls.Add(_next);
        bar.Controls.Add(_cancel);
        bar.Resize += (_, _) =>
        {
            _cancel.Location = new Point(bar.Width - _cancel.Width - 24, 14);
            _next.Location = new Point(_cancel.Left - _next.Width - 12, 14);
            _back.Location = new Point(_next.Left - _back.Width - 8, 14);
        };
        return bar;
    }

    private static GraphicsPath RoundRect(Rectangle r, int d)
    {
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    /*================================================================
     * 各ページ
     *==============================================================*/

    private Panel BuildWelcome()
    {
        var p = new Panel();
        var items = new[]
        {
            ("アプリケーション 3 種", "Windows フォーム版・ASP.NET 版・ブラウザ版 (React)。同じデータベースを使います。"
                + "\n.NET ランタイムと Node.js を同梱しているため、このPCに入れる必要はありません。"),
            ("データベース", "統制データベースと、グループ会社 3 社ぶんのデータベースを SQL Server に作成します。"),
            ("SQL Server 2022 Express", "未導入の場合だけ、Microsoft の配布元から取得して導入します (無償)。"),
            ("ショートカット", "デスクトップとスタートメニューに登録し、「アプリと機能」から削除できるようにします。"),
        };

        var list = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 2, Padding = new Padding(0, 4, 0, 0) };
        list.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 30));
        list.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        foreach (var (head, text) in items)
        {
            var dot = new Label { Text = "●", ForeColor = Accent, Font = FontSub, AutoSize = true, Margin = new Padding(6, 4, 0, 0) };
            var cell = new Label { Text = head + "\n" + text, AutoSize = true, MaximumSize = new Size(480, 0), Font = FontBase, ForeColor = TextMain, Margin = new Padding(0, 2, 0, 12) };
            list.Controls.Add(dot);
            list.Controls.Add(cell);
        }

        p.Controls.Add(Para("管理者権限は SQL Server・ODBC Driver を新しく導入するとき、または停止中のサービスを開始するときだけ求められます。"
                            + "インストール先は利用者のフォルダ (%LOCALAPPDATA%) のため、通常は昇格なしで完了します。", 60, TextSub, FontSub));
        p.Controls.Add(list);
        p.Controls.Add(Para("このセットアップは、次の作業をまとめて行います。", 30, TextMain, FontBold));
        return p;
    }

    private Panel BuildComponents()
    {
        var p = new Panel();
        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1 };

        Control Note(string text) => new Label
        {
            Text = text, Font = FontSub, ForeColor = TextSub, AutoSize = true,
            MaximumSize = new Size(520, 0), Margin = new Padding(22, 0, 0, 12),
        };

        grid.Controls.Add(new Label { Text = "どれも同じデータベースを読み書きします。使い方に合わせて選んでください。", Font = FontBase, AutoSize = true, Margin = new Padding(0, 0, 0, 12) });

        _forms.Checked = true;
        _forms.Enabled = false;
        grid.Controls.Add(_forms);
        grid.Controls.Add(Note("このPCで動くアプリ。データベースを作る道具 (DB 初期化ツール) もここに入るため、いつも入れます。"));

        grid.Controls.Add(_aspnet);
        grid.Controls.Add(Note("ブラウザで使う版 (" + SetupEngine.AspNetUrl + ")。ショートカットからサーバーを起動すると、ブラウザが開きます。"
                               + ".NET ランタイム同梱。"));

        grid.Controls.Add(_react);
        grid.Controls.Add(Note("React + Node.js で作ったブラウザ版 (" + SetupEngine.ReactUrl + ")。Node.js と部品・画面は組み立て済みで同梱。"
                               + "SQL Server へは ODBC Driver で繋ぐため、無ければ下の指定で導入します。"));

        _odbc.Margin = new Padding(22, 0, 0, 4);
        grid.Controls.Add(_odbc);

        _react.CheckedChanged += (_, _) => _odbc.Enabled = _react.Checked;

        p.Controls.Add(grid);

        _aspnet.Checked = _options.InstallAspNet;
        _react.Checked = _options.InstallReact;
        _odbc.Checked = _options.InstallOdbc;
        _odbc.Enabled = _react.Checked;
        return p;
    }

    private Panel BuildSettings()
    {
        var p = new Panel();
        var grid = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 1 };

        grid.Controls.Add(new Label { Text = "インストール先", Font = FontBold, AutoSize = true, Margin = new Padding(0, 0, 0, 4) });
        var dirRow = new Panel { Height = 32, Width = 520, Margin = new Padding(0, 0, 0, 12) };
        _dir.SetBounds(0, 3, 420, 26);
        var browse = MakeButton("参照...", false);
        browse.SetBounds(428, 0, 92, 30);
        browse.Click += (_, _) =>
        {
            using var dlg = new FolderBrowserDialog { Description = "インストール先のフォルダを選んでください", SelectedPath = _dir.Text };
            if (dlg.ShowDialog(this) == DialogResult.OK) _dir.Text = Path.Combine(dlg.SelectedPath, "WorkflowKikan");
        };
        dirRow.Controls.Add(_dir);
        dirRow.Controls.Add(browse);
        grid.Controls.Add(dirRow);

        grid.Controls.Add(new Label { Text = "SQL Server のインスタンス", Font = FontBold, AutoSize = true, Margin = new Padding(0, 0, 0, 4) });
        _server.Width = 260;
        _server.Margin = new Padding(0, 0, 0, 2);
        grid.Controls.Add(_server);
        grid.Controls.Add(new Label
        {
            Text = @"通常は .\SQLEXPRESS のまま (このPCの SQL Server Express)。別のサーバーを使うときだけ変えます。",
            Font = FontSub, ForeColor = TextSub, AutoSize = true, Margin = new Padding(0, 0, 0, 14),
        });

        grid.Controls.Add(new Label { Text = "オプション", Font = FontBold, AutoSize = true, Margin = new Padding(0, 0, 0, 2) });
        foreach (var c in new Control[] { _installSql, _demo, _desktop, _startMenu, _reinit }) grid.Controls.Add(c);
        _reinit.ForeColor = Danger;

        p.Controls.Add(grid);

        _dir.Text = _options.InstallDir;
        _server.Text = _options.Server;
        _demo.Checked = _options.WithDemo;
        _desktop.Checked = _options.DesktopShortcut;
        _startMenu.Checked = _options.StartMenuShortcut;
        _installSql.Checked = _options.InstallSqlServer;
        _reinit.Checked = _options.Reinitialize;
        return p;
    }

    private Panel BuildChecks()
    {
        var p = new Panel();
        _checks.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 28));
        _checks.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        _checks.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        p.Controls.Add(_checks);
        return p;
    }

    private Panel BuildProgress()
    {
        var p = new Panel();
        p.Controls.Add(_log);
        p.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 12 });
        p.Controls.Add(_bar);
        p.Controls.Add(_step);
        return p;
    }

    private Panel BuildFinish()
    {
        var p = new Panel();
        _launch.Dock = DockStyle.Top;
        _launch.Checked = true;
        p.Controls.Add(_launch);
        p.Controls.Add(_resultBody);
        p.Controls.Add(_resultTitle);
        return p;
    }

    /*================================================================
     * ページの移動
     *==============================================================*/

    private void ShowPage(int index)
    {
        _page = index;
        for (var i = 0; i < _pages.Length; i++) _pages[i].Visible = i == index;

        switch (index)
        {
            case PageWelcome:
                _title.Text = SetupEngine.AppName + " のセットアップへようこそ";
                _subtitle.Text = "申請・承認から会計・決算、工事・製造までを扱う基幹システムを、このPCに導入します。";
                break;
            case PageComponents:
                _title.Text = "入れるもの";
                _subtitle.Text = "Windows フォーム版に加えて、ブラウザで使う 2 つの版を選べます。";
                break;
            case PageSettings:
                _title.Text = "インストールの設定";
                _subtitle.Text = "インストール先と、データベースの作り方を選んでください。";
                break;
            case PageChecks:
                _title.Text = "環境の確認";
                _subtitle.Text = "このPCの状態を確認しました。問題が無ければ [インストール] を押してください。";
                RunChecks();
                break;
            case PageInstall:
                _title.Text = "インストールしています";
                _subtitle.Text = "完了するまでお待ちください。SQL Server を導入する場合は 10 分ほどかかります。";
                break;
            case PageFinish:
                _title.Text = "セットアップの完了";
                _subtitle.Text = "";
                break;
        }

        _back.Visible = index is PageComponents or PageSettings or PageChecks;
        _next.Text = index switch { PageChecks => "インストール", PageFinish => "完了", _ => "次へ >" };
        _next.Enabled = !(index == PageChecks && _checksBlocking) && index != PageInstall;
        _cancel.Visible = index != PageFinish;
        _cancel.Enabled = index != PageInstall;
        _side.Invalidate();
    }

    private void Go(int index)
    {
        if (index < 0 || index >= _pages.Length) return;
        ShowPage(index);
    }

    private void Next()
    {
        switch (_page)
        {
            case PageComponents:
                _options.InstallAspNet = _aspnet.Checked;
                _options.InstallReact = _react.Checked;
                _options.InstallOdbc = _odbc.Checked;
                Go(PageSettings);
                return;

            case PageSettings:
                ReadSettings();
                var error = _options.Validate();
                if (error is not null)
                {
                    MessageBox.Show(this, error, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                    return;
                }
                if (_options.Reinitialize &&
                    MessageBox.Show(this, "作成済みのデータベースを作り直します。\n入力済みのデータはすべて消えます。よろしいですか?",
                        Text, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                    return;
                Go(PageChecks);
                return;

            case PageChecks:
                if (SetupEngine.IsAppRunning(_options.InstallDir) &&
                    MessageBox.Show(this, "インストール先のアプリ (またはブラウザ版・ASP.NET 版のサーバー) が起動しています。終了してから更新します。よろしいですか?",
                        Text, MessageBoxButtons.OKCancel, MessageBoxIcon.Question) != DialogResult.OK)
                    return;
                Go(PageInstall);
                StartInstall();
                return;

            case PageFinish:
                if (_launch.Visible && _launch.Checked) SetupEngine.LaunchApp(_options.InstallDir);
                Close();
                return;

            default:
                Go(_page + 1);
                return;
        }
    }

    private void ReadSettings()
    {
        _options.InstallDir = _dir.Text.Trim();
        _options.Server = _server.Text.Trim();
        _options.WithDemo = _demo.Checked;
        _options.DesktopShortcut = _desktop.Checked;
        _options.StartMenuShortcut = _startMenu.Checked;
        _options.InstallSqlServer = _installSql.Checked;
        _options.Reinitialize = _reinit.Checked;
    }

    /*================================================================
     * 環境の確認
     *==============================================================*/

    private void RunChecks()
    {
        _checks.SuspendLayout();
        _checks.Controls.Clear();
        _checks.RowStyles.Clear();
        _checksBlocking = false;

        void Row(Color color, string mark, string head, string text)
        {
            _checks.Controls.Add(new Label { Text = mark, ForeColor = color, Font = FontBold, AutoSize = true, Margin = new Padding(2, 6, 0, 6) });
            _checks.Controls.Add(new Label { Text = head, Font = FontBold, ForeColor = TextMain, AutoSize = true, Margin = new Padding(0, 6, 0, 6) });
            _checks.Controls.Add(new Label { Text = text, Font = FontBase, ForeColor = TextMain, AutoSize = true, MaximumSize = new Size(340, 0), Margin = new Padding(0, 6, 0, 6) });
        }

        Cursor = Cursors.WaitCursor;
        try
        {
            // 配布物
            if (!SetupEngine.HasEmbeddedPayload)
            {
                Row(Danger, "×", "配布物", "このセットアップには配布物が含まれていません。build-setup.cmd で作り直してください。");
                _checksBlocking = true;
            }

            // OS
            if (Environment.Is64BitOperatingSystem)
                Row(Ok, "✓", "Windows", SetupEnvironment.DescribeWindows() + " (64 ビット)");
            else
            {
                Row(Danger, "×", "Windows", "64 ビット版の Windows が必要です。");
                _checksBlocking = true;
            }

            // SQL Server
            var sql = _options.IsLocalExpress ? SetupEnvironment.GetSqlServiceState() : SqlServiceState.Unknown;
            var needSql = _options.IsLocalExpress && sql == SqlServiceState.NotInstalled;
            if (!_options.IsLocalExpress)
                Row(Ok, "i", "SQL Server", _options.Server + " に接続します (サービスの確認は行いません)。");
            else if (sql == SqlServiceState.Running)
                Row(Ok, "✓", "SQL Server", "SQLEXPRESS が動作しています。");
            else if (sql == SqlServiceState.Stopped)
                Row(Warn, "!", "SQL Server", "SQLEXPRESS が停止しています。インストール時に開始します (管理者の確認が出ます)。");
            else if (needSql && _options.InstallSqlServer)
                Row(Warn, "!", "SQL Server", "見つかりません。SQL Server 2022 Express を導入します。管理者の確認が出ます。インターネット接続が必要で、10 分ほどかかります。");
            else if (needSql)
                Row(Warn, "!", "SQL Server", "見つかりません。アプリだけを入れ、データベースは作りません (後から作れます)。");
            else
                Row(Warn, "!", "SQL Server", "状態を確認できませんでした。そのまま接続を試みます。");

            // ブラウザ版 : Node.js は同梱、ODBC Driver は PC に要る
            if (_options.InstallReact)
            {
                var odbc = SetupEngine.FindOdbcDriver();
                if (odbc is not null)
                    Row(Ok, "✓", "ODBC Driver", odbc + " (ブラウザ版が使います)");
                else if (_options.InstallOdbc)
                    Row(Warn, "!", "ODBC Driver", "見つかりません。winget で ODBC Driver 18 for SQL Server を導入します (管理者の確認・使用許諾への同意を含みます)。"
                                                  + "SQL Server を新しく入れる場合は、そのとき一緒に入ることもあります。");
                else
                    Row(Warn, "!", "ODBC Driver", "見つかりません。ブラウザ版はデータベースに繋げません (後から入れられます)。");
            }

            // 空き容量
            var free = SetupEnvironment.GetFreeBytes(_options.InstallDir);
            var need = SetupEnvironment.RequiredBytes
                       + (_options.InstallAspNet ? SetupEnvironment.AspNetBytes : 0)
                       + (_options.InstallReact ? SetupEnvironment.ReactBytes : 0)
                       + (needSql && _options.InstallSqlServer ? SetupEnvironment.SqlServerBytes : 0);
            if (free < 0)
                Row(Warn, "!", "空き容量", "確認できませんでした。");
            else if (free >= need)
                Row(Ok, "✓", "空き容量", SetupEnvironment.FormatBytes(free) + " (必要 : 約 " + SetupEnvironment.FormatBytes(need) + ")");
            else
            {
                Row(Danger, "×", "空き容量", SetupEnvironment.FormatBytes(free) + " しかありません (必要 : 約 " + SetupEnvironment.FormatBytes(need) + ")");
                _checksBlocking = true;
            }

            // 既存のインストール
            if (SetupEnvironment.IsInstalled(_options.InstallDir))
            {
                var keep = File.Exists(Path.Combine(_options.InstallDir, SetupEngine.SettingsFile));
                Row(Ok, "i", "既存のインストール", "上書きして更新します。" + (keep ? "接続先などの設定 (appsettings.json) は引き継ぎます。" : ""));
            }
            else
                Row(Ok, "✓", "インストール先", Path.GetFullPath(_options.InstallDir));

            // データベース
            Row(_options.Reinitialize ? Danger : Ok, _options.Reinitialize ? "!" : "i", "データベース",
                _options.Reinitialize
                    ? "作成済みでも作り直します。既存のデータは消えます。"
                    : "未作成なら作成します" + (_options.WithDemo ? " (デモデータ付き)" : "") + "。作成済みならそのまま使います。");
        }
        finally
        {
            Cursor = Cursors.Default;
            _checks.ResumeLayout();
        }
    }

    /*================================================================
     * インストール
     *==============================================================*/

    private void StartInstall()
    {
        _running = true;
        _cts = new CancellationTokenSource();
        var engine = new SetupEngine(_options);
        engine.Progress += (pct, step) => BeginInvoke(new Action(() =>
        {
            _bar.Value = Math.Max(0, Math.Min(100, pct));
            _step.Text = step;
        }));
        engine.Log += line => BeginInvoke(new Action(() => _log.AppendText(line + Environment.NewLine)));

        Task.Run(() => engine.Run(_cts.Token)).ContinueWith(t =>
        {
            _running = false;
            _outcome = t.Status == TaskStatus.RanToCompletion ? t.Result : SetupOutcome.Failed;
            ShowResult();
            // 結果を見てもらうため、ログの画面から自動では進めない ([次へ] で完了の画面へ)
            _next.Enabled = true;
            _next.Text = "次へ >";
        }, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private void ShowResult()
    {
        string head, body;
        Color color;
        switch (_outcome)
        {
            case SetupOutcome.Succeeded:
                head = "インストールが完了しました";
                color = Ok;
                body = "デスクトップまたはスタートメニューの「" + SetupEngine.AppName + "」から起動できます。\n"
                     + (_options.InstallAspNet ? "  ASP.NET 版 : 「" + SetupEngine.AspNetLinkName + "」→ " + SetupEngine.AspNetUrl + "\n" : "")
                     + (_options.InstallReact ? "  ブラウザ版 : 「" + SetupEngine.ReactLinkName + "」→ " + SetupEngine.ReactUrl + "\n" : "")
                     + "\n"
                     + "初期のログイン (デモデータを入れた場合)\n"
                     + "    admin   / Admin#2026   システム管理者\n"
                     + "    keiri   / Pass#2026    経理\n"
                     + "    yamada  / Pass#2026    営業部 一般\n\n"
                     + "ログイン画面の「会社」で操作する会社を選びます。\n"
                     + "初回ログイン後はパスワードを変更してください。";
                break;
            case SetupOutcome.Partial:
                head = "インストールしましたが、一部の手順が完了していません";
                color = Warn;
                body = "アプリケーションは入りました。SQL Server またはデータベースの準備が終わっていません。\n"
                     + "前の画面のログを確認し、原因を取り除いてからこのセットアップをもう一度実行してください\n"
                     + "(展開済みのファイルは上書きされ、設定は引き継がれます)。";
                break;
            case SetupOutcome.Canceled:
                head = "インストールを取り消しました";
                color = Warn;
                body = "途中まで展開したファイルは残っています。もう一度実行すると続きから上書きします。";
                break;
            default:
                head = "インストールに失敗しました";
                color = Danger;
                body = "前の画面のログに原因が出ています。内容を確認してから、もう一度実行してください。";
                break;
        }

        _resultTitle.Text = head;
        _resultTitle.ForeColor = color;
        _resultBody.Text = body;
        _launch.Visible = _outcome == SetupOutcome.Succeeded || _outcome == SetupOutcome.Partial;
        _launch.Checked = _outcome == SetupOutcome.Succeeded;
        _launch.Text = "今すぐ Windows フォーム版を起動する";
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (_running)
        {
            if (MessageBox.Show(this, "インストールを中止しますか?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                _cts?.Cancel();
            e.Cancel = true;
            return;
        }

        if (_page < PageInstall && e.CloseReason == CloseReason.UserClosing &&
            MessageBox.Show(this, "セットアップを終了しますか?", Text, MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
        {
            e.Cancel = true;
            return;
        }

        base.OnFormClosing(e);
    }
}
