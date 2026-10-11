using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 商品マスタの管理 (物販)。
///
/// 1 つの商品に複数の仕入先を登録でき、明細ごとにどこから引くかを選べる。
/// セット品・加工品は構成品を登録し、原価は子の原価を積み上げて求める
/// (子がさらにセット品でも辿る。循環参照は検出して止める)。
///
/// 金額は本システム共通の扱いに合わせてすべて税込で保持する。
/// </summary>
public sealed class ProductService
{
    /// <summary>構成の入れ子をたどる深さの上限。これを超えたら循環しているとみなす。</summary>
    private const int MaxDepth = 10;

    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;

    public ProductService(Database db, AuditService audit, MasterService master)
    {
        _db = db;
        _audit = audit;
        _master = master;
    }

    /*================================================================
     * 参照
     *==============================================================*/

    private const string Select = @"
SELECT ProductCode, ProductName, ProductKana, ProductType, CategoryName, Spec, UnitName,
       StandardPrice, StandardCost, ProcessingCost, TaxCode, PurchaseTaxCode,
       SalesAccountCode, PurchaseAccountCode, Remarks, DisplayOrder, IsActive, RowVer
FROM dbo.m_product";

    private static Product Map(SqlDataReader r) => new()
    {
        ProductCode = Database.GetString(r, "ProductCode"),
        ProductName = Database.GetString(r, "ProductName"),
        ProductKana = Database.GetStringOrNull(r, "ProductKana"),
        ProductType = Database.GetString(r, "ProductType"),
        CategoryName = Database.GetStringOrNull(r, "CategoryName"),
        Spec = Database.GetStringOrNull(r, "Spec"),
        UnitName = Database.GetStringOrNull(r, "UnitName"),
        StandardPrice = Database.GetDecimal(r, "StandardPrice"),
        StandardCost = Database.GetDecimal(r, "StandardCost"),
        ProcessingCost = Database.GetDecimal(r, "ProcessingCost"),
        TaxCode = Database.GetString(r, "TaxCode"),
        PurchaseTaxCode = Database.GetString(r, "PurchaseTaxCode"),
        SalesAccountCode = Database.GetString(r, "SalesAccountCode"),
        PurchaseAccountCode = Database.GetString(r, "PurchaseAccountCode"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        DisplayOrder = Database.GetInt(r, "DisplayOrder"),
        IsActive = Database.GetBool(r, "IsActive"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    private static ProductSupplier MapSupplier(SqlDataReader r) => new()
    {
        ProductSupplierId = Database.GetInt(r, "ProductSupplierId"),
        ProductCode = Database.GetString(r, "ProductCode"),
        PartnerCode = Database.GetString(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        SupplierItemNo = Database.GetStringOrNull(r, "SupplierItemNo"),
        PurchasePrice = Database.GetDecimal(r, "PurchasePrice"),
        MinOrderQty = Database.GetDecimal(r, "MinOrderQty"),
        LeadTimeDays = Database.GetInt(r, "LeadTimeDays"),
        Priority = Database.GetInt(r, "Priority"),
        IsPrimary = Database.GetBool(r, "IsPrimary"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        IsActive = Database.GetBool(r, "IsActive"),
    };

    private static ProductComponent MapComponent(SqlDataReader r) => new()
    {
        ComponentId = Database.GetInt(r, "ComponentId"),
        ParentProductCode = Database.GetString(r, "ParentProductCode"),
        LineNo = Database.GetInt(r, "LineNo"),
        ChildProductCode = Database.GetString(r, "ChildProductCode"),
        ChildProductName = Database.GetStringOrNull(r, "ChildProductName"),
        ChildUnitName = Database.GetStringOrNull(r, "ChildUnitName"),
        Quantity = Database.GetDecimal(r, "Quantity"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
    };

    public List<Product> ListProducts(bool activeOnly = true) => _db.Query(Select + @"
WHERE (@ActiveOnly = 0 OR IsActive = 1)
ORDER BY DisplayOrder, ProductCode;", Map, ("@ActiveOnly", activeOnly));

    /// <summary>コード・名称・カナ・型番の部分一致で探す (コード入力の候補用)。</summary>
    public List<Product> SearchProducts(string? keyword, bool activeOnly = true) => _db.Query(Select + @"
WHERE (@ActiveOnly = 0 OR IsActive = 1)
  AND (@Key IS NULL OR ProductCode LIKE @Key OR ProductName LIKE @Key
       OR ProductKana LIKE @Key OR Spec LIKE @Key)
ORDER BY DisplayOrder, ProductCode;",
        Map, ("@ActiveOnly", activeOnly),
        ("@Key", string.IsNullOrWhiteSpace(keyword) ? null : $"%{keyword.Trim()}%"));

    public Product? Get(string productCode, bool withDetails = true)
    {
        var p = _db.QueryFirst(Select + " WHERE ProductCode = @C;", Map, ("@C", productCode));
        if (p is null) return null;
        if (withDetails)
        {
            p.Suppliers = ListSuppliers(productCode);
            p.Components = ListComponents(productCode);
        }
        return p;
    }

    public List<ProductSupplier> ListSuppliers(string productCode) => _db.Query(@"
SELECT s.ProductSupplierId, s.ProductCode, s.PartnerCode, p.PartnerName, s.SupplierItemNo,
       s.PurchasePrice, s.MinOrderQty, s.LeadTimeDays, s.Priority, s.IsPrimary, s.Remarks, s.IsActive
FROM dbo.m_product_supplier s
INNER JOIN dbo.m_partner p ON p.PartnerCode = s.PartnerCode
WHERE s.ProductCode = @C
ORDER BY s.IsPrimary DESC, s.Priority, s.PurchasePrice;", MapSupplier, ("@C", productCode));

    public List<ProductComponent> ListComponents(string parentCode) => _db.Query(@"
SELECT c.ComponentId, c.ParentProductCode, c.[LineNo], c.ChildProductCode,
       p.ProductName AS ChildProductName, p.UnitName AS ChildUnitName, c.Quantity, c.Remarks
FROM dbo.m_product_component c
INNER JOIN dbo.m_product p ON p.ProductCode = c.ChildProductCode
WHERE c.ParentProductCode = @C
ORDER BY c.[LineNo];", MapComponent, ("@C", parentCode));

    /// <summary>この商品を構成品として使っている親商品 (削除の可否判断に使う)。</summary>
    public List<string> ListParents(string childCode) => _db.Query(@"
SELECT DISTINCT ParentProductCode FROM dbo.m_product_component WHERE ChildProductCode = @C;",
        r => r.GetString(0), ("@C", childCode));

    /*================================================================
     * 原価計算
     *==============================================================*/

    /// <summary>
    /// 商品の原価を計算する。
    /// 単品は登録された標準原価、セット品・加工品は構成品の積み上げ + 加工費。
    /// </summary>
    public ProductCostBreakdown CalculateCost(string productCode)
    {
        var products = ListProducts(activeOnly: false)
            .ToDictionary(p => p.ProductCode, StringComparer.OrdinalIgnoreCase);

        var components = _db.Query(@"
SELECT c.ComponentId, c.ParentProductCode, c.[LineNo], c.ChildProductCode,
       p.ProductName AS ChildProductName, p.UnitName AS ChildUnitName, c.Quantity, c.Remarks
FROM dbo.m_product_component c
INNER JOIN dbo.m_product p ON p.ProductCode = c.ChildProductCode
ORDER BY c.ParentProductCode, c.[LineNo];", MapComponent)
            .GroupBy(c => c.ParentProductCode, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(g => g.Key, g => g.ToList(), StringComparer.OrdinalIgnoreCase);

        return Rollup(productCode, products, components, depth: 0);
    }

    private static ProductCostBreakdown Rollup(
        string code,
        IReadOnlyDictionary<string, Product> products,
        IReadOnlyDictionary<string, List<ProductComponent>> components,
        int depth)
    {
        if (!products.TryGetValue(code, out var product))
            throw new BusinessException($"商品 '{code}' が見つかりません。");

        if (depth > MaxDepth)
            throw new BusinessException($"商品 '{code}' の構成が循環しています。構成品を見直してください。");

        var result = new ProductCostBreakdown
        {
            ProductCode = product.ProductCode,
            ProductName = product.ProductName,
            ProductType = product.ProductType,
            ProcessingCost = product.ProcessingCost,
            OwnCost = product.StandardCost,
        };

        if (!product.IsComposite) return result;

        if (!components.TryGetValue(code, out var children) || children.Count == 0)
        {
            // 構成品が未登録のセット品は、登録済みの標準原価をそのまま使う
            result.ComponentCost = product.StandardCost;
            return result;
        }

        foreach (var c in children)
        {
            var child = Rollup(c.ChildProductCode, products, components, depth + 1);
            var line = new ProductComponent
            {
                ComponentId = c.ComponentId,
                ParentProductCode = c.ParentProductCode,
                LineNo = c.LineNo,
                ChildProductCode = c.ChildProductCode,
                ChildProductName = c.ChildProductName,
                ChildUnitName = c.ChildUnitName,
                Quantity = c.Quantity,
                Remarks = c.Remarks,
                UnitCost = child.TotalCost,
            };
            result.Components.Add(line);
            result.ComponentCost += line.Amount;
        }

        return result;
    }

    /// <summary>
    /// セット品・加工品の標準原価を、構成品の積み上げ結果で更新する。
    /// 構成を直したあとに呼ぶ。戻り値は更新した商品の数。
    /// </summary>
    public int RefreshCompositeCosts(User actor)
    {
        var updated = 0;
        foreach (var p in ListProducts(activeOnly: false).Where(p => p.IsComposite))
        {
            var cost = CalculateCost(p.ProductCode).TotalCost;
            if (cost == p.StandardCost) continue;

            _db.Execute(@"
UPDATE dbo.m_product SET StandardCost = @Cost, UpdatedAt = SYSDATETIME() WHERE ProductCode = @C;",
                ("@C", p.ProductCode), ("@Cost", cost));
            updated++;
        }

        if (updated > 0)
            _audit.Log(actor, "PRODUCT_COST_REFRESHED", "PRODUCT", null, $"{updated} 件の原価を再計算");

        return updated;
    }

    /*================================================================
     * 入力チェック
     *==============================================================*/

    public List<ValidationIssue> Validate(Product p, bool isNew)
    {
        var issues = new List<ValidationIssue>();

        if (string.IsNullOrWhiteSpace(p.ProductCode))
            issues.Add(new ValidationIssue(true, "商品コード", "商品コードを入力してください。"));
        else if (isNew && Get(p.ProductCode, withDetails: false) is not null)
            issues.Add(new ValidationIssue(true, "商品コード", $"商品コード '{p.ProductCode}' は既に登録されています。"));

        if (string.IsNullOrWhiteSpace(p.ProductName))
            issues.Add(new ValidationIssue(true, "商品名", "商品名を入力してください。"));

        if (p.StandardPrice < 0 || p.StandardCost < 0 || p.ProcessingCost < 0)
            issues.Add(new ValidationIssue(true, "金額", "金額に負の値は入力できません。"));

        if (!p.IsComposite && p.ProcessingCost > 0)
            issues.Add(new ValidationIssue(false, "加工費", "単品に加工費を入れても原価には反映されません。"));

        if (p.IsComposite && p.Components.Count == 0)
            issues.Add(new ValidationIssue(false, "構成",
                $"{p.TypeName}ですが構成品が登録されていません。原価は標準原価の入力値をそのまま使います。"));

        foreach (var c in p.Components)
        {
            if (string.Equals(c.ChildProductCode, p.ProductCode, StringComparison.OrdinalIgnoreCase))
                issues.Add(new ValidationIssue(true, "構成", "自分自身を構成品にはできません。"));
            if (c.Quantity <= 0)
                issues.Add(new ValidationIssue(true, "構成", "構成品の数量は 0 より大きい値にしてください。"));
        }

        var duplicated = p.Components.GroupBy(c => c.ChildProductCode, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        foreach (var d in duplicated)
            issues.Add(new ValidationIssue(false, "構成", $"構成品 '{d}' が重複しています。数量にまとめられます。"));

        var primaries = p.Suppliers.Count(s => s.IsPrimary);
        if (primaries > 1)
            issues.Add(new ValidationIssue(true, "仕入先", "既定の仕入先は 1 件だけ指定してください。"));
        if (p.Suppliers.Count > 0 && primaries == 0)
            issues.Add(new ValidationIssue(false, "仕入先", "既定の仕入先が指定されていません。優先順位の高いものを使います。"));

        foreach (var s in p.Suppliers)
        {
            if (string.IsNullOrWhiteSpace(s.PartnerCode))
                issues.Add(new ValidationIssue(true, "仕入先", "仕入先を選択してください。"));
            if (s.PurchasePrice < 0)
                issues.Add(new ValidationIssue(true, "仕入先", "仕入単価に負の値は入力できません。"));
            if (s.MinOrderQty <= 0)
                issues.Add(new ValidationIssue(true, "仕入先", "最低発注数量は 0 より大きい値にしてください。"));
        }

        var dupSupplier = p.Suppliers.GroupBy(s => s.PartnerCode, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1).Select(g => g.Key).ToList();
        foreach (var d in dupSupplier)
            issues.Add(new ValidationIssue(true, "仕入先", $"仕入先 '{d}' が重複しています。"));

        if (p.StandardPrice > 0 && p.StandardCost > p.StandardPrice)
            issues.Add(new ValidationIssue(false, "粗利", "標準原価が標準売価を上回っています (逆ざや)。"));

        return issues;
    }

    /*================================================================
     * 登録・更新・削除
     *==============================================================*/

    public void Save(User actor, Product p, bool isNew)
    {
        RequirePermission(actor);

        var errors = Validate(p, isNew).Where(i => i.IsError).ToList();
        if (errors.Count > 0)
            throw new BusinessException(string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}")));

        _db.InTransaction((con, tx) =>
        {
            var ps = new (string, object?)[]
            {
                ("@Code", p.ProductCode), ("@Name", p.ProductName), ("@Kana", p.ProductKana),
                ("@Type", p.ProductType), ("@Cat", p.CategoryName), ("@Spec", p.Spec),
                ("@Unit", p.UnitName), ("@Price", p.StandardPrice), ("@Cost", p.StandardCost),
                ("@Proc", p.ProcessingCost), ("@Tax", p.TaxCode), ("@PTax", p.PurchaseTaxCode),
                ("@SAcc", p.SalesAccountCode), ("@PAcc", p.PurchaseAccountCode),
                ("@Remarks", p.Remarks), ("@Order", p.DisplayOrder), ("@Active", p.IsActive),
            };

            if (isNew)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.m_product
 (ProductCode, ProductName, ProductKana, ProductType, CategoryName, Spec, UnitName,
  StandardPrice, StandardCost, ProcessingCost, TaxCode, PurchaseTaxCode,
  SalesAccountCode, PurchaseAccountCode, Remarks, DisplayOrder, IsActive)
VALUES (@Code, @Name, @Kana, @Type, @Cat, @Spec, @Unit, @Price, @Cost, @Proc,
        @Tax, @PTax, @SAcc, @PAcc, @Remarks, @Order, @Active);", ps);
            }
            else
            {
                var cur = Database.QueryFirst(con, tx,
                    "SELECT RowVer FROM dbo.m_product WITH (UPDLOCK) WHERE ProductCode = @C;",
                    r => (byte[])r[0], ("@C", p.ProductCode))
                    ?? throw new BusinessException("対象の商品が見つかりません。");

                if (p.RowVer is not null && !cur.SequenceEqual(p.RowVer))
                    throw new BusinessException("他の利用者がこの商品を更新しました。画面を再表示してからやり直してください。");

                Database.Execute(con, tx, @"
UPDATE dbo.m_product
SET ProductName = @Name, ProductKana = @Kana, ProductType = @Type, CategoryName = @Cat,
    Spec = @Spec, UnitName = @Unit, StandardPrice = @Price, StandardCost = @Cost,
    ProcessingCost = @Proc, TaxCode = @Tax, PurchaseTaxCode = @PTax,
    SalesAccountCode = @SAcc, PurchaseAccountCode = @PAcc, Remarks = @Remarks,
    DisplayOrder = @Order, IsActive = @Active, UpdatedAt = SYSDATETIME()
WHERE ProductCode = @Code;", ps);

                Database.Execute(con, tx,
                    "DELETE FROM dbo.m_product_supplier WHERE ProductCode = @C;", ("@C", p.ProductCode));
                Database.Execute(con, tx,
                    "DELETE FROM dbo.m_product_component WHERE ParentProductCode = @C;", ("@C", p.ProductCode));
            }

            foreach (var s in p.Suppliers)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.m_product_supplier
 (ProductCode, PartnerCode, SupplierItemNo, PurchasePrice, MinOrderQty, LeadTimeDays,
  Priority, IsPrimary, Remarks, IsActive)
VALUES (@Code, @Partner, @ItemNo, @Price, @MinQty, @Lead, @Prio, @Primary, @Remarks, @Active);",
                    ("@Code", p.ProductCode), ("@Partner", s.PartnerCode), ("@ItemNo", s.SupplierItemNo),
                    ("@Price", s.PurchasePrice), ("@MinQty", s.MinOrderQty), ("@Lead", s.LeadTimeDays),
                    ("@Prio", s.Priority), ("@Primary", s.IsPrimary), ("@Remarks", s.Remarks),
                    ("@Active", s.IsActive));
            }

            var no = 1;
            foreach (var c in p.Components)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.m_product_component (ParentProductCode, [LineNo], ChildProductCode, Quantity, Remarks)
VALUES (@Parent, @No, @Child, @Qty, @Remarks);",
                    ("@Parent", p.ProductCode), ("@No", no++), ("@Child", c.ChildProductCode),
                    ("@Qty", c.Quantity), ("@Remarks", c.Remarks));
            }

            AuditService.Log(con, tx, actor, isNew ? "PRODUCT_CREATED" : "PRODUCT_UPDATED",
                "PRODUCT", p.ProductCode, $"{p.ProductName} ({p.TypeName})");
        });
    }

    /// <summary>
    /// 商品を削除する。取引で使われている商品は削除せず、無効にするよう促す。
    /// </summary>
    public void Delete(User actor, string productCode)
    {
        RequirePermission(actor);

        _db.InTransaction((con, tx) =>
        {
            var used = Convert.ToInt32(Database.Scalar(con, tx, @"
SELECT (SELECT COUNT(*) FROM dbo.t_sales_quotation_line WHERE ProductCode = @C)
     + (SELECT COUNT(*) FROM dbo.t_purchase_order_line WHERE ProductCode = @C)
     + (SELECT COUNT(*) FROM dbo.t_invoice_line WHERE ProductCode = @C);", ("@C", productCode)));

            if (used > 0)
                throw new BusinessException(
                    $"この商品は取引 {used} 件で使われているため削除できません。使わない場合は「無効」にしてください。");

            var parents = Database.Query(con, tx,
                "SELECT DISTINCT ParentProductCode FROM dbo.m_product_component WHERE ChildProductCode = @C;",
                r => r.GetString(0), ("@C", productCode));

            if (parents.Count > 0)
                throw new BusinessException(
                    $"この商品は {string.Join(", ", parents)} の構成品として使われています。先に構成から外してください。");

            try
            {
                Database.Execute(con, tx, "DELETE FROM dbo.m_product WHERE ProductCode = @C;", ("@C", productCode));
            }
            catch (SqlException ex) when (ex.Number == 547)
            {
                // C# 版の不具合を修正: 製造ロット・在庫・店舗在庫・生産計画などで使われている商品は外部キーで消せず、
                // SQL のエラー (547) がそのまま出ていた。業務のメッセージにして、無効にするよう促す。
                throw new BusinessException(
                    "この商品は製造ロット・在庫・計画などの記録で使われているため削除できません。使わない場合は「無効」にしてください。");
            }
            AuditService.Log(con, tx, actor, "PRODUCT_DELETED", "PRODUCT", productCode, null);
        });
    }

    /// <summary>新規登録用に、システム設定の既定値を入れた商品を作る。</summary>
    public Product CreateNew() => new()
    {
        ProductType = Codes.ProductSingle,
        TaxCode = _master.GetConfig(Codes.CfgProductSalesTax, "T10S"),
        PurchaseTaxCode = _master.GetConfig(Codes.CfgProductPurchaseTax, "T10"),
        SalesAccountCode = _master.GetConfig(Codes.CfgAccSales, "4120"),
        PurchaseAccountCode = _master.GetConfig(Codes.CfgAccCogs, "5120"),
        UnitName = "個",
    };

    private static void RequirePermission(User actor)
    {
        if (!actor.IsAccountingStaff && actor.RoleCode != Codes.RoleManager)
            throw new BusinessException("商品マスタを更新できるのは、部門長・経理・システム管理者だけです。");
    }
}
