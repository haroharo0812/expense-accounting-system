namespace ExpenseAccounting.Core.Models;

/*====================================================================
 * 工場型生産管理
 *
 *   生産計画 (MPS) ─→ 所要量計算 (MRP) ─┬─→ 製造ロット   (自社工場)
 *                                       ├─→ 発注         (購買)
 *                                       └─→ 外注加工     (委託)
 *
 *   生産計画 ─→ 工順の展開 ─→ 作業区ごとの負荷 (山積み)
 *==================================================================*/

/// <summary>作業区 (設備・ライン)。自社工場と委託先の両方を表す。</summary>
public sealed class Workcenter
{
    public string WorkcenterCode { get; set; } = "";
    public string WorkcenterName { get; set; } = "";
    public string? DeptCode { get; set; }
    public string? DeptName { get; set; }

    /// <summary>委託先の作業区か。</summary>
    public bool IsSubcontract { get; set; }

    public string? PartnerCode { get; set; }
    public string? PartnerName { get; set; }
    public decimal DailyHours { get; set; } = 8m;
    public int ParallelCount { get; set; } = 1;

    /// <summary>稼働率 (%)。段取り・保全を見込む。</summary>
    public decimal Efficiency { get; set; } = 85m;

    public decimal HourlyRate { get; set; }
    public string? Description { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;

    /// <summary>1 日あたりに流せる時間 (稼働率を考慮後)。</summary>
    public decimal DailyCapacity =>
        Math.Round(DailyHours * ParallelCount * Efficiency / 100m, 2);

    public string KindName => IsSubcontract ? "委託" : "自社";
    public string Display => $"{WorkcenterName} ({KindName})";
}

/// <summary>基準生産計画。</summary>
public sealed class ProductionPlan
{
    public int PlanId { get; set; }
    public string PlanNo { get; set; } = "";
    public string Title { get; set; } = "";
    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }
    public DateTime PlanFrom { get; set; } = DateTime.Today;
    public DateTime PlanTo { get; set; } = DateTime.Today.AddDays(60);
    public string Bucket { get; set; } = Codes.BucketWeek;
    public string Status { get; set; } = Codes.PlanDraft;
    public DateTime? FixedAt { get; set; }
    public int? FixedByUserId { get; set; }
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    public List<ProductionPlanLine> Lines { get; set; } = new();

    public string StatusName => Codes.PlanStatusName(Status);
    public string BucketName => Codes.BucketName(Bucket);
    public bool IsEditable => Status == Codes.PlanDraft;

    /// <summary>所要量計算にかけられるか。</summary>
    public bool CanRunMrp => Status is Codes.PlanFixed;

    public decimal TotalQty => Lines.Sum(l => l.PlanQty);
    public string PeriodText => $"{PlanFrom:yyyy/MM/dd} 〜 {PlanTo:yyyy/MM/dd}";
}

public sealed class ProductionPlanLine
{
    public int PlanLineId { get; set; }
    public int PlanId { get; set; }
    public int LineNo { get; set; }
    public string ProductCode { get; set; } = "";
    public string? ProductName { get; set; }
    public string? UnitName { get; set; }
    public DateTime DueDate { get; set; } = DateTime.Today.AddDays(14);
    public decimal PlanQty { get; set; }
    public string DemandType { get; set; } = Codes.DemandForecast;
    public int? SalesQuotationId { get; set; }
    public decimal ReleasedQty { get; set; }
    public string? Remarks { get; set; }

    public string DemandTypeName => Codes.DemandTypeName(DemandType);
    public decimal RemainingQty => Math.Max(0m, PlanQty - ReleasedQty);
    public bool IsFullyReleased => ReleasedQty >= PlanQty;
}

/// <summary>所要量計算の実行 1 回。</summary>
public sealed class MrpRun
{
    public int MrpRunId { get; set; }
    public int PlanId { get; set; }
    public string? PlanNo { get; set; }
    public string RunNo { get; set; } = "";
    public DateTime RunAt { get; set; }
    public int RunByUserId { get; set; }
    public string? RunByName { get; set; }
    public int? JobId { get; set; }
    public string Status { get; set; } = Codes.MrpRunning;
    public int ProductCount { get; set; }
    public int ShortageCount { get; set; }
    public int ElapsedMs { get; set; }
    public string? ErrorMessage { get; set; }

    public List<MrpResult> Results { get; set; } = new();

    public string ElapsedText => ElapsedMs >= 1000 ? $"{ElapsedMs / 1000.0:0.0} 秒" : $"{ElapsedMs} ミリ秒";

    /// <summary>分散処理で流したか。</summary>
    public bool IsDistributed => JobId is not null;
}

/// <summary>所要量計算の結果 1 行 (品目 × 期日)。</summary>
public sealed class MrpResult
{
    public int MrpResultId { get; set; }
    public int MrpRunId { get; set; }
    public string ProductCode { get; set; } = "";
    public string? ProductName { get; set; }
    public string? UnitName { get; set; }

    /// <summary>部品表の階層。0 = 製品。</summary>
    public int BomLevel { get; set; }

