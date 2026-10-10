using ExpenseAccounting.Core.Navigation;

namespace ExpenseAccounting.Web.Infrastructure;

/// <summary>
/// 左メニューと業務メニューに出す内容。WinForms 版の MainForm.BuildNav / BusinessMenuView と同じ組み立て。
///   - 出す機能 : m_feature のロール既定 × 利用者ごとの表示設定 (S.VisibleFeatures) のうち、画面 (URL) があるもの
///   - 並べ方   : Core の <see cref="MenuLayout"/> (WinForms 版と共有)
/// </summary>
public sealed class ShellMenu
{
    public IReadOnlyList<MenuGroup> Groups { get; private init; } = [];
    public IReadOnlyDictionary<string, string> Names { get; private init; } = new Dictionary<string, string>();
    public IReadOnlyDictionary<string, string> Descriptions { get; private init; } = new Dictionary<string, string>();

    /// <summary>承認待ちの件数 (取れなければ 0)。</summary>
    public int ApprovalWaiting { get; private init; }

    public string? Error { get; private init; }

    public static ShellMenu Build(KikanSession s, bool includeHome = true)
    {
        try
        {
            var visible = s.VisibleFeatures;
            var features = s.Features.ListFeatures()
                .Where(f => visible.Contains(f.FeatureKey) && FeatureRoutes.PathOf(f.FeatureKey) is not null)
                .OrderBy(f => f.DisplayOrder)
                .ToList();

            var names = features.ToDictionary(f => f.FeatureKey, f => f.FeatureName);
            names[MenuLayout.HomeKey] = "業務メニュー";
            var descriptions = features
                .Where(f => !string.IsNullOrWhiteSpace(f.Description))
                .ToDictionary(f => f.FeatureKey, f => f.Description!);
            descriptions[MenuLayout.HomeKey] = "使える機能を、業務の流れの順にアイコンで一覧します。";

            var waiting = 0;
            if (visible.Contains(Codes.Features.Approval))
            {
                try { waiting = s.Report.GetDashboard(s.CurrentUser).TotalApprovalWaitingCount; }
                catch { /* 件数が取れなくてもメニューは出す */ }
            }

            return new ShellMenu
            {
                Groups = MenuLayout.Resolve(features.Select(f => f.FeatureKey).ToList(), includeHome),
                Names = names,
                Descriptions = descriptions,
                ApprovalWaiting = waiting,
            };
        }
        catch (Exception ex)
        {
            return new ShellMenu { Error = ex.Message };
        }
    }

    public string NameOf(string key) => Names.TryGetValue(key, out var n) ? n : key;
    public string? DescriptionOf(string key) => Descriptions.TryGetValue(key, out var d) ? d : null;
    public int BadgeOf(string key) => key == Codes.Features.Approval ? ApprovalWaiting : 0;
    public bool IsEmpty => Groups.Sum(g => g.Items.Count()) <= 1;

    /// <summary>CSS の色 (#rrggbb)。</summary>
    public static string Css(MenuGroup g) => "#" + (g.AccentArgb & 0xFFFFFF).ToString("x6");

    /// <summary>アイコン文字を HTML の数値参照にする (&amp;#xE80F;)。</summary>
    public static Microsoft.AspNetCore.Html.HtmlString Glyph(string glyph) =>
        new($"<span class=\"ks-ico\" aria-hidden=\"true\">&#x{(int)glyph[0]:X4};</span>");

    /// <summary>
    /// いまの URL がどの機能か。最も長く一致する URL の機能を選ぶ (WinForms 版の選択表示に当たる)。
    /// </summary>
    public string? ActiveKey(string path)
    {
        return Groups.SelectMany(g => g.Items)
            .Select(i => (i.Key, Path: FeatureRoutes.PathOf(i.Key)))
            .Where(x => x.Path is not null
                     && (path.Equals(x.Path, StringComparison.OrdinalIgnoreCase)
                         || path.StartsWith(x.Path + "/", StringComparison.OrdinalIgnoreCase)))
            .OrderByDescending(x => x.Path!.Length)
            .Select(x => x.Key)
            .FirstOrDefault();
    }
}
