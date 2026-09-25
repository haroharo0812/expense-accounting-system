namespace ExpenseAccounting.Core.Models;

/// <summary>コード値の定義。DB の CHECK 制約と一致させること。</summary>
public static class Codes
{
    /*--- ロール ---*/
    public const string RoleEmployee   = "EMPLOYEE";
    public const string RoleManager    = "MANAGER";
    public const string RoleAccounting = "ACCOUNTING";
    public const string RoleExecutive  = "EXECUTIVE";
    public const string RoleAdmin      = "ADMIN";

    /*--- 経費申請ステータス ---*/
    public const string ReqDraft       = "DRAFT";
    public const string ReqPending     = "PENDING";
    public const string ReqReturned    = "RETURNED";
    public const string ReqRejected    = "REJECTED";
    public const string ReqCanceled    = "CANCELED";
    public const string ReqApproved    = "APPROVED";
    public const string ReqJournalized = "JOURNALIZED";
    public const string ReqPaid        = "PAID";

    /*--- 支払方法 ---*/
    public const string PayReimburse = "REIMBURSE";
    public const string PayAdvance   = "ADVANCE";
    public const string PayCard      = "CARD";

    /*--- 承認タスク ---*/
    public const string TaskWaiting  = "WAITING";
    public const string TaskApproved = "APPROVED";
    public const string TaskRejected = "REJECTED";
    public const string TaskReturned = "RETURNED";
    public const string TaskSkipped  = "SKIPPED";

    public const string ApproverDeptManager = "DEPT_MANAGER";
    public const string ApproverRole        = "ROLE";
    public const string ApproverUser        = "USER";

    /*--- 承認履歴アクション ---*/
    public const string ActSubmit  = "SUBMIT";
    public const string ActApprove = "APPROVE";
    public const string ActReject  = "REJECT";
    public const string ActReturn  = "RETURN";
    public const string ActCancel  = "CANCEL";
    public const string ActJournal = "JOURNAL";
    public const string ActPay     = "PAY";

    /*--- 仕訳 ---*/
    public const string JnlNormal   = "NORMAL";
    public const string JnlExpense  = "EXPENSE";
    public const string JnlPayment  = "PAYMENT";
    public const string JnlAdjust   = "ADJUST";
    public const string JnlTransfer = "TRANSFER";
    public const string JnlCarry    = "CARRY";

    public const string JnlDraft    = "DRAFT";
    public const string JnlPosted   = "POSTED";
    public const string JnlReversed = "REVERSED";

    public const char Debit  = 'D';
    public const char Credit = 'C';

    /*--- 債務・支払 ---*/
    public const string PayableOpen     = "OPEN";
    public const string PayablePartial  = "PARTIAL";
    public const string PayablePaid     = "PAID";
    public const string PayableCanceled = "CANCELED";

    public const string PayeeEmployee = "EMPLOYEE";
    public const string PayeePartner  = "PARTNER";

    public const string PaymentDraft     = "DRAFT";
    public const string PaymentConfirmed = "CONFIRMED";
    public const string PaymentCanceled  = "CANCELED";

    /*--- 見積 ---*/
    public const string QuoDraft    = "DRAFT";
    public const string QuoReceived = "RECEIVED";
    public const string QuoAdopted  = "ADOPTED";
    public const string QuoRejected = "REJECTED";

    /*--- 発注 ---*/
    public const string PoDraft    = "DRAFT";
    public const string PoOrdered  = "ORDERED";
    public const string PoReceived = "RECEIVED";
    public const string PoCanceled = "CANCELED";

    /*--- 請求 ---*/
    public const string InvDraft    = "DRAFT";
    public const string InvIssued   = "ISSUED";
    public const string InvPartial  = "PARTIAL";
    public const string InvPaid     = "PAID";
    public const string InvCanceled = "CANCELED";

    /*--- 入金 ---*/
    public const string RcpDraft     = "DRAFT";
    public const string RcpConfirmed = "CONFIRMED";
    public const string RcpCanceled  = "CANCELED";

    /*--- 商品 (物販) ---*/
    public const string ProductSingle    = "SINGLE";
    public const string ProductSet       = "SET";
    public const string ProductProcessed = "PROCESSED";

    /*--- 販売見積 (物販) ---*/
    public const string SqDraft     = "DRAFT";
    public const string SqSubmitted = "SUBMITTED";
    public const string SqAccepted  = "ACCEPTED";
    public const string SqLost      = "LOST";
    public const string SqExpired   = "EXPIRED";
    public const string SqCanceled  = "CANCELED";

    /*--- 業態 ---*/
    public const string BizRetail        = "RETAIL";
    public const string BizConstruction  = "CONSTRUCTION";
    public const string BizManufacturing = "MANUFACTURING";

    /*--- 工事 ---*/
    public const string PjPlanned  = "PLANNED";
    public const string PjOrdered  = "ORDERED";
    public const string PjActive   = "ACTIVE";
    public const string PjDone     = "DONE";
    public const string PjClosed   = "CLOSED";
    public const string PjCanceled = "CANCELED";

    public const string RecogCompleted  = "COMPLETED";
    public const string RecogPercentage = "PERCENTAGE";

    /*--- 原価区分 ---*/
    public const string CostMaterial = "MATERIAL";
    public const string CostLabor    = "LABOR";
    public const string CostSubcon   = "SUBCON";
    public const string CostMachine  = "MACHINE";   // 積算で使う機械経費
    public const string CostExpense  = "EXPENSE";

    /*--- 実行予算・出来高 ---*/
    public const string BudgetDraft = "DRAFT";
    public const string BudgetFixed = "FIXED";

    /*--- 配賦 ---*/
    public const string BasisCost   = "COST";
    public const string BasisLabor  = "LABOR";
    public const string BasisBudget = "BUDGET";
    public const string BasisEqual  = "EQUAL";

    public const string AllocDraft    = "DRAFT";
    public const string AllocPosted   = "POSTED";
    public const string AllocCanceled = "CANCELED";

    /*--- 製造ロット ---*/
    public const string LotPlanned  = "PLANNED";
    public const string LotReleased = "RELEASED";
    public const string LotWip      = "WIP";
    public const string LotSemi     = "SEMI";
    public const string LotFinished = "FINISHED";
    public const string LotCanceled = "CANCELED";

    /*--- 工程実績 ---*/
    public const string ProcWaiting = "WAITING";
    public const string ProcRunning = "RUNNING";
    public const string ProcDone    = "DONE";
    public const string ProcSkipped = "SKIPPED";

    /*--- 在庫の状態 ---*/
    public const string StockMaterial = "MATERIAL";
    public const string StockWip      = "WIP";
    public const string StockSemi     = "SEMI";
    public const string StockFinished = "FINISHED";

    public const string MoveIn     = "IN";
    public const string MoveOut    = "OUT";
    public const string MoveAdjust = "ADJUST";

