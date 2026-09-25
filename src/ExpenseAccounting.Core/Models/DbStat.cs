namespace ExpenseAccounting.Core.Models;

/*--------------------------------------------------------------------
 * テーブルと機能の対応
 *
 * 画面には<b>機能名</b>で出す。テーブル名だけを並べても、
 * どの業務が重いのかが読み取れないため。
 *
 * ここに持つ理由は BiMetricCatalog / ReportCatalog と同じで、
 * 対応はスキーマと一対一に結びついており、
 * データベースに置くとスキーマを変えたときに直し忘れるから。
 * テストが「データベースの全テーブルがこの表に載っていること」を見張る。
 *------------------------------------------------------------------*/

/// <summary>テーブル 1 つと、それを使う機能の対応。</summary>
public sealed class TableInfo
{
    public TableInfo(string table, string featureKey, string role)
    {
        Table = table;
        FeatureKey = featureKey;
        Role = role;
    }

    /// <summary>テーブル名 (<c>t_journal</c> など)。</summary>
    public string Table { get; }

    /// <summary>
    /// 使う機能。<c>m_feature.FeatureKey</c> か、
    /// どの機能のものとも言い切れないものに付ける共通キー (<c>common.*</c>)。
    /// </summary>
    public string FeatureKey { get; }

    /// <summary>その機能の中で、このテーブルが持っているもの。</summary>
    public string Role { get; }
}

/// <summary>
/// 機能に結びつけられないテーブルのための、共通の区分。
/// どの画面にも出てこないので <c>m_feature</c> には入れていない。
/// </summary>
public sealed class CommonGroup
{
    public CommonGroup(string key, string name, string category)
    {
        Key = key;
        Name = name;
        Category = category;
    }

    public string Key { get; }
    public string Name { get; }
    public string Category { get; }
}

public static class TableCatalog
{
    public const string CommonMaster = "common.master";
    public const string CommonSystem = "common.system";
    public const string CommonEvidence = "common.evidence";

    public static readonly CommonGroup[] CommonGroups =
    {
        new(CommonMaster,   "共通マスタ",   "管理"),
        new(CommonSystem,   "システム共通", "システム"),
        new(CommonEvidence, "証憑",         "申請"),
    };

