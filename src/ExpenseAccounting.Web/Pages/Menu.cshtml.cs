using ExpenseAccounting.Core.Navigation;

namespace ExpenseAccounting.Web.Pages;

/// <summary>
/// 業務メニュー (WinForms 版 BusinessMenuView)。ログイン直後に開く。
/// 使える機能を区分ごとのカードに並べ、業務の流れがあるものは番号と矢印でつなぐ。
/// m_feature には無い画面なので [Feature] は付けない (誰でも開ける)。
/// </summary>
public sealed class MenuModel : KikanPageModel
{
    public sealed record QuickAction(string Key, string Glyph, string Text, bool Primary);

    public ShellMenu Menu { get; private set; } = null!;
    public List<MenuGroup> Groups { get; } = new();
    public List<QuickAction> Actions { get; } = new();
    public string Greeting { get; private set; } = "";
    public string Subline { get; private set; } = "";

    public void OnGet()
    {
        ViewData["Feature"] = MenuLayout.HomeKey;

        // ホーム (この画面・ダッシュボード・掲示板) は上の帯の近道に回す
        Menu = ShellMenu.Build(S, includeHome: false);
        Groups.AddRange(Menu.Groups.Where(g => g.Id != "home"));

        void Add(string key, string glyph, string text, bool primary = false)
        {
            if (S.CanSee(key) && FeatureRoutes.PathOf(key) is not null) Actions.Add(new(key, glyph, text, primary));
        }
        Add(Codes.Features.ExpenseNew, MenuLayout.Glyphs.Add, "経費を申請する", primary: true);
        Add(Codes.Features.GeneralNew, MenuLayout.Glyphs.Folder, "稟議を申請する");
        Add(Codes.Features.Approval, MenuLayout.Glyphs.Check, "承認待ち");
        Add(Codes.Features.Dashboard, MenuLayout.Glyphs.Dashboard, "ダッシュボード");
        Add(Codes.Features.Board, MenuLayout.Glyphs.Message, "掲示板");

        var now = DateTime.Now;
        var hello = now.Hour < 11 ? "おはようございます" : now.Hour < 18 ? "こんにちは" : "おつかれさまです";
        Greeting = $"{hello}、{Me.UserName} さん";
        var company = S.CurrentCompany?.CompanyName ?? S.CompanyName;
        Subline = $"{now:yyyy年M月d日 (ddd)}   {company}   {Me.DeptName} / {Me.RoleName}";
    }
}
