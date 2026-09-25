namespace ExpenseAccounting.Core.Models;

/*==================================================================
 * 製造小売 (SPA) の入れ物
 *
 *   作ったものを自分の店で売る形。
 *   製造 (ロット・生産計画) と物販 (商品・粗利) の間を繋ぐ。
 *================================================================*/

/// <summary>店舗。</summary>
public sealed class Store
{
    public string StoreCode { get; set; } = "";
    public string StoreName { get; set; } = "";
    public string? StoreKana { get; set; }
    public string StoreType { get; set; } = Codes.StoreDirect;
    public string? DeptCode { get; set; }
    public string? DeptName { get; set; }
    public string? AreaName { get; set; }
    public decimal? FloorSpace { get; set; }
    public DateTime? OpenDate { get; set; }
    public DateTime? CloseDate { get; set; }
    public string? Remarks { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public string StoreTypeName => Codes.StoreTypeName(StoreType);

    /// <summary>閉店済みか。閉店した店に出荷させないための判定。</summary>
    public bool IsClosedOn(DateTime date) => CloseDate is { } c && date.Date > c.Date;

    public override string ToString() => $"{StoreCode} {StoreName}";
}

/// <summary>店舗ごと・商品ごとの在庫と、消化率のもとになる累計。</summary>
public sealed class StoreStock
{
    public string StoreCode { get; set; } = "";
    public string? StoreName { get; set; }
    public string ProductCode { get; set; } = "";
    public string? ProductName { get; set; }
    public string? CategoryName { get; set; }

    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal Amount { get; set; }

    public decimal ReceivedQty { get; set; }
    public decimal SoldQty { get; set; }
    public decimal SalesAmount { get; set; }
    public decimal CostAmount { get; set; }

    public DateTime? FirstReceivedAt { get; set; }
    public DateTime? LastSoldAt { get; set; }

    /// <summary>粗利 = 売上 − 原価。</summary>
    public decimal GrossProfit => SalesAmount - CostAmount;

    /// <summary>粗利率 (%)。売上が 0 のときは 0。</summary>
    public decimal GrossMarginRate =>
        SalesAmount == 0 ? 0 : Math.Round(GrossProfit * 100m / SalesAmount, 1);

    /// <summary>
    /// 消化率 (%) = 売れた数 ÷ 店に入れた数。
    /// 入れた数が 0 のときは、まだ判断の材料が無いので 0 を返す。
    /// </summary>
    public decimal SellThroughRate =>
        ReceivedQty == 0 ? 0 : Math.Round(SoldQty * 100m / ReceivedQty, 1);

    /// <summary>売れ残っている数。</summary>
    public decimal RemainQty => ReceivedQty - SoldQty;

    public override string ToString() => $"{StoreName ?? StoreCode} {ProductName ?? ProductCode} {Quantity:N0}";
}

/// <summary>店舗在庫の動き 1 件。</summary>
public sealed class StoreMove
{
    public int MoveId { get; set; }
    public DateTime MoveDate { get; set; } = DateTime.Today;
    public string MoveType { get; set; } = Codes.SMoveShip;

    public string? FromStoreCode { get; set; }
    public string? FromStoreName { get; set; }
    public string? ToStoreCode { get; set; }
    public string? ToStoreName { get; set; }