    /// <summary>
    /// テーブルの全量。データベースの全テーブルと一致していること
    /// (<c>DbStatTests</c> が実データベースに対して確かめる)。
    /// </summary>
    public static readonly TableInfo[] Tables =
    {
        /*--- 共通マスタ ---*/
        new("m_system_config",        CommonMaster,   "システム設定"),
        new("m_department",           CommonMaster,   "部門"),
        new("m_user",                 CommonMaster,   "利用者"),
        new("m_fiscal_year",          CommonMaster,   "会計年度"),
        new("m_fiscal_period",        CommonMaster,   "会計期間 (月次)"),
        new("m_account",              CommonMaster,   "勘定科目"),
        new("m_partner",              CommonMaster,   "取引先"),
        new("m_tax_class",            CommonMaster,   "税区分"),
        new("m_invoice_transition",   CommonMaster,   "インボイス経過措置の控除割合"),
        new("m_expense_category",     CommonMaster,   "経費費目"),
        new("m_approval_rule",        CommonMaster,   "承認ルート"),
        new("m_feature",              CommonMaster,   "機能 (メニューの単位)"),
        new("m_user_feature",         CommonMaster,   "利用者ごとの機能表示"),
        new("m_request_type",         CommonMaster,   "申請種別"),
        new("m_request_field",        CommonMaster,   "申請種別ごとの入力項目"),

        /*--- システム共通 ---*/
        new("t_number_sequence",      CommonSystem,   "伝票番号の採番"),
        new("t_db_snapshot",          "sys.dbusage",  "使用状況の記録"),
        new("t_db_snapshot_table",    "sys.dbusage",  "記録したテーブルごとの値"),

        /*--- 証憑 ---*/
        new("t_evidence",             CommonEvidence, "証憑の登録とハッシュ"),

        /*--- 経費精算 ---*/
        new("t_expense_request",      "expense.list", "経費申請"),
        new("t_expense_line",         "expense.list", "経費申請の明細"),

        /*--- 申請 (稟議など) ---*/
        new("t_general_request",      "general.list", "汎用申請"),
        new("t_general_request_value","general.list", "汎用申請の入力値"),

        /*--- 承認 ---*/
        new("t_approval_task",        "approval",     "承認待ち (経費)"),
        new("t_approval_history",     "approval",     "承認の履歴 (経費)"),
        new("t_general_approval_task","approval",     "承認待ち (汎用申請)"),
        new("t_general_approval_history", "approval", "承認の履歴 (汎用申請)"),

        /*--- 作業依頼 ---*/
        new("t_task",                 "task",         "作業依頼"),
        new("t_task_comment",         "task",         "対応履歴"),
        new("t_task_watcher",         "task",         "ウォッチャー"),

        /*--- 掲示板 ---*/
        new("t_bulletin",             "board",        "掲示"),
        new("t_bulletin_target",      "board",        "掲示の宛先"),
        new("t_bulletin_read",        "board",        "既読"),

        /*--- 購買 ---*/
        new("t_quotation",            "proc.quotation", "相見積"),
        new("t_quotation_line",       "proc.quotation", "相見積の明細"),
        new("t_purchase_order",       "proc.order",   "発注"),
        new("t_purchase_order_line",  "proc.order",   "発注の明細"),
        new("t_fax_log",              "proc.order",   "FAX 送信の記録"),
        new("m_edi_interface",        "proc.edi",     "EDI のインターフェース定義"),
        new("m_edi_field",            "proc.edi",     "EDI のファイルレイアウト"),
        new("t_edi_job_log",          "proc.edi",     "EDI ジョブの実行記録"),
        new("t_edi_file_log",         "proc.edi",     "EDI ファイルの取込記録"),
        new("t_edi_error",            "proc.edi",     "EDI 明細のエラー"),
        new("t_edi_notification",     "proc.edi",     "EDI 失敗の通知"),

        /*--- 販売 ---*/
        new("m_product",              "sales.product", "商品"),
        new("m_product_supplier",     "sales.product", "商品の仕入先"),
        new("m_product_component",    "sales.product", "セット品・加工品の構成"),
        new("t_sales_quotation",      "sales.quotation", "販売見積"),
        new("t_sales_quotation_line", "sales.quotation", "販売見積の明細"),
        new("t_invoice",              "ar.invoice",   "請求書"),
        new("t_invoice_line",         "ar.invoice",   "請求の明細"),
        new("t_receipt",              "ar.receipt",   "入金"),
        new("t_receipt_detail",       "ar.receipt",   "入金の消込明細"),
        new("m_partner_account",      "ar.ebimport",  "取引先の振込依頼人名・口座"),
        new("t_eb_import",            "ar.ebimport",  "EB 取込 1 回ぶん"),
        new("t_eb_line",              "ar.ebimport",  "EB 明細と突合の結果"),
        new("m_eb_format",            "ar.ebformat",  "EB の取込形式"),
        new("m_eb_field",             "ar.ebformat",  "EB 項目の割り付け"),

        /*--- 会計 ---*/
        new("t_journal",              "acc.journal",  "仕訳"),
        new("t_journal_line",         "acc.journal",  "仕訳の明細"),
        new("t_payable",              "acc.payable",  "債務 (未払金)"),
        new("t_payment",              "acc.payable",  "支払"),
        new("t_payment_detail",       "acc.payable",  "支払の消込明細"),
        new("t_note",                 "fin.note",     "手形・でんさい・ファクタリングの証書"),
        new("t_note_event",           "fin.note",     "証書に起きたこと"),
        new("t_note_application",     "fin.note",     "証書と請求書 / 債務の消し込み"),
        new("t_opening_balance",      "closing",      "期首残高"),
        new("t_audit_log",            "audit",        "操作の記録"),

        /*--- 税務 ---*/
        new("m_tax_adjust_item",      "tax.return",   "別表四の加算・減算項目"),
        new("t_tax_adjustment",       "tax.return",   "別表四の加算・減算額"),
        new("t_tax_return",           "tax.return",   "申告書"),
        new("t_tax_return_line",      "tax.return",   "申告書の明細"),

        /*--- 工事 ---*/
        new("m_project",              "const.project", "工事"),
        new("m_project_jv",           "const.project", "JV の構成員"),
        new("t_project_budget",       "const.project", "実行予算 (版)"),
        new("t_project_budget_line",  "const.project", "実行予算の明細"),
        new("t_project_labor",        "const.labor",  "工数"),
        new("t_project_progress",     "const.progress", "出来高査定"),
        new("t_project_revenue",      "const.progress", "工事進行基準の収益計上"),
        new("m_allocation_rule",      "const.cost",   "配賦基準"),
        new("t_allocation",           "const.cost",   "配賦の実行"),
        new("t_allocation_line",      "const.cost",   "配賦の明細"),
        new("m_cost_item",            "const.estimate", "積算科目"),
        new("m_unit_price",           "const.estimate", "単価"),
        new("m_composite_price",      "const.estimate", "複合単価 (歩掛)"),
        new("m_composite_line",       "const.estimate", "複合単価の構成"),
        new("t_estimate",             "const.estimate", "積算書"),
        new("t_estimate_line",        "const.estimate", "積算の明細"),
        new("m_construction_type",    "const.keishin", "建設業の許可業種"),
        new("m_engineer",             "const.keishin", "技術職員名簿"),
        new("m_keishin_score_rule",   "const.keishin", "評点の換算表"),
        new("t_keishin",              "const.keishin", "経審の申請"),
        new("t_keishin_work",         "const.keishin", "業種別・年度別の完成工事高"),
        new("t_keishin_engineer",     "const.keishin", "技術職員の区分別人数"),
        new("t_order_acceptance",     "const.acceptance", "発注書・請書の受領状況"),

        /*--- 製造 ---*/
        new("m_process",              "mfg.process",  "工程"),
        new("m_product_process",      "mfg.process",  "製品ごとの標準工順"),
        new("t_lot",                  "mfg.lot",      "製造ロット"),
        new("t_lot_process",          "mfg.lot",      "ロットの工程実績"),
        new("t_lot_material",         "mfg.lot",      "ロットへの材料投入"),
        new("t_inventory",            "mfg.inventory", "在庫"),
        new("t_inventory_move",       "mfg.inventory", "入出庫"),
        new("t_production_plan",      "mfg.plan",     "生産計画"),
        new("t_production_plan_line", "mfg.plan",     "生産計画の明細"),
        new("t_mrp_run",              "mfg.mrp",      "所要量計算の実行"),
        new("t_mrp_result",           "mfg.mrp",      "所要量計算の結果"),
        new("m_workcenter",           "mfg.load",     "作業区 (設備・ライン)"),
        new("t_workcenter_load",      "mfg.load",     "作業区の負荷 (山積み)"),
        new("t_subcontract_order",    "mfg.subcontract", "外注加工の委託"),
        new("t_subcontract_line",     "mfg.subcontract", "外注加工の支給明細"),

        /*--- 人事 ---*/
        new("m_position",             "hr.employee",  "役職"),
        new("m_employee",             "hr.employee",  "社員"),
        new("t_employee_history",     "hr.employee",  "人事異動の履歴"),
        new("m_pay_item",             "hr.payroll",   "支給控除項目"),
        new("m_employee_pay",         "hr.payroll",   "社員ごとの固定支給控除"),
        new("m_insurance_grade",      "hr.payroll",   "標準報酬月額の等級"),
        new("t_payroll",              "hr.payroll",   "給与計算 (年月)"),
        new("t_payroll_detail",       "hr.payroll",   "社員ごとの計算結果"),
        new("t_payroll_line",         "hr.payroll",   "支給控除の明細"),
        new("t_withholding_slip",     "hr.withholding", "源泉徴収票"),
        new("t_assignment",           "hr.assignment", "人員手配"),

        /*--- BI・帳票 ---*/
        new("t_budget",               "bi.budget",    "予算"),
        new("t_budget_line",          "bi.budget",    "予算の明細"),
        new("t_bi_snapshot",          "bi.export",    "分析用データのコピー"),
        new("t_bi_snapshot_table",    "bi.export",    "コピーしたテーブルごとの記録"),
        new("m_bi_layout",            "bi.dashboard", "BI 画面の表示設定"),
        new("m_bi_layout_card",       "bi.dashboard", "BI 画面のカード"),
        new("m_report_layout",        "rep.layout",   "帳票レイアウト"),
        new("m_report_layout_column", "rep.layout",   "帳票の列"),

        /*--- グループ・連結 ---*/
        new("m_consol_account",       "consol.package", "連結の勘定科目"),
        new("m_consol_mapping",       "consol.package", "各社科目 → 連結科目の対応"),
        new("t_consolidation",        "consol.package", "連結決算 1 回ぶん"),
        new("t_consol_company",       "consol.package", "連結の対象会社"),
        new("t_consol_balance",       "consol.package", "取り込んだ各社の残高"),
        new("t_consol_elimination",   "consol.worksheet", "消去仕訳"),
        new("t_consol_elim_line",     "consol.worksheet", "消去仕訳の明細"),
        new("t_consol_interco",       "consol.package", "内部取引の照合"),

        /*--- 製造小売 (SPA) ---*/
        new("m_store",                "spa.store",      "店舗"),
        new("t_store_stock",          "spa.store",      "店舗ごとの在庫と投入数・販売数"),
        new("t_store_move",           "spa.store",      "店舗在庫の動き (出荷・移動・売上・返品・調整)"),
        new("t_sales_plan",           "spa.salesplan",  "販売計画"),
        new("t_sales_plan_line",      "spa.salesplan",  "販売計画の明細 (店舗 × 商品 × 月)"),
        new("t_product_cost",         "spa.sellthrough","製造ロット原価を商品原価へ引き継いだ記録"),

        /*--- 導入残高 ---*/
        new("t_opening_batch",        "acc.opening",    "導入残高の登録 1 回ぶん"),
        new("t_opening_account",      "acc.opening",    "科目 × 部門の残高"),
        new("t_opening_ar",           "acc.opening",    "売掛金の取引先別明細"),
        new("t_opening_ap",           "acc.opening",    "買掛金の取引先別明細"),
        new("t_opening_stock",        "acc.opening",    "在庫の品目別明細"),
        new("t_opening_note",         "acc.opening",    "手形・でんさいの証書別明細"),
        new("t_opening_project",      "acc.opening",    "進行中の工事"),
        new("t_opening_lot",          "acc.opening",    "仕掛の製造ロット"),

        /*--- デモデータ ---*/
        new("t_demo_history",         "sys.demodata",   "デモデータを切り替えた記録"),
    };

