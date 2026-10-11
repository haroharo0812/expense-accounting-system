namespace ExpenseAccounting.Web.Infrastructure;

/// <summary>
/// 機能キー (m_feature.FeatureKey) と画面の URL の対応。
///
/// WinForms 版の <c>MainForm.CreateView</c> に当たる。メニューはここを引いて作るので、
/// 画面を足したらここに 1 行足す。対応が無い機能はメニューに出さない
/// (押しても何も起きないボタンを作らないため)。
/// </summary>
public static class FeatureRoutes
{
    public static readonly IReadOnlyDictionary<string, string> Paths = new Dictionary<string, string>
    {
        /*--- 業務メニュー (ログイン直後の画面。m_feature には無く、誰でも開ける) ---*/
        [ExpenseAccounting.Core.Navigation.MenuLayout.HomeKey] = "/Menu",

        [Codes.Features.Dashboard] = "/Dashboard",
        [Codes.Features.Board] = "/Board",
        [Codes.Features.ExpenseList] = "/Expense",
        [Codes.Features.ExpenseNew] = "/Expense/Edit",
        [Codes.Features.GeneralList] = "/General",
        [Codes.Features.GeneralNew] = "/General/New",
        [Codes.Features.Task] = "/Tasks",
        [Codes.Features.Approval] = "/Approval",

        [Codes.Features.ProcQuotation] = "/Procurement/Quotations",
        [Codes.Features.ProcOrder] = "/Procurement/Orders",
        [Codes.Features.ProcEdi] = "/Procurement/Edi",

        [Codes.Features.SalesProduct] = "/Sales/Products",
        [Codes.Features.SalesQuote] = "/Sales/Quotations",
        [Codes.Features.ArInvoice] = "/Sales/Invoices",
        [Codes.Features.ArReceipt] = "/Sales/Receipts",
        [Codes.Features.SalesProfit] = "/Sales/Profit",
        [Codes.Features.ArEbImport] = "/Sales/EbImport",
        [Codes.Features.ArEbFormat] = "/Sales/EbFormat",

        [Codes.Features.ConstProject] = "/Construction/Projects",
        [Codes.Features.ConstLabor] = "/Construction/Labor",
        [Codes.Features.ConstProgress] = "/Construction/Progress",
        [Codes.Features.ConstCost] = "/Construction/Cost",
        [Codes.Features.ConstEstimate] = "/Construction/Estimates",
        [Codes.Features.ConstKeishin] = "/Construction/Keishin",
        [Codes.Features.ConstAcceptance] = "/Construction/Acceptance",

        [Codes.Features.AccJournalize] = "/Accounting/Journalize",
        [Codes.Features.AccVoucher] = "/Accounting/Voucher",
        [Codes.Features.AccJournal] = "/Accounting/Journals",
        [Codes.Features.AccPayable] = "/Accounting/Payables",
        [Codes.Features.FinNote] = "/Accounting/Notes",
        [Codes.Features.FinDueSchedule] = "/Accounting/DueSchedule",

        [Codes.Features.MfgLot] = "/Manufacturing/Lots",
        [Codes.Features.MfgInventory] = "/Manufacturing/Inventory",
        [Codes.Features.MfgProcess] = "/Manufacturing/Processes",
        [Codes.Features.MfgPlan] = "/Manufacturing/Plan",
        [Codes.Features.MfgMrp] = "/Manufacturing/Mrp",
        [Codes.Features.MfgLoad] = "/Manufacturing/Load",
        [Codes.Features.MfgSubcontract] = "/Manufacturing/Subcontract",

        [Codes.Features.HrEmployee] = "/Hr/Employees",
        [Codes.Features.HrPayroll] = "/Hr/Payroll",
        [Codes.Features.HrWithholding] = "/Hr/Withholding",
        [Codes.Features.HrAssignment] = "/Hr/Assignments",

        [Codes.Features.RepTrial] = "/Reports/TrialBalance",
        [Codes.Features.RepLedger] = "/Reports/Ledger",
        [Codes.Features.RepStatement] = "/Reports/Statement",
        [Codes.Features.RepExpense] = "/Reports/ExpenseSummary",
        [Codes.Features.RepDetail] = "/Reports/DetailSearch",
        [Codes.Features.RepLayout] = "/Reports/Layout",

        [Codes.Features.BiBudget] = "/Bi/Budgets",
        [Codes.Features.BiVariance] = "/Bi/Variance",
        [Codes.Features.BiManagement] = "/Bi/Management",
        [Codes.Features.BiDashboard] = "/Bi/Dashboard",
        [Codes.Features.BiExport] = "/Bi/Export",

        [Codes.Features.Closing] = "/Closing",
        [Codes.Features.TaxReturn] = "/Closing/TaxReturn",

        [Codes.Features.Master] = "/Admin/Master",
        [Codes.Features.Audit] = "/Admin/Audit",

        [Codes.Features.GroupCompany] = "/Group/Companies",
        [Codes.Features.ConsolPackage] = "/Group/Consolidation",
        [Codes.Features.ConsolWorksheet] = "/Group/Worksheet",
        [Codes.Features.ConsolBi] = "/Group/Bi",
        [Codes.Features.ConsolTax] = "/Group/Tax",

        [Codes.Features.ClusterMonitor] = "/System/Cluster",
        [Codes.Features.SysDbLoad] = "/System/DbLoad",
        [Codes.Features.SysDbUsage] = "/System/DbUsage",
        [Codes.Features.SysDemoData] = "/System/DemoData",

        /*--- 製造小売 (SPA) ---*/
        [Codes.Features.SpaStore] = "/Spa/Stores",
        [Codes.Features.SpaSalesPlan] = "/Spa/SalesPlan",
        [Codes.Features.SpaSellThrough] = "/Spa/SellThrough",

        [Codes.Features.AccOpening] = "/Accounting/Opening",
    };

    public static string? PathOf(string featureKey) =>
        Paths.TryGetValue(featureKey, out var p) ? p : null;
}
