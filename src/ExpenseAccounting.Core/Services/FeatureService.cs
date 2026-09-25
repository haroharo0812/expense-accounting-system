using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 機能 (メニュー) の表示制御。
///
/// 既定はロールで決まり、利用者ごとの設定があればそれが優先される。
/// 表示制御はあくまで導線の制御であり、実際の操作可否は各サービスの権限判定で担保する。
/// </summary>
public sealed class FeatureService
{
    private readonly Database _db;
    private readonly AuditService _audit;

    public FeatureService(Database db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    /// <summary>
    /// 有効な業態 (システム設定 BUSINESS_TYPES)。
    /// 1 つの会社が物販・工事・製造を兼ねることを前提に、複数を有効にできる。
    /// 設定が空のときは、業態で絞らない (すべて表示する)。
    /// </summary>
    public List<string> GetEnabledBusinessTypes()
    {
        var value = _db.QueryFirst(
            "SELECT ConfigValue FROM dbo.m_system_config WHERE ConfigKey = @Key;",
            r => r.GetString(0), ("@Key", Codes.CfgBusinessTypes));

        if (string.IsNullOrWhiteSpace(value))
        {
            return new List<string> { Codes.BizRetail, Codes.BizConstruction, Codes.BizManufacturing };
        }

        return value.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(v => v.ToUpperInvariant())
                    .Distinct()
                    .ToList();
    }

    /// <summary>有効な業態を設定する。</summary>
    public void SetEnabledBusinessTypes(User actor, IEnumerable<string> businessTypes)
    {
        if (!actor.IsAdmin)
            throw new BusinessException("業態を変更できるのはシステム管理者だけです。");

        var value = string.Join(",", businessTypes.Select(v => v.Trim().ToUpperInvariant()).Distinct());

        _db.Execute(@"
UPDATE dbo.m_system_config SET ConfigValue = @Value, UpdatedAt = SYSDATETIME() WHERE ConfigKey = @Key;",
            ("@Key", Codes.CfgBusinessTypes), ("@Value", value));

        _audit.Log(actor, "BUSINESS_TYPES_CHANGED", "CONFIG", Codes.CfgBusinessTypes, value);
    }

    private static Feature MapFeature(SqlDataReader r) => new()
    {
        FeatureKey = Database.GetString(r, "FeatureKey"),
        FeatureName = Database.GetString(r, "FeatureName"),
        CategoryName = Database.GetString(r, "CategoryName"),
        Description = Database.GetStringOrNull(r, "Description"),
        DefaultRoles = Database.GetString(r, "DefaultRoles"),
        BusinessType = Database.GetStringOrNull(r, "BusinessType"),
        ParentOnly = Database.GetBool(r, "ParentOnly"),
        DisplayOrder = Database.GetInt(r, "DisplayOrder"),
        IsActive = Database.GetBool(r, "IsActive"),
    };

    public List<Feature> ListFeatures(bool activeOnly = true)
    {
        return _db.Query(@"
SELECT FeatureKey, FeatureName, CategoryName, Description, DefaultRoles, BusinessType,
       ParentOnly, DisplayOrder, IsActive
FROM dbo.m_feature
WHERE (@ActiveOnly = 0 OR IsActive = 1)
ORDER BY DisplayOrder, FeatureKey;", MapFeature, ("@ActiveOnly", activeOnly));
    }

    /// <summary>指定利用者に表示する機能キーの集合。</summary>
    /// <summary>
    /// この利用者に出す機能キー。
    ///
    /// isParentCompany には、いま開いている会社が連結の頂点かどうかを渡す。
    /// 連結決算などの機能は、子会社でログインしたときには出さない。
    /// </summary>
    public HashSet<string> GetVisibleKeys(User user, bool isParentCompany = true)
    {
        var features = ListFeatures();
        var overrides = GetOverrides(user.UserId);
        var enabled = GetEnabledBusinessTypes();

        var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var f in features)
        {
            // 使っていない業態の機能は、利用者ごとの設定より先に落とす
            if (!f.IsEnabledFor(enabled)) continue;

            // 親会社だけの機能は、子会社では利用者の設定にかかわらず出さない
            if (!f.IsAllowedForCompany(isParentCompany)) continue;

            var visible = overrides.TryGetValue(f.FeatureKey, out var ov)
                ? ov
                : f.IsDefaultVisibleFor(user.RoleCode);
            if (visible) set.Add(f.FeatureKey);
        }
        return set;
    }

    public Dictionary<string, bool> GetOverrides(int userId)
    {
        var dict = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        foreach (var (key, visible) in _db.Query(
            "SELECT FeatureKey, IsVisible FROM dbo.m_user_feature WHERE UserId = @Id;",
            r => (r.GetString(0), r.GetBoolean(1)), ("@Id", userId)))
        {
            dict[key] = visible;
        }
        return dict;
    }

    /// <summary>利用者ごとの設定画面用に、既定と個別設定を並べた一覧を返す。</summary>
    public List<FeatureVisibility> GetVisibilityList(User target)
    {
        var overrides = GetOverrides(target.UserId);

        return ListFeatures(activeOnly: false).Select(f => new FeatureVisibility
        {
            Feature = f,
            DefaultVisible = f.IsDefaultVisibleFor(target.RoleCode),
            Override = overrides.TryGetValue(f.FeatureKey, out var ov) ? ov : null,
        }).ToList();
    }

    /// <summary>個別設定をまとめて保存する。null の項目は既定に戻す。</summary>
    public void SaveOverrides(User actor, int targetUserId, IEnumerable<(string FeatureKey, bool? Visible)> settings)
    {
        if (!actor.IsAdmin)
            throw new BusinessException("機能の表示設定を変更する権限がありません。");

        var list = settings.ToList();

        _db.InTransaction((con, tx) =>
        {
            foreach (var (key, visible) in list)
            {
                if (visible is null)
                {
                    Database.Execute(con, tx,
                        "DELETE FROM dbo.m_user_feature WHERE UserId = @U AND FeatureKey = @K;",
                        ("@U", targetUserId), ("@K", key));
                }
                else
                {
                    Database.Execute(con, tx, @"
UPDATE dbo.m_user_feature
SET IsVisible = @V, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @By
WHERE UserId = @U AND FeatureKey = @K;
IF @@ROWCOUNT = 0
    INSERT INTO dbo.m_user_feature (UserId, FeatureKey, IsVisible, UpdatedByUserId)
    VALUES (@U, @K, @V, @By);",
                        ("@U", targetUserId), ("@K", key), ("@V", visible.Value), ("@By", actor.UserId));
                }
            }

            var changed = list.Count(x => x.Visible is not null);
            AuditService.Log(con, tx, actor, "FEATURE_VISIBILITY_SAVED", "USER", targetUserId.ToString(),
                $"個別設定 {changed} 件 / 既定に戻し {list.Count - changed} 件");
        });
    }

    /// <summary>指定利用者の個別設定をすべて削除し、ロール既定に戻す。</summary>
    public void ResetToDefault(User actor, int targetUserId)
    {
        if (!actor.IsAdmin)
            throw new BusinessException("機能の表示設定を変更する権限がありません。");

        _db.Execute("DELETE FROM dbo.m_user_feature WHERE UserId = @U;", ("@U", targetUserId));
        _audit.Log(actor, "FEATURE_VISIBILITY_RESET", "USER", targetUserId.ToString());
    }
}