    private static readonly Dictionary<string, TableInfo> ByTable =
        Tables.ToDictionary(t => t.Table, StringComparer.OrdinalIgnoreCase);

    private static readonly Dictionary<string, CommonGroup> ByCommon =
        CommonGroups.ToDictionary(g => g.Key, StringComparer.Ordinal);

    public static TableInfo? Find(string table) =>
        ByTable.TryGetValue(table, out var info) ? info : null;

    public static CommonGroup? FindCommon(string key) =>
        ByCommon.TryGetValue(key, out var g) ? g : null;

    /// <summary><c>m_feature</c> に載せない共通のキーかどうか。</summary>
    public static bool IsCommon(string featureKey) => ByCommon.ContainsKey(featureKey);
}

/*--------------------------------------------------------------------
 * 負荷の状況
 *------------------------------------------------------------------*/

/// <summary>テーブル 1 つの、いまの状態。</summary>
public sealed class TableLoad
{
    public string TableName { get; set; } = "";

    /*--- 機能 (画面に出すのはこちら) ---*/
    public string FeatureKey { get; set; } = "";
    public string FeatureName { get; set; } = "";
    public string CategoryName { get; set; } = "";
    public string Role { get; set; } = "";

    /*--- 大きさ ---*/
    public long RowCount { get; set; }
    public long DataKb { get; set; }
    public long IndexKb { get; set; }
    public long TotalKb { get; set; }

