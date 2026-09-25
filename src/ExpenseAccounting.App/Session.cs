using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.App;

/// <summary>
/// アプリケーション全体で共有する状態とサービス群。
/// </summary>
public sealed class Session
{
    public Session(AppSettings settings)
    {
        Settings = settings;

        // 統制データベース (グループ会社・分散処理) は会社を切り替えても変わらない
        Companies = new CompanyService(settings);
        Provisioner = new CompanyProvisioner(settings);
        Cluster = new ClusterService(settings);
        Entra = new EntraAuthService(settings);
        Mail = new MailNotifier(settings);

        // 会社が決まるまでは既定の接続を使う。ログイン画面で会社を選ぶと差し替わる。
        Db = new Database(settings.ConnectionString);
        BuildServices();
    }

    /// <summary>
    /// 業務サービスを、いま選ばれている会社のデータベースで作り直す。
    /// 会社を切り替えるたびに呼ぶ。
    /// </summary>
    private void BuildServices()
    {
        Audit = new AuditService(Db);
        Master = new MasterService(Db, Audit);
        Auth = new AuthService(Db, Audit);
        Expense = new ExpenseService(Db, Audit, Master);
        Journal = new JournalService(Db, Audit);
        ExpenseJournal = new ExpenseJournalService(Db, Audit, Expense);
        Report = new ReportService(Db, Master);
        Payment = new PaymentService(Db, Audit);
        Closing = new ClosingService(Db, Audit, Master, Report);
        Features = new FeatureService(Db, Audit);
        General = new GeneralRequestService(Db, Audit);
        Evidence = new EvidenceService(Db, Audit, Settings);
        Quotation = new QuotationService(Db, Audit, Master);
        Order = new PurchaseOrderService(Db, Audit, Master, Quotation);
        Invoice = new InvoiceService(Db, Audit, Master);
        Receipt = new ReceiptService(Db, Audit, Master, Invoice);
        Edi = new EdiService(Db, Audit, Master, Order, Mail);
        TaxReturn = new TaxReturnService(Db, Audit, Master, Report);
        Product = new ProductService(Db, Audit, Master);
        SalesQuote = new SalesQuotationService(Db, Audit, Master, Product);
        Projects = new ProjectService(Db, Audit, Master);
        ProjectBudget = new ProjectBudgetService(Db, Audit, Master);
        ProjectLabor = new ProjectLaborService(Db, Audit, Master);
        Allocation = new AllocationService(Db, Audit, Master);
        Inventory = new InventoryService(Db, Audit);
        Manufacturing = new ManufacturingService(Db, Audit, Master, Product);
        Bulletin = new BulletinService(Db, Audit);
        Tasks = new TaskService(Db, Audit);
        Employees = new EmployeeService(Db, Audit);
        Payroll = new PayrollService(Db, Audit, Employees);
        Assignments = new AssignmentService(Db, Audit);
        Budgets = new BudgetService(Db, Audit);
        Management = new ManagementAccountingService(Db, Master);
        BiExport = new BiExportService(Db, Audit, Master);

        /*--- 追加機能 (グループ会社・工事・製造) ---*/
        Consolidation = new ConsolidationService(Db, Audit, Master, Companies);
        GroupBi = new GroupBiService(Companies);
        Keishin = new KeishinService(Db, Audit, Master);
        Estimates = new EstimateService(Db, Audit, Master);
        Acceptance = new OrderAcceptanceService(Db, Audit, Master);
        Production = new ProductionService(Db, Audit, Master, Product, Inventory);

        /*--- 期日管理・明細検索 ---*/
        Notes = new NoteService(Db, Audit, Master);
        DueSchedule = new DueScheduleService(Db);
        DetailSearch = new DetailSearchService(Db);

        /*--- 表示レイアウト (BI 画面・帳票) ---*/
        Layouts = new LayoutService(Db, Audit);

        /*--- EB データ (銀行の入出金明細) の取り込み ---*/
        EbImport = new EbImportService(Db, Audit, Master, Invoice, Receipt);

        /*--- データベースの負荷と使用状況 ---*/
        DbStat = new DbStatService(Db, Audit, Master);

        /*--- 製造小売 (SPA)・導入残高・デモデータの切替 ---*/
        Spa = new SpaService(Db, Audit);
        Opening = new OpeningService(Db, Audit);
        DemoData = new DemoDataService(Db, Audit);
    }

    /// <summary>
    /// 会社を切り替える。業務データは会社ごとに別のデータベースにあるため、
    /// 接続を差し替えてサービスをすべて作り直す。
    /// ログイン中の利用者と、読み込み済みの設定は破棄する。
    /// </summary>
    public void SwitchCompany(Company company)
    {
        CurrentCompany = company ?? throw new ArgumentNullException(nameof(company));
        Db = Companies.DatabaseFor(company);

        _currentUser = null;
        _visibleFeatures = null;
        _config = null;

        BuildServices();
    }

    public AppSettings Settings { get; }
    public Database Db { get; private set; }

    /*----------------------------------------------------------------
     * グループ会社 : 統制データベース側。会社を切り替えても作り直さない。
     *--------------------------------------------------------------*/

    public CompanyService Companies { get; }

    /// <summary>会社のデータベースを作る。グループ会社の画面から使う。</summary>
    public CompanyProvisioner Provisioner { get; }
    public ClusterService Cluster { get; }

    /// <summary>いま開いている会社。ログイン画面で選ぶまでは null。</summary>
    public Company? CurrentCompany { get; private set; }

    /// <summary>この会社が連結の頂点 (親会社) か。連結メニューの出し分けに使う。</summary>
    public bool IsParentCompany => CurrentCompany?.IsParent == true;

    public string CompanyLabel => CurrentCompany?.CompanyName ?? "";


