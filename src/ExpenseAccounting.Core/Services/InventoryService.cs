using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 在庫。商品と状態 (材料 / 仕掛品 / 半製品 / 製品) の組で数量と評価額を持つ。
///
/// 評価は移動平均。入庫のたびに
///   新単価 = (これまでの評価額 + 入庫額) ÷ (これまでの数量 + 入庫数量)
/// を求め、出庫はその時点の単価で払い出す。
///
/// 在庫を動かすと必ず入出庫の履歴を残すため、残高は履歴から再計算できる。
/// </summary>
public sealed class InventoryService
{
    private readonly Database _db;
    private readonly AuditService _audit;

    public InventoryService(Database db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    /*================================================================
     * 参照
     *==============================================================*/

    public List<InventoryItem> ListStock(ManufacturingFilter f) => _db.Query(@"
SELECT i.ProductCode, p.ProductName, p.UnitName, i.StockState, i.Quantity, i.UnitCost,
       i.Amount, i.UpdatedAt
FROM dbo.t_inventory i
INNER JOIN dbo.m_product p ON p.ProductCode = i.ProductCode
WHERE (@State IS NULL OR i.StockState = @State)
  AND (@Product IS NULL OR i.ProductCode = @Product)
  AND (@Keyword IS NULL OR p.ProductName LIKE @Keyword OR i.ProductCode LIKE @Keyword)
ORDER BY i.StockState, i.ProductCode;",
        r => new InventoryItem
        {
            ProductCode = Database.GetString(r, "ProductCode"),
            ProductName = Database.GetStringOrNull(r, "ProductName"),
            UnitName = Database.GetStringOrNull(r, "UnitName"),
            StockState = Database.GetString(r, "StockState"),
            Quantity = Database.GetDecimal(r, "Quantity"),
            UnitCost = Database.GetDecimal(r, "UnitCost"),
            Amount = Database.GetDecimal(r, "Amount"),
            UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        },
        ("@State", f.StockState), ("@Product", f.ProductCode),
        ("@Keyword", string.IsNullOrWhiteSpace(f.Keyword) ? null : $"%{f.Keyword.Trim()}%"));

    public InventoryItem? GetStock(string productCode, string stockState) =>
        ListStock(new ManufacturingFilter { ProductCode = productCode, StockState = stockState })
            .FirstOrDefault();

    public List<InventoryMove> ListMoves(ManufacturingFilter f) => _db.Query(@"
SELECT m.MoveId, m.MoveDate, m.ProductCode, p.ProductName, m.StockState, m.MoveType,
       m.Quantity, m.UnitCost, m.Amount, m.BalanceQty, m.SourceType, m.SourceId,
       m.Description, m.CreatedAt, m.CreatedByUserId, u.UserName AS CreatedByName
FROM dbo.t_inventory_move m
INNER JOIN dbo.m_product p ON p.ProductCode = m.ProductCode
INNER JOIN dbo.m_user u ON u.UserId = m.CreatedByUserId
WHERE (@From IS NULL OR m.MoveDate >= @From)
  AND (@To IS NULL OR m.MoveDate <= @To)
  AND (@Product IS NULL OR m.ProductCode = @Product)
  AND (@State IS NULL OR m.StockState = @State)
ORDER BY m.MoveDate DESC, m.MoveId DESC;",
        r => new InventoryMove
        {
            MoveId = Database.GetInt(r, "MoveId"),
            MoveDate = Database.GetDate(r, "MoveDate"),
            ProductCode = Database.GetString(r, "ProductCode"),
            ProductName = Database.GetStringOrNull(r, "ProductName"),
            StockState = Database.GetString(r, "StockState"),
            MoveType = Database.GetString(r, "MoveType"),
            Quantity = Database.GetDecimal(r, "Quantity"),
            UnitCost = Database.GetDecimal(r, "UnitCost"),
            Amount = Database.GetDecimal(r, "Amount"),
            BalanceQty = Database.GetDecimal(r, "BalanceQty"),
            SourceType = Database.GetStringOrNull(r, "SourceType"),
            SourceId = Database.GetIntOrNull(r, "SourceId"),
            Description = Database.GetStringOrNull(r, "Description"),
            CreatedAt = Database.GetDate(r, "CreatedAt"),
            CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
            CreatedByName = Database.GetStringOrNull(r, "CreatedByName"),
        },
        ("@From", f.From?.Date), ("@To", f.To?.Date),
        ("@Product", f.ProductCode), ("@State", f.StockState));

    /*================================================================
     * 入出庫
     *==============================================================*/

    /// <summary>入庫する (仕入・製造完成)。移動平均で単価を計算し直す。</summary>
    public void Receive(User actor, string productCode, string stockState, decimal quantity,
        decimal unitCost, DateTime moveDate, string? sourceType, int? sourceId, string? description)
    {
        if (quantity <= 0m) throw new BusinessException("入庫数量は 0 より大きい値にしてください。");

        _db.InTransaction((con, tx) =>
            ReceiveInternal(con, tx, actor, productCode, stockState, quantity, unitCost,
                moveDate, sourceType, sourceId, description));
    }

    /// <summary>出庫する (製造投入・売上)。在庫が足りなければ止める。</summary>
    public decimal Issue(User actor, string productCode, string stockState, decimal quantity,
        DateTime moveDate, string? sourceType, int? sourceId, string? description)
    {
        if (quantity <= 0m) throw new BusinessException("出庫数量は 0 より大きい値にしてください。");

        return _db.InTransaction((con, tx) =>
            IssueInternal(con, tx, actor, productCode, stockState, quantity,
                moveDate, sourceType, sourceId, description));
    }

    /// <summary>棚卸で数量を合わせる。差分だけを入出庫として記録する。</summary>
    public void Adjust(User actor, string productCode, string stockState, decimal actualQuantity,
        DateTime moveDate, string reason)
    {
        if (actualQuantity < 0m) throw new BusinessException("実地数量に負の値は入力できません。");
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("棚卸調整の理由を入力してください。");

        _db.InTransaction((con, tx) =>
        {
            var current = LoadStock(con, tx, productCode, stockState);
            var diff = actualQuantity - current.Quantity;

            if (diff == 0m) throw new BusinessException("帳簿数量と一致しているため、調整は不要です。");

            var amount = decimal.Round(diff * current.UnitCost, 0, MidpointRounding.AwayFromZero);
            var balance = actualQuantity;

            Database.Execute(con, tx, @"
UPDATE dbo.t_inventory
SET Quantity = @Qty, Amount = @Amount, UpdatedAt = SYSDATETIME()
WHERE ProductCode = @Code AND StockState = @State;",
                ("@Code", productCode), ("@State", stockState), ("@Qty", actualQuantity),
                ("@Amount", decimal.Round(actualQuantity * current.UnitCost, 0, MidpointRounding.AwayFromZero)));

            InsertMove(con, tx, actor, moveDate, productCode, stockState, Codes.MoveAdjust,
                diff, current.UnitCost, amount, balance, "MANUAL", null, reason.Trim());

            AuditService.Log(con, tx, actor, "INVENTORY_ADJUSTED", "INVENTORY", productCode,
                $"{Codes.StockStateName(stockState)} {current.Quantity:N0} → {actualQuantity:N0} ({reason.Trim()})");
        });
    }

    /*================================================================
     * トランザクション内から呼ぶ処理
     *==============================================================*/

    internal static void ReceiveInternal(SqlConnection con, SqlTransaction tx, User actor,
        string productCode, string stockState, decimal quantity, decimal unitCost,
        DateTime moveDate, string? sourceType, int? sourceId, string? description)
    {
        var current = LoadStock(con, tx, productCode, stockState);

        var amount = decimal.Round(quantity * unitCost, 0, MidpointRounding.AwayFromZero);
        var newQty = current.Quantity + quantity;
        var newAmount = current.Amount + amount;

        // 移動平均。数量が 0 になる場合は単価を持ち越す
        var newUnitCost = newQty > 0m
            ? decimal.Round(newAmount / newQty, 4, MidpointRounding.AwayFromZero)
            : current.UnitCost;

        UpsertStock(con, tx, productCode, stockState, newQty, newUnitCost, newAmount);

        InsertMove(con, tx, actor, moveDate, productCode, stockState, Codes.MoveIn,
            quantity, unitCost, amount, newQty, sourceType, sourceId, description);
    }

    internal static decimal IssueInternal(SqlConnection con, SqlTransaction tx, User actor,
        string productCode, string stockState, decimal quantity,
        DateTime moveDate, string? sourceType, int? sourceId, string? description)
    {
        var current = LoadStock(con, tx, productCode, stockState);

        if (current.Quantity < quantity)
        {
            throw new BusinessException(
                $"在庫が足りません。{Codes.StockStateName(stockState)} {productCode} : "
                + $"在庫 {current.Quantity:N2} / 出庫 {quantity:N2}");
        }

        var amount = decimal.Round(quantity * current.UnitCost, 0, MidpointRounding.AwayFromZero);
        var newQty = current.Quantity - quantity;
        var newAmount = current.Amount - amount;
        if (newQty == 0m) newAmount = 0m;

        UpsertStock(con, tx, productCode, stockState, newQty, current.UnitCost, newAmount);

        InsertMove(con, tx, actor, moveDate, productCode, stockState, Codes.MoveOut,
            -quantity, current.UnitCost, -amount, newQty, sourceType, sourceId, description);

        return current.UnitCost;
    }

    private static InventoryItem LoadStock(SqlConnection con, SqlTransaction tx,
        string productCode, string stockState)
    {
        return Database.QueryFirst(con, tx, @"
SELECT Quantity, UnitCost, Amount FROM dbo.t_inventory WITH (UPDLOCK)
WHERE ProductCode = @Code AND StockState = @State;",
            r => new InventoryItem
            {
                ProductCode = productCode,
                StockState = stockState,
                Quantity = r.GetDecimal(0),
                UnitCost = r.GetDecimal(1),
                Amount = r.GetDecimal(2),
            },
            ("@Code", productCode), ("@State", stockState))
            ?? new InventoryItem { ProductCode = productCode, StockState = stockState };
    }

    private static void UpsertStock(SqlConnection con, SqlTransaction tx,
        string productCode, string stockState, decimal quantity, decimal unitCost, decimal amount)
    {
        Database.Execute(con, tx, @"
MERGE dbo.t_inventory WITH (HOLDLOCK) AS t
USING (SELECT @Code AS ProductCode, @State AS StockState) AS s
    ON t.ProductCode = s.ProductCode AND t.StockState = s.StockState
WHEN MATCHED THEN
    UPDATE SET Quantity = @Qty, UnitCost = @Unit, Amount = @Amount, UpdatedAt = SYSDATETIME()
WHEN NOT MATCHED THEN
    INSERT (ProductCode, StockState, Quantity, UnitCost, Amount)
    VALUES (@Code, @State, @Qty, @Unit, @Amount);",
            ("@Code", productCode), ("@State", stockState), ("@Qty", quantity),
            ("@Unit", unitCost), ("@Amount", amount));
    }

    private static void InsertMove(SqlConnection con, SqlTransaction tx, User actor,
        DateTime moveDate, string productCode, string stockState, string moveType,
        decimal quantity, decimal unitCost, decimal amount, decimal balance,
        string? sourceType, int? sourceId, string? description)
    {
        Database.Execute(con, tx, @"
INSERT INTO dbo.t_inventory_move
 (MoveDate, ProductCode, StockState, MoveType, Quantity, UnitCost, Amount, BalanceQty,
  SourceType, SourceId, Description, CreatedByUserId)
VALUES (@Date, @Code, @State, @Type, @Qty, @Unit, @Amount, @Balance, @SrcType, @SrcId, @Desc, @User);",
            ("@Date", moveDate.Date), ("@Code", productCode), ("@State", stockState),
            ("@Type", moveType), ("@Qty", quantity), ("@Unit", unitCost), ("@Amount", amount),
            ("@Balance", balance), ("@SrcType", sourceType), ("@SrcId", sourceId),
            ("@Desc", description), ("@User", actor.UserId));
    }

    /// <summary>在庫の評価額の合計 (状態ごと)。</summary>
    public List<(string StockState, decimal Quantity, decimal Amount)> Summary() => _db.Query(@"
SELECT StockState, SUM(Quantity) AS Quantity, SUM(Amount) AS Amount
FROM dbo.t_inventory
GROUP BY StockState
ORDER BY CASE StockState WHEN N'MATERIAL' THEN 1 WHEN N'WIP' THEN 2
                         WHEN N'SEMI' THEN 3 ELSE 4 END;",
        r => (r.GetString(0), r.GetDecimal(1), r.GetDecimal(2)));
}