    /*--- 読み書き。データベースが開いてからの回数 ---*/
    public long Reads { get; set; }
    public long Writes { get; set; }
    public DateTime? LastAccessAt { get; set; }

    /*--- 索引 ---*/
    public int IndexCount { get; set; }
    public decimal? MaxFragmentPercent { get; set; }

    /*--- 前の記録との差 (記録がある場合だけ) ---*/
    public long? RowDelta { get; set; }
    public long? KbDelta { get; set; }

    /// <summary>1 行あたりの平均バイト数。行が無ければ 0。</summary>
    public long BytesPerRow => RowCount > 0 ? TotalKb * 1024 / RowCount : 0;

    /// <summary>読み書きの合計。並べ替えの軸に使う。</summary>
    public long Access => Reads + Writes;
}

/// <summary>機能ごとにまとめた負荷。</summary>
public sealed class FeatureLoad
{
    public string FeatureKey { get; set; } = "";
    public string FeatureName { get; set; } = "";
    public string CategoryName { get; set; } = "";
    public int TableCount { get; set; }
    public long RowCount { get; set; }
    public long TotalKb { get; set; }
    public long Reads { get; set; }
    public long Writes { get; set; }
    public long Access => Reads + Writes;
}

/// <summary>いま見えている負荷の全体。</summary>
public sealed class DbLoadResult
{
    public string DatabaseName { get; set; } = "";
    public List<TableLoad> Tables { get; set; } = new();
    public List<FeatureLoad> Features { get; set; } = new();

