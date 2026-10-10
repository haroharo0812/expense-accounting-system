using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.App.Navigation;

/// <summary>
/// レーンの中の並べ方。
/// <see cref="Steps"/> は業務の流れ (矢印でつなぐ)、<see cref="Set"/> は独立した機能の集まり。
/// </summary>
public enum LaneFlow
{
    Steps,
    Set,
}

/// <summary>メニューの 1 項目。表示名は m_feature の機能名を使い、ここではアイコンだけを持つ。</summary>
public sealed record MenuItemDef(string Key, string Glyph);

/// <summary>グループの中の 1 本の流れ (例 : 業種別業務 の「工事」)。</summary>
public sealed record MenuLane(string Title, LaneFlow Flow, IReadOnlyList<MenuItemDef> Items);

/// <summary>
/// 左のナビゲーションと業務メニュー画面の 1 区分。
/// <paramref name="AccentArgb"/> はグループの色 (アイコンの円・見出しの帯に使う)。
/// </summary>
public sealed record MenuGroup(
    string Id,
    string Title,
    string Glyph,
    int AccentArgb,
    string Description,
    IReadOnlyList<MenuLane> Lanes)
{
    public IEnumerable<MenuItemDef> Items => Lanes.SelectMany(l => l.Items);
}

/// <summary>
/// WinForms 版のメニュー構成。
///
/// m_feature の CategoryName は Web 版と共有しているため変えず、
/// WinForms 版だけここで<b>業務の流れ</b>に沿って並べ直す。
///   - 業種別業務 : 購買・販売 / 工事 / 製造 / 製造小売 を、業務を進める順に並べる
///   - 経理財務・人事総務 : 業種に関係なく会社全体で行う業務をまとめる
///   - 検索・BI分析 : 帳票 (検索系) と BI をまとめる
///   - グループ / 管理 / システム : 従来どおり
/// ここに載っていない機能 (あとから m_feature に足したもの) は「その他」に出るので、
/// 載せ忘れても画面から消えることはない。
/// </summary>
public static class MenuLayout
{
    /// <summary>業務メニュー画面 (ログイン直後に開く)。m_feature には無い、WinForms 版だけの画面。</summary>
    public const string HomeKey = "home.menu";

    /// <summary>載っていない機能を集める区分の ID。</summary>
    public const string OtherGroupId = "other";

    /// <summary>Segoe Fluent Icons の文字。</summary>
    public static class Glyphs
    {
        public const string Menu      = "";
        public const string Home      = "";
        public const string Dashboard = "";
        public const string Message   = "";
        public const string Add       = "";
        public const string Card      = "";
        public const string Check     = "";
        public const string Folder    = "";
        public const string Document  = "";
        public const string Checklist = "";
        public const string Tag       = "";
        public const string Calc      = "";
        public const string Clipboard = "";
        public const string Cart      = "";
        public const string Swap      = "";
        public const string Invoice   = "";
        public const string Bank      = "";
        public const string Import    = "";
        public const string Pie       = "";
        public const string Project   = "";
        public const string Ruler     = "";
        public const string Contract  = "";
        public const string Clock     = "";
        public const string Gauge     = "";
        public const string Report    = "";
        public const string Flag      = "";
        public const string Nodes     = "";
        public const string Calendar  = "";
        public const string Gears     = "";
        public const string Box       = "";
        public const string Outsource = "";
        public const string Shelves   = "";
        public const string Shop      = "";
        public const string Area      = "";
        public const string Database  = "";
        public const string Export    = "";
        public const string Book      = "";
        public const string List      = "";
        public const string Page      = "";
        public const string DateTime  = "";
        public const string Accept    = "";
        public const string Setting   = "";
        public const string Contact   = "";
        public const string People    = "";
        public const string Search    = "";
        public const string Grid      = "";
        public const string Sliders   = "";
        public const string UpDown    = "";
        public const string Copy      = "";
        public const string Group     = "";
        public const string History   = "";
        public const string Network   = "";
        public const string Pulse     = "";
        public const string Sync      = "";
        public const string Key       = "";
        public const string Logout    = "";
        public const string Chevron   = "";
        public const string ChevronDn = "";
        public const string Building  = "";
        public const string Apps      = "";
    }

    private static MenuItemDef I(string key, string glyph) => new(key, glyph);
    private static MenuLane Steps(string title, params MenuItemDef[] items) => new(title, LaneFlow.Steps, items);
    private static MenuLane Set(string title, params MenuItemDef[] items) => new(title, LaneFlow.Set, items);

