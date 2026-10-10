using ExpenseAccounting.App.Controls;
using ExpenseAccounting.Core.Navigation;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

public sealed class MainForm : Form
{
    private readonly Session _session;
    private readonly Panel _content = new() { Dock = DockStyle.Fill, BackColor = Ui.Surface };
    private readonly SideNav _nav = new();
    private readonly Dictionary<string, ViewBase> _views = new();
    private readonly Label _statusLabel = new() { Dock = DockStyle.Fill, Font = Ui.FontSub, ForeColor = Ui.TextSub, TextAlign = ContentAlignment.MiddleLeft, Padding = new Padding(12, 0, 0, 0) };

    private readonly ToolTip _tips = new() { AutoPopDelay = 12000, InitialDelay = 500, ReshowDelay = 200 };

    private string _currentKey = "";

    public MainForm(Session session)
    {
        _session = session;

        Font = Ui.FontBase;
        BackColor = Ui.Surface;
        StartPosition = FormStartPosition.CenterScreen;
        Ui.ApplyIcon(this);
        MinimumSize = new Size(1180, 720);
        WindowState = FormWindowState.Maximized;

        BuildShell();
        StartEdiScheduler();
    }

    /*================================================================
     * EDI のスケジュール実行
     *
     * アプリを開いている間だけ動く簡易スケジューラ。
     * 常時稼働させたい場合は、コンソール版 (ExpenseAccounting.EdiRunner) を
     * Windows のタスクスケジューラに登録する。
     * 複数の端末で同時に動いても、実行対象は DB 側で 1 件ずつ確保するため二重処理にならない。
     *==============================================================*/

    private System.Windows.Forms.Timer? _ediTimer;
    private bool _ediRunning;

    private void StartEdiScheduler()
    {
        // 実行する権限があり、スケジュール実行の連携が登録されている場合だけ動かす
        if (!_session.CurrentUser.IsAccountingStaff) return;

        _ediTimer = new System.Windows.Forms.Timer { Interval = 60_000 };
        _ediTimer.Tick += (_, _) => RunDueEdi();
        _ediTimer.Start();
    }

    private void RunDueEdi()
    {
        if (_ediRunning) return;
        _ediRunning = true;

        try
        {
            var jobs = _session.Edi.RunDue();
            if (jobs.Count == 0) return;

            var failed = jobs.Where(j => j.IsFailure).ToList();
            SetStatusMessage(failed.Count == 0
                ? $"EDI 連携を {jobs.Count} 件実行しました ({DateTime.Now:HH:mm})"
                : $"EDI 連携で {failed.Count} 件の失敗があります ({DateTime.Now:HH:mm})");
        }
        catch (Exception ex)
        {
            // スケジュール実行の失敗で画面を止めない。内容はステータスバーに出す
            SetStatusMessage("EDI 連携の実行でエラー : " + ex.Message);
        }
        finally
        {
            _ediRunning = false;
        }
    }

    private void SetStatusMessage(string text)
    {
        if (IsDisposed) return;
        _statusLabel.Text = text;
    }

    /// <summary>
    /// ログイン中の利用者に合わせて画面全体を組み立てる。
    /// ログアウト → 別の利用者でログインした場合にも呼び直す。
    /// </summary>
    private void BuildShell()
    {
        Text = $"ワークフロー型基幹システム - {_session.CompanyName}";

        Controls.Clear();
        _views.Clear();
        _content.Controls.Clear();

        BuildTopBar();
        BuildStatusBar();

        Controls.Add(_content);
        Controls.Add(_nav);
        BuildNav();

        _content.BringToFront();

        // 上部バーと状態表示は画面の幅いっぱいに (左のメニューはその間に収める)
        foreach (var c in Controls.OfType<Control>().Where(c => c.Dock is DockStyle.Top or DockStyle.Bottom).ToList())
            c.SendToBack();

        Navigate(MenuLayout.HomeKey);
    }

    /*================================================================
     * 上部バー
     *==============================================================*/