    /// <summary>読み書きの回数がいつから積み上がっているか。</summary>
    public DateTime? StatsSinceAt { get; set; }

    /// <summary>読み書きの回数を読めたか。権限が足りなければ false。</summary>
    public bool StatsAvailable { get; set; }

    /// <summary>読めなかったときの理由。画面にそのまま出す。</summary>
    public string? StatsNote { get; set; }

    /// <summary>AUTO_CLOSE が有効か。有効だと読み書きの回数がすぐ消える。</summary>
    public bool AutoClose { get; set; }

    /// <summary>断片化を調べたか (調べると少し時間がかかるため任意)。</summary>
    public bool FragmentChecked { get; set; }

    public int TableCount => Tables.Count;
    public long TotalRows => Tables.Sum(t => t.RowCount);
    public long TotalKb => Tables.Sum(t => t.TotalKb);
    public long TotalReads => Tables.Sum(t => t.Reads);
    public long TotalWrites => Tables.Sum(t => t.Writes);
}

/*--------------------------------------------------------------------
 * 使用状況の記録
 *------------------------------------------------------------------*/

public static class DbStatCodes
{
    public const string TakenManual = "MANUAL";
    public const string TakenAuto = "AUTO";

    public static string TakenByName(string value) =>
        value == TakenAuto ? "自動" : "手動";
}

/// <summary>
/// 大きさの書き方。
///
/// 「524288 KB」と出しても大きさが掴めないので、桁に応じて単位を変える。
/// ブラウザ版も同じ規則にしてあり、テストで突き合わせている
/// (同じ数字が 2 つの版で違って見えると、どちらが正しいのか分からなくなる)。
/// </summary>
public static class SizeText
{
    public static string Of(long kb)
    {
        if (kb <= 0) return "0 KB";
        if (kb < 1024) return $"{kb:N0} KB";
        if (kb < 1024 * 1024) return $"{kb / 1024m:0.0} MB";
        return $"{kb / 1024m / 1024m:0.00} GB";
    }

    /// <summary>増減を符号つきで。減ったものは会計の慣行に合わせて △ で出す。</summary>
    public static string Delta(long kb) =>
        kb == 0 ? "±0" : (kb > 0 ? "+" : "△") + Of(Math.Abs(kb));
}

/// <summary>使用状況の記録 1 回ぶん。</summary>
public sealed class DbSnapshot
{
    public int SnapshotId { get; set; }
    public string SnapshotNo { get; set; } = "";
    public DateTime TakenAt { get; set; }
    public string DatabaseName { get; set; } = "";
    public string TakenBy { get; set; } = DbStatCodes.TakenManual;