    /*--- FAX 送信 ---*/
    public const string FaxQueued = "QUEUED";
    public const string FaxSent   = "SENT";
    public const string FaxFailed = "FAILED";

    /*--- 掲示板 ---*/
    public const string BoardNotice = "NOTICE";
    public const string BoardRule   = "RULE";
    public const string BoardSystem = "SYSTEM";
    public const string BoardEvent  = "EVENT";
    public const string BoardOther  = "OTHER";

    public const string ImpNormal = "NORMAL";
    public const string ImpHigh   = "HIGH";
    public const string ImpUrgent = "URGENT";

    public const string BoardDraft     = "DRAFT";
    public const string BoardPublished = "PUBLISHED";
    public const string BoardClosed    = "CLOSED";

    public const string TargetAll  = "ALL";
    public const string TargetDept = "DEPT";
    public const string TargetRole = "ROLE";
    public const string TargetUser = "USER";

    /*--- 作業依頼 (承認タスクとは別物なので Work 接頭辞にする) ---*/
    public const string WorkNew        = "NEW";
    public const string WorkAssigned   = "ASSIGNED";
    public const string WorkInProgress = "IN_PROGRESS";
    public const string WorkReview     = "REVIEW";
    public const string WorkDone       = "DONE";
    public const string WorkClosed     = "CLOSED";
    public const string WorkCanceled   = "CANCELED";

    public const string PrioLow    = "LOW";
    public const string PrioNormal = "NORMAL";
    public const string PrioHigh   = "HIGH";
    public const string PrioUrgent = "URGENT";

    /*--- 人事 ---*/
    public const string EmpRegular  = "REGULAR";    // 正社員
    public const string EmpContract = "CONTRACT";   // 契約社員
    public const string EmpPart     = "PART";       // パート・アルバイト
    public const string EmpOfficer  = "OFFICER";    // 役員

    public const string EmpActive  = "ACTIVE";      // 在籍
    public const string EmpLeave   = "LEAVE";       // 休職
    public const string EmpRetired = "RETIRED";     // 退職

    public const string GenderMale   = "MALE";
    public const string GenderFemale = "FEMALE";
    public const string GenderOther  = "OTHER";

    /*--- 人事異動の種別 ---*/
    public const string HrHire     = "HIRE";
    public const string HrTransfer = "TRANSFER";
    public const string HrPromote  = "PROMOTE";
    public const string HrDemote   = "DEMOTE";
    public const string HrLeave    = "LEAVE";
    public const string HrReturn   = "RETURN";
    public const string HrRetire   = "RETIRE";
    public const string HrSalary   = "SALARY";

    /*--- 給与 ---*/
    public const string PayEarning   = "EARNING";     // 支給
    public const string PayDeduction = "DEDUCTION";   // 控除

    public const string PayFixed  = "FIXED";          // 社員ごとの固定額
    public const string PayManual = "MANUAL";         // 毎月入力
    public const string PayAuto   = "AUTO";           // 計算で求める

    public const string PayrollDraft = "DRAFT";
    public const string PayrollFixed = "FIXED";

    public const string SlipDraft = "DRAFT";
    public const string SlipFixed = "FIXED";

    /*--- 支給控除項目コード (計算で使う既定の項目) ---*/
    public const string ItemBasic     = "BASIC";      // 基本給
    public const string ItemPosition  = "POSITION";   // 役職手当
    public const string ItemOvertime  = "OVERTIME";   // 時間外手当
    public const string ItemCommute   = "COMMUTE";    // 通勤手当 (非課税)
    public const string ItemHealth    = "HEALTH";     // 健康保険料
    public const string ItemPension   = "PENSION";    // 厚生年金保険料
    public const string ItemEmpIns    = "EMPINS";     // 雇用保険料
    public const string ItemIncomeTax = "INCOMETAX";  // 源泉所得税
    public const string ItemResTax    = "RESTAX";     // 住民税

    /*--- 人員手配 ---*/
    public const string AsgProject = "PROJECT";   // 工事
    public const string AsgLot     = "LOT";       // 製造ロット
    public const string AsgTask    = "TASK";      // 作業依頼

    public const string AsgPlanned   = "PLANNED";
    public const string AsgConfirmed = "CONFIRMED";
    public const string AsgDone      = "DONE";
    public const string AsgCanceled  = "CANCELED";

    /*--- BI (予算・管理会計・分析用データ) ---*/
    /* 予算の状態は工事の実行予算と同じ DRAFT / FIXED を使う (Codes.BudgetDraft / BudgetFixed) */

    /* 費用の性質。限界利益と損益分岐点を出すのに使う */
    public const string CostVariable = "VARIABLE";
    public const string CostFixed    = "FIXED";
    public const string CostNone     = "NONE";

    public const string SnapRunning = "RUNNING";
    public const string SnapSuccess = "SUCCESS";
    public const string SnapFailed  = "FAILED";

    /*--- 期間・年度 ---*/
    public const string PeriodOpen   = "OPEN";
    public const string PeriodClosed = "CLOSED";
    public const string YearOpen     = "OPEN";
    public const string YearClosing  = "CLOSING";
    public const string YearClosed   = "CLOSED";

    /*--- 勘定科目 ---*/
    public const byte TypeAsset     = 1;
    public const byte TypeLiability = 2;
    public const byte TypeEquity    = 3;
    public const byte TypeRevenue   = 4;
    public const byte TypeExpense   = 5;

    public const string StBs = "BS";
    public const string StPl = "PL";

    /*--- システム設定キー ---*/
    public const string CfgCompanyName        = "COMPANY_NAME";
    public const string CfgCurrentFiscalYear  = "CURRENT_FISCAL_YEAR";
    public const string CfgExpenseDeadline    = "EXPENSE_DEADLINE_DAYS";
    public const string CfgTaxRounding        = "TAX_ROUNDING";
    public const string CfgAccCash            = "ACC_CASH";
    public const string CfgAccBank            = "ACC_BANK";
    public const string CfgAccAdvance         = "ACC_ADVANCE";
    public const string CfgAccReceivableOther = "ACC_RECEIVABLE_OTHER";
    public const string CfgAccInputTax        = "ACC_INPUT_TAX";
    public const string CfgAccPayableOther    = "ACC_PAYABLE_OTHER";
    public const string CfgAccIncomeSummary   = "ACC_INCOME_SUMMARY";
    public const string CfgAccRetainedEarn    = "ACC_RETAINED_EARNINGS";

    /// <summary>この金額以上の発注は、承認済みの申請への紐づけを必須にする。</summary>
    public const string CfgOrderRequestRequired = "ORDER_REQUEST_REQUIRED_AMOUNT";