    private void BuildTopBar()
    {
        var top = new TopBar { Dock = DockStyle.Top, Height = S(58) };

        var menuButton = new BarButton(MenuLayout.Glyphs.Menu, null) { Size = new Size(S(44), S(40)) };
        _tips.SetToolTip(menuButton, "メニューの幅を切り替えます (アイコンだけの表示)");
        menuButton.Click += (_, _) => _nav.Compact = !_nav.Compact;
        top.Controls.Add(menuButton);

        var u = _session.CurrentUser;
        top.Title = "ワークフロー型基幹システム";
        top.Company = _session.CurrentCompany is { } c
            ? c.CompanyName + (c.IsParent ? "  (親会社)" : "")
            : _session.CompanyName;
        top.UserName = u.UserName;
        top.UserSub = $"{u.DeptName} / {u.RoleName}";

        var pwButton = new BarButton(MenuLayout.Glyphs.Key, "パスワード変更");
        pwButton.Click += (_, _) =>
        {
            using var f = new ChangePasswordForm(_session);
            f.ShowDialog(this);
        };
        top.Controls.Add(pwButton);

        var logoutButton = new BarButton(MenuLayout.Glyphs.Logout, "ログアウト");
        logoutButton.Click += (_, _) => Logout();
        top.Controls.Add(logoutButton);

        top.Resize += (_, _) =>
        {
            menuButton.Location = new Point(S(8), (top.Height - menuButton.Height) / 2);
            logoutButton.Location = new Point(top.Width - logoutButton.Width - S(14), (top.Height - logoutButton.Height) / 2);
            pwButton.Location = new Point(logoutButton.Left - pwButton.Width - S(6), logoutButton.Top);
            top.UserRight = pwButton.Left - S(18);
            top.Invalidate();
        };

        Controls.Add(top);
    }

    private int S(int px) => (int)Math.Round(px * DeviceDpi / 96f);

    /// <summary>上部バーの地 (グラデーション・ロゴ・会社名の札・利用者の丸)。ボタンは子コントロール。</summary>
    private sealed class TopBar : Panel
    {
        public string Title = "";
        public string Company = "";
        public string UserName = "";
        public string UserSub = "";
        public int UserRight;

        public TopBar()
        {
            DoubleBuffered = true;
            ResizeRedraw = true;
        }

        private int S(int px) => (int)Math.Round(px * DeviceDpi / 96f);