    public long DataSizeKb { get; set; }
    public long DataUsedKb { get; set; }
    public long LogSizeKb { get; set; }
    public long LogUsedKb { get; set; }
    public int DataFileCount { get; set; }

    public int TableCount { get; set; }
    public long TotalRows { get; set; }
    public long TotalKb { get; set; }

    public long TotalReads { get; set; }
    public long TotalWrites { get; set; }
    public DateTime? StatsSinceAt { get; set; }
    public bool StatsAvailable { get; set; }

    public string? Note { get; set; }
    public int? TakenByUserId { get; set; }
    public string? TakenByUserName { get; set; }

    public List<DbSnapshotTable> Tables { get; set; } = new();

    public string TakenByName => DbStatCodes.TakenByName(TakenBy);

    /// <summary>ファイルの大きさの合計 (データ + ログ)。</summary>
    public long FileSizeKb => DataSizeKb + LogSizeKb;

    /// <summary>データファイルの空き。確保済みのうち使っていないぶん。</summary>
    public long DataFreeKb => Math.Max(0, DataSizeKb - DataUsedKb);

    public decimal DataUsedPercent =>
        DataSizeKb > 0 ? Math.Round(DataUsedKb * 100m / DataSizeKb, 1) : 0m;

    public decimal LogUsedPercent =>
        LogSizeKb > 0 ? Math.Round(LogUsedKb * 100m / LogSizeKb, 1) : 0m;
}

/// <summary>記録した時点の、テーブル 1 つの値。</summary>
public sealed class DbSnapshotTable
{
    public int SnapshotId { get; set; }
    public string TableName { get; set; } = "";
    public long RowCount { get; set; }
    public long DataKb { get; set; }
    public long IndexKb { get; set; }
    public long TotalKb { get; set; }
    public long Reads { get; set; }
    public long Writes { get; set; }
    public DateTime? LastAccessAt { get; set; }
}

/// <summary>2 つの記録を比べた結果 (テーブル 1 つぶん)。</summary>
public sealed class DbGrowthRow
{
    public string TableName { get; set; } = "";
    public string FeatureName { get; set; } = "";
    public string CategoryName { get; set; } = "";
    public string Role { get; set; } = "";

    public long FromRows { get; set; }
    public long ToRows { get; set; }
    public long FromKb { get; set; }
    public long ToKb { get; set; }

    /// <summary>期間中の読み書き。途中で 0 に戻っていたら後の値をそのまま使う。</summary>
    public long Reads { get; set; }
    public long Writes { get; set; }

    /// <summary>読み書きの回数が期間の途中で 0 に戻ったか。</summary>
    public bool CounterReset { get; set; }

    public long RowDelta => ToRows - FromRows;
    public long KbDelta => ToKb - FromKb;

    public decimal RowPercent =>
        FromRows > 0 ? Math.Round(RowDelta * 100m / FromRows, 1) : (ToRows > 0 ? 100m : 0m);
}

/// <summary>2 つの記録を比べた結果。</summary>
public sealed class DbGrowthResult
{
    public DbSnapshot From { get; set; } = new();
    public DbSnapshot To { get; set; } = new();
    public List<DbGrowthRow> Rows { get; set; } = new();

    /// <summary>期間の日数。同じ日なら 0。</summary>
    public int Days => Math.Max(0, (To.TakenAt.Date - From.TakenAt.Date).Days);

    public long RowDelta => To.TotalRows - From.TotalRows;
    public long KbDelta => To.TotalKb - From.TotalKb;

    /// <summary>1 日あたりの増え方 (KB)。期間が 0 日なら null。</summary>
    public decimal? KbPerDay => Days > 0 ? Math.Round(KbDelta / (decimal)Days, 1) : null;

    /// <summary>
    /// いまの増え方が続いたとき、データファイルの空きを使い切るまでの日数。
    /// 増えていない (または減っている) ときは null。
    /// </summary>
    public int? DaysUntilFull
    {
        get
        {
            var perDay = KbPerDay;
            if (perDay is null || perDay <= 0) return null;
            return (int)Math.Floor(To.DataFreeKb / perDay.Value);
        }
    }
}
