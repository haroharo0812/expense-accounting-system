using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Navigation;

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
/// WinForms 版・ASP.NET 版で共有するメニュー構成。
///
/// m_feature の CategoryName は Web 版と共有しているため変えず、
/// 画面側 (WinForms 版・ASP.NET 版) はここで<b>業務の流れ</b>に沿って並べ直す。
///   - 業種別業務 : 購買・販売 / 工事 / 製造 / 製造小売 を、業務を進める順に並べる
///   - 経理財務・人事総務 : 業種に関係なく会社全体で行う業務をまとめる
///   - 検索・BI分析 : 帳票 (検索系) と BI をまとめる
///   - グループ / 管理 / システム : 従来どおり
/// ここに載っていない機能 (あとから m_feature に足したもの) は「その他」に出るので、
/// 載せ忘れても画面から消えることはない。
/// </summary>
public static class MenuLayout
{
    /// <summary>業務メニュー画面 (ログイン直後に開く)。m_feature には無く、すべての版に共通の画面。</summary>
    public const string HomeKey = "home.menu";

    /// <summary>載っていない機能を集める区分の ID。</summary>
    public const string OtherGroupId = "other";

    /// <summary>Segoe Fluent Icons の文字。</summary>
    public static class Glyphs
    {
        public const string Menu      = "\uE700";
        public const string Home      = "\uE80F";
        public const string Dashboard = "\uF246";
        public const string Message   = "\uE8BD";
        public const string Add       = "\uE710";
        public const string Card      = "\uE8C7";
        public const string Check     = "\uE73A";
        public const string Folder    = "\uE8F4";
        public const string Document  = "\uE8A5";
        public const string Checklist = "\uE9D5";
        public const string Tag       = "\uE8EC";
        public const string Calc      = "\uE8EF";
        public const string Clipboard = "\uF0E3";
        public const string Cart      = "\uE7BF";
        public const string Swap      = "\uE8AB";
        public const string Invoice   = "\uE8A1";
        public const string Bank      = "\uE825";
        public const string Import    = "\uE8B5";
        public const string Pie       = "\uEB05";
        public const string Project   = "\uE8B7";
        public const string Ruler     = "\uEB3C";
        public const string Contract  = "\uEADF";
        public const string Clock     = "\uE823";
        public const string Gauge     = "\uEC4A";
        public const string Report    = "\uE9F9";
        public const string Flag      = "\uE7C1";
        public const string Nodes     = "\uEBD2";
        public const string Calendar  = "\uE787";
        public const string Gears     = "\uE9F5";
        public const string Box       = "\uE7B8";
        public const string Outsource = "\uE8DE";
        public const string Shelves   = "\uE8F1";
        public const string Shop      = "\uE719";
        public const string Area      = "\uE9D2";
        public const string Database  = "\uEE94";
        public const string Export    = "\uE8E5";
        public const string Book      = "\uE82D";
        public const string List      = "\uE8FD";
        public const string Page      = "\uE7C3";
        public const string DateTime  = "\uEC92";
        public const string Accept    = "\uE8FB";
        public const string Setting   = "\uE713";
        public const string Contact   = "\uE77B";
        public const string People    = "\uE716";
        public const string Search    = "\uE721";
        public const string Grid      = "\uE80A";
        public const string Sliders   = "\uE9E9";
        public const string UpDown    = "\uE8CB";
        public const string Copy      = "\uE8C8";
        public const string Group     = "\uE902";
        public const string History   = "\uE81C";
        public const string Network   = "\uE968";
        public const string Pulse     = "\uE9D9";
        public const string Sync      = "\uE895";
        public const string Key       = "\uE8D7";
        public const string Logout    = "\uE7E8";
        public const string Chevron   = "\uE76C";
        public const string ChevronDn = "\uE70D";
        public const string Building  = "\uE80A";
        public const string Apps      = "\uE71D";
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
