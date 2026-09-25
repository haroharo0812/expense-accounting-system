using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 製造小売 (SPA)。作ったものを自分の店で売る形を扱う。
///
///   販売計画 ─→ 正味所要量 ─→ 生産計画 ─→ (所要量計算) ─→ 製造ロット
///                                                            │
///                                          完成したロットの単価
///                                                            ↓
///                          本部在庫 ─ 出荷 → 店舗在庫 ─ 店頭売上 → 粗利・消化率
///
/// 本部 (倉庫) の在庫は既存の t_inventory、店舗の在庫は t_store_stock。
/// 出荷は「本部から出庫して、店舗へ入れる」1 つの操作として扱う。
/// 出庫だけ通って入庫で落ちると在庫が消えるため、必ず同じトランザクションで行う。
/// </summary>
public sealed class SpaService
{
    private readonly Database _db;
    private readonly AuditService _audit;

    public SpaService(Database db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    /*================================================================
     * 設定
     *==============================================================*/

    private string Config(string key, string fallback) =>
        _db.QueryFirst("SELECT ConfigValue FROM dbo.m_system_config WHERE ConfigKey = @Key;",
            r => r.GetString(0), ("@Key", key)) is { Length: > 0 } v ? v : fallback;

    /// <summary>消化率がこれを下回ると注意を出す (%)。</summary>
    public decimal WarnPercent =>
        decimal.TryParse(Config(Codes.CfgSpaSellThroughWarn, "60"), out var v) ? v : 60m;

    /// <summary>製造原価を商品原価へ引き継ぐ既定の方法。</summary>
    public string CostMethod
    {
        get
        {
            var v = Config(Codes.CfgSpaCostMethod, Codes.CostMethodLatest).ToUpperInvariant();
            return v == Codes.CostMethodAverage ? Codes.CostMethodAverage : Codes.CostMethodLatest;
        }
    }

    /// <summary>生産計画へ展開するとき、安全在庫を上乗せするか。</summary>
    public bool UseSafetyStock => Config(Codes.CfgSpaPlanUseSafety, "1") == "1";

    /*================================================================
     * 店舗
     *==============================================================*/

    private const string StoreSelect = @"
SELECT s.StoreCode, s.StoreName, s.StoreKana, s.StoreType, s.DeptCode, d.DeptName,
       s.AreaName, s.FloorSpace, s.OpenDate, s.CloseDate, s.Remarks, s.DisplayOrder, s.IsActive
FROM dbo.m_store s
LEFT JOIN dbo.m_department d ON d.DeptCode = s.DeptCode";

    private static Store MapStore(SqlDataReader r) => new()
    {
        StoreCode = Database.GetString(r, "StoreCode"),
        StoreName = Database.GetString(r, "StoreName"),
        StoreKana = Database.GetStringOrNull(r, "StoreKana"),
        StoreType = Database.GetString(r, "StoreType"),
        DeptCode = Database.GetStringOrNull(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        AreaName = Database.GetStringOrNull(r, "AreaName"),
        FloorSpace = Database.GetDecimalOrNull(r, "FloorSpace"),
        OpenDate = Database.GetDateOrNull(r, "OpenDate"),
        CloseDate = Database.GetDateOrNull(r, "CloseDate"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        DisplayOrder = Database.GetInt(r, "DisplayOrder"),
        IsActive = Database.GetBool(r, "IsActive"),
    };

    public List<Store> ListStores(bool activeOnly = true) => _db.Query(StoreSelect + @"
WHERE (@ActiveOnly = 0 OR s.IsActive = 1)
ORDER BY s.DisplayOrder, s.StoreCode;", MapStore, ("@ActiveOnly", activeOnly));

    public Store? GetStore(string storeCode) => _db.QueryFirst(StoreSelect + @"
WHERE s.StoreCode = @Code;", MapStore, ("@Code", storeCode));

    public void SaveStore(User actor, Store s, bool isNew)
    {
        if (string.IsNullOrWhiteSpace(s.StoreCode)) throw new BusinessException("店舗コードを入力してください。");
        if (string.IsNullOrWhiteSpace(s.StoreName)) throw new BusinessException("店舗名を入力してください。");
        if (s.StoreCode.Length > 20) throw new BusinessException("店舗コードは 20 文字以内で入力してください。");
        if (s.CloseDate is { } c && s.OpenDate is { } o && c < o)
            throw new BusinessException("閉店日は開店日以降にしてください。");
        if (s.FloorSpace is < 0) throw new BusinessException("売場面積に負の値は入力できません。");

        if (isNew && GetStore(s.StoreCode) is not null)
            throw new BusinessException($"店舗コード '{s.StoreCode}' は既に登録されています。");

        _db.Execute(@"
MERGE dbo.m_store WITH (HOLDLOCK) AS t
USING (SELECT @Code AS StoreCode) AS s ON t.StoreCode = s.StoreCode
WHEN MATCHED THEN UPDATE SET
    StoreName = @Name, StoreKana = @Kana, StoreType = @Type, DeptCode = @Dept,
    AreaName = @Area, FloorSpace = @Floor, OpenDate = @Open, CloseDate = @Close,
    Remarks = @Remarks, DisplayOrder = @Order, IsActive = @Active, UpdatedAt = SYSDATETIME()
WHEN NOT MATCHED THEN INSERT
    (StoreCode, StoreName, StoreKana, StoreType, DeptCode, AreaName, FloorSpace,
     OpenDate, CloseDate, Remarks, DisplayOrder, IsActive)
    VALUES (@Code, @Name, @Kana, @Type, @Dept, @Area, @Floor,
            @Open, @Close, @Remarks, @Order, @Active);",
            ("@Code", s.StoreCode.Trim()), ("@Name", s.StoreName.Trim()), ("@Kana", s.StoreKana),
            ("@Type", s.StoreType), ("@Dept", string.IsNullOrWhiteSpace(s.DeptCode) ? null : s.DeptCode),
            ("@Area", s.AreaName), ("@Floor", s.FloorSpace),
            ("@Open", s.OpenDate?.Date), ("@Close", s.CloseDate?.Date),
            ("@Remarks", s.Remarks), ("@Order", s.DisplayOrder), ("@Active", s.IsActive));

        _audit.Log(actor, isNew ? "STORE_CREATED" : "STORE_UPDATED", "STORE",
            s.StoreCode, $"{s.StoreName} ({s.StoreTypeName})");
    }

    public void DeleteStore(User actor, string storeCode)
    {
        var used = Convert.ToInt32(_db.Scalar(@"
SELECT (SELECT COUNT(*) FROM dbo.t_store_stock WHERE StoreCode = @Code)
     + (SELECT COUNT(*) FROM dbo.t_store_move WHERE FromStoreCode = @Code OR ToStoreCode = @Code)
     + (SELECT COUNT(*) FROM dbo.t_sales_plan_line WHERE StoreCode = @Code);",
            ("@Code", storeCode)));

        // 在庫や動きが付いた店舗を消すと、過去の売上がどの店のものか分からなくなる。
        // 使わなくなった店舗は「閉店日を入れて無効にする」で残す。
        if (used > 0)
            throw new BusinessException(
                $"この店舗には在庫・動き・計画が {used:N0} 件あるため削除できません。閉店日を入れて無効にしてください。");

        _db.Execute("DELETE FROM dbo.m_store WHERE StoreCode = @Code;", ("@Code", storeCode));
        _audit.Log(actor, "STORE_DELETED", "STORE", storeCode, null);
    }

    /*================================================================
     * 店舗在庫
     *==============================================================*/

    private static StoreStock MapStock(SqlDataReader r) => new()
    {
        StoreCode = Database.GetString(r, "StoreCode"),
        StoreName = Database.GetStringOrNull(r, "StoreName"),
        ProductCode = Database.GetString(r, "ProductCode"),
        ProductName = Database.GetStringOrNull(r, "ProductName"),
        CategoryName = Database.GetStringOrNull(r, "CategoryName"),
        Quantity = Database.GetDecimal(r, "Quantity"),
        UnitCost = Database.GetDecimal(r, "UnitCost"),
        Amount = Database.GetDecimal(r, "Amount"),
        ReceivedQty = Database.GetDecimal(r, "ReceivedQty"),
        SoldQty = Database.GetDecimal(r, "SoldQty"),
        SalesAmount = Database.GetDecimal(r, "SalesAmount"),
        CostAmount = Database.GetDecimal(r, "CostAmount"),
        FirstReceivedAt = Database.GetDateOrNull(r, "FirstReceivedAt"),
        LastSoldAt = Database.GetDateOrNull(r, "LastSoldAt"),
    };

    /// <summary>店舗在庫の一覧。店舗・商品で絞れる。</summary>
    public List<StoreStock> ListStoreStock(string? storeCode = null, string? productCode = null,
                                           bool hideZero = false) => _db.Query(@"
SELECT k.StoreCode, s.StoreName, k.ProductCode, p.ProductName, p.CategoryName,
       k.Quantity, k.UnitCost, k.Amount, k.ReceivedQty, k.SoldQty,
       k.SalesAmount, k.CostAmount, k.FirstReceivedAt, k.LastSoldAt
FROM dbo.t_store_stock k
INNER JOIN dbo.m_store s ON s.StoreCode = k.StoreCode
INNER JOIN dbo.m_product p ON p.ProductCode = k.ProductCode
WHERE (@Store IS NULL OR k.StoreCode = @Store)
  AND (@Product IS NULL OR k.ProductCode LIKE '%' + @Product + '%' OR p.ProductName LIKE '%' + @Product + '%')
  AND (@HideZero = 0 OR k.Quantity <> 0)
ORDER BY s.DisplayOrder, k.StoreCode, k.ProductCode;", MapStock,
        ("@Store", storeCode), ("@Product", productCode), ("@HideZero", hideZero));

    private static StoreMove MapMove(SqlDataReader r) => new()
    {
        MoveId = Database.GetInt(r, "MoveId"),
        MoveDate = Database.GetDate(r, "MoveDate"),
        MoveType = Database.GetString(r, "MoveType"),
        FromStoreCode = Database.GetStringOrNull(r, "FromStoreCode"),
        FromStoreName = Database.GetStringOrNull(r, "FromStoreName"),
        ToStoreCode = Database.GetStringOrNull(r, "ToStoreCode"),
        ToStoreName = Database.GetStringOrNull(r, "ToStoreName"),
        ProductCode = Database.GetString(r, "ProductCode"),
        ProductName = Database.GetStringOrNull(r, "ProductName"),
        Quantity = Database.GetDecimal(r, "Quantity"),
        UnitCost = Database.GetDecimal(r, "UnitCost"),
        Amount = Database.GetDecimal(r, "Amount"),
        SalePrice = Database.GetDecimalOrNull(r, "SalePrice"),
        SaleAmount = Database.GetDecimalOrNull(r, "SaleAmount"),
        SourceType = Database.GetStringOrNull(r, "SourceType"),
        SourceId = Database.GetIntOrNull(r, "SourceId"),
        Description = Database.GetStringOrNull(r, "Description"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByName = Database.GetStringOrNull(r, "CreatedByName"),
    };

    public List<StoreMove> ListMoves(DateTime from, DateTime to,
        string? storeCode = null, string? moveType = null, int max = 500) => _db.Query(@"
SELECT TOP (@Max) m.MoveId, m.MoveDate, m.MoveType,
       m.FromStoreCode, sf.StoreName AS FromStoreName,
       m.ToStoreCode,   st.StoreName AS ToStoreName,
       m.ProductCode, p.ProductName, m.Quantity, m.UnitCost, m.Amount,
       m.SalePrice, m.SaleAmount, m.SourceType, m.SourceId, m.Description,
       m.CreatedAt, u.UserName AS CreatedByName
FROM dbo.t_store_move m
LEFT JOIN dbo.m_store sf ON sf.StoreCode = m.FromStoreCode
LEFT JOIN dbo.m_store st ON st.StoreCode = m.ToStoreCode
LEFT JOIN dbo.m_product p ON p.ProductCode = m.ProductCode
LEFT JOIN dbo.m_user u ON u.UserId = m.CreatedByUserId
WHERE m.MoveDate BETWEEN @From AND @To
  AND (@Store IS NULL OR m.FromStoreCode = @Store OR m.ToStoreCode = @Store)
  AND (@Type IS NULL OR m.MoveType = @Type)
ORDER BY m.MoveDate DESC, m.MoveId DESC;", MapMove,
        ("@From", from.Date), ("@To", to.Date), ("@Store", storeCode),
        ("@Type", moveType), ("@Max", max));

    /*================================================================
     * 出荷・移動・売上
     *==============================================================*/

    /// <summary>
    /// 本部 (倉庫) から店舗へ出荷する。
    /// 本部の在庫を出庫し、その単価のまま店舗在庫へ入れる。
    /// 出荷した数は消化率の分母 (ReceivedQty) に積む。
    /// </summary>
    public decimal ShipToStore(User actor, string storeCode, string productCode,
        decimal quantity, DateTime moveDate, string stockState = Codes.StockFinished,
        string? description = null)
    {
        if (quantity <= 0) throw new BusinessException("出荷数は 0 より大きい値にしてください。");
        var store = GetStore(storeCode) ?? throw new BusinessException("店舗が見つかりません。");
        if (!store.IsActive) throw new BusinessException($"{store.StoreName} は無効になっています。");
        if (store.IsClosedOn(moveDate))
            throw new BusinessException($"{store.StoreName} は {store.CloseDate:yyyy-MM-dd} に閉店しています。");

        return _db.InTransaction((con, tx) =>
        {
            // 本部から出す。足りなければここで止まる (店舗在庫は増えない)
            var unitCost = InventoryService.IssueInternal(con, tx, actor, productCode, stockState,
                quantity, moveDate, "STORE_SHIP", null,
                description ?? $"{store.StoreName} へ出荷");

            var amount = decimal.Round(quantity * unitCost, 2, MidpointRounding.AwayFromZero);

            AddStoreStock(con, tx, storeCode, productCode, quantity, amount,
                receivedDelta: quantity, soldDelta: 0, salesDelta: 0, costDelta: 0,
                receivedAt: moveDate, soldAt: null);

            InsertMove(con, tx, actor, moveDate, Codes.SMoveShip, null, storeCode,
                productCode, quantity, unitCost, amount, null, null,
                description ?? $"本部 → {store.StoreName}");

            AuditService.Log(con, tx, actor, "STORE_SHIPPED", "STORE_STOCK",
                $"{storeCode}/{productCode}", $"{quantity:N0} @ {unitCost:N2}");
            return unitCost;
        });
    }

    /// <summary>店舗から店舗へ移す。売れている店へ在庫を寄せるための操作。</summary>
    public void TransferBetweenStores(User actor, string fromStoreCode, string toStoreCode,
        string productCode, decimal quantity, DateTime moveDate, string? description = null)
    {
        if (quantity <= 0) throw new BusinessException("移動数は 0 より大きい値にしてください。");
        if (string.Equals(fromStoreCode, toStoreCode, StringComparison.OrdinalIgnoreCase))
            throw new BusinessException("同じ店舗へは移動できません。");

        var from = GetStore(fromStoreCode) ?? throw new BusinessException("移動元の店舗が見つかりません。");
        var to = GetStore(toStoreCode) ?? throw new BusinessException("移動先の店舗が見つかりません。");
        if (to.IsClosedOn(moveDate))
            throw new BusinessException($"{to.StoreName} は {to.CloseDate:yyyy-MM-dd} に閉店しています。");

        _db.InTransaction((con, tx) =>
        {
            var stock = LoadStoreStock(con, tx, fromStoreCode, productCode);
            if (stock.Quantity < quantity)
                throw new BusinessException(
                    $"{from.StoreName} の在庫が足りません。在庫 {stock.Quantity:N0} / 移動 {quantity:N0}");

            var amount = decimal.Round(quantity * stock.UnitCost, 2, MidpointRounding.AwayFromZero);

            // 移動元は減らすだけ。投入数 (ReceivedQty) も一緒に減らさないと、
            // 移した店の消化率が「入れていないのに売れた」形で 100% を超える
            AddStoreStock(con, tx, fromStoreCode, productCode, -quantity, -amount,
                receivedDelta: -quantity, soldDelta: 0, salesDelta: 0, costDelta: 0,
                receivedAt: null, soldAt: null);

            AddStoreStock(con, tx, toStoreCode, productCode, quantity, amount,
                receivedDelta: quantity, soldDelta: 0, salesDelta: 0, costDelta: 0,
                receivedAt: moveDate, soldAt: null);

            InsertMove(con, tx, actor, moveDate, Codes.SMoveTransfer, fromStoreCode, toStoreCode,
                productCode, quantity, stock.UnitCost, amount, null, null,
                description ?? $"{from.StoreName} → {to.StoreName}");

            AuditService.Log(con, tx, actor, "STORE_TRANSFERRED", "STORE_STOCK",
                $"{fromStoreCode}→{toStoreCode}/{productCode}", $"{quantity:N0}");
        });
    }

    /// <summary>店舗から本部へ戻す (返品)。</summary>
    public void ReturnToWarehouse(User actor, string storeCode, string productCode,
        decimal quantity, DateTime moveDate, string stockState = Codes.StockFinished,
        string? description = null)
    {
        if (quantity <= 0) throw new BusinessException("返品数は 0 より大きい値にしてください。");
        var store = GetStore(storeCode) ?? throw new BusinessException("店舗が見つかりません。");

        _db.InTransaction((con, tx) =>
        {
            var stock = LoadStoreStock(con, tx, storeCode, productCode);
            if (stock.Quantity < quantity)
                throw new BusinessException(
                    $"{store.StoreName} の在庫が足りません。在庫 {stock.Quantity:N0} / 返品 {quantity:N0}");

            var amount = decimal.Round(quantity * stock.UnitCost, 2, MidpointRounding.AwayFromZero);

            AddStoreStock(con, tx, storeCode, productCode, -quantity, -amount,
                receivedDelta: -quantity, soldDelta: 0, salesDelta: 0, costDelta: 0,
                receivedAt: null, soldAt: null);

            InventoryService.ReceiveInternal(con, tx, actor, productCode, stockState,
                quantity, stock.UnitCost, moveDate, "STORE_RETURN", null,
                description ?? $"{store.StoreName} から返品");

            InsertMove(con, tx, actor, moveDate, Codes.SMoveReturn, storeCode, null,
                productCode, quantity, stock.UnitCost, amount, null, null,
                description ?? $"{store.StoreName} → 本部");

            AuditService.Log(con, tx, actor, "STORE_RETURNED", "STORE_STOCK",
                $"{storeCode}/{productCode}", $"{quantity:N0}");
        });
    }

    /// <summary>
    /// 店頭で売れたぶんを登録する。
    /// 売価は値引きすることがあるので、商品マスタの標準売価ではなく実際の値を受け取る。
    /// </summary>
    public decimal RegisterSale(User actor, string storeCode, string productCode,
        decimal quantity, decimal salePrice, DateTime moveDate, string? description = null)
    {
        if (quantity <= 0) throw new BusinessException("販売数は 0 より大きい値にしてください。");
        if (salePrice < 0) throw new BusinessException("売価に負の値は入力できません。");

        var store = GetStore(storeCode) ?? throw new BusinessException("店舗が見つかりません。");

        return _db.InTransaction((con, tx) =>
        {
            var stock = LoadStoreStock(con, tx, storeCode, productCode);
            if (stock.Quantity < quantity)
                throw new BusinessException(
                    $"{store.StoreName} の在庫が足りません。在庫 {stock.Quantity:N0} / 販売 {quantity:N0}");

            var cost = decimal.Round(quantity * stock.UnitCost, 2, MidpointRounding.AwayFromZero);
            var sales = decimal.Round(quantity * salePrice, 2, MidpointRounding.AwayFromZero);

            AddStoreStock(con, tx, storeCode, productCode, -quantity, -cost,
                receivedDelta: 0, soldDelta: quantity, salesDelta: sales, costDelta: cost,
                receivedAt: null, soldAt: moveDate);

            InsertMove(con, tx, actor, moveDate, Codes.SMoveSale, storeCode, null,
                productCode, quantity, stock.UnitCost, cost, salePrice, sales,
                description ?? $"{store.StoreName} 店頭売上");

            AuditService.Log(con, tx, actor, "STORE_SOLD", "STORE_STOCK",
                $"{storeCode}/{productCode}", $"{quantity:N0} × {salePrice:N0} = {sales:N0}");

            return sales - cost;   // 粗利
        });
    }

    /// <summary>棚卸で店舗の数量を合わせる。</summary>
    public decimal AdjustStoreStock(User actor, string storeCode, string productCode,
        decimal actualQuantity, DateTime moveDate, string reason)
    {
        if (actualQuantity < 0) throw new BusinessException("実地数量に負の値は入力できません。");
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("棚卸調整の理由を入力してください。");

        return _db.InTransaction((con, tx) =>
        {
            var stock = LoadStoreStock(con, tx, storeCode, productCode);
            var diff = actualQuantity - stock.Quantity;
            if (diff == 0) throw new BusinessException("帳簿数量と一致しているため、調整は不要です。");

            var amount = decimal.Round(diff * stock.UnitCost, 2, MidpointRounding.AwayFromZero);

            // 棚卸の差は投入数には触らない。
            // 数え間違いや紛失を「店に入れた数」に混ぜると、消化率の意味が変わる
            AddStoreStock(con, tx, storeCode, productCode, diff, amount,
                receivedDelta: 0, soldDelta: 0, salesDelta: 0, costDelta: 0,
                receivedAt: null, soldAt: null);

            InsertMove(con, tx, actor, moveDate, Codes.SMoveAdjust, storeCode, null,
                productCode, diff, stock.UnitCost, amount, null, null, reason.Trim());

            AuditService.Log(con, tx, actor, "STORE_ADJUSTED", "STORE_STOCK",
                $"{storeCode}/{productCode}", $"{stock.Quantity:N0} → {actualQuantity:N0} ({reason.Trim()})");
            return diff;
        });
    }

    /*----------------------------------------------------------------
     * 店舗在庫の読み書き (トランザクション内)
     *--------------------------------------------------------------*/

    private static StoreStock LoadStoreStock(SqlConnection con, SqlTransaction tx,
        string storeCode, string productCode)
    {
        var row = Database.QueryFirst(con, tx, @"
SELECT Quantity, UnitCost, Amount FROM dbo.t_store_stock WITH (UPDLOCK, HOLDLOCK)
WHERE StoreCode = @Store AND ProductCode = @Product;",
            r => new StoreStock
            {
                StoreCode = storeCode,
                ProductCode = productCode,
                Quantity = r.GetDecimal(0),
                UnitCost = r.GetDecimal(1),
                Amount = r.GetDecimal(2),
            }, ("@Store", storeCode), ("@Product", productCode));

        return row ?? new StoreStock { StoreCode = storeCode, ProductCode = productCode };
    }

    /// <summary>
    /// 店舗在庫に差分を足す。単価は金額 ÷ 数量で持ち直す (移動平均)。
    /// 数量が 0 になったときは、直前の単価を残す。次に入ってくるまでの目安になる。
    /// </summary>
    private static void AddStoreStock(SqlConnection con, SqlTransaction tx,
        string storeCode, string productCode, decimal qtyDelta, decimal amountDelta,
        decimal receivedDelta, decimal soldDelta, decimal salesDelta, decimal costDelta,
        DateTime? receivedAt, DateTime? soldAt)
    {
        var current = LoadStoreStock(con, tx, storeCode, productCode);

        var newQty = current.Quantity + qtyDelta;
        var newAmount = current.Amount + amountDelta;
        if (newQty == 0) newAmount = 0;

        var newUnitCost = newQty > 0
            ? decimal.Round(newAmount / newQty, 4, MidpointRounding.AwayFromZero)
            : current.UnitCost;

        Database.Execute(con, tx, @"
MERGE dbo.t_store_stock WITH (HOLDLOCK) AS t
USING (SELECT @Store AS StoreCode, @Product AS ProductCode) AS s
    ON t.StoreCode = s.StoreCode AND t.ProductCode = s.ProductCode
WHEN MATCHED THEN UPDATE SET
    Quantity = @Qty, UnitCost = @Cost, Amount = @Amount,
    ReceivedQty = t.ReceivedQty + @Recv, SoldQty = t.SoldQty + @Sold,
    SalesAmount = t.SalesAmount + @Sales, CostAmount = t.CostAmount + @CostAmt,
    FirstReceivedAt = COALESCE(t.FirstReceivedAt, @RecvAt),
    LastSoldAt = COALESCE(@SoldAt, t.LastSoldAt),
    UpdatedAt = SYSDATETIME()
WHEN NOT MATCHED THEN INSERT
    (StoreCode, ProductCode, Quantity, UnitCost, Amount,
     ReceivedQty, SoldQty, SalesAmount, CostAmount, FirstReceivedAt, LastSoldAt)
    VALUES (@Store, @Product, @Qty, @Cost, @Amount,
            @Recv, @Sold, @Sales, @CostAmt, @RecvAt, @SoldAt);",
            ("@Store", storeCode), ("@Product", productCode),
            ("@Qty", newQty), ("@Cost", newUnitCost), ("@Amount", newAmount),
            ("@Recv", receivedDelta), ("@Sold", soldDelta),
            ("@Sales", salesDelta), ("@CostAmt", costDelta),
            ("@RecvAt", receivedAt?.Date), ("@SoldAt", soldAt?.Date));
    }

    private static void InsertMove(SqlConnection con, SqlTransaction tx, User actor,
        DateTime moveDate, string moveType, string? fromStore, string? toStore,
        string productCode, decimal quantity, decimal unitCost, decimal amount,
        decimal? salePrice, decimal? saleAmount, string? description)
        => Database.Execute(con, tx, @"
INSERT INTO dbo.t_store_move
 (MoveDate, MoveType, FromStoreCode, ToStoreCode, ProductCode, Quantity, UnitCost, Amount,
  SalePrice, SaleAmount, Description, CreatedByUserId)
VALUES (@Date, @Type, @From, @To, @Product, @Qty, @Cost, @Amount,
        @Price, @Sale, @Desc, @User);",
            ("@Date", moveDate.Date), ("@Type", moveType), ("@From", fromStore), ("@To", toStore),
            ("@Product", productCode), ("@Qty", quantity), ("@Cost", unitCost), ("@Amount", amount),
            ("@Price", salePrice), ("@Sale", saleAmount), ("@Desc", description),
            ("@User", actor.UserId));

    /*================================================================
     * 販売計画
     *==============================================================*/

    private const string PlanSelect = @"
SELECT p.PlanId, p.PlanNo, p.Title, p.PlanFrom, p.PlanTo, p.Status,
       p.FixedAt, uf.UserName AS FixedByName, p.ProductionPlanId, pp.PlanNo AS ProductionPlanNo,
       p.ReleasedAt, p.Remarks, p.CreatedAt, uc.UserName AS CreatedByName
FROM dbo.t_sales_plan p
LEFT JOIN dbo.m_user uf ON uf.UserId = p.FixedByUserId
LEFT JOIN dbo.m_user uc ON uc.UserId = p.CreatedByUserId
LEFT JOIN dbo.t_production_plan pp ON pp.PlanId = p.ProductionPlanId";

    private static SalesPlan MapPlan(SqlDataReader r) => new()
    {
        PlanId = Database.GetInt(r, "PlanId"),
        PlanNo = Database.GetString(r, "PlanNo"),
        Title = Database.GetString(r, "Title"),
        PlanFrom = Database.GetDate(r, "PlanFrom"),
        PlanTo = Database.GetDate(r, "PlanTo"),
        Status = Database.GetString(r, "Status"),
        FixedAt = Database.GetDateOrNull(r, "FixedAt"),
        FixedByName = Database.GetStringOrNull(r, "FixedByName"),
        ProductionPlanId = Database.GetIntOrNull(r, "ProductionPlanId"),
        ProductionPlanNo = Database.GetStringOrNull(r, "ProductionPlanNo"),
        ReleasedAt = Database.GetDateOrNull(r, "ReleasedAt"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByName = Database.GetStringOrNull(r, "CreatedByName"),
    };

    public List<SalesPlan> ListPlans(string? status = null) => _db.Query(PlanSelect + @"
WHERE (@Status IS NULL OR p.Status = @Status)
ORDER BY p.PlanFrom DESC, p.PlanId DESC;", MapPlan, ("@Status", status));

    public SalesPlan? GetPlan(int planId)
    {
        var plan = _db.QueryFirst(PlanSelect + " WHERE p.PlanId = @Id;", MapPlan, ("@Id", planId));
        if (plan is not null) plan.Lines = ListPlanLines(planId);
        return plan;
    }

    public List<SalesPlanLine> ListPlanLines(int planId) => _db.Query(@"
SELECT l.PlanLineId, l.PlanId, l.[LineNo], l.StoreCode, s.StoreName,
       l.ProductCode, p.ProductName, l.TargetMonth, l.PlanQty, l.PlanPrice, l.PlanAmount,
       l.ReleasedQty, l.Remarks
FROM dbo.t_sales_plan_line l
LEFT JOIN dbo.m_store s ON s.StoreCode = l.StoreCode
LEFT JOIN dbo.m_product p ON p.ProductCode = l.ProductCode
WHERE l.PlanId = @Id
ORDER BY l.[LineNo];",
        r => new SalesPlanLine
        {
            PlanLineId = Database.GetInt(r, "PlanLineId"),
            PlanId = Database.GetInt(r, "PlanId"),
            LineNo = Database.GetInt(r, "LineNo"),
            StoreCode = Database.GetStringOrNull(r, "StoreCode"),
            StoreName = Database.GetStringOrNull(r, "StoreName"),
            ProductCode = Database.GetString(r, "ProductCode"),
            ProductName = Database.GetStringOrNull(r, "ProductName"),
            TargetMonth = Database.GetString(r, "TargetMonth"),
            PlanQty = Database.GetDecimal(r, "PlanQty"),
            PlanPrice = Database.GetDecimal(r, "PlanPrice"),
            PlanAmount = Database.GetDecimal(r, "PlanAmount"),
            ReleasedQty = Database.GetDecimal(r, "ReleasedQty"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
        }, ("@Id", planId));

    public int SavePlan(User actor, SalesPlan p)
    {
        if (string.IsNullOrWhiteSpace(p.Title)) throw new BusinessException("計画の名称を入力してください。");
        if (p.PlanTo < p.PlanFrom) throw new BusinessException("計画期間の終了日は開始日以降にしてください。");
        if (p.PlanId > 0 && !p.IsEditable) throw new BusinessException("確定した計画は変更できません。");

        foreach (var l in p.Lines)
        {
            if (string.IsNullOrWhiteSpace(l.ProductCode))
                throw new BusinessException("商品を選んでいない行があります。");
            if (l.PlanQty <= 0)
                throw new BusinessException($"{l.ProductName ?? l.ProductCode} : 計画数は 1 以上で入力してください。");
            if (!IsValidMonth(l.TargetMonth))
                throw new BusinessException($"{l.ProductName ?? l.ProductCode} : 対象月は yyyy-MM の形で入力してください。");

            // 計画期間の外の月を入れると、生産計画へ展開したときに
            // 期間外の完成希望日になって生産計画側の検証で落ちる
            var due = l.DueDate;
            if (due < new DateTime(p.PlanFrom.Year, p.PlanFrom.Month, 1) || due > p.PlanTo)
                throw new BusinessException(
                    $"{l.ProductName ?? l.ProductCode} : 対象月 {l.TargetMonth} が計画期間の外です。");
        }

        return _db.InTransaction((con, tx) =>
        {
            if (p.PlanId > 0)
            {
                Database.Execute(con, tx, @"
UPDATE dbo.t_sales_plan
SET Title = @Title, PlanFrom = @From, PlanTo = @To, Remarks = @Remarks, UpdatedAt = SYSDATETIME()
WHERE PlanId = @Id;",
                    ("@Id", p.PlanId), ("@Title", p.Title.Trim()),
                    ("@From", p.PlanFrom.Date), ("@To", p.PlanTo.Date), ("@Remarks", p.Remarks));

                Database.Execute(con, tx,
                    "DELETE FROM dbo.t_sales_plan_line WHERE PlanId = @Id;", ("@Id", p.PlanId));
            }
            else
            {
                p.PlanNo = NumberGenerator.NextByPrefix(con, tx, "SPL", p.PlanFrom);
                p.PlanId = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_sales_plan (PlanNo, Title, PlanFrom, PlanTo, Status, Remarks, CreatedByUserId)
OUTPUT INSERTED.PlanId
VALUES (@No, @Title, @From, @To, @Status, @Remarks, @User);",
                    ("@No", p.PlanNo), ("@Title", p.Title.Trim()),
                    ("@From", p.PlanFrom.Date), ("@To", p.PlanTo.Date),
                    ("@Status", Codes.PlanDraft), ("@Remarks", p.Remarks), ("@User", actor.UserId)));
            }

            var no = 0;
            foreach (var l in p.Lines)
            {
                no++;
                var amount = l.PlanAmount != 0
                    ? l.PlanAmount
                    : decimal.Round(l.PlanQty * l.PlanPrice, 2, MidpointRounding.AwayFromZero);

                Database.Execute(con, tx, @"
INSERT INTO dbo.t_sales_plan_line
 (PlanId, [LineNo], StoreCode, ProductCode, TargetMonth, PlanQty, PlanPrice, PlanAmount, Remarks)
VALUES (@Id, @No, @Store, @Product, @Month, @Qty, @Price, @Amount, @Remarks);",
                    ("@Id", p.PlanId), ("@No", no),
                    ("@Store", string.IsNullOrWhiteSpace(l.StoreCode) ? null : l.StoreCode),
                    ("@Product", l.ProductCode), ("@Month", l.TargetMonth),
                    ("@Qty", l.PlanQty), ("@Price", l.PlanPrice), ("@Amount", amount),
                    ("@Remarks", l.Remarks));
            }

            AuditService.Log(con, tx, actor, "SALES_PLAN_SAVED", "SALES_PLAN",
                p.PlanId.ToString(), $"{p.PlanNo} {p.Title} 明細 {p.Lines.Count} 件");
            return p.PlanId;
        });
    }

    private static bool IsValidMonth(string? month) =>
        month is { Length: 7 } && month[4] == '-'
        && DateTime.TryParse(month + "-01", out _);

    public void FixPlan(User actor, int planId)
    {
        var p = GetPlan(planId) ?? throw new BusinessException("販売計画が見つかりません。");
        if (p.Status != Codes.PlanDraft) throw new BusinessException("作成中の計画だけ確定できます。");
        if (p.Lines.Count == 0) throw new BusinessException("明細が 1 行もありません。");

        _db.Execute(@"
UPDATE dbo.t_sales_plan
SET Status = @Status, FixedAt = SYSDATETIME(), FixedByUserId = @User, UpdatedAt = SYSDATETIME()
WHERE PlanId = @Id;",
            ("@Id", planId), ("@Status", Codes.PlanFixed), ("@User", actor.UserId));

        _audit.Log(actor, "SALES_PLAN_FIXED", "SALES_PLAN", planId.ToString(), p.PlanNo);
    }

    public void DeletePlan(User actor, int planId)
    {
        var p = GetPlan(planId) ?? throw new BusinessException("販売計画が見つかりません。");
        if (p.Status != Codes.PlanDraft) throw new BusinessException("作成中の計画だけ削除できます。");
        if (p.IsReleased) throw new BusinessException("生産計画へ展開済みの計画は削除できません。");

        _db.Execute("DELETE FROM dbo.t_sales_plan WHERE PlanId = @Id;", ("@Id", planId));
        _audit.Log(actor, "SALES_PLAN_DELETED", "SALES_PLAN", planId.ToString(), p.PlanNo);
    }

    /*================================================================
     * 販売計画 → 生産計画
     *==============================================================*/

    /// <summary>
    /// 正味所要量を計算する (保存はしない)。画面で内訳を見せるために使う。
    ///
    ///   正味 = 販売計画 − 本部在庫 − 店舗在庫 + 安全在庫
    ///
    /// マイナスになったものは作らない。
    /// ロットの単位があるときは、その倍数へ切り上げる。
    /// </summary>
    public List<SalesPlanNetLine> CalculateNet(int planId)
    {
        var lines = ListPlanLines(planId);
        var useSafety = UseSafetyStock;

        // 商品ごと・月ごとにまとめる。
        // 店舗別に計画していても、作るのは 1 か所なので合算して考える
        var grouped = lines
            .GroupBy(l => (l.ProductCode, l.TargetMonth))
            .OrderBy(g => g.Key.TargetMonth)
            .ThenBy(g => g.Key.ProductCode)
            .ToList();

        if (grouped.Count == 0) return new List<SalesPlanNetLine>();

        var stockByProduct = _db.Query(@"
SELECT p.ProductCode, p.ProductName, p.SafetyStock, p.LotSize,
       ISNULL(w.Qty, 0) AS WarehouseQty, ISNULL(s.Qty, 0) AS StoreQty
FROM dbo.m_product p
LEFT JOIN (SELECT ProductCode, SUM(Quantity) AS Qty FROM dbo.t_inventory GROUP BY ProductCode) w
       ON w.ProductCode = p.ProductCode
LEFT JOIN (SELECT ProductCode, SUM(Quantity) AS Qty FROM dbo.t_store_stock GROUP BY ProductCode) s
       ON s.ProductCode = p.ProductCode;",
            r => (Code: Database.GetString(r, "ProductCode"),
                  Name: Database.GetString(r, "ProductName"),
                  Safety: Database.GetDecimal(r, "SafetyStock"),
                  Lot: Database.GetDecimal(r, "LotSize"),
                  Warehouse: Database.GetDecimal(r, "WarehouseQty"),
                  Store: Database.GetDecimal(r, "StoreQty")))
            .ToDictionary(x => x.Code, StringComparer.OrdinalIgnoreCase);

        /* 在庫は 1 つしか無いのに、月が 2 つあると同じ在庫で 2 回引いてしまう。
           前の月で使ったぶんを覚えておいて、残りだけを次の月に回す。 */
        var remaining = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

        /* 安全在庫は「常に持っておきたい量」なので、期間の最初の月に 1 度だけ足す。
           毎月足すと、3 か月の計画で安全在庫を 3 回作ることになる。 */
        var safetyDone = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var result = new List<SalesPlanNetLine>();
        foreach (var g in grouped)
        {
            var (code, month) = g.Key;
            stockByProduct.TryGetValue(code, out var info);

            if (!remaining.TryGetValue(code, out var stock))
            {
                stock = info.Warehouse + info.Store;
                remaining[code] = stock;
            }

            var planQty = g.Sum(l => l.PlanQty);
            var safety = useSafety && safetyDone.Add(code) ? info.Safety : 0m;

            var used = Math.Min(stock, planQty);
            remaining[code] = stock - used;

            var raw = planQty - used + safety;
            var net = raw <= 0 ? 0m : RoundUpToLot(raw, info.Lot);

            result.Add(new SalesPlanNetLine
            {
                ProductCode = code,
                ProductName = info.Name ?? g.First().ProductName,
                TargetMonth = month,
                PlanQty = planQty,
                WarehouseQty = info.Warehouse,
                StoreQty = info.Store,
                SafetyStock = safety,
                LotSize = info.Lot,
                RawNetQty = raw,
                NetQty = net,
            });
        }

        return result;
    }

    /// <summary>ロットの単位へ切り上げる。単位が 0 以下なら切り上げない。</summary>
    public static decimal RoundUpToLot(decimal quantity, decimal lotSize)
    {
        if (lotSize <= 0) return quantity;
        var lots = Math.Ceiling(quantity / lotSize);
        return lots * lotSize;
    }

    /// <summary>
    /// 確定した販売計画を生産計画へ展開する。
    /// 作らなくてよい行 (在庫でまかなえる) は飛ばす。
    /// </summary>
    public SalesPlanReleaseResult ReleaseToProduction(User actor, int planId, string deptCode)
    {
        var plan = GetPlan(planId) ?? throw new BusinessException("販売計画が見つかりません。");
        if (plan.Status != Codes.PlanFixed)
            throw new BusinessException("確定した販売計画だけ生産計画へ展開できます。");
        if (plan.IsReleased)
            throw new BusinessException($"この計画は既に生産計画 {plan.ProductionPlanNo} へ展開済みです。");
        if (string.IsNullOrWhiteSpace(deptCode))
            throw new BusinessException("生産計画を作る部門を選んでください。");

        var net = CalculateNet(planId);
        var targets = net.Where(n => !n.IsCovered).ToList();
        if (targets.Count == 0)
            throw new BusinessException("いまの在庫ですべてまかなえるため、作る必要がありません。");

        // 展開した明細から販売計画の行を辿れるよう、商品と月の組で代表行を持っておく
        var lineByKey = plan.Lines
            .GroupBy(l => (l.ProductCode, l.TargetMonth))
            .ToDictionary(g => g.Key, g => g.OrderBy(l => l.LineNo).First().PlanLineId);

        return _db.InTransaction((con, tx) =>
        {
            var planNo = NumberGenerator.NextByPrefix(con, tx, "MPS", plan.PlanFrom);

            var productionPlanId = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_production_plan
 (PlanNo, Title, DeptCode, PlanFrom, PlanTo, Bucket, Status, Remarks, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.PlanId
VALUES (@No, @Title, @Dept, @From, @To, @Bucket, @Status, @Remarks, @User, @User);",
                ("@No", planNo), ("@Title", $"{plan.Title} (販売計画 {plan.PlanNo} から)"),
                ("@Dept", deptCode), ("@From", plan.PlanFrom.Date), ("@To", plan.PlanTo.Date),
                ("@Bucket", Codes.BucketMonth), ("@Status", Codes.PlanDraft),
                ("@Remarks", $"販売計画 {plan.PlanNo} を展開 (在庫と安全在庫を差し引いた正味所要量)"),
                ("@User", actor.UserId)));

            var no = 0;
            foreach (var t in targets)
            {
                no++;
                lineByKey.TryGetValue((t.ProductCode, t.TargetMonth), out var salesPlanLineId);

                var due = DateTime.TryParse(t.TargetMonth + "-01", out var d)
                    ? new DateTime(d.Year, d.Month, DateTime.DaysInMonth(d.Year, d.Month))
                    : plan.PlanTo;
                if (due > plan.PlanTo) due = plan.PlanTo;

                Database.Execute(con, tx, @"
INSERT INTO dbo.t_production_plan_line
 (PlanId, [LineNo], ProductCode, DueDate, PlanQty, DemandType, ReleasedQty, SalesPlanLineId, Remarks)
VALUES (@Id, @No, @Product, @Due, @Qty, @Type, 0, @SalesLine, @Remarks);",
                    ("@Id", productionPlanId), ("@No", no), ("@Product", t.ProductCode),
                    ("@Due", due.Date), ("@Qty", t.NetQty), ("@Type", Codes.DemandSalesPlan),
                    ("@SalesLine", salesPlanLineId > 0 ? salesPlanLineId : null),
                    ("@Remarks", t.Reason));

                if (salesPlanLineId > 0)
                {
                    Database.Execute(con, tx, @"
UPDATE dbo.t_sales_plan_line SET ReleasedQty = @Qty WHERE PlanLineId = @Id;",
                        ("@Id", salesPlanLineId), ("@Qty", t.NetQty));
                }
            }

            Database.Execute(con, tx, @"
UPDATE dbo.t_sales_plan
SET ProductionPlanId = @Pid, ReleasedAt = SYSDATETIME(), UpdatedAt = SYSDATETIME()
WHERE PlanId = @Id;", ("@Id", planId), ("@Pid", productionPlanId));

            AuditService.Log(con, tx, actor, "SALES_PLAN_RELEASED", "SALES_PLAN",
                planId.ToString(), $"{plan.PlanNo} → 生産計画 {planNo} ({targets.Count} 行)");

            return new SalesPlanReleaseResult
            {
                ProductionPlanId = productionPlanId,
                ProductionPlanNo = planNo,
                Lines = net,
            };
        });
    }

    /*================================================================
     * 製造原価 → 商品原価
     *==============================================================*/

    /// <summary>
    /// 完成したロットがあるのに、商品の標準原価が古いままのものを探す。
    /// 差が 0 のものは出さない (押す意味が無い)。
    /// </summary>
    public List<ProductCostCandidate> ListCostCandidates(string method)
    {
        var rows = _db.Query(@"
SELECT p.ProductCode, p.ProductName, p.StandardCost,
       COUNT(l.LotId)        AS LotCount,
       SUM(l.CompletedQty)   AS CompletedQty,
       SUM(l.TotalCost)      AS TotalCost
FROM dbo.m_product p
INNER JOIN dbo.t_lot l ON l.ProductCode = p.ProductCode
WHERE l.Status = @Finished AND l.CompletedQty > 0
GROUP BY p.ProductCode, p.ProductName, p.StandardCost
ORDER BY p.ProductCode;",
            r => new ProductCostCandidate
            {
                ProductCode = Database.GetString(r, "ProductCode"),
                ProductName = Database.GetString(r, "ProductName"),
                StandardCost = Database.GetDecimal(r, "StandardCost"),
                LotCount = Database.GetInt(r, "LotCount"),
                CompletedQty = Database.GetDecimal(r, "CompletedQty"),
                AverageUnitCost = Database.GetDecimal(r, "CompletedQty") == 0
                    ? 0
                    : decimal.Round(Database.GetDecimal(r, "TotalCost") / Database.GetDecimal(r, "CompletedQty"),
                                    4, MidpointRounding.AwayFromZero),
            }, ("@Finished", Codes.LotFinished));

        foreach (var c in rows)
        {
            var latest = _db.QueryFirst(@"
SELECT TOP 1 LotId, LotNo, FinishDate, UnitCost
FROM dbo.t_lot
WHERE ProductCode = @Code AND Status = @Finished AND CompletedQty > 0
ORDER BY FinishDate DESC, LotId DESC;",
                r => (Id: Database.GetInt(r, "LotId"),
                      No: Database.GetString(r, "LotNo"),
                      Finish: Database.GetDateOrNull(r, "FinishDate"),
                      Cost: Database.GetDecimal(r, "UnitCost")),
                ("@Code", c.ProductCode), ("@Finished", Codes.LotFinished));

            c.LatestLotId = latest.Id == 0 ? null : latest.Id;
            c.LatestLotNo = latest.No;
            c.LatestFinishDate = latest.Finish;
            c.LatestUnitCost = latest.Cost;
        }

        return rows.Where(c => c.DiffFor(method) != 0).ToList();
    }

    /// <summary>
    /// 製造ロットの原価を商品の標準原価へ引き継ぐ。
    /// 上書き前の値を残すので、あとから「いつ、どのロットで変えたか」を追える。
    /// </summary>
    public ProductCostApply ApplyCost(User actor, string productCode, string method, string? remarks = null)
    {
        if (actor.RoleCode is not (Codes.RoleAccounting or Codes.RoleAdmin))
            throw new BusinessException("原価の引き継ぎは経理またはシステム管理者が行います。");

        var candidate = ListCostCandidates(method)
            .FirstOrDefault(c => string.Equals(c.ProductCode, productCode, StringComparison.OrdinalIgnoreCase))
            ?? throw new BusinessException("引き継ぐ完成ロットがありません。");

        var after = candidate.NewCostFor(method);

        return _db.InTransaction((con, tx) =>
        {
            Database.Execute(con, tx, @"
UPDATE dbo.m_product SET StandardCost = @Cost, UpdatedAt = SYSDATETIME() WHERE ProductCode = @Code;",
                ("@Code", productCode), ("@Cost", after));

            var id = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_product_cost
 (ProductCode, LotId, LotNo, CompletedQty, LotUnitCost, BeforeCost, AfterCost, Method, Remarks, AppliedByUserId)
OUTPUT INSERTED.CostId
VALUES (@Code, @LotId, @LotNo, @Qty, @LotCost, @Before, @After, @Method, @Remarks, @User);",
                ("@Code", productCode), ("@LotId", candidate.LatestLotId), ("@LotNo", candidate.LatestLotNo),
                ("@Qty", candidate.CompletedQty), ("@LotCost", candidate.LatestUnitCost),
                ("@Before", candidate.StandardCost), ("@After", after),
                ("@Method", method), ("@Remarks", remarks), ("@User", actor.UserId)));

            AuditService.Log(con, tx, actor, "PRODUCT_COST_APPLIED", "PRODUCT", productCode,
                $"{candidate.StandardCost:N2} → {after:N2} ({Codes.CostMethodName(method)})");

            return new ProductCostApply
            {
                CostId = id,
                ProductCode = productCode,
                ProductName = candidate.ProductName,
                AppliedAt = DateTime.Now,
                LotId = candidate.LatestLotId,
                LotNo = candidate.LatestLotNo,
                CompletedQty = candidate.CompletedQty,
                LotUnitCost = candidate.LatestUnitCost,
                BeforeCost = candidate.StandardCost,
                AfterCost = after,
                Method = method,
                Remarks = remarks,
                AppliedByName = actor.UserName,
            };
        });
    }

    public List<ProductCostApply> ListCostHistory(int max = 200) => _db.Query(@"
SELECT TOP (@Max) c.CostId, c.ProductCode, p.ProductName, c.AppliedAt, c.LotId, c.LotNo,
       c.CompletedQty, c.LotUnitCost, c.BeforeCost, c.AfterCost, c.Method, c.Remarks,
       u.UserName AS AppliedByName
FROM dbo.t_product_cost c
LEFT JOIN dbo.m_product p ON p.ProductCode = c.ProductCode
LEFT JOIN dbo.m_user u ON u.UserId = c.AppliedByUserId
ORDER BY c.AppliedAt DESC, c.CostId DESC;",
        r => new ProductCostApply
        {
            CostId = Database.GetInt(r, "CostId"),
            ProductCode = Database.GetString(r, "ProductCode"),
            ProductName = Database.GetStringOrNull(r, "ProductName"),
            AppliedAt = Database.GetDate(r, "AppliedAt"),
            LotId = Database.GetIntOrNull(r, "LotId"),
            LotNo = Database.GetStringOrNull(r, "LotNo"),
            CompletedQty = Database.GetDecimal(r, "CompletedQty"),
            LotUnitCost = Database.GetDecimal(r, "LotUnitCost"),
            BeforeCost = Database.GetDecimal(r, "BeforeCost"),
            AfterCost = Database.GetDecimal(r, "AfterCost"),
            Method = Database.GetString(r, "Method"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
            AppliedByName = Database.GetStringOrNull(r, "AppliedByName"),
        }, ("@Max", max));

    /*================================================================
     * 消化率・粗利
     *==============================================================*/

    /// <summary>
    /// 期間の店舗売上から、店舗別と商品別のまとめを作る。
    ///
    /// 売上・原価・粗利は<b>期間のぶん</b>。
    /// 投入数・販売数・消化率は<b>期末までの累計</b>で出す。
    ///
    /// ここを揃えて期間で切ると、先月入れて今月売れた商品が
    /// 「投入 0 / 販売 229 / 消化率 4,580%」になる。
    /// 店に入れた日と売れた日は同じ月とはかぎらないので、
    /// 分母を期間で切った時点で消化率は意味を失う。
    /// 累計で見れば 残り = 分母 − 分子 が実際の在庫と一致する。
    /// </summary>
    public SellThroughResult SellThrough(DateTime from, DateTime to, string? storeCode = null)
    {
        var result = new SellThroughResult
        {
            From = from.Date,
            To = to.Date,
            WarnPercent = WarnPercent,
        };

        const string Sql = @"
SELECT {0} AS GroupKey, {1} AS GroupLabel, {2} AS SubLabel,
       /* 投入数・販売数は期末までの累計 (期間で切ると消化率が意味を失う) */
       SUM(CASE WHEN m.MoveType IN (@Ship, @Transfer) THEN m.Quantity ELSE 0 END) AS ReceivedQty,
       SUM(CASE WHEN m.MoveType = @Sale THEN m.Quantity ELSE 0 END) AS SoldQty,
       /* 売上・原価は期間のぶんだけ */
       SUM(CASE WHEN m.MoveType = @Sale AND m.MoveDate >= @From
                THEN ISNULL(m.SaleAmount, 0) ELSE 0 END) AS SalesAmount,
       SUM(CASE WHEN m.MoveType = @Sale AND m.MoveDate >= @From
                THEN m.Amount ELSE 0 END) AS CostAmount
FROM dbo.t_store_move m
LEFT JOIN dbo.m_store s ON s.StoreCode = COALESCE(m.ToStoreCode, m.FromStoreCode)
LEFT JOIN dbo.m_product p ON p.ProductCode = m.ProductCode
WHERE m.MoveDate <= @To
  AND (@Store IS NULL OR m.FromStoreCode = @Store OR m.ToStoreCode = @Store)
GROUP BY {0}, {1}, {2}
ORDER BY {1};";

        List<SellThroughRow> Load(string key, string label, string sub) => _db.Query(
            string.Format(Sql, key, label, sub),
            r => new SellThroughRow
            {
                Key = Database.GetStringOrNull(r, "GroupKey") ?? "",
                Label = Database.GetStringOrNull(r, "GroupLabel") ?? "",
                SubLabel = Database.GetStringOrNull(r, "SubLabel"),
                ReceivedQty = Database.GetDecimal(r, "ReceivedQty"),
                SoldQty = Database.GetDecimal(r, "SoldQty"),
                SalesAmount = Database.GetDecimal(r, "SalesAmount"),
                CostAmount = Database.GetDecimal(r, "CostAmount"),
            },
            ("@From", from.Date), ("@To", to.Date), ("@Store", storeCode),
            ("@Ship", Codes.SMoveShip), ("@Transfer", Codes.SMoveTransfer), ("@Sale", Codes.SMoveSale));

        result.ByStore = Load("COALESCE(m.ToStoreCode, m.FromStoreCode)", "s.StoreName", "s.AreaName");
        result.ByProduct = Load("m.ProductCode", "p.ProductName", "p.CategoryName");

        /* 在庫金額は動きの合計では出ない (期間の外で入ったぶんがある)。
           いまの残高をそのまま足す */
        foreach (var (code, amount) in _db.Query(@"
SELECT StoreCode, SUM(Amount) AS Amount FROM dbo.t_store_stock
WHERE (@Store IS NULL OR StoreCode = @Store)
GROUP BY StoreCode;",
            r => (Database.GetString(r, "StoreCode"), Database.GetDecimal(r, "Amount")),
            ("@Store", storeCode)))
        {
            var row = result.ByStore.FirstOrDefault(x => x.Key == code);
            if (row is not null) row.StockAmount = amount;
        }

        foreach (var (code, amount) in _db.Query(@"
SELECT ProductCode, SUM(Amount) AS Amount FROM dbo.t_store_stock
WHERE (@Store IS NULL OR StoreCode = @Store)
GROUP BY ProductCode;",
            r => (Database.GetString(r, "ProductCode"), Database.GetDecimal(r, "Amount")),
            ("@Store", storeCode)))
        {
            var row = result.ByProduct.FirstOrDefault(x => x.Key == code);
            if (row is not null) row.StockAmount = amount;
        }

        return result;
    }
}