    public const string CfgAccReceivable      = "ACC_RECEIVABLE";
    public const string CfgAccSales           = "ACC_SALES";
    public const string CfgAccOutputTax       = "ACC_OUTPUT_TAX";
    public const string CfgAccBankFee         = "ACC_BANK_FEE";
    public const string CfgAccSuspenseReceipt = "ACC_SUSPENSE_RECEIPT";

    /*--- 期日管理 (手形・でんさい・ファクタリング) ---*/
    public const string CfgAccNoteReceivable  = "ACC_NOTE_RECEIVABLE";
    public const string CfgAccNotePayable     = "ACC_NOTE_PAYABLE";
    public const string CfgAccDensaiReceivable = "ACC_DENSAI_RECEIVABLE";
    public const string CfgAccDensaiPayable   = "ACC_DENSAI_PAYABLE";
    public const string CfgAccNoteDishonored  = "ACC_NOTE_DISHONORED";
    public const string CfgAccNoteSaleLoss    = "ACC_NOTE_SALE_LOSS";

    /// <summary>期日管理で「まもなく期日」として色を付ける日数。</summary>
    public const string CfgNoteAlertDays      = "NOTE_ALERT_DAYS";

    /// <summary>期日予定表で先まで見る月数。</summary>
    public const string CfgDueScheduleMonths  = "DUE_SCHEDULE_MONTHS";

    public const string CfgAccCogs            = "ACC_COGS";
    public const string CfgProductSalesTax    = "PRODUCT_SALES_TAX";
    public const string CfgProductPurchaseTax = "PRODUCT_PURCHASE_TAX";

    /// <summary>目標粗利率(%)。販売見積がこれを下回ると画面で注意を出す。</summary>
    public const string CfgTargetMarginRate   = "SALES_TARGET_MARGIN_RATE";

    /// <summary>有効な業態の CSV。ここに無い業態のメニューは出さない。</summary>
    public const string CfgBusinessTypes      = "BUSINESS_TYPES";

    public const string CfgAccProjectWip      = "ACC_PROJECT_WIP";
    public const string CfgAccProjectSales    = "ACC_PROJECT_SALES";
    public const string CfgAccProjectCogs     = "ACC_PROJECT_COGS";
    public const string CfgAccProjectAdvance  = "ACC_PROJECT_ADVANCE";
    public const string CfgAccLaborTransfer   = "ACC_LABOR_TRANSFER";
    public const string CfgProjectDefaultRate = "PROJECT_DEFAULT_RATE";

    public const string CfgAccMaterial        = "ACC_MATERIAL";
    public const string CfgAccWip             = "ACC_WIP";
    public const string CfgAccSemi            = "ACC_SEMI";
    public const string CfgAccFinished        = "ACC_FINISHED";

    /*--- 給与計算のパラメータ ---*/
    public const string CfgPayHealthRate     = "PAY_HEALTH_RATE";
    public const string CfgPayCareRate       = "PAY_CARE_RATE";
    public const string CfgPayCareAge        = "PAY_CARE_AGE";
    public const string CfgPayPensionRate    = "PAY_PENSION_RATE";
    public const string CfgPayEmpInsRate     = "PAY_EMPLOYMENT_RATE";
    public const string CfgPayOvertimeRate   = "PAY_OVERTIME_RATE";
    public const string CfgPayMonthlyHours   = "PAY_MONTHLY_HOURS";
    public const string CfgPayBasicDeduction = "PAY_BASIC_DEDUCTION";
    public const string CfgPayDependentDed   = "PAY_DEPENDENT_DEDUCTION";
    public const string CfgAccSalary         = "ACC_SALARY";
    public const string CfgAccOfficerSalary  = "ACC_OFFICER_SALARY";
    public const string CfgAccLegalWelfare   = "ACC_LEGAL_WELFARE";
    public const string CfgAccDeposit        = "ACC_DEPOSIT";

    /// <summary>1 人が同じ日に手配される稼働率の上限(%)。超えると画面で注意を出す。</summary>
    public const string CfgAssignMaxRate     = "ASSIGN_MAX_RATE";

    /*--- BI ---*/
    public const string CfgBiTargetServer   = "BI_TARGET_SERVER";
    public const string CfgBiTargetDatabase = "BI_TARGET_DATABASE";
    public const string CfgBiTargetAuth     = "BI_TARGET_AUTH";
    public const string CfgBiTargetUser     = "BI_TARGET_USER";
    public const string CfgBiTargetPassword = "BI_TARGET_PASSWORD";
    public const string CfgBiTargetTables   = "BI_TARGET_TABLES";

    /// <summary>目標限界利益率(%)。管理会計の画面でこれを下回ると注意を出す。</summary>
    public const string CfgBiMarginRate     = "BI_TARGET_MARGIN_RATE";

    public const string DeptCommon = "*";

    /*--- 機能キー (m_feature.FeatureKey) ---*/
    public static class Features
    {
        public const string Dashboard     = "dashboard";
        public const string ExpenseList   = "expense.list";
        public const string ExpenseNew    = "expense.new";
        public const string GeneralList   = "general.list";
        public const string GeneralNew    = "general.new";
        public const string Approval      = "approval";
        public const string AccJournalize = "acc.journalize";
        public const string AccVoucher    = "acc.voucher";
        public const string AccJournal    = "acc.journal";
        public const string AccPayable    = "acc.payable";
        public const string RepTrial      = "rep.trial";
        public const string RepLedger     = "rep.ledger";
        public const string RepStatement  = "rep.statement";
        public const string RepExpense    = "rep.expense";
        public const string Closing       = "closing";
        public const string ProcQuotation = "proc.quotation";
        public const string ProcOrder     = "proc.order";
        public const string ArInvoice     = "ar.invoice";
        public const string ArReceipt     = "ar.receipt";
        public const string ProcEdi       = "proc.edi";
        public const string TaxReturn     = "tax.return";
        public const string SalesProduct  = "sales.product";
        public const string SalesQuote    = "sales.quotation";
        public const string SalesProfit   = "sales.profit";
        public const string ConstProject  = "const.project";
        public const string ConstLabor    = "const.labor";
        public const string ConstProgress = "const.progress";
        public const string ConstCost     = "const.cost";
        public const string MfgLot        = "mfg.lot";
        public const string MfgInventory  = "mfg.inventory";
        public const string MfgProcess    = "mfg.process";
        public const string Board         = "board";
        public const string Task          = "task";
        public const string HrEmployee    = "hr.employee";
        public const string HrPayroll     = "hr.payroll";
        public const string HrWithholding = "hr.withholding";
        public const string HrAssignment  = "hr.assignment";
        public const string BiBudget      = "bi.budget";
        public const string BiVariance    = "bi.variance";
        public const string BiManagement  = "bi.management";
        public const string BiDashboard   = "bi.dashboard";
        public const string BiExport      = "bi.export";
        public const string Master        = "master";
        public const string Audit         = "audit";