        protected override void OnPaintBackground(PaintEventArgs e)
        {
            using var brush = new System.Drawing.Drawing2D.LinearGradientBrush(
                ClientRectangle, Color.FromArgb(14, 42, 72), Color.FromArgb(23, 78, 128),
                System.Drawing.Drawing2D.LinearGradientMode.Horizontal);
            e.Graphics.FillRectangle(brush, ClientRectangle);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

            // ロゴ (角丸の札にチェック) と名前
            var logo = new Rectangle(S(60), (Height - S(32)) / 2, S(32), S(32));
            using (var lp = Ui.RoundedRect(logo, S(10)))
            using (var lb = new SolidBrush(Color.FromArgb(0, 150, 130)))
                g.FillPath(lb, lp);
            Ui.DrawGlyph(g, MenuLayout.Glyphs.Accept, 12f, Color.White, logo);

            using var titleFont = new Font("Yu Gothic UI", 12.5f, FontStyle.Bold);
            var titleSize = g.MeasureString(Title, titleFont);
            g.DrawString(Title, titleFont, Brushes.White, logo.Right + S(10), (Height - titleSize.Height) / 2);

            // 会社名の札
            if (!string.IsNullOrEmpty(Company))
            {
                var cs = g.MeasureString(Company, Ui.FontSub);
                var chip = new Rectangle(logo.Right + S(22) + (int)titleSize.Width, (Height - S(26)) / 2, (int)cs.Width + S(34), S(26));
                using var cp = Ui.RoundedRect(chip, S(26));
                using var cb = new SolidBrush(Color.FromArgb(40, 255, 255, 255));
                g.FillPath(cb, cp);
                Ui.DrawGlyph(g, MenuLayout.Glyphs.Building, 8.5f, Color.FromArgb(190, 220, 245), new RectangleF(chip.X + S(6), chip.Y, S(18), chip.Height));
                using var fmt = new StringFormat { LineAlignment = StringAlignment.Center };
                using var tb = new SolidBrush(Color.FromArgb(225, 238, 250));
                g.DrawString(Company, Ui.FontSub, tb, new RectangleF(chip.X + S(26), chip.Y, chip.Width - S(26), chip.Height), fmt);
            }

            // 利用者 : 名前の 1 文字目を丸に入れる
            if (UserRight > 0 && !string.IsNullOrEmpty(UserName))
            {
                var nameSize = g.MeasureString(UserName, Ui.FontBold);
                var subSize = g.MeasureString(UserSub, Ui.FontSub);
                var textW = (int)Math.Max(nameSize.Width, subSize.Width);
                var textX = UserRight - textW;
                var avatar = new Rectangle(textX - S(42), (Height - S(34)) / 2, S(34), S(34));
                using (var ab = new SolidBrush(Color.FromArgb(232, 240, 248)))
                    g.FillEllipse(ab, avatar);
                using (var af = new Font("Yu Gothic UI", 11f, FontStyle.Bold))
                using (var afb = new SolidBrush(Ui.PrimaryDark))
                using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(UserName[..1], af, afb, avatar, fmt);

                g.DrawString(UserName, Ui.FontBold, Brushes.White, textX, Height / 2 - nameSize.Height + S(2));
                using var sb = new SolidBrush(Color.FromArgb(180, 205, 230));
                g.DrawString(UserSub, Ui.FontSub, sb, textX, Height / 2);
            }
        }
    }

    /// <summary>上部バーのボタン (アイコン + 文字)。文字が null ならアイコンだけ。</summary>
    private sealed class BarButton : Control
    {
        private readonly string _glyph;
        private readonly string? _label;
        private bool _hover;

        public BarButton(string glyph, string? label)
        {
            _glyph = glyph;
            _label = label;
            SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint
                | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
            BackColor = Color.Transparent;
            Cursor = Cursors.Hand;
            Font = Ui.FontSub;
            if (label is not null)
            {
                var w = TextRenderer.MeasureText(label, Font).Width;
                Size = new Size(w + S(44), S(34));
            }
        }

        private int S(int px) => (int)Math.Round(px * DeviceDpi / 96f);

        protected override void OnMouseEnter(EventArgs e) { base.OnMouseEnter(e); _hover = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { base.OnMouseLeave(e); _hover = false; Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            using (var path = Ui.RoundedRect(r, S(10)))
            using (var bg = new SolidBrush(Color.FromArgb(_hover ? 60 : _label is null ? 0 : 24, 255, 255, 255)))
                g.FillPath(bg, path);

            if (_label is null)
            {
                Ui.DrawGlyph(g, _glyph, 13f, Color.White, r);
                return;
            }
            Ui.DrawGlyph(g, _glyph, 10f, Color.White, new RectangleF(S(8), 0, S(22), Height));
            using var fmt = new StringFormat { LineAlignment = StringAlignment.Center };
            g.DrawString(_label, Font, Brushes.White, new RectangleF(S(32), 0, Width - S(34), Height), fmt);
        }
    }

    private void BuildStatusBar()
    {
        var bar = new Panel { Dock = DockStyle.Bottom, Height = 26, BackColor = Color.White };
        bar.Controls.Add(_statusLabel);
        bar.Paint += (s, e) =>
        {
            using var pen = new Pen(Ui.Border);
            e.Graphics.DrawLine(pen, 0, 0, ((Panel)s!).Width, 0);
        };
        Controls.Add(bar);
        UpdateStatus();
    }

