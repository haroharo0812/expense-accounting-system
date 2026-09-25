namespace ExpenseAccounting.Core.Models;

/*====================================================================
 * 「選べるもの」の一覧
 *
 * BI 画面に出せる指標と、帳票が持つ列の定義。
 * データベースではなくプログラムが持つ。理由は 2 つ。
 *
 *   ・指標や列は、集計する処理と一対一で結びついている。
 *     片方だけデータベースで増やしても、出すものが無い。
 *   ・こちらに持っておけば、列が増えても設定表を作り直さずに済む。
 *     利用者が変えた分だけが m_bi_layout / m_report_layout に入る。
 *
 * ブラウザ版の bi-catalog.js / report-catalog.js と同じ内容にすること。
 * 食い違うと、片方で作った設定がもう片方で行方不明になる。
 *==================================================================*/

/// <summary>BI 画面に出せる指標。</summary>
public static class BiMetricCatalog
{
    public const string MonthlyRevenueExpense = "TREND_RE";
    public const string MonthlyProfit = "TREND_PROFIT";
    public const string MonthlyRevenueCumulative = "TREND_CUM";
    public const string BudgetAchievement = "TREND_RATE";
    public const string DeptRevenue = "DEPT_REVENUE";
    public const string DeptProfit = "DEPT_PROFIT";
    public const string DeptMarginRate = "DEPT_MARGIN";
    public const string ExpenseBreakdown = "EXPENSE_BREAKDOWN";

    public static readonly BiMetric[] All =
    {
        new()
        {
            Key = MonthlyRevenueExpense,
            Name = "月次の収益と費用",
            Description = "月ごとの収益・費用と、収益の予算を並べます。",
            AllowedKinds = new[] { ChartKinds.Bar, ChartKinds.Line, ChartKinds.Table },
            DefaultKind = ChartKinds.Bar,
        },
        new()
        {
            Key = MonthlyProfit,
            Name = "月次の利益の推移",
            Description = "月ごとの利益を、実績と予算で並べます。",
            AllowedKinds = new[] { ChartKinds.Line, ChartKinds.Bar, ChartKinds.Table },
            DefaultKind = ChartKinds.Line,
        },
        new()
        {
            Key = MonthlyRevenueCumulative,
            Name = "売上高の累計",
            Description = "期首からの売上高の積み上がりを、実績と予算で見ます。",
            AllowedKinds = new[] { ChartKinds.Line, ChartKinds.Bar, ChartKinds.Table },
            DefaultKind = ChartKinds.Line,
        },
        new()
        {
            Key = BudgetAchievement,
            Name = "月次の予算達成率",
            Description = "月ごとの売上高が、その月の予算の何 % かを見ます。",
            AllowedKinds = new[] { ChartKinds.Bar, ChartKinds.Line, ChartKinds.Table },
            DefaultKind = ChartKinds.Bar,
        },
        new()
        {
            Key = DeptRevenue,
            Name = "部門別の売上高",
            Description = "部門ごとの売上高を比べます。",
            AllowedKinds = new[] { ChartKinds.HorizontalBar, ChartKinds.Bar, ChartKinds.Pie, ChartKinds.Table },
            DefaultKind = ChartKinds.HorizontalBar,
            SupportsTopN = true,
            SupportsSort = true,
        },
        new()
        {
            Key = DeptProfit,
            Name = "部門別の営業利益",
            Description = "部門ごとの営業利益を比べます。赤字の部門も分かります。",
            AllowedKinds = new[] { ChartKinds.HorizontalBar, ChartKinds.Bar, ChartKinds.Table },
            DefaultKind = ChartKinds.HorizontalBar,
            SupportsTopN = true,
            SupportsSort = true,
        },
        new()
        {
            Key = DeptMarginRate,
            Name = "部門別の限界利益率",
            Description = "売上高に対する限界利益の割合を、部門ごとに比べます。",
            AllowedKinds = new[] { ChartKinds.HorizontalBar, ChartKinds.Bar, ChartKinds.Table },
            DefaultKind = ChartKinds.HorizontalBar,
            SupportsTopN = true,
            SupportsSort = true,
        },
        new()
        {
            Key = ExpenseBreakdown,
            Name = "費用の内訳",
            Description = "費用を勘定科目ごとに分けて、大きいものを見ます。",
            AllowedKinds = new[] { ChartKinds.Pie, ChartKinds.HorizontalBar, ChartKinds.Table },
            DefaultKind = ChartKinds.Pie,
            SupportsTopN = true,
            SupportsSort = true,
        },
    };