        /*--- グループ会社・連結 (親会社だけ) ---*/
        public const string GroupCompany    = "group.company";
        public const string ConsolPackage   = "consol.package";
        public const string ConsolWorksheet = "consol.worksheet";
        public const string ConsolBi        = "consol.bi";
        public const string ConsolTax       = "consol.tax";

        /*--- 分散処理 ---*/
        public const string ClusterMonitor  = "cluster.monitor";

        /*--- 工事 ---*/
        public const string ConstEstimate   = "const.estimate";
        public const string ConstKeishin    = "const.keishin";
        public const string ConstAcceptance = "const.acceptance";

        /*--- 製造 ---*/
        public const string MfgPlan         = "mfg.plan";
        public const string MfgMrp          = "mfg.mrp";
        public const string MfgLoad         = "mfg.load";
        public const string MfgSubcontract  = "mfg.subcontract";

        /*--- 期日管理 ---*/
        public const string FinNote         = "fin.note";
        public const string FinDueSchedule  = "fin.duesched";

        /*--- 明細検索 ---*/
        public const string RepDetail       = "rep.detail";

        /*--- 帳票レイアウト ---*/
        public const string RepLayout       = "rep.layout";

        /*--- EB データ (銀行の入出金明細) ---*/
        public const string ArEbImport      = "ar.ebimport";
        public const string ArEbFormat      = "ar.ebformat";

        /*--- データベースの負荷と使用状況 ---*/
        public const string SysDbLoad       = "sys.dbload";
        public const string SysDbUsage      = "sys.dbusage";

        /*--- 製造小売 (SPA) ---*/
        public const string SpaStore        = "spa.store";
        public const string SpaSalesPlan    = "spa.salesplan";
        public const string SpaSellThrough  = "spa.sellthrough";

        /*--- 導入残高・デモデータ ---*/
        public const string AccOpening      = "acc.opening";
        public const string SysDemoData     = "sys.demodata";
    }

    /*--- 表示名 ---*/
    public static string RequestStatusName(string s) => s switch
    {
        ReqDraft       => "下書き",
        ReqPending     => "承認待ち",
        ReqReturned    => "差戻し",
        ReqRejected    => "却下",
        ReqCanceled    => "取下げ",
        ReqApproved    => "承認済",
        ReqJournalized => "仕訳起票済",
        ReqPaid        => "支払済",
        _              => s,
    };

    public static string PaymentMethodName(string s) => s switch
    {
        PayReimburse => "立替精算",
        PayAdvance   => "仮払精算",
        PayCard      => "法人カード",
        _            => s,
    };

    public static string RoleName(string s) => s switch
    {
        RoleEmployee   => "一般",
        RoleManager    => "部門長",
        RoleAccounting => "経理",
        RoleExecutive  => "役員",
        RoleAdmin      => "システム管理者",
        _              => s,
    };

    public static string JournalTypeName(string s) => s switch
    {
        JnlNormal   => "通常仕訳",
        JnlExpense  => "経費精算",
        JnlPayment  => "支払",
        JnlAdjust   => "決算整理",
        JnlTransfer => "損益振替",
        JnlCarry    => "次期繰越",
        _           => s,
    };

    public static string JournalStatusName(string s) => s switch
    {
        JnlDraft    => "未転記",
        JnlPosted   => "転記済",
        JnlReversed => "取消済",
        _           => s,
    };

    public static string TaskStatusName(string s) => s switch
    {
        TaskWaiting  => "承認待ち",
        TaskApproved => "承認",
        TaskRejected => "却下",
        TaskReturned => "差戻し",
        TaskSkipped  => "スキップ",
        _            => s,
    };

    public static string ActionName(string s) => s switch
    {
        ActSubmit  => "申請",
        ActApprove => "承認",
        ActReject  => "却下",
        ActReturn  => "差戻し",
        ActCancel  => "取下げ",
        ActJournal => "仕訳起票",
        ActPay     => "支払",
        _          => s,
    };

    public static string InvoiceStatusName(string s) => s switch
    {
        InvDraft    => "未発行",
        InvIssued   => "発行済",
        InvPartial  => "一部入金",
        InvPaid     => "入金済",
        InvCanceled => "取消",
        _           => s,
    };

    public static string ReceiptStatusName(string s) => s switch
    {
        RcpDraft     => "未確定",
        RcpConfirmed => "確定",
        RcpCanceled  => "取消",
        _            => s,
    };

    public static string QuotationStatusName(string s) => s switch
    {
        QuoDraft    => "下書き",
        QuoReceived => "入手済",
        QuoAdopted  => "採用",
        QuoRejected => "不採用",
        _           => s,
    };

    public static string ProductTypeName(string s) => s switch
    {
        ProductSingle    => "単品",
        ProductSet       => "セット品",
        ProductProcessed => "加工品",
        _                => s,
    };

    public static string SalesQuoteStatusName(string s) => s switch
    {
        SqDraft     => "作成中",
        SqSubmitted => "提出済",
        SqAccepted  => "受注",
        SqLost      => "失注",
        SqExpired   => "期限切れ",
        SqCanceled  => "取消",
        _           => s,
    };

    public static string BoardCategoryName(string s) => s switch
    {
        BoardNotice => "お知らせ",
        BoardRule   => "規程・通達",
        BoardSystem => "システム連絡",
        BoardEvent  => "行事",
        BoardOther  => "その他",
        _           => s,
    };

    public static string ImportanceName(string s) => s switch
    {
        ImpNormal => "通常",
        ImpHigh   => "重要",
        ImpUrgent => "緊急",
        _         => s,
    };

    public static string BoardStatusName(string s) => s switch
    {
        BoardDraft     => "下書き",
        BoardPublished => "掲載中",
        BoardClosed    => "掲載終了",
        _              => s,
    };

    public static string TargetTypeName(string s) => s switch
    {
        TargetAll  => "全社",
        TargetDept => "部門",
        TargetRole => "ロール",
        TargetUser => "個人",
        _          => s,
    };

    public static string WorkTaskStatusName(string s) => s switch
    {
        WorkNew        => "新規",
        WorkAssigned   => "担当割当",
        WorkInProgress => "対応中",
        WorkReview     => "確認待ち",
        WorkDone       => "完了",
        WorkClosed     => "終了",
        WorkCanceled   => "取消",
        _              => s,
    };

    public static string PriorityName(string s) => s switch
    {
        PrioLow    => "低",
        PrioNormal => "通常",
        PrioHigh   => "高",
        PrioUrgent => "緊急",
        _          => s,
    };

    public static string EmploymentTypeName(string s) => s switch
    {
        EmpRegular  => "正社員",
        EmpContract => "契約社員",
        EmpPart     => "パート・アルバイト",
        EmpOfficer  => "役員",
        _           => s,
    };

    public static string EmployeeStatusName(string s) => s switch
    {
        EmpActive  => "在籍",
        EmpLeave   => "休職",
        EmpRetired => "退職",
        _          => s,
    };