    private void UpdateStatus()
    {
        var period = _session.Master.FindPeriodByDate(DateTime.Today);
        var periodText = period is null
            ? "会計期間が未登録です"
            : $"{period.DisplayName} : {(period.IsClosed ? "締め済み" : "オープン")}";

        var company = _session.CurrentCompany is { } c
            ? $"{c.CompanyName}{(c.IsParent ? " (親会社)" : "")}   |   "
            : "";

        _statusLabel.Text = $"{company}会計年度 {_session.CurrentFiscalYear}年度   |   {periodText}   |   接続先 {DescribeServer()}";
    }

    private string DescribeServer()
    {
        try
        {
            var b = new Microsoft.Data.SqlClient.SqlConnectionStringBuilder(_session.Db.ConnectionString);
            return $"{b.DataSource} / {b.InitialCatalog}";
        }
        catch
        {
            return "-";
        }
    }

    /*================================================================
     * ナビゲーション
     *==============================================================*/

    /// <summary>
    /// メニューを組み立てる。表示する機能は m_feature のロール既定と、
    /// 利用者ごとの表示設定 (m_user_feature) から決まる。
    /// 並べ方は <see cref="MenuLayout"/> (業務の流れ順・区分の統合) に従う。
    /// </summary>
    private void BuildNav()
    {
        List<Feature> features;
        try
        {
            var visible = _session.VisibleFeatures;
            features = _session.Features.ListFeatures()
                .Where(f => visible.Contains(f.FeatureKey))
                .OrderBy(f => f.DisplayOrder)
                .ToList();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
            features = new List<Feature>();
        }

        var names = features.ToDictionary(f => f.FeatureKey, f => f.FeatureName);
        var descriptions = features
            .Where(f => !string.IsNullOrWhiteSpace(f.Description))
            .ToDictionary(f => f.FeatureKey, f => f.Description!);
        descriptions[MenuLayout.HomeKey] = "使える機能を、業務の流れの順にアイコンで一覧します。";

        _nav.SetMenu(MenuLayout.Resolve(features.Select(f => f.FeatureKey).ToList()), names, descriptions);
        UpdateBadges();
    }

    /// <summary>承認待ちの件数をメニューに出す。</summary>
    private void UpdateBadges()
    {
        try
        {
            if (!_session.CanSee(Codes.Features.Approval)) return;
            _nav.SetBadge(Codes.Features.Approval, _session.Report.GetDashboard(_session.CurrentUser).TotalApprovalWaitingCount);
        }
        catch
        {
            // 件数が取れなくてもメニューは使える
        }
    }