    public static BiMetric? Find(string key) => All.FirstOrDefault(m => m.Key == key);

    public static string NameOf(string key) => Find(key)?.Name ?? key;

    /// <summary>何も設定が無いときに出す並び。今までの画面と同じ 4 枚。</summary>
    public static List<BiLayoutCard> DefaultCards()
    {
        var cards = new List<BiLayoutCard>();
        var no = 0;

        void Add(string metric, string kind, int span, int topN = 0, string sort = SortModes.None)
        {
            no++;
            cards.Add(new BiLayoutCard
            {
                CardNo = no,
                MetricKey = metric,
                ChartKind = kind,
                ColumnSpan = span,
                TopN = topN,
                SortMode = sort,
                DisplayOrder = no * 10,
                IsVisible = true,
                /* 横棒と円は 1 本ずつ数字を添えたほうが読みやすい。
                   縦棒・折れ線は本数が多く、書くと重なるので添えない */
                ShowValue = kind is ChartKinds.HorizontalBar or ChartKinds.Pie,
            });
        }

        Add(MonthlyRevenueExpense, ChartKinds.Bar, 1);
        Add(ExpenseBreakdown, ChartKinds.Pie, 1, topN: 8, sort: SortModes.Desc);
        Add(MonthlyProfit, ChartKinds.Line, 1);
        Add(DeptRevenue, ChartKinds.HorizontalBar, 1, sort: SortModes.Desc);

        /* ここから下は既定では隠しておく。設定画面で出せることが分かるよう、
           行そのものは作っておく。 */
        Add(MonthlyRevenueCumulative, ChartKinds.Line, 1);
        Add(BudgetAchievement, ChartKinds.Bar, 1);
        Add(DeptProfit, ChartKinds.HorizontalBar, 1, sort: SortModes.Desc);
        Add(DeptMarginRate, ChartKinds.HorizontalBar, 1, sort: SortModes.Desc);

        foreach (var c in cards.Skip(4)) c.IsVisible = false;
        return cards;
    }
}

/*--------------------------------------------------------------------
 * 帳票
 *------------------------------------------------------------------*/

/// <summary>帳票の列 1 つぶんの既定値。</summary>
public sealed class ReportColumnDef
{
    public string Key { get; init; } = "";
    public string Caption { get; init; } = "";
    public decimal WidthMm { get; init; } = 25m;
    public string Align { get; init; } = ColumnAligns.Left;
    public string ValueFormat { get; init; } = ValueFormats.Text;
    public bool IsTotal { get; init; }

    /// <summary>既定で隠しておく列。出したければ設定画面で出せる。</summary>
    public bool HiddenByDefault { get; init; }
}

/// <summary>帳票 1 種類の定義。</summary>
public sealed class ReportDef
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public string Category { get; init; } = "";
    public string Description { get; init; } = "";
    public string DefaultOrientation { get; init; } = "PORTRAIT";
    public ReportColumnDef[] Columns { get; init; } = Array.Empty<ReportColumnDef>();
}

/// <summary>
/// 帳票の一覧。Key は画面が出力するときに渡すもので、
/// 列の Key は画面の DataGridView の列名と同じにしてある
/// (同じ名前で突き合わせて値を取り出すため)。
/// </summary>
public static class ReportCatalog
{
    private static ReportColumnDef Text(string key, string caption, decimal w, bool hidden = false) =>
        new() { Key = key, Caption = caption, WidthMm = w, Align = ColumnAligns.Left, ValueFormat = ValueFormats.Text, HiddenByDefault = hidden };

    private static ReportColumnDef Date(string key, string caption, decimal w = 22m, bool hidden = false) =>
        new() { Key = key, Caption = caption, WidthMm = w, Align = ColumnAligns.Center, ValueFormat = ValueFormats.Date, HiddenByDefault = hidden };

    private static ReportColumnDef Money(string key, string caption, decimal w = 26m, bool total = true, bool hidden = false) =>
        new() { Key = key, Caption = caption, WidthMm = w, Align = ColumnAligns.Right, ValueFormat = ValueFormats.Money, IsTotal = total, HiddenByDefault = hidden };

