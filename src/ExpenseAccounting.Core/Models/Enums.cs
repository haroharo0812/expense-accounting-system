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
        CostExpense  => "経費",
        _            => s,
    };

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
}