    public string ProductCode { get; set; } = "";
    public string? ProductName { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal Amount { get; set; }

    public decimal? SalePrice { get; set; }
    public decimal? SaleAmount { get; set; }

    public string? SourceType { get; set; }
    public int? SourceId { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? CreatedByName { get; set; }

    public string MoveTypeName => Codes.StoreMoveTypeName(MoveType);

    /// <summary>売上のときの粗利。それ以外は 0。</summary>
    public decimal GrossProfit =>
        MoveType == Codes.SMoveSale ? (SaleAmount ?? 0) - Amount : 0;

    public override string ToString() => $"{MoveDate:yyyy-MM-dd} {MoveTypeName} {ProductName ?? ProductCode} {Quantity:N0}";
}

/// <summary>販売計画 (ヘッダ)。</summary>
public sealed class SalesPlan
{
    public int PlanId { get; set; }
    public string PlanNo { get; set; } = "";
    public string Title { get; set; } = "";
    public DateTime PlanFrom { get; set; } = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
    public DateTime PlanTo { get; set; } = new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(3).AddDays(-1);
    public string Status { get; set; } = Codes.PlanDraft;
    public DateTime? FixedAt { get; set; }
    public string? FixedByName { get; set; }
    public int? ProductionPlanId { get; set; }
    public string? ProductionPlanNo { get; set; }
    public DateTime? ReleasedAt { get; set; }
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? CreatedByName { get; set; }

    public List<SalesPlanLine> Lines { get; set; } = new();

    public string StatusName => Codes.PlanStatusName(Status);
    public bool IsEditable => Status == Codes.PlanDraft;

    /// <summary>生産計画へ展開済みか。</summary>
    public bool IsReleased => ProductionPlanId is > 0;

    public decimal TotalQty => Lines.Sum(l => l.PlanQty);
    public decimal TotalAmount => Lines.Sum(l => l.PlanAmount);

    public override string ToString() => $"{PlanNo} {Title}";
}

/// <summary>販売計画の明細 (店舗 × 商品 × 月)。</summary>
public sealed class SalesPlanLine
{
    public int PlanLineId { get; set; }
    public int PlanId { get; set; }
    public int LineNo { get; set; }

    public string? StoreCode { get; set; }
    public string? StoreName { get; set; }
    public string ProductCode { get; set; } = "";
    public string? ProductName { get; set; }

    /// <summary>yyyy-MM。</summary>
    public string TargetMonth { get; set; } = DateTime.Today.ToString("yyyy-MM");

    public decimal PlanQty { get; set; }
    public decimal PlanPrice { get; set; }
    public decimal PlanAmount { get; set; }
    public decimal ReleasedQty { get; set; }
    public string? Remarks { get; set; }

    /// <summary>全店ぶんの計画か。</summary>
    public bool IsAllStores => string.IsNullOrWhiteSpace(StoreCode);

    public string StoreLabel => IsAllStores ? "全店" : (StoreName ?? StoreCode!);

    /// <summary>その月の末日。生産計画の完成希望日に使う。</summary>
    public DateTime DueDate =>
        DateTime.TryParse(TargetMonth + "-01", out var d)
            ? new DateTime(d.Year, d.Month, DateTime.DaysInMonth(d.Year, d.Month))
            : DateTime.Today;

    public override string ToString() => $"{StoreLabel} {ProductName ?? ProductCode} {TargetMonth} {PlanQty:N0}";
}

/// <summary>
/// 販売計画を生産計画へ展開したときの、商品ごとの計算内訳。
///
/// 「計画数そのまま」を作ると作りすぎになる。
/// いま持っている在庫を引き、安全在庫を足したものが正味の所要量になる。
/// 画面にこの内訳を出さないと、なぜその数になったのかが分からない。
/// </summary>
public sealed class SalesPlanNetLine
{
    public string ProductCode { get; set; } = "";
    public string? ProductName { get; set; }
    public string TargetMonth { get; set; } = "";

    /// <summary>販売計画の合計数 (全店ぶん)。</summary>
    public decimal PlanQty { get; set; }
    /// <summary>本部 (倉庫) の在庫。</summary>
    public decimal WarehouseQty { get; set; }
    /// <summary>店舗にある在庫の合計。</summary>
    public decimal StoreQty { get; set; }
    /// <summary>安全在庫 (商品マスタ)。</summary>
    public decimal SafetyStock { get; set; }
    /// <summary>ロットの単位。端数はこの単位へ切り上げる。</summary>
    public decimal LotSize { get; set; }

    /// <summary>在庫を引いて安全在庫を足した、丸める前の数。</summary>
    public decimal RawNetQty { get; set; }
    /// <summary>実際に生産計画へ渡す数。</summary>
    public decimal NetQty { get; set; }

    /// <summary>作らなくてよいと判断した行か。</summary>
    public bool IsCovered => NetQty <= 0;

    public string Reason =>
        IsCovered ? "在庫でまかなえる" : $"計画 {PlanQty:N0} − 在庫 {WarehouseQty + StoreQty:N0} + 安全在庫 {SafetyStock:N0}";

    public override string ToString() => $"{ProductName ?? ProductCode} {TargetMonth} {NetQty:N0}";
}

/// <summary>販売計画を生産計画へ展開した結果。</summary>
public sealed class SalesPlanReleaseResult
{
    public int ProductionPlanId { get; set; }
    public string ProductionPlanNo { get; set; } = "";
    public List<SalesPlanNetLine> Lines { get; set; } = new();

    public int CreatedLineCount => Lines.Count(l => !l.IsCovered);
    public int SkippedLineCount => Lines.Count(l => l.IsCovered);
    public decimal TotalQty => Lines.Sum(l => l.NetQty);
}

/// <summary>製造ロットの原価を商品原価へ引き継いだ記録。</summary>
public sealed class ProductCostApply
{
    public int CostId { get; set; }
    public string ProductCode { get; set; } = "";
    public string? ProductName { get; set; }
    public DateTime AppliedAt { get; set; }
    public int? LotId { get; set; }
    public string? LotNo { get; set; }
    public decimal CompletedQty { get; set; }
    public decimal LotUnitCost { get; set; }
    public decimal BeforeCost { get; set; }
    public decimal AfterCost { get; set; }
    public string Method { get; set; } = Codes.CostMethodLatest;
    public string? Remarks { get; set; }
    public string? AppliedByName { get; set; }

    public string MethodName => Codes.CostMethodName(Method);
    public decimal Diff => AfterCost - BeforeCost;

    public decimal DiffRate =>
        BeforeCost == 0 ? 0 : Math.Round(Diff * 100m / BeforeCost, 1);

    public override string ToString() => $"{ProductName ?? ProductCode} {BeforeCost:N2} → {AfterCost:N2}";
}

/// <summary>引き継ぎの候補 (完成したロットがあるのに、商品原価が古いままのもの)。</summary>
public sealed class ProductCostCandidate
{
    public string ProductCode { get; set; } = "";
    public string ProductName { get; set; } = "";
    public decimal StandardCost { get; set; }
    public int LotCount { get; set; }
    public int? LatestLotId { get; set; }
    public string? LatestLotNo { get; set; }
    public DateTime? LatestFinishDate { get; set; }
    public decimal LatestUnitCost { get; set; }
    public decimal AverageUnitCost { get; set; }
    public decimal CompletedQty { get; set; }

    /// <summary>選んだ方法での引き継ぎ後の原価。</summary>
    public decimal NewCostFor(string method) =>
        method == Codes.CostMethodAverage ? AverageUnitCost : LatestUnitCost;

    public decimal DiffFor(string method) => NewCostFor(method) - StandardCost;

    public override string ToString() => $"{ProductName} {StandardCost:N2} → {LatestUnitCost:N2}";
}

/// <summary>店舗別・商品別の売上と消化率のまとめ。</summary>
public sealed class SellThroughRow
{
    public string Key { get; set; } = "";
    public string Label { get; set; } = "";
    public string? SubLabel { get; set; }

    public decimal ReceivedQty { get; set; }
    public decimal SoldQty { get; set; }
    public decimal RemainQty => ReceivedQty - SoldQty;
    public decimal SalesAmount { get; set; }
    public decimal CostAmount { get; set; }
    public decimal StockAmount { get; set; }

    public decimal GrossProfit => SalesAmount - CostAmount;

    public decimal GrossMarginRate =>
        SalesAmount == 0 ? 0 : Math.Round(GrossProfit * 100m / SalesAmount, 1);

    public decimal SellThroughRate =>
        ReceivedQty == 0 ? 0 : Math.Round(SoldQty * 100m / ReceivedQty, 1);

    /// <summary>注意すべき行か (消化率が基準を下回っている)。</summary>
    public bool IsWarning(decimal warnPercent) => ReceivedQty > 0 && SellThroughRate < warnPercent;

    public override string ToString() => $"{Label} 消化率 {SellThroughRate:N1}%";
}

/// <summary>店舗売上・消化率の画面が使うひとまとまり。</summary>
public sealed class SellThroughResult
{
    public DateTime From { get; set; }
    public DateTime To { get; set; }
    public decimal WarnPercent { get; set; } = 60m;

    public List<SellThroughRow> ByStore { get; set; } = new();
    public List<SellThroughRow> ByProduct { get; set; } = new();

    public decimal TotalSales => ByStore.Sum(r => r.SalesAmount);
    public decimal TotalCost => ByStore.Sum(r => r.CostAmount);
    public decimal TotalProfit => TotalSales - TotalCost;
    public decimal TotalStock => ByStore.Sum(r => r.StockAmount);

    public decimal TotalMarginRate =>
        TotalSales == 0 ? 0 : Math.Round(TotalProfit * 100m / TotalSales, 1);

    public decimal TotalReceived => ByStore.Sum(r => r.ReceivedQty);
    public decimal TotalSold => ByStore.Sum(r => r.SoldQty);

    public decimal TotalSellThrough =>
        TotalReceived == 0 ? 0 : Math.Round(TotalSold * 100m / TotalReceived, 1);

    /// <summary>消化率が基準を下回っている商品。次の生産計画で減らす対象になる。</summary>
    public List<SellThroughRow> SlowProducts =>
        ByProduct.Where(r => r.IsWarning(WarnPercent))
                 .OrderBy(r => r.SellThroughRate)
                 .ToList();
}