    public AuditService Audit { get; private set; } = null!;
    public MasterService Master { get; private set; } = null!;

    /*--- 期日管理 (手形・でんさい・ファクタリング) と明細検索 ---*/
    public NoteService Notes { get; private set; } = null!;
    public DueScheduleService DueSchedule { get; private set; } = null!;
    public DetailSearchService DetailSearch { get; private set; } = null!;
    public AuthService Auth { get; private set; } = null!;
    public ExpenseService Expense { get; private set; } = null!;
    public JournalService Journal { get; private set; } = null!;
    public ExpenseJournalService ExpenseJournal { get; private set; } = null!;
    public ReportService Report { get; private set; } = null!;
    public PaymentService Payment { get; private set; } = null!;
    public ClosingService Closing { get; private set; } = null!;
    public FeatureService Features { get; private set; } = null!;
    public GeneralRequestService General { get; private set; } = null!;
    public EvidenceService Evidence { get; private set; } = null!;
    public QuotationService Quotation { get; private set; } = null!;
    public PurchaseOrderService Order { get; private set; } = null!;
    public EntraAuthService Entra { get; }
    public InvoiceService Invoice { get; private set; } = null!;
    public ReceiptService Receipt { get; private set; } = null!;
    public MailNotifier Mail { get; }
    public EdiService Edi { get; private set; } = null!;
    public TaxReturnService TaxReturn { get; private set; } = null!;
    public ProductService Product { get; private set; } = null!;
    public SalesQuotationService SalesQuote { get; private set; } = null!;
    public ProjectService Projects { get; private set; } = null!;
    public ProjectBudgetService ProjectBudget { get; private set; } = null!;
    public ProjectLaborService ProjectLabor { get; private set; } = null!;
    public AllocationService Allocation { get; private set; } = null!;
    public InventoryService Inventory { get; private set; } = null!;
    public ManufacturingService Manufacturing { get; private set; } = null!;
    public BulletinService Bulletin { get; private set; } = null!;
    public TaskService Tasks { get; private set; } = null!;
    public EmployeeService Employees { get; private set; } = null!;
    public PayrollService Payroll { get; private set; } = null!;
    public AssignmentService Assignments { get; private set; } = null!;
    public BudgetService Budgets { get; private set; } = null!;
    public ManagementAccountingService Management { get; private set; } = null!;
    public BiExportService BiExport { get; private set; } = null!;

    /// <summary>BI 画面と帳票の表示レイアウト。</summary>
    public LayoutService Layouts { get; private set; } = null!;

    /// <summary>EB データ (銀行の入出金明細) の取り込みと、入金への引き当て。</summary>
    public EbImportService EbImport { get; private set; } = null!;

    /// <summary>テーブルの負荷と、データベース使用状況の記録。</summary>
    public DbStatService DbStat { get; private set; } = null!;

    /*----------------------------------------------------------------
     * 追加機能
     *--------------------------------------------------------------*/

    /// <summary>連結決算。親会社でログインしたときだけ意味を持つ。</summary>
    public ConsolidationService Consolidation { get; private set; } = null!;

    /// <summary>統合 BI と連結税務。会社をまたいで読む。</summary>
    public GroupBiService GroupBi { get; private set; } = null!;

    /// <summary>経営事項審査。</summary>
    public KeishinService Keishin { get; private set; } = null!;

    /// <summary>積算。</summary>
    public EstimateService Estimates { get; private set; } = null!;

    /// <summary>発注書と請書。</summary>
    public OrderAcceptanceService Acceptance { get; private set; } = null!;

    /// <summary>生産計画・所要量計算・外注加工・設備負荷。</summary>
    public ProductionService Production { get; private set; } = null!;

    /// <summary>製造小売 (SPA)。店舗・店舗在庫・販売計画・消化率。</summary>
    public SpaService Spa { get; private set; } = null!;

    /// <summary>導入開始前の残高登録。</summary>
    public OpeningService Opening { get; private set; } = null!;

    /// <summary>デモデータの切替。</summary>
    public DemoDataService DemoData { get; private set; } = null!;

    private User? _currentUser;
    private HashSet<string>? _visibleFeatures;

    /// <summary>ログイン中の利用者。未ログインの状態で参照すると例外。</summary>
    public User CurrentUser =>
        _currentUser ?? throw new InvalidOperationException("ログインしていません。");

    public bool IsLoggedIn => _currentUser is not null;

    public void SetUser(User user)
    {
        _currentUser = user;
        _visibleFeatures = null;
    }

    public void ClearUser()
    {
        _currentUser = null;
        _visibleFeatures = null;
    }

    /*----------------------------------------------------------------
     * 機能の表示制御
     *--------------------------------------------------------------*/

    /// <summary>ログイン中の利用者に表示する機能キー。</summary>
    public HashSet<string> VisibleFeatures =>
        _visibleFeatures ??= Features.GetVisibleKeys(CurrentUser, IsParentCompany);

    public bool CanSee(string featureKey) => VisibleFeatures.Contains(featureKey);

    public void ReloadFeatures() => _visibleFeatures = null;

    /*----------------------------------------------------------------
     * よく使う設定値のキャッシュ
     *--------------------------------------------------------------*/

    private Dictionary<string, string>? _config;

    public Dictionary<string, string> Config => _config ??= Master.LoadConfig();

    public void ReloadConfig() => _config = Master.LoadConfig();

    public string CompanyName => Config.TryGetValue(Codes.CfgCompanyName, out var v) ? v : "";

    public int CurrentFiscalYear =>
        Config.TryGetValue(Codes.CfgCurrentFiscalYear, out var v) && int.TryParse(v, out var y)
            ? y
            : DateTime.Today.Month >= 4 ? DateTime.Today.Year : DateTime.Today.Year - 1;
}