    private static readonly IReadOnlyList<MenuGroup> _groups =
    [
        new("home", "ホーム", Glyphs.Home, unchecked((int)0xFF174E80),
            "業務メニューとダッシュボード、社内の掲示板。",
        [
            Set("ホーム",
                I(HomeKey, Glyphs.Apps),
                I(Codes.Features.Dashboard, Glyphs.Dashboard),
                I(Codes.Features.Board, Glyphs.Message)),
        ]),

        new("request", "申請・承認", Glyphs.Document, unchecked((int)0xFF00826F),
            "経費精算・稟議などの申請から承認まで。全社員が使う入口。",
        [
            Steps("経費精算",
                I(Codes.Features.ExpenseNew, Glyphs.Add),
                I(Codes.Features.ExpenseList, Glyphs.Card),
                I(Codes.Features.Approval, Glyphs.Check)),
            Steps("稟議・作業依頼",
                I(Codes.Features.GeneralNew, Glyphs.Folder),
                I(Codes.Features.GeneralList, Glyphs.Document),
                I(Codes.Features.Task, Glyphs.Checklist)),
        ]),

        new("industry", "業種別業務", Glyphs.Shop, unchecked((int)0xFF2F6FD0),
            "業種ごとの業務を、仕事を進める順に左から並べています。",
        [
            Steps("購買・販売",
                I(Codes.Features.SalesProduct, Glyphs.Tag),
                I(Codes.Features.SalesQuote, Glyphs.Calc),
                I(Codes.Features.ProcQuotation, Glyphs.Clipboard),
                I(Codes.Features.ProcOrder, Glyphs.Cart),
                I(Codes.Features.ProcEdi, Glyphs.Swap),
                I(Codes.Features.ArInvoice, Glyphs.Invoice),
                I(Codes.Features.ArReceipt, Glyphs.Bank),
                I(Codes.Features.ArEbImport, Glyphs.Import),
                I(Codes.Features.SalesProfit, Glyphs.Pie)),
            Steps("工事",
                I(Codes.Features.ConstProject, Glyphs.Project),
                I(Codes.Features.ConstEstimate, Glyphs.Ruler),
                I(Codes.Features.ConstAcceptance, Glyphs.Contract),
                I(Codes.Features.ConstLabor, Glyphs.Clock),
                I(Codes.Features.ConstProgress, Glyphs.Gauge),
                I(Codes.Features.ConstCost, Glyphs.Report),
                I(Codes.Features.ConstKeishin, Glyphs.Flag)),
            Steps("製造",
                I(Codes.Features.MfgProcess, Glyphs.Nodes),
                I(Codes.Features.MfgPlan, Glyphs.Calendar),
                I(Codes.Features.MfgMrp, Glyphs.Calc),
                I(Codes.Features.MfgLoad, Glyphs.Gears),
                I(Codes.Features.MfgLot, Glyphs.Box),
                I(Codes.Features.MfgSubcontract, Glyphs.Outsource),
                I(Codes.Features.MfgInventory, Glyphs.Shelves)),
            Steps("製造小売",
                I(Codes.Features.SpaStore, Glyphs.Shop),
                I(Codes.Features.SpaSalesPlan, Glyphs.Area),
                I(Codes.Features.SpaSellThrough, Glyphs.Pie)),
        ]),

        new("corporate", "経理財務・人事総務", Glyphs.Bank, unchecked((int)0xFF7A4FB8),
            "業種に関係なく会社全体で行う業務。経理は日々の記帳から決算・申告の順。",
        [
            Steps("経理",
                I(Codes.Features.AccOpening, Glyphs.Database),
                I(Codes.Features.AccJournalize, Glyphs.Export),
                I(Codes.Features.AccVoucher, Glyphs.Book),
                I(Codes.Features.AccJournal, Glyphs.List),
                I(Codes.Features.AccPayable, Glyphs.Card),
                I(Codes.Features.Closing, Glyphs.Accept),
                I(Codes.Features.TaxReturn, Glyphs.Clipboard)),
            Set("財務 (資金・債権)",
                I(Codes.Features.FinNote, Glyphs.Page),
                I(Codes.Features.FinDueSchedule, Glyphs.DateTime),
                I(Codes.Features.ArEbFormat, Glyphs.Setting)),
            Steps("人事総務",
                I(Codes.Features.HrEmployee, Glyphs.Contact),
                I(Codes.Features.HrAssignment, Glyphs.People),
                I(Codes.Features.HrPayroll, Glyphs.Calc),
                I(Codes.Features.HrWithholding, Glyphs.Document)),
        ]),

        new("analysis", "検索・BI分析", Glyphs.Search, unchecked((int)0xFFC2410C),
            "明細の検索・帳票の出力と、予算から経営分析までの BI。",
        [
            Set("検索・帳票",
                I(Codes.Features.RepDetail, Glyphs.Search),
                I(Codes.Features.RepLedger, Glyphs.Book),
                I(Codes.Features.RepTrial, Glyphs.Grid),
                I(Codes.Features.RepStatement, Glyphs.Report),
                I(Codes.Features.RepExpense, Glyphs.Pie),
                I(Codes.Features.RepLayout, Glyphs.Sliders)),
            Steps("BI分析",
                I(Codes.Features.BiBudget, Glyphs.Calc),
                I(Codes.Features.BiVariance, Glyphs.UpDown),
                I(Codes.Features.BiManagement, Glyphs.Area),
                I(Codes.Features.BiDashboard, Glyphs.Dashboard),
                I(Codes.Features.BiExport, Glyphs.Copy)),
        ]),

        new("group", "グループ", Glyphs.Group, unchecked((int)0xFF0E7490),
            "グループ会社の登録と連結決算 (親会社でログインしたときだけ表示)。",
        [
            Steps("連結",
                I(Codes.Features.GroupCompany, Glyphs.Group),
                I(Codes.Features.ConsolPackage, Glyphs.Box),
                I(Codes.Features.ConsolWorksheet, Glyphs.Grid),
                I(Codes.Features.ConsolBi, Glyphs.Area),
                I(Codes.Features.ConsolTax, Glyphs.Clipboard)),
        ]),

        new("admin", "管理", Glyphs.Setting, unchecked((int)0xFF4B5563),
            "マスタの保守と監査ログ。",
        [
            Set("管理",
                I(Codes.Features.Master, Glyphs.Setting),
                I(Codes.Features.Audit, Glyphs.History)),
        ]),

        new("system", "システム", Glyphs.Network, unchecked((int)0xFF4B5563),
            "処理の分散・データベースの状態・デモデータ。",
        [
            Set("システム",
                I(Codes.Features.ClusterMonitor, Glyphs.Network),
                I(Codes.Features.SysDbLoad, Glyphs.Pulse),
                I(Codes.Features.SysDbUsage, Glyphs.Database),
                I(Codes.Features.SysDemoData, Glyphs.Sync)),
        ]),
    ];