    public static string GenderName(string? s) => s switch
    {
        GenderMale   => "男性",
        GenderFemale => "女性",
        GenderOther  => "その他",
        _            => "",
    };

    public static string HrEventName(string s) => s switch
    {
        HrHire     => "入社",
        HrTransfer => "異動",
        HrPromote  => "昇格",
        HrDemote   => "降格",
        HrLeave    => "休職",
        HrReturn   => "復職",
        HrRetire   => "退職",
        HrSalary   => "給与改定",
        _          => s,
    };

    public static string PayItemTypeName(string s) => s switch
    {
        PayEarning   => "支給",
        PayDeduction => "控除",
        _            => s,
    };

    public static string PayCalcTypeName(string s) => s switch
    {
        PayFixed  => "固定",
        PayManual => "毎月入力",
        PayAuto   => "自動計算",
        _         => s,
    };

    public static string PayrollStatusName(string s) => s switch
    {
        PayrollDraft => "計算中",
        PayrollFixed => "確定",
        _            => s,
    };

    public static string AssignTargetName(string s) => s switch
    {
        AsgProject => "工事",
        AsgLot     => "製造ロット",
        AsgTask    => "作業依頼",
        _          => s,
    };

    public static string AssignStatusName(string s) => s switch
    {
        AsgPlanned   => "予定",
        AsgConfirmed => "確定",
        AsgDone      => "完了",
        AsgCanceled  => "取消",
        _            => s,
    };

    public static string BudgetStatusName(string s) => s switch
    {
        BudgetDraft => "編集中",
        BudgetFixed => "確定",
        _           => s,
    };

    public static string CostBehaviorName(string? s) => s switch
    {
        CostVariable => "変動費",
        CostFixed    => "固定費",
        CostNone     => "",
        _            => "",
    };

    public static string SnapshotStatusName(string s) => s switch
    {
        SnapRunning => "実行中",
        SnapSuccess => "成功",
        SnapFailed  => "失敗",
        _           => s,
    };

    public static string BusinessTypeName(string s) => s switch
    {
        BizRetail        => "物販",
        BizConstruction  => "工事",
        BizManufacturing => "製造",
        _                => s,
    };

    public static string ProjectStatusName(string s) => s switch
    {
        PjPlanned  => "計画",
        PjOrdered  => "受注",
        PjActive   => "施工中",
        PjDone     => "完成",
        PjClosed   => "精算済",
        PjCanceled => "中止",
        _          => s,
    };

    public static string RecognitionName(string s) => s switch
    {
        RecogCompleted  => "工事完成基準",
        RecogPercentage => "工事進行基準",
        _               => s,
    };

    public static string CostCategoryName(string s) => s switch
    {
        CostMaterial => "材料費",
        CostLabor    => "労務費",
        CostSubcon   => "外注費",
        CostMachine  => "機械経費",
        CostExpense  => "経費",
        _            => s,
    };

    /// <summary>積算でも同じ区分を使う。</summary>
    public static string CostTypeName(string s) => CostCategoryName(s);

    public static string BasisTypeName(string s) => s switch
    {
        BasisCost   => "直接原価の比",
        BasisLabor  => "工数の比",
        BasisBudget => "実行予算の比",
        BasisEqual  => "均等",
        _           => s,
    };

    public static string LotStatusName(string s) => s switch
    {
        LotPlanned  => "計画",
        LotReleased => "製造指示済",
        LotWip      => "仕掛",
        LotSemi     => "半製品",
        LotFinished => "製品",
        LotCanceled => "中止",
        _           => s,
    };

    public static string ProcessStatusName(string s) => s switch
    {
        ProcWaiting => "待機",
        ProcRunning => "作業中",
        ProcDone    => "完了",
        ProcSkipped => "省略",
        _           => s,
    };

    public static string StockStateName(string s) => s switch
    {
        StockMaterial => "材料",
        StockWip      => "仕掛品",
        StockSemi     => "半製品",
        StockFinished => "製品",
        _             => s,
    };

    public static string MoveTypeName(string s) => s switch
    {
        MoveIn     => "入庫",
        MoveOut    => "出庫",
        MoveAdjust => "棚卸調整",
        _          => s,
    };

    public static string OrderStatusName(string s) => s switch
    {
        PoDraft    => "未発注",
        PoOrdered  => "発注済",
        PoReceived => "検収済",
        PoCanceled => "取消",
        _          => s,
    };

    public static string PayableStatusName(string s) => s switch
    {
        PayableOpen     => "未払",
        PayablePartial  => "一部支払",
        PayablePaid     => "支払済",
        PayableCanceled => "取消",
        _               => s,
    };

    public static string PlCategoryName(string? s) => s switch
    {
        "SALES" => "売上高",
        "COGS"  => "売上原価",
        "SGA"   => "販売費及び一般管理費",
        "NOI"   => "営業外収益",
        "NOE"   => "営業外費用",
        "EXI"   => "特別利益",
        "EXE"   => "特別損失",
        "TAX"   => "法人税、住民税及び事業税",
        "SUMM"  => "決算振替",
        _       => s ?? "",
    };

    public static string BsCategoryName(string? s) => s switch
    {
        "CA" => "流動資産",
        "FA" => "固定資産",
        "CL" => "流動負債",
        "FL" => "固定負債",
        "NA" => "純資産",
        _    => s ?? "",
    };

    /*================================================================
     * グループ会社・連結
     *==============================================================*/
    public const string ConsolFull   = "FULL";
    public const string ConsolEquity = "EQUITY";
    public const string ConsolNone   = "NONE";

    public static string ConsolScopeName(string s) => s switch
    {
        ConsolFull   => "連結",
        ConsolEquity => "持分法",
        ConsolNone   => "対象外",
        _            => s,
    };

    /*--- 連結パッケージの状態 ---*/
    public const string CnsDraft      = "DRAFT";
    public const string CnsImported   = "IMPORTED";
    public const string CnsEliminated = "ELIMINATED";
    public const string CnsFixed      = "FIXED";

    public static string ConsolStatusName(string s) => s switch
    {
        CnsDraft      => "作成中",
        CnsImported   => "残高取込済",
        CnsEliminated => "消去入力済",
        CnsFixed      => "確定",
        _             => s,
    };

    /*--- 消去仕訳の種類 ---*/
    public const string ElimCapital    = "CAPITAL";
    public const string ElimInterco    = "INTERCO";
    public const string ElimReceivable = "RECEIVABLE";
    public const string ElimUnrealized = "UNREALIZED";
    public const string ElimDividend   = "DIVIDEND";
    public const string ElimOther      = "OTHER";

    public static string ElimTypeName(string s) => s switch
    {
        ElimCapital    => "投資と資本の消去",
        ElimInterco    => "内部取引高の消去",
        ElimReceivable => "内部債権債務の消去",
        ElimUnrealized => "未実現利益の消去",
        ElimDividend   => "受取配当金の消去",
        ElimOther      => "その他",
        _              => s,
    };

