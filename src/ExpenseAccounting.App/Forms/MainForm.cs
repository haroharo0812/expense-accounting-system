using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Forms;

public sealed class MainForm : Form
{
    private readonly Session _session;
    private readonly Panel _content = new() { Dock = DockStyle.Fill, BackColor = Ui.Surface };
    private readonly Panel _nav = new() { Dock = DockStyle.Left, Width = 226, BackColor = Color.White, AutoScroll = true };
    private readonly Dictionary<string, ViewBase> _views = new();
    private readonly List<NavButton> _navButtons = new();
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
        _navButtons.Clear();
        _nav.Controls.Clear();
        _content.Controls.Clear();

        BuildTopBar();
        BuildStatusBar();

        Controls.Add(_content);
        Controls.Add(_nav);
        BuildNav();

        _content.BringToFront();

        Navigate("dashboard");
    }

    /*================================================================
     * 上部バー
     *==============================================================*/

    private void BuildTopBar()
    {
        var top = new Panel { Dock = DockStyle.Top, Height = 54, BackColor = Ui.Primary };

        var titleLabel = new Label
        {
            Text = "ワークフロー型基幹システム",
            Font = new Font("Yu Gothic UI", 12f, FontStyle.Bold),
            ForeColor = Color.White,
            AutoSize = true,
            Location = new Point(18, 15),
        };
        top.Controls.Add(titleLabel);

        var u = _session.CurrentUser;
        var userLabel = new Label
        {
            Text = $"{u.UserName}  ({u.DeptName} / {u.RoleName})",
            Font = Ui.FontBase,
            ForeColor = Color.FromArgb(205, 225, 242),
            AutoSize = true,
            Anchor = AnchorStyles.Top | AnchorStyles.Right,
        };
        top.Controls.Add(userLabel);

        var pwButton = MakeTopButton("パスワード変更", 110);
        pwButton.Click += (_, _) =>
        {
            using var f = new ChangePasswordForm(_session);
            f.ShowDialog(this);
        };
        top.Controls.Add(pwButton);

        var logoutButton = MakeTopButton("ログアウト", 88);
        logoutButton.Click += (_, _) => Logout();
        top.Controls.Add(logoutButton);

        top.Resize += (_, _) =>
        {
            logoutButton.Location = new Point(top.Width - logoutButton.Width - 14, 12);
            pwButton.Location = new Point(logoutButton.Left - pwButton.Width - 8, 12);
            userLabel.Location = new Point(pwButton.Left - userLabel.Width - 20, 18);
        };

        Controls.Add(top);
    }

    private static Button MakeTopButton(string text, int width)
    {
        var b = new Button
        {
            Text = text,
            Width = width,
            Height = 30,
            FlatStyle = FlatStyle.Flat,
            BackColor = Ui.PrimaryDark,
            ForeColor = Color.White,
            Font = Ui.FontSub,
            Cursor = Cursors.Hand,
            UseVisualStyleBackColor = false,
        };
        b.FlatAppearance.BorderColor = Color.FromArgb(70, 120, 165);
        return b;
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

        _statusLabel.Text = $"会計年度 {_session.CurrentFiscalYear}年度   |   {periodText}   |   接続先 {DescribeServer()}";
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

    private sealed class NavButton : Button
    {
        [System.ComponentModel.DesignerSerializationVisibility(
            System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public string Key { get; }

        private bool _selected;

        public NavButton(string key, string text)
        {
            Key = key;
            Text = "   " + text;
            Dock = DockStyle.Top;
            Height = 36;
            FlatStyle = FlatStyle.Flat;
            TextAlign = ContentAlignment.MiddleLeft;
            Font = Ui.FontBase;
            ForeColor = Ui.TextMain;
            BackColor = Color.White;
            Cursor = Cursors.Hand;
            UseVisualStyleBackColor = false;
            FlatAppearance.BorderSize = 0;
            FlatAppearance.MouseOverBackColor = Ui.PrimaryLight;
        }

        [System.ComponentModel.DesignerSerializationVisibility(
            System.ComponentModel.DesignerSerializationVisibility.Hidden)]
        public bool Selected
        {
            get => _selected;
            set
            {
                _selected = value;
                BackColor = value ? Ui.PrimaryLight : Color.White;
                ForeColor = value ? Ui.PrimaryDark : Ui.TextMain;
                Font = value ? Ui.FontBold : Ui.FontBase;
                Invalidate();
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e);
            if (!_selected) return;
            using var brush = new SolidBrush(Ui.Primary);
            e.Graphics.FillRectangle(brush, 0, 0, 3, Height);
        }
    }

    /// <summary>
    /// メニューを組み立てる。表示する機能は m_feature のロール既定と、
    /// 利用者ごとの表示設定 (m_user_feature) から決まる。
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

        // カテゴリごとにまとめる (表示順は最小の DisplayOrder に従う)
        var sections = features
            .GroupBy(f => f.CategoryName)
            .Select(g => (Title: g.Key, Items: g.OrderBy(x => x.DisplayOrder).ToList()))
            .OrderBy(x => x.Items.Min(i => i.DisplayOrder))
            .ToList();

        // Dock=Top は後から追加したものが上に来るため、逆順に登録する
        for (var i = sections.Count - 1; i >= 0; i--)
        {
            var (title, items) = sections[i];
            for (var k = items.Count - 1; k >= 0; k--)
            {
                var feature = items[k];
                var btn = new NavButton(feature.FeatureKey, feature.FeatureName);
                if (!string.IsNullOrWhiteSpace(feature.Description))
                    _tips.SetToolTip(btn, feature.Description);
                btn.Click += (_, _) => Navigate(feature.FeatureKey);
                _nav.Controls.Add(btn);
                _navButtons.Add(btn);
            }
            _nav.Controls.Add(MakeNavHeader(title));
        }

        _nav.Controls.Add(new Panel { Dock = DockStyle.Top, Height = 8, BackColor = Color.White });

        if (_navButtons.Count == 0)
        {
            _nav.Controls.Add(new Label
            {
                Text = "表示できる機能がありません。\nシステム管理者に連絡してください。",
                Dock = DockStyle.Top,
                Height = 60,
                Font = Ui.FontSub,
                ForeColor = Ui.TextSub,
                Padding = new Padding(12, 8, 8, 0),
            });
        }
    }

    private static Label MakeNavHeader(string text) => new()
    {
        Text = text,
        Dock = DockStyle.Top,
        Height = 30,
        Font = Ui.FontSub,
        ForeColor = Ui.TextSub,
        TextAlign = ContentAlignment.BottomLeft,
        Padding = new Padding(12, 0, 0, 4),
        BackColor = Color.White,
    };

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
            foreach (var b in _navButtons) b.Selected = b.Key == key;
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

    private ViewBase? CreateView(string key) => key switch
    {
        Codes.Features.Dashboard     => new DashboardView(_session),
        Codes.Features.ExpenseList   => new ExpenseListView(_session),
        Codes.Features.GeneralList   => new GeneralRequestListView(_session),
        Codes.Features.Approval      => new ApprovalInboxView(_session),
        Codes.Features.AccJournalize => new JournalizeView(_session),
        Codes.Features.AccJournal    => new JournalListView(_session),
        Codes.Features.AccPayable    => new PayableView(_session),
        Codes.Features.ProcQuotation => new QuotationListView(_session),
        Codes.Features.ProcOrder     => new PurchaseOrderListView(_session),
        Codes.Features.SalesProduct   => new ProductListView(_session),
        Codes.Features.SalesQuote     => new SalesQuotationListView(_session),
        Codes.Features.SalesProfit    => new SalesProfitView(_session),
        Codes.Features.ConstProject   => new ProjectListView(_session),
        Codes.Features.ConstLabor     => new ProjectLaborView(_session),
        Codes.Features.ConstProgress  => new ProjectProgressView(_session),
        Codes.Features.ConstCost      => new ProjectCostView(_session),
        Codes.Features.MfgLot         => new LotListView(_session),
        Codes.Features.MfgInventory   => new InventoryView(_session),
        Codes.Features.MfgProcess     => new ProcessListView(_session),
        Codes.Features.Board          => new BulletinView(_session),
        Codes.Features.Task           => new TaskListView(_session),
        Codes.Features.HrEmployee     => new EmployeeListView(_session),
        Codes.Features.HrPayroll      => new PayrollView(_session),
        Codes.Features.HrWithholding  => new WithholdingSlipView(_session),
        Codes.Features.HrAssignment   => new AssignmentView(_session),
        Codes.Features.BiBudget       => new BudgetView(_session),
        Codes.Features.BiVariance     => new VarianceView(_session),
        Codes.Features.BiManagement   => new ManagementView(_session),
        Codes.Features.BiDashboard    => new BiDashboardView(_session),
        Codes.Features.BiExport       => new BiExportView(_session),
        Codes.Features.ArInvoice      => new InvoiceListView(_session),
        Codes.Features.ArReceipt      => new ReceiptListView(_session),
        Codes.Features.ProcEdi        => new EdiView(_session),
        Codes.Features.TaxReturn      => new TaxReturnView(_session),
        Codes.Features.RepTrial      => new TrialBalanceView(_session),
        Codes.Features.RepLedger     => new LedgerView(_session),
        Codes.Features.RepStatement  => new StatementView(_session),
        Codes.Features.RepExpense    => new ExpenseSummaryView(_session),
        Codes.Features.Closing       => new ClosingView(_session),
        Codes.Features.Master        => new MasterView(_session),
        Codes.Features.Audit         => new AuditLogView(_session),
        _                            => null,
    };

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
