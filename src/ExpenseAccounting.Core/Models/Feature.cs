namespace ExpenseAccounting.Core.Models;

/// <summary>メニュー・画面の単位。利用者ごとに表示/非表示を切り替えられる。</summary>
public sealed class Feature
{
    public string FeatureKey { get; set; } = "";
    public string FeatureName { get; set; } = "";
    public string CategoryName { get; set; } = "";
    public string? Description { get; set; }

    /// <summary>既定で表示するロール (カンマ区切り)。</summary>
    public string DefaultRoles { get; set; } = "";

    /// <summary>
    /// この機能が属する業態 (RETAIL / CONSTRUCTION / MANUFACTURING)。
    /// null なら業態を問わず使う共通機能。
    /// </summary>
    public string? BusinessType { get; set; }

    /// <summary>
    /// 連結の頂点 (親会社) でだけ出す機能か。
    /// 連結決算・統合 BI・連結税務がこれにあたる。
    /// </summary>
    public bool ParentOnly { get; set; }

    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public IEnumerable<string> Roles =>
        DefaultRoles.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>このロールに対する既定の表示可否。</summary>
    public bool IsDefaultVisibleFor(string roleCode) =>
        Roles.Contains(roleCode, StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// この機能が要求する業態。
    /// <c>MANUFACTURING+RETAIL</c> のように「+」で連ねたものは、
    /// そのすべてを使っている会社でだけ出す、という意味になる。
    /// </summary>
    public IReadOnlyList<string> RequiredBusinessTypes =>
        string.IsNullOrWhiteSpace(BusinessType)
            ? Array.Empty<string>()
            : BusinessType.Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>業態の名前 (共通機能は「共通」)。</summary>
    public string BusinessTypeName =>
        RequiredBusinessTypes.Count == 0
            ? "共通"
            : string.Join(" + ", RequiredBusinessTypes.Select(Codes.BusinessTypeName));

    /// <summary>
    /// 有効な業態の一覧に照らして、この機能を使えるか。
    ///
    /// 製造小売 (SPA) の画面は、作る側と売る側の両方があって初めて意味を持つ。
    /// 作るだけの会社に店舗の画面を出しても使いようがなく、
    /// 仕入れて売るだけの会社に生産計画への展開を出しても押せない。
    /// そのため「+」で連ねたものは、すべて満たすことを求める。
    /// </summary>
    public bool IsEnabledFor(IReadOnlyCollection<string> enabledBusinessTypes) =>
        RequiredBusinessTypes.Count == 0 ||
        RequiredBusinessTypes.All(t => enabledBusinessTypes.Contains(t, StringComparer.OrdinalIgnoreCase));

    /// <summary>いま開いている会社で、この機能を出してよいか。</summary>
    public bool IsAllowedForCompany(bool isParentCompany) => !ParentOnly || isParentCompany;

    public override string ToString() => $"{CategoryName} / {FeatureName}";
}

/// <summary>利用者ごとの表示設定 (ロール既定の上書き)。</summary>
public sealed class UserFeature
{
    public int UserId { get; set; }
    public string FeatureKey { get; set; } = "";
    public bool IsVisible { get; set; }
}

/// <summary>機能一覧画面の1行 (既定と個別設定をあわせて表示する)。</summary>
public sealed class FeatureVisibility
{
    public Feature Feature { get; set; } = new();

    /// <summary>ロール既定での表示可否。</summary>
    public bool DefaultVisible { get; set; }

    /// <summary>個別設定。null なら既定に従う。</summary>
    public bool? Override { get; set; }

    public bool Effective => Override ?? DefaultVisible;

    public string OverrideName => Override switch
    {
        true => "表示",
        false => "非表示",
        _ => "(既定)",
    };

    /// <summary>ロールが許可していない機能を表示する設定になっているか (操作は権限で拒否される)。</summary>
    public bool IsBeyondRole => Override == true && !DefaultVisible;
}