    public DateTime DueDate { get; set; }
    public decimal GrossQty { get; set; }
    public decimal OnHandQty { get; set; }
    public decimal ScheduledQty { get; set; }
    public decimal SafetyQty { get; set; }
    public decimal NetQty { get; set; }
    public decimal OrderQty { get; set; }
    public string SourceType { get; set; } = Codes.SourceMake;
    public int LeadTimeDays { get; set; }
    public DateTime? StartDate { get; set; }
    public string? PartnerCode { get; set; }
    public string? PartnerName { get; set; }
    public bool IsReleased { get; set; }
    public int? LotId { get; set; }
    public int? PurchaseOrderId { get; set; }
    public int? SubcontractId { get; set; }
    public string? Remarks { get; set; }

    public string SourceTypeName => Codes.SourceTypeName(SourceType);
    public bool HasShortage => NetQty > 0m;

    /// <summary>着手日が今日より前 = 間に合わない。</summary>
    public bool IsLate => HasShortage && StartDate is { } s && s.Date < DateTime.Today;

    public string LevelIndent => new string('　', Math.Min(BomLevel, 6));
}

/// <summary>外注加工 (委託生産)。</summary>
public sealed class SubcontractOrder
{
    public int SubcontractId { get; set; }
    public string SubcontractNo { get; set; } = "";
    public string PartnerCode { get; set; } = "";
    public string? PartnerName { get; set; }
    public string? WorkcenterCode { get; set; }
    public string? WorkcenterName { get; set; }
    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }
    public string ProductCode { get; set; } = "";
    public string? ProductName { get; set; }
    public string? ProcessCode { get; set; }
    public string? ProcessName { get; set; }
    public int? LotId { get; set; }
    public string? LotNo { get; set; }
    public decimal OrderQty { get; set; }
    public decimal ReceivedQty { get; set; }
    public decimal DefectQty { get; set; }
    public DateTime OrderDate { get; set; } = DateTime.Today;
    public DateTime? DueDate { get; set; }
    public DateTime? ReceivedDate { get; set; }
    public string SupplyType { get; set; } = Codes.SupplyFree;
    public decimal ProcessingFee { get; set; }
    public decimal SupplyAmount { get; set; }
    public string Status { get; set; } = Codes.SbcDraft;
    public int? PurchaseOrderId { get; set; }
    public string? PurchaseOrderNo { get; set; }
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    public List<SubcontractLine> Lines { get; set; } = new();

    public string StatusName => Codes.SubcontractStatusName(Status);
    public string SupplyTypeName => Codes.SupplyTypeName(SupplyType);

    public bool IsEditable => Status is Codes.SbcDraft;
    public bool CanSupply => Status is Codes.SbcOrdered && SupplyType != Codes.SupplyNone;
    public bool CanReceive => Status is Codes.SbcOrdered or Codes.SbcSupplied;

    public decimal RemainingQty => Math.Max(0m, OrderQty - ReceivedQty - DefectQty);
    public decimal GoodRate => OrderQty == 0 ? 0m : Math.Round(ReceivedQty * 100m / OrderQty, 1);

    /// <summary>納期を過ぎても受入が終わっていない。</summary>
    public bool IsOverdue =>
        Status is Codes.SbcOrdered or Codes.SbcSupplied &&
        DueDate is { } d && d.Date < DateTime.Today;

    /// <summary>
    /// 有償支給のときは、支給額を先に売り上げ、加工後に買い戻す。
    /// 買戻し額 = 支給額 + 加工賃。
    /// </summary>
    public decimal BuybackAmount => SupplyType == Codes.SupplyPaid
        ? SupplyAmount + ProcessingFee
        : ProcessingFee;
}

public sealed class SubcontractLine
{
    public int SubcontractLineId { get; set; }
    public int SubcontractId { get; set; }
    public int LineNo { get; set; }
    public string ProductCode { get; set; } = "";
    public string? ProductName { get; set; }
    public string? UnitName { get; set; }
    public decimal SupplyQty { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
    public DateTime? SuppliedDate { get; set; }
    public int? InventoryMoveId { get; set; }
    public string? Remarks { get; set; }

    public bool IsSupplied => SuppliedDate is not null;
}

/// <summary>作業区の負荷 (山積み) 1 行。</summary>
public sealed class WorkcenterLoad
{
    public int LoadId { get; set; }
    public int PlanId { get; set; }
    public string WorkcenterCode { get; set; } = "";
    public string? WorkcenterName { get; set; }
    public DateTime LoadDate { get; set; }
    public decimal CapacityHours { get; set; }
    public decimal LoadHours { get; set; }
    public decimal LoadRate { get; set; }
    public bool IsOverload { get; set; }

    public decimal FreeHours => Math.Max(0m, CapacityHours - LoadHours);
    public decimal ShortHours => Math.Max(0m, LoadHours - CapacityHours);
}

/// <summary>作業区ごとの負荷のまとめ (画面の見出し用)。</summary>
public sealed class WorkcenterLoadSummary
{
    public string WorkcenterCode { get; set; } = "";
    public string WorkcenterName { get; set; } = "";
    public bool IsSubcontract { get; set; }
    public decimal TotalCapacity { get; set; }
    public decimal TotalLoad { get; set; }
    public int OverloadDays { get; set; }
    public List<WorkcenterLoad> Days { get; set; } = new();

    public decimal AverageRate =>
        TotalCapacity == 0 ? 0m : Math.Round(TotalLoad * 100m / TotalCapacity, 1);

    public string KindName => IsSubcontract ? "委託" : "自社";
}

public sealed class SubcontractFilter
{
    public string? Status { get; set; }
    public string? PartnerCode { get; set; }
    public bool OverdueOnly { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
}