    /*--- 内部取引の種類 ---*/
    public const string IcSales      = "SALES";
    public const string IcReceivable = "RECEIVABLE";
    public const string IcDividend   = "DIVIDEND";

    public static string IntercoTypeName(string s) => s switch
    {
        IcSales      => "売上・仕入",
        IcReceivable => "債権・債務",
        IcDividend   => "配当",
        _            => s,
    };

    /*--- 各社残高の取込状況 ---*/
    public const string ImpPending   = "PENDING";
    public const string ImpImporting = "IMPORTING";
    public const string ImpDone      = "DONE";
    public const string ImpFailed    = "FAILED";

    public static string ImportStatusName(string s) => s switch
    {
        ImpPending   => "未取込",
        ImpImporting => "取込中",
        ImpDone      => "取込済",
        ImpFailed    => "失敗",
        _            => s,
    };

    /*--- 連結固有の科目 ---*/
    public const string ConsolGoodwill         = "C110";   // のれん
    public const string ConsolNegativeGoodwill = "C120";   // 負ののれん発生益
    public const string ConsolMinority         = "C210";   // 非支配株主持分
    public const string ConsolGoodwillAmort    = "C310";   // のれん償却額
    public const string ConsolMinorityProfit   = "C320";   // 非支配株主に帰属する当期純利益
    public const string ConsolEquityProfit     = "C330";   // 持分法による投資損益

    /*================================================================
     * 分散処理
     *==============================================================*/
    public const string NodeOnline  = "ONLINE";
    public const string NodeBusy    = "BUSY";
    public const string NodeOffline = "OFFLINE";

    public static string NodeStatusName(string s) => s switch
    {
        NodeOnline  => "待機中",
        NodeBusy    => "処理中",
        NodeOffline => "停止",
        _           => s,
    };

    public const string JobQueued   = "QUEUED";
    public const string JobRunning  = "RUNNING";
    public const string JobDone     = "DONE";
    public const string JobFailed   = "FAILED";
    public const string JobCanceled = "CANCELED";

    public static string JobStatusName(string s) => s switch
    {
        JobQueued   => "待機",
        JobRunning  => "実行中",
        JobDone     => "完了",
        JobFailed   => "失敗あり",
        JobCanceled => "中止",
        _           => s,
    };

    public const string ShardQueued  = "QUEUED";
    public const string ShardRunning = "RUNNING";
    public const string ShardDone    = "DONE";
    public const string ShardFailed  = "FAILED";
    public const string ShardSkipped = "SKIPPED";

    public static string ShardStatusName(string s) => s switch
    {
        ShardQueued  => "待機",
        ShardRunning => "処理中",
        ShardDone    => "完了",
        ShardFailed  => "失敗",
        ShardSkipped => "対象なし",
        _            => s,
    };

    public const string SplitByCompany = "COMPANY";
    public const string SplitByPeriod  = "PERIOD";
    public const string SplitByDept    = "DEPT";
    public const string SplitByTable   = "TABLE";
    public const string SplitByProduct = "PRODUCT";

    public static string SplitByName(string s) => s switch
    {
        SplitByCompany => "会社ごと",
        SplitByPeriod  => "会計期ごと",
        SplitByDept    => "部門ごと",
        SplitByTable   => "テーブルごと",
        SplitByProduct => "品目ごと",
        _              => s,
    };

    /*--- ジョブの種類 ---*/
    public const string JobConsolImport  = "CONSOL_IMPORT";
    public const string JobConsolInterco = "CONSOL_INTERCO";
    public const string JobBiExport      = "BI_EXPORT";
    public const string JobTrialBalance  = "TRIAL_BALANCE";
    public const string JobMrp           = "MRP";
    public const string JobProjectCost   = "PROJECT_COST";

    /*================================================================
     * 工事 : 経営事項審査
     *==============================================================*/
    public const string OrderPrime = "PRIME";   // 元請
    public const string OrderSub   = "SUB";     // 下請

    public static string OrderTypeName(string s) => s switch
    {
        OrderPrime => "元請",
        OrderSub   => "下請",
        _          => s,
    };

    public const string KsnDraft      = "DRAFT";
    public const string KsnCalculated = "CALCULATED";
    public const string KsnSubmitted  = "SUBMITTED";

    public static string KeishinStatusName(string s) => s switch
    {
        KsnDraft      => "作成中",
        KsnCalculated => "試算済",
        KsnSubmitted  => "提出済",
        _             => s,
    };

    /*--- 技術者の区分 ---*/
    public const string GradeL1 = "L1";
    public const string GradeL2 = "L2";
    public const string GradeL3 = "L3";
    public const string GradeL4 = "L4";
    public const string GradeL5 = "L5";
    public const string GradeL6 = "L6";

    public static string EngineerGradeName(string s) => s switch
    {
        GradeL1 => "1級監理受講者",
        GradeL2 => "1級技術者",
        GradeL3 => "監理技術者補佐",
        GradeL4 => "登録基幹技能者",
        GradeL5 => "2級技術者",
        GradeL6 => "その他技術者",
        _       => s,
    };

    /*--- 評点換算表の種類 ---*/
    public const string RuleX1Sales   = "X1_SALES";
    public const string RuleX2Capital = "X2_CAPITAL";
    public const string RuleX2Profit  = "X2_PROFIT";
    public const string RuleYScore    = "Y_SCORE";
    public const string RuleZEngineer = "Z_ENGINEER";
    public const string RuleZSales    = "Z_SALES";
    public const string RuleEngineer  = "ENGINEER";
    public const string RuleWItem     = "W_ITEM";

    /*================================================================
     * 工事 : 積算
     *==============================================================*/
    /* 原価区分 (MATERIAL / LABOR / SUBCON / MACHINE / EXPENSE) は工事の節に定義済み */

    public const string EstDraft    = "DRAFT";
    public const string EstFixed    = "FIXED";
    public const string EstCanceled = "CANCELED";

    public static string EstimateStatusName(string s) => s switch
    {
        EstDraft    => "作成中",
        EstFixed    => "確定",
        EstCanceled => "取消",
        _           => s,
    };

    /*================================================================
     * 発注書・請書
     *==============================================================*/
    public const string SendPrint = "PRINT";
    public const string SendMail  = "MAIL";
    public const string SendEmail = "EMAIL";
    public const string SendFax   = "FAX";
    public const string SendEdi   = "EDI";

    public static string SendMethodName(string s) => s switch
    {
        SendPrint => "印刷して手渡し",
        SendMail  => "郵送",
        SendEmail => "メール",
        SendFax   => "FAX",
        SendEdi   => "EDI",
        _         => s,
    };

    public const string AccWaiting  = "WAITING";
    public const string AccReceived = "RECEIVED";
    public const string AccRejected = "REJECTED";
    public const string AccWaived   = "WAIVED";