    private static ReportColumnDef Num(string key, string caption, decimal w = 16m, bool total = false, bool hidden = false) =>
        new() { Key = key, Caption = caption, WidthMm = w, Align = ColumnAligns.Right, ValueFormat = ValueFormats.Number, IsTotal = total, HiddenByDefault = hidden };

    private static ReportColumnDef Rate(string key, string caption, decimal w = 18m, bool hidden = false) =>
        new() { Key = key, Caption = caption, WidthMm = w, Align = ColumnAligns.Right, ValueFormat = ValueFormats.Percent, HiddenByDefault = hidden };

    public const string TrialBalance = "rep.trial";
    public const string Ledger = "rep.ledger";
    public const string ProfitAndLoss = "rep.pl";
    public const string BalanceSheet = "rep.bs";
    public const string ExpenseList = "rep.expense";
    public const string InvoiceList = "rep.invoice";
    public const string JournalList = "rep.journal";
    public const string DueSchedule = "rep.duesched";
    public const string NoteList = "rep.note";
    public const string DetailSearch = "rep.detail";

    public static readonly ReportDef[] All =
    {
        new()
        {
            Key = TrialBalance,
            Name = "合計残高試算表",
            Category = "会計帳票",
            Description = "勘定科目ごとの前期繰越・当期間・累計・残高。",
            DefaultOrientation = "LANDSCAPE",
            Columns = new[]
            {
                Text("AccountCode", "コード", 16),
                Text("AccountName", "勘定科目", 42),
                Text("Type", "区分", 16),
                Money("OpeningDebit", "前期繰越 借方"),
                Money("OpeningCredit", "前期繰越 貸方"),
                Money("PeriodDebit", "当期間 借方"),
                Money("PeriodCredit", "当期間 貸方"),
                Money("TotalDebit", "累計 借方", hidden: true),
                Money("TotalCredit", "累計 貸方", hidden: true),
                Money("BalanceDebit", "残高 借方"),
                Money("BalanceCredit", "残高 貸方"),
            },
        },
        new()
        {
            Key = Ledger,
            Name = "総勘定元帳",
            Category = "会計帳票",
            Description = "勘定科目 1 つぶんの、日付順の増減と残高。",
            DefaultOrientation = "LANDSCAPE",
            Columns = new[]
            {
                Date("Date", "計上日"),
                Text("JournalNo", "仕訳番号", 30),
                Text("CounterAccount", "相手勘定", 40),
                Text("Dept", "部門", 24),
                Text("Partner", "取引先", 32),
                Text("Description", "摘要", 44),
                Money("Debit", "借方"),
                Money("Credit", "貸方"),
                Money("Balance", "残高", 28, total: false),
            },
        },
        new()
        {
            Key = ProfitAndLoss,
            Name = "損益計算書",
            Category = "会計帳票",
            Description = "収益と費用の区分ごとの金額。",
            Columns = new[]
            {
                Text("Label", "科目", 110),
                Money("Amount", "金額", 40, total: false),
                Text("Code", "コード", 20, hidden: true),
            },
        },
        new()
        {
            Key = BalanceSheet,
            Name = "貸借対照表",
            Category = "会計帳票",
            Description = "資産・負債・純資産の区分ごとの金額。",
            Columns = new[]
            {
                Text("Label", "科目", 110),
                Money("Amount", "金額", 40, total: false),
                Text("Code", "コード", 20, hidden: true),
            },
        },
        new()
        {
            Key = ExpenseList,
            Name = "経費申請一覧",
            Category = "申請",
            Description = "経費精算の申請を、状態や期間で絞って並べたもの。",
            DefaultOrientation = "LANDSCAPE",
            Columns = new[]
            {
                Text("RequestNo", "申請番号", 30),
                Date("RequestDate", "申請日"),
                Text("Applicant", "申請者", 24),
                Text("Dept", "部門", 24),
                Text("Title", "件名", 55),
                Text("Method", "支払方法", 22),
                Money("TotalAmount", "税込金額"),
                Text("Status", "状態", 20),
                Text("Step", "現在の承認", 30, hidden: true),
                Text("JournalNo", "仕訳番号", 30, hidden: true),
            },
        },
        new()
        {
            Key = InvoiceList,
            Name = "請求一覧",
            Category = "販売",
            Description = "発行した請求書と、入金済・残額。",
            DefaultOrientation = "LANDSCAPE",
            Columns = new[]
            {
                Text("InvoiceNo", "請求番号", 30),
                Text("Partner", "得意先", 40),
                Text("Title", "件名", 48),
                Date("InvoiceDate", "請求日"),
                Date("DueDate", "入金期日"),
                Money("Amount", "請求額 (税込)", 28),
                Money("Received", "入金済"),
                Money("Outstanding", "残額"),
                Text("Dept", "計上部門", 24, hidden: true),
                Text("Journal", "仕訳", 28, hidden: true),
                Text("Status", "状態", 18),
            },
        },
        new()
        {
            Key = JournalList,
            Name = "仕訳一覧",
            Category = "会計帳票",
            Description = "仕訳の見出しと、借方・貸方の合計。",
            DefaultOrientation = "LANDSCAPE",
            Columns = new[]
            {
                Text("JournalNo", "仕訳番号", 32),
                Date("JournalDate", "計上日"),
                Text("Period", "会計期間", 22),
                Text("Type", "種別", 22),
                Text("Description", "摘要", 70),
                Money("TotalDebit", "借方合計"),
                Money("TotalCredit", "貸方合計"),
                Text("Status", "状態", 18),
                Text("CreatedBy", "作成者", 24, hidden: true),
            },
        },
        new()
        {
            Key = DueSchedule,
            Name = "期日管理・資金繰り",
            Category = "会計帳票",
            Description = "月別・週別の入金と支払、残高の見込み。",
            Columns = new[]
            {
                Text("Bucket", "期", 30),
                Num("InCount", "入金件数", total: true),
                Money("InAmount", "入金"),
                Num("OutCount", "支払件数", total: true),
                Money("OutAmount", "支払"),
                Money("NetAmount", "差引"),
                Money("Balance", "残高の見込み", 30, total: false),
            },
        },
        new()
        {
            Key = NoteList,
            Name = "手形・債権一覧",
            Category = "会計帳票",
            Description = "受取手形・支払手形・でんさいの 1 枚ごとの明細。",
            DefaultOrientation = "LANDSCAPE",
            Columns = new[]
            {
                Text("NoteNo", "番号", 30),
                Text("Kind", "区分", 14),
                Text("Instrument", "種類", 24),
                Text("Partner", "取引先", 40),
                Text("DraftNo", "手形番号", 26, hidden: true),
                Date("IssueDate", "振出日"),
                Date("DueDate", "期日"),
                Money("Amount", "金額"),
                Text("Status", "状態", 20),
                Text("JournalNo", "発生仕訳", 28, hidden: true),
            },
        },
        new()
        {
            Key = DetailSearch,
            Name = "明細検索",
            Category = "帳票",
            Description = "7 種類の伝票明細を横断して探した結果。",
            DefaultOrientation = "LANDSCAPE",
            Columns = new[]
            {
                Date("SlipDate", "日付"),
                Text("SourceType", "種類", 22),
                Text("SlipNo", "伝票番号", 30),
                Text("Account", "科目", 32),
                Text("Dept", "部門", 24),
                Text("Partner", "取引先", 36),
                Money("Amount", "金額"),
                Money("TaxAmount", "消費税", 22),
                Text("Description", "摘要", 50),
            },
        },
    };

    public static ReportDef? Find(string key) => All.FirstOrDefault(r => r.Key == key);

    public static string NameOf(string key) => Find(key)?.Name ?? key;

    /// <summary>その帳票の、何も設定していないときのレイアウト。</summary>
    public static ReportLayout DefaultLayout(string reportKey)
    {
        var def = Find(reportKey);
        var layout = new ReportLayout
        {
            ReportKey = reportKey,
            LayoutName = "既定",
            Orientation = def?.DefaultOrientation ?? "PORTRAIT",
            IsDefault = true,
        };

        var order = 0;
        foreach (var c in def?.Columns ?? Array.Empty<ReportColumnDef>())
        {
            order += 10;
            layout.Columns.Add(new ReportLayoutColumn
            {
                ColumnKey = c.Key,
                Caption = c.Caption,
                DisplayOrder = order,
                WidthMm = c.WidthMm,
                Align = c.Align,
                ValueFormat = c.ValueFormat,
                IsVisible = !c.HiddenByDefault,
                IsTotal = c.IsTotal,
            });
        }
        return layout;
    }
}
