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

    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public IEnumerable<string> Roles =>
        DefaultRoles.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    /// <summary>このロールに対する既定の表示可否。</summary>
    public bool IsDefaultVisibleFor(string roleCode) =>
        Roles.Contains(roleCode, StringComparer.OrdinalIgnoreCase);

    /// <summary>業態の名前 (共通機能は「共通」)。</summary>
    public string BusinessTypeName =>
        string.IsNullOrWhiteSpace(BusinessType) ? "共通" : Codes.BusinessTypeName(BusinessType);

    /// <summary>有効な業態の一覧に照らして、この機能を使えるか。</summary>
    public bool IsEnabledFor(IReadOnlyCollection<string> enabledBusinessTypes) =>
        string.IsNullOrWhiteSpace(BusinessType) ||
        enabledBusinessTypes.Contains(BusinessType, StringComparer.OrdinalIgnoreCase);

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