    public static string AcceptanceStatusName(string s) => s switch
    {
        AccWaiting  => "未受領",
        AccReceived => "受領済",
        AccRejected => "差戻し",
        AccWaived   => "省略",
        _           => s,
    };

    public const string RecvPaper = "PAPER";
    public const string RecvEmail = "EMAIL";
    public const string RecvFax   = "FAX";
    public const string RecvSeal  = "SEAL";

    public static string ReceiveMethodName(string? s) => s switch
    {
        RecvPaper => "紙",
        RecvEmail => "メール",
        RecvFax   => "FAX",
        RecvSeal  => "押印済PDF",
        _         => s ?? "",
    };

    /*================================================================
     * 製造 : 生産管理
     *==============================================================*/
    public const string PlanDraft  = "DRAFT";
    public const string PlanFixed  = "FIXED";
    public const string PlanClosed = "CLOSED";

    public static string PlanStatusName(string s) => s switch
    {
        PlanDraft  => "作成中",
        PlanFixed  => "確定",
        PlanClosed => "完了",
        _          => s,
    };

    public const string BucketDay   = "DAY";
    public const string BucketWeek  = "WEEK";
    public const string BucketMonth = "MONTH";

    public static string BucketName(string s) => s switch
    {
        BucketDay   => "日次",
        BucketWeek  => "週次",
        BucketMonth => "月次",
        _           => s,
    };

    public const string DemandOrder    = "ORDER";
    public const string DemandForecast = "FORECAST";
    public const string DemandSafety   = "SAFETY";

    public static string DemandTypeName(string s) => s switch
    {
        DemandOrder    => "受注",
        DemandForecast => "見込",
        DemandSafety   => "安全在庫",
        _              => s,
    };

    public const string SourceMake   = "MAKE";
    public const string SourceBuy    = "BUY";
    public const string SourceSubcon = "SUBCON";

    public static string SourceTypeName(string s) => s switch
    {
        SourceMake   => "自社製造",
        SourceBuy    => "購買",
        SourceSubcon => "外注加工",
        _            => s,
    };

    public const string SupplyFree = "FREE";
    public const string SupplyPaid = "PAID";
    public const string SupplyNone = "NONE";

    public static string SupplyTypeName(string s) => s switch
    {
        SupplyFree => "無償支給",
        SupplyPaid => "有償支給",
        SupplyNone => "支給なし",
        _          => s,
    };

    public const string SbcDraft    = "DRAFT";
    public const string SbcOrdered  = "ORDERED";
    public const string SbcSupplied = "SUPPLIED";
    public const string SbcReceived = "RECEIVED";
    public const string SbcClosed   = "CLOSED";
    public const string SbcCanceled = "CANCELED";

    public static string SubcontractStatusName(string s) => s switch
    {
        SbcDraft    => "作成中",
        SbcOrdered  => "発注済",
        SbcSupplied => "支給済",
        SbcReceived => "受入済",
        SbcClosed   => "完了",
        SbcCanceled => "取消",
        _           => s,
    };

    public const string MrpRunning = "RUNNING";
    public const string MrpDone    = "DONE";
    public const string MrpFailed  = "FAILED";

    /*================================================================
     * 期日管理 (手形・電子記録債権・ファクタリング)
     *
     * DB の CHECK 制約 (db/06_notes_schema.sql) と一致させること。
     *==============================================================*/

    /*--- 区分 : 受け取ったものか、振り出したものか ---*/
    public const string NoteReceivable = "RECEIVABLE";
    public const string NotePayable    = "PAYABLE";

    public static string NoteKindName(string s) => s switch
    {
        NoteReceivable => "受取",
        NotePayable    => "支払",
        _              => s,
    };

    /*--- 種類 ---*/
    public const string InstBill      = "BILL";        // 手形
    public const string InstDensai    = "DENSAI";      // 電子記録債権
    public const string InstFactoring = "FACTORING";   // 譲渡した債権
    public const string InstCheck     = "CHECK";       // 小切手

    public static string InstrumentName(string s) => s switch
    {
        InstBill      => "手形",
        InstDensai    => "でんさい",
        InstFactoring => "ファクタリング",
        InstCheck     => "小切手",
        _             => s,
    };

    /*--- 状態 ---*/
    public const string NoteHeld       = "HELD";        // 手元にある / 振出済
    public const string NoteEndorsed   = "ENDORSED";    // 裏書譲渡した
    public const string NoteDiscounted = "DISCOUNTED";  // 割り引いた
    public const string NoteFactored   = "FACTORED";    // 譲渡した
    public const string NoteSettled    = "SETTLED";     // 決済された
    public const string NoteDishonored = "DISHONORED";  // 不渡りになった
    public const string NoteCanceled   = "CANCELED";

    public static string NoteStatusName(string s) => s switch
    {
        NoteHeld       => "保有",
        NoteEndorsed   => "裏書譲渡",
        NoteDiscounted => "割引",
        NoteFactored   => "譲渡",
        NoteSettled    => "決済済",
        NoteDishonored => "不渡",
        NoteCanceled   => "取消",
        _              => s,
    };

    /*--- できごと ---*/
    public const string NoteEvReceive  = "RECEIVE";
    public const string NoteEvIssue    = "ISSUE";
    public const string NoteEvEndorse  = "ENDORSE";
    public const string NoteEvDiscount = "DISCOUNT";
    public const string NoteEvFactor   = "FACTOR";
    public const string NoteEvSettle   = "SETTLE";
    public const string NoteEvDishonor = "DISHONOR";
    public const string NoteEvJump     = "JUMP";

    public static string NoteEventName(string s) => s switch
    {
        NoteEvReceive  => "受取",
        NoteEvIssue    => "振出",
        NoteEvEndorse  => "裏書譲渡",
        NoteEvDiscount => "割引",
        NoteEvFactor   => "債権譲渡",
        NoteEvSettle   => "決済",
        NoteEvDishonor => "不渡",
        NoteEvJump     => "期日延期",
        _              => s,
    };

    /*--- 消し込む相手 ---*/
    public const string NoteTargetInvoice = "INVOICE";
    public const string NoteTargetPayable = "PAYABLE";

    /*--- 取引先の決済条件 ---*/
    public const string SettleTransfer = "TRANSFER";
    public const string SettleBill     = "BILL";
    public const string SettleDensai   = "DENSAI";
    public const string SettleMixed    = "MIXED";

    public static string SettlementTypeName(string? s) => s switch
    {
        SettleTransfer => "振込",
        SettleBill     => "手形",
        SettleDensai   => "でんさい",
        SettleMixed    => "現金・手形併用",
        null or ""     => "",
        _              => s,
    };