    /// <summary>定義済みの区分 (「その他」は含まない)。</summary>
    public static IReadOnlyList<MenuGroup> Groups => _groups;

    private static readonly Dictionary<string, (MenuGroup Group, MenuLane Lane, MenuItemDef Item)> _index =
        _groups
            .SelectMany(g => g.Lanes.SelectMany(l => l.Items.Select(i => (Group: g, Lane: l, Item: i))))
            .ToDictionary(x => x.Item.Key, StringComparer.Ordinal);

    /// <summary>機能キーが載っている区分。載っていなければ null。</summary>
    public static MenuGroup? GroupOf(string key) => _index.TryGetValue(key, out var x) ? x.Group : null;

    /// <summary>機能キーのアイコン。載っていなければ汎用のアイコン。</summary>
    public static string GlyphOf(string key) => _index.TryGetValue(key, out var x) ? x.Item.Glyph : Glyphs.Page;

    /// <summary>
    /// 表示できる機能だけを残した構成を作る。
    /// 空になったレーン・区分は落とし、どこにも載っていない機能は末尾の「その他」へ集める。
    /// </summary>
    /// <param name="visibleKeys">表示してよい機能キー (並びは m_feature の表示順)。</param>
    /// <param name="includeHome">業務メニュー自体を含めるか。</param>
    public static IReadOnlyList<MenuGroup> Resolve(IReadOnlyCollection<string> visibleKeys, bool includeHome = true)
    {
        var visible = new HashSet<string>(visibleKeys, StringComparer.Ordinal);
        if (includeHome) visible.Add(HomeKey);

        var result = new List<MenuGroup>();
        foreach (var g in _groups)
        {
            var lanes = g.Lanes
                .Select(l => l with { Items = l.Items.Where(i => visible.Contains(i.Key)).ToList() })
                .Where(l => l.Items.Count > 0)
                .ToList();
            if (lanes.Count > 0) result.Add(g with { Lanes = lanes });
        }

        var others = visibleKeys
            .Where(k => !_index.ContainsKey(k))
            .Distinct(StringComparer.Ordinal)
            .Select(k => new MenuItemDef(k, Glyphs.Page))
            .ToList();
        if (others.Count > 0)
        {
            result.Add(new MenuGroup(OtherGroupId, "その他", Glyphs.Apps, unchecked((int)0xFF4B5563),
                "追加された機能。", [Set("その他", others.ToArray())]));
        }

        return result;
    }
}