    /// <summary>画面を切り替える。必要になった時点で生成する。</summary>
    public void Navigate(string key)
    {
        try
        {
            switch (key)
            {
                case Codes.Features.ExpenseNew:
                    OpenNewExpense();
                    return;
                case Codes.Features.GeneralNew:
                    OpenNewGeneralRequest();
                    return;
                case Codes.Features.AccVoucher:
                    OpenNewVoucher();
                    return;
            }

            if (!_views.TryGetValue(key, out var view))
            {
                view = CreateView(key);
                if (view is null) return;
                view.NavigateRequested += Navigate;
                _views[key] = view;
            }

            _content.SuspendLayout();
            if (!_content.Controls.Contains(view))
            {
                _content.Controls.Clear();
                _content.Controls.Add(view);
            }
            else
            {
                foreach (Control c in _content.Controls) c.Visible = false;
                view.Visible = true;
            }
            _content.ResumeLayout();

            Ui.Busy(this, view.ReloadData);

            _currentKey = key;
            _nav.SelectedKey = key;
            if (key is MenuLayout.HomeKey or Codes.Features.Approval or Codes.Features.Dashboard) UpdateBadges();
            UpdateStatus();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    /// <summary>現在の画面を再読み込みする。</summary>
    public void RefreshCurrent()
    {
        if (_views.TryGetValue(_currentKey, out var v))
            Ui.Busy(this, v.ReloadData);
        UpdateStatus();
    }

    /// <summary>
    /// 機能キーに対応する画面を作る。
    ///
    /// 画面を PNG に撮る道具 (機能仕様説明書のスクリーンショット) からも
    /// 同じ対応を使えるよう static にしてある。
    /// ここと説明書が別々に対応を持つと、<b>実物と違う画面を載せた説明書</b>ができる。
    /// </summary>
    public static ViewBase? CreateView(Session session, string key) => key switch
    {
        MenuLayout.HomeKey           => new BusinessMenuView(session),
        Codes.Features.Dashboard     => new DashboardView(session),
        Codes.Features.ExpenseList   => new ExpenseListView(session),
        Codes.Features.GeneralList   => new GeneralRequestListView(session),
        Codes.Features.Approval      => new ApprovalInboxView(session),
        Codes.Features.AccJournalize => new JournalizeView(session),
        Codes.Features.AccJournal    => new JournalListView(session),
        Codes.Features.AccPayable    => new PayableView(session),
        Codes.Features.ProcQuotation => new QuotationListView(session),
        Codes.Features.ProcOrder     => new PurchaseOrderListView(session),
        Codes.Features.SalesProduct   => new ProductListView(session),
        Codes.Features.SalesQuote     => new SalesQuotationListView(session),
        Codes.Features.SalesProfit    => new SalesProfitView(session),
        Codes.Features.ConstProject   => new ProjectListView(session),
        Codes.Features.ConstLabor     => new ProjectLaborView(session),
        Codes.Features.ConstProgress  => new ProjectProgressView(session),
        Codes.Features.ConstCost      => new ProjectCostView(session),
        Codes.Features.MfgLot         => new LotListView(session),
        Codes.Features.MfgInventory   => new InventoryView(session),
        Codes.Features.MfgProcess     => new ProcessListView(session),
        Codes.Features.Board          => new BulletinView(session),
        Codes.Features.Task           => new TaskListView(session),
        Codes.Features.HrEmployee     => new EmployeeListView(session),
        Codes.Features.HrPayroll      => new PayrollView(session),
        Codes.Features.HrWithholding  => new WithholdingSlipView(session),
        Codes.Features.HrAssignment   => new AssignmentView(session),
        Codes.Features.BiBudget       => new BudgetView(session),
        Codes.Features.BiVariance     => new VarianceView(session),
        Codes.Features.BiManagement   => new ManagementView(session),
        Codes.Features.BiDashboard    => new BiDashboardView(session),
        Codes.Features.BiExport       => new BiExportView(session),
        Codes.Features.ArInvoice      => new InvoiceListView(session),
        Codes.Features.ArReceipt      => new ReceiptListView(session),
        Codes.Features.ProcEdi        => new EdiView(session),
        Codes.Features.TaxReturn      => new TaxReturnView(session),
        Codes.Features.RepTrial      => new TrialBalanceView(session),
        Codes.Features.RepLedger     => new LedgerView(session),
        Codes.Features.RepStatement  => new StatementView(session),
        Codes.Features.RepExpense    => new ExpenseSummaryView(session),
        Codes.Features.Closing       => new ClosingView(session),
        Codes.Features.Master        => new MasterView(session),
        Codes.Features.Audit         => new AuditLogView(session),

        /*--- グループ会社・連結 (親会社でログインしたときだけ出る) ---*/
        Codes.Features.GroupCompany    => new GroupCompanyView(session),
        Codes.Features.ConsolPackage   => new ConsolidationView(session),
        Codes.Features.ConsolWorksheet => new ConsolWorksheetView(session),
        Codes.Features.ConsolBi        => new GroupBiView(session),
        Codes.Features.ConsolTax       => new GroupTaxView(session),

        /*--- 分散処理 ---*/
        Codes.Features.ClusterMonitor  => new ClusterMonitorView(session),

        /*--- 工事 ---*/
        Codes.Features.ConstEstimate   => new EstimateListView(session),
        Codes.Features.ConstKeishin    => new KeishinView(session),
        Codes.Features.ConstAcceptance => new AcceptanceView(session),

        /*--- 期日管理・明細検索 ---*/
        Codes.Features.FinNote         => new NoteView(session),
        Codes.Features.FinDueSchedule  => new DueScheduleView(session),
        Codes.Features.RepDetail       => new DetailSearchView(session),
        Codes.Features.RepLayout       => new ReportLayoutView(session),

        /*--- EB データ (銀行の入出金明細) ---*/
        Codes.Features.ArEbImport      => new EbImportView(session),
        Codes.Features.ArEbFormat      => new EbFormatView(session),

        /*--- データベースの負荷と使用状況 ---*/
        Codes.Features.SysDbLoad       => new DbLoadView(session),
        Codes.Features.SysDbUsage      => new DbUsageView(session),

        /*--- 製造 ---*/
        Codes.Features.MfgPlan         => new ProductionPlanView(session),
        Codes.Features.MfgMrp          => new MrpView(session),
        Codes.Features.MfgLoad         => new WorkcenterLoadView(session),
        Codes.Features.MfgSubcontract  => new SubcontractView(session),

        /*--- 製造小売 (SPA) ---*/
        Codes.Features.SpaStore        => new StoreView(session),
        Codes.Features.SpaSalesPlan    => new SalesPlanView(session),
        Codes.Features.SpaSellThrough  => new SellThroughView(session),

        /*--- 導入残高・デモデータの切替 ---*/
        Codes.Features.AccOpening      => new OpeningView(session),
        Codes.Features.SysDemoData     => new DemoDataView(session),

        _                            => null,
    };

    private ViewBase? CreateView(string key) => CreateView(_session, key);

    private void OpenNewExpense()
    {
        var req = new ExpenseRequest
        {
            ApplicantUserId = _session.CurrentUser.UserId,
            ApplicantName = _session.CurrentUser.UserName,
            DeptCode = _session.CurrentUser.DeptCode,
            DeptName = _session.CurrentUser.DeptName,
            RequestDate = DateTime.Today,
            Status = Codes.ReqDraft,
        };

        using var f = new ExpenseEditForm(_session, req);
        if (f.ShowDialog(this) == DialogResult.OK)
        {
            Navigate(Codes.Features.ExpenseList);
            RefreshCurrent();
        }
    }

    /// <summary>稟議などの汎用申請を新規作成する。</summary>
    private void OpenNewGeneralRequest()
    {
        try
        {
            using var picker = new RequestTypePickerForm(_session);
            if (picker.ShowDialog(this) != DialogResult.OK || picker.SelectedType is null) return;

            var user = _session.CurrentUser;
            var req = new GeneralRequest
            {
                RequestTypeCode = picker.SelectedType.RequestTypeCode,
                TypeName = picker.SelectedType.TypeName,
                ApplicantUserId = user.UserId,
                ApplicantName = user.UserName,
                DeptCode = user.DeptCode,
                DeptName = user.DeptName,
                RequestDate = DateTime.Today,
            };

            using var f = new GeneralRequestEditForm(_session, req, picker.SelectedType);
            if (f.ShowDialog(this) == DialogResult.OK)
            {
                Navigate(Codes.Features.GeneralList);
                RefreshCurrent();
            }
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    /// <summary>振替伝票を新規に起票する。</summary>
    private void OpenNewVoucher()
    {
        try
        {
            var journal = new Journal
            {
                JournalDate = DateTime.Today,
                JournalType = Codes.JnlNormal,
                Status = Codes.JnlDraft,
            };

            using var f = new VoucherEntryForm(_session, journal, readOnly: false);
            if (f.ShowDialog(this) == DialogResult.OK) RefreshCurrent();
        }
        catch (Exception ex)
        {
            Ui.ShowException(this, ex);
        }
    }

    /// <summary>ログアウトが要求されたときに発生する。画面の切り替えは ShellContext が行う。</summary>
    public event Action? LogoutRequested;

    private void Logout()
    {
        if (!Ui.Confirm(this, "ログアウトしますか?")) return;

        try { _session.Auth.Logout(_session.CurrentUser); } catch { /* 記録失敗は無視 */ }

        _session.ClearUser();
        _session.ReloadConfig();

        LogoutRequested?.Invoke();
    }
}