    /// <summary>
    /// 期日一覧の「決済手段」の表示名。
    ///
    /// v_due_schedule は、請求と債務には決済条件のコード (TRANSFER)、
    /// 証書には証書の種類のコード (BILL / DENSAI …) を入れている。
    /// どちらで来ても読める名前にする。
    /// </summary>
    public static string DueInstrumentName(string? s) => s switch
    {
        null or ""    => "",
        InstBill      => "手形",
        InstDensai    => "でんさい",
        InstFactoring => "ファクタリング",
        InstCheck     => "小切手",
        SettleTransfer => "振込",
        SettleMixed    => "現金・手形併用",
        _             => s,
    };

    /*--- 期日の向き (資金繰り) ---*/
    public const string DueIn  = "IN";    // 入金
    public const string DueOut = "OUT";   // 支払

    public static string DueDirectionName(string s) => s switch
    {
        DueIn  => "入金",
        DueOut => "支払",
        _      => s,
    };

    /*================================================================
     * 明細検索で探せる伝票の種類
     *==============================================================*/

    public const string SrcJournal = "JOURNAL";
    public const string SrcExpense = "EXPENSE";
    public const string SrcInvoice = "INVOICE";
    public const string SrcOrder   = "ORDER";
    public const string SrcReceipt = "RECEIPT";
    public const string SrcPayment = "PAYMENT";
    public const string SrcNote    = "NOTE";

    public static string DetailSourceName(string s) => s switch
    {
        SrcJournal => "仕訳明細",
        SrcExpense => "経費明細",
        SrcInvoice => "請求明細",
        SrcOrder   => "発注明細",
        SrcReceipt => "入金充当",
        SrcPayment => "支払充当",
        SrcNote    => "手形・債権",
        _          => s,
    };

    /// <summary>明細検索で選べる種類を、画面に出す順で返す。</summary>
    public static IReadOnlyList<(string Value, string Label)> DetailSources { get; } = new[]
    {
        (SrcJournal, "仕訳明細"),
        (SrcExpense, "経費明細"),
        (SrcInvoice, "請求明細"),
        (SrcOrder,   "発注明細"),
        (SrcReceipt, "入金充当"),
        (SrcPayment, "支払充当"),
        (SrcNote,    "手形・債権"),
    };

    /*================================================================
     * 製造小売 (SPA)
     *==============================================================*/

    /*--- 店舗の種類 ---*/
    public const string StoreDirect = "DIRECT";
    public const string StoreFc     = "FC";
    public const string StoreEc     = "EC";
    public const string StoreOutlet = "OUTLET";

    public static string StoreTypeName(string s) => s switch
    {
        StoreDirect => "直営",
        StoreFc     => "フランチャイズ",
        StoreEc     => "ネット",
        StoreOutlet => "アウトレット",
        _           => s,
    };

    public static IReadOnlyList<(string Value, string Label)> StoreTypes { get; } = new[]
    {
        (StoreDirect, "直営"),
        (StoreFc,     "フランチャイズ"),
        (StoreEc,     "ネット"),
        (StoreOutlet, "アウトレット"),
    };

    /*--- 店舗在庫の動き ---*/
    public const string SMoveShip     = "SHIP";      // 本部 → 店舗
    public const string SMoveTransfer = "TRANSFER";  // 店舗 → 店舗
    public const string SMoveSale     = "SALE";      // 店頭で売れた
    public const string SMoveReturn   = "RETURN";    // 店舗 → 本部
    public const string SMoveAdjust   = "ADJUST";    // 棚卸調整

    public static string StoreMoveTypeName(string s) => s switch
    {
        SMoveShip     => "本部出荷",
        SMoveTransfer => "店舗間移動",
        SMoveSale     => "店頭売上",
        SMoveReturn   => "本部返品",
        SMoveAdjust   => "棚卸調整",
        _             => s,
    };

    /*--- 販売計画から生産計画へ渡したことを表す需要区分 ---*/
    public const string DemandSalesPlan = "SALES_PLAN";

    /*--- 製造原価を商品原価へ引き継ぐ方法 ---*/
    public const string CostMethodLatest  = "LATEST";
    public const string CostMethodAverage = "AVERAGE";

    public static string CostMethodName(string s) => s switch
    {
        CostMethodLatest  => "直近ロット",
        CostMethodAverage => "加重平均",
        _                 => s,
    };

    public const string CfgSpaSellThroughWarn = "SPA_SELLTHROUGH_WARN";
    public const string CfgSpaCostMethod      = "SPA_COST_METHOD";
    public const string CfgSpaPlanUseSafety   = "SPA_PLAN_USE_SAFETY";
    public const string CfgSpaStockAccount    = "SPA_STOCK_ACCOUNT";

    /*================================================================
     * 導入残高
     *==============================================================*/

    public const string OpeningDraft = "DRAFT";
    public const string OpeningFixed = "FIXED";

    public static string OpeningStatusName(string s) => s switch
    {
        OpeningDraft => "作成中",
        OpeningFixed => "確定",
        _            => s,
    };

    /*--- 補助明細の種類。画面のタブと検算の単位がこれで揃う ---*/
    public const string OpeningAccount = "ACCOUNT";
    public const string OpeningAr      = "AR";
    public const string OpeningAp      = "AP";
    public const string OpeningStock   = "STOCK";
    public const string OpeningNote    = "NOTE";
    public const string OpeningProject = "PROJECT";
    public const string OpeningLot     = "LOT";

    public static string OpeningSectionName(string s) => s switch
    {
        OpeningAccount => "科目残高",
        OpeningAr      => "売掛金",
        OpeningAp      => "買掛金",
        OpeningStock   => "在庫",
        OpeningNote    => "手形・でんさい",
        OpeningProject => "工事",
        OpeningLot     => "製造ロット",
        _              => s,
    };

    /*--- 手形の向き ---*/
    public const string NoteReceive = "RECEIVE";
    public const string NotePay     = "PAY";

    public static string NoteDirectionName(string s) => s switch
    {
        NoteReceive => "受取",
        NotePay     => "支払",
        _           => s,
    };

    public const string CfgOpeningTolerance = "OPENING_TOLERANCE";
    public const string CfgOpeningStrict    = "OPENING_STRICT";

    /*================================================================
     * デモデータの切替
     *==============================================================*/

    public const string DemoNone         = "NONE";
    public const string DemoStandard     = "STANDARD";
    public const string DemoConstruction = "CONSTRUCTION";

    public static string DemoModeName(string s) => s switch
    {
        DemoNone         => "データ無し (本番開始)",
        DemoStandard     => "総合デモ",
        DemoConstruction => "建設業 (業種別)",
        _                => s,
    };

    public const string DemoActionClear = "CLEAR";
    public const string DemoActionApply = "APPLY";

    public const string CfgDemoMode         = "DEMO_MODE";
    public const string CfgDemoConstType    = "DEMO_CONST_TYPE";
    public const string CfgDemoClearKeyword = "DEMO_CLEAR_KEYWORD";
}
