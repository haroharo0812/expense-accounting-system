using System.Security.Claims;
using ExpenseAccounting.Core.Data;

namespace ExpenseAccounting.Web.Infrastructure;

/// <summary>
/// 1 回の要求 (リクエスト) の間だけ使う、業務サービスの入れ物。
///
/// WinForms 版の <c>Session</c> と同じ組み立てをする。違いは寿命だけで、
/// WinForms 版は起動中ずっと 1 つを使い回すが、Web 版は要求のたびに
/// Cookie に入っている「会社コード」と「利用者 ID」から作り直す。
/// こうすると、利用者の無効化・権限の変更が次の要求からすぐ効く。
///
/// サービスは会社のデータベースを指す <see cref="Database"/> を受け取るだけの軽い
/// オブジェクトなので、要求ごとに作っても負担にならない。
/// </summary>
public sealed class KikanSession
{
    public const string ClaimUserId = "kikan:uid";
    public const string ClaimCompany = "kikan:company";

    public KikanSession(AppSettings settings)
    {
        Settings = settings;

        // 統制データベース (グループ会社・分散処理) は会社を切り替えても変わらない
        Companies = new CompanyService(settings);
        Provisioner = new CompanyProvisioner(settings);
        Cluster = new ClusterService(settings);
        Mail = new MailNotifier(settings);

        Db = new Database(settings.ConnectionString);
        BuildServices();
    }

    /// <summary>Cookie の内容から、会社と利用者を復元する。失敗したら false。</summary>
    public bool Restore(ClaimsPrincipal principal)
    {
        if (principal.Identity?.IsAuthenticated != true) return false;

        var code = principal.FindFirstValue(ClaimCompany);
        if (!string.IsNullOrEmpty(code))
        {
            Company? company;
            try { company = Companies.Get(code); }
            catch { company = null; }
            if (company is null) return false;
            SwitchCompany(company);
        }

        if (!int.TryParse(principal.FindFirstValue(ClaimUserId), out var uid)) return false;

        var user = Master.GetUser(uid);
        if (user is null || !user.IsActive) return false;

        SetUser(user);
        return true;
    }

    /// <summary>業務サービスを、いま選ばれている会社のデータベースで作り直す。</summary>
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

        Consolidation = new ConsolidationService(Db, Audit, Master, Companies);
        GroupBi = new GroupBiService(Companies);
        Keishin = new KeishinService(Db, Audit, Master);
        Estimates = new EstimateService(Db, Audit, Master);
        Acceptance = new OrderAcceptanceService(Db, Audit, Master);
        Production = new ProductionService(Db, Audit, Master, Product, Inventory);

        Notes = new NoteService(Db, Audit, Master);
        DueSchedule = new DueScheduleService(Db);
        DetailSearch = new DetailSearchService(Db);

        Layouts = new LayoutService(Db, Audit);
        EbImport = new EbImportService(Db, Audit, Master, Invoice, Receipt);
        DbStat = new DbStatService(Db, Audit, Master);

        /*--- 製造小売 (SPA)・導入残高・デモデータの切替 ---*/
        Spa = new SpaService(Db, Audit);
        Opening = new OpeningService(Db, Audit);
        DemoData = new DemoDataService(Db, Audit);
    }

    /// <summary>会社を切り替える。接続を差し替えてサービスをすべて作り直す。</summary>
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

    public CompanyService Companies { get; }
    public CompanyProvisioner Provisioner { get; }
    public ClusterService Cluster { get; }
    public MailNotifier Mail { get; }

    /// <summary>いま開いている会社。単独のデータベースで動かしているときは null。</summary>
    public Company? CurrentCompany { get; private set; }

    /// <summary>この会社が連結の頂点 (親会社) か。連結メニューの出し分けに使う。</summary>
    public bool IsParentCompany => CurrentCompany?.IsParent == true;

    public string CompanyLabel => CurrentCompany?.CompanyName ?? "";

    public AuditService Audit { get; private set; } = null!;
    public MasterService Master { get; private set; } = null!;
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
    public InvoiceService Invoice { get; private set; } = null!;
    public ReceiptService Receipt { get; private set; } = null!;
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
    public LayoutService Layouts { get; private set; } = null!;
    public EbImportService EbImport { get; private set; } = null!;
    public DbStatService DbStat { get; private set; } = null!;
    public ConsolidationService Consolidation { get; private set; } = null!;
    public GroupBiService GroupBi { get; private set; } = null!;
    public KeishinService Keishin { get; private set; } = null!;
    public EstimateService Estimates { get; private set; } = null!;
    public OrderAcceptanceService Acceptance { get; private set; } = null!;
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

    /// <summary>ログイン中の利用者に表示する機能キー。</summary>
    public HashSet<string> VisibleFeatures =>
        _visibleFeatures ??= Features.GetVisibleKeys(CurrentUser, IsParentCompany);

    public bool CanSee(string featureKey) => VisibleFeatures.Contains(featureKey);

    public void ReloadFeatures() => _visibleFeatures = null;

    private Dictionary<string, string>? _config;

    public Dictionary<string, string> Config => _config ??= Master.LoadConfig();

    public void ReloadConfig() => _config = Master.LoadConfig();

    public string CompanyName => Config.TryGetValue(Codes.CfgCompanyName, out var v) ? v : "";

    public int CurrentFiscalYear =>
        Config.TryGetValue(Codes.CfgCurrentFiscalYear, out var v) && int.TryParse(v, out var y)
            ? y
            : DateTime.Today.Month >= 4 ? DateTime.Today.Year : DateTime.Today.Year - 1;
}
