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
        Db = new Database(settings.ConnectionString);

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
        Evidence = new EvidenceService(Db, Audit, settings);
        Quotation = new QuotationService(Db, Audit, Master);
        Order = new PurchaseOrderService(Db, Audit, Master, Quotation);
        Entra = new EntraAuthService(settings);
        Invoice = new InvoiceService(Db, Audit, Master);
        Receipt = new ReceiptService(Db, Audit, Master, Invoice);
        Mail = new MailNotifier(settings);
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
    }

    public AppSettings Settings { get; }
    public Database Db { get; }

    public AuditService Audit { get; }
    public MasterService Master { get; }
    public AuthService Auth { get; }
    public ExpenseService Expense { get; }
    public JournalService Journal { get; }
    public ExpenseJournalService ExpenseJournal { get; }
    public ReportService Report { get; }
    public PaymentService Payment { get; }
    public ClosingService Closing { get; }
    public FeatureService Features { get; }
    public GeneralRequestService General { get; }
    public EvidenceService Evidence { get; }
    public QuotationService Quotation { get; }
    public PurchaseOrderService Order { get; }
    public EntraAuthService Entra { get; }
    public InvoiceService Invoice { get; }
    public ReceiptService Receipt { get; }
    public MailNotifier Mail { get; }
    public EdiService Edi { get; }
    public TaxReturnService TaxReturn { get; }
    public ProductService Product { get; }
    public SalesQuotationService SalesQuote { get; }
    public ProjectService Projects { get; }
    public ProjectBudgetService ProjectBudget { get; }
    public ProjectLaborService ProjectLabor { get; }
    public AllocationService Allocation { get; }
    public InventoryService Inventory { get; }
    public ManufacturingService Manufacturing { get; }
    public BulletinService Bulletin { get; }
    public TaskService Tasks { get; }
    public EmployeeService Employees { get; }
    public PayrollService Payroll { get; }
    public AssignmentService Assignments { get; }
    public BudgetService Budgets { get; }
    public ManagementAccountingService Management { get; }
    public BiExportService BiExport { get; }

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
        _visibleFeatures ??= Features.GetVisibleKeys(CurrentUser);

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
