namespace ExpenseAccounting.Core.Models;

/// <summary>工程マスタ。賃率と製造経費率を持ち、工程を終えた時点の状態を決める。</summary>
public sealed class Process
{
    public string ProcessCode { get; set; } = "";
    public string ProcessName { get; set; } = "";
    public string? DeptCode { get; set; }
    public string? DeptName { get; set; }

    /// <summary>賃率 (円/時)。作業時間を掛けて労務費にする。</summary>
    public decimal HourlyRate { get; set; }

    /// <summary>製造経費率 (円/時)。作業時間を掛けて製造経費にする。</summary>
    public decimal OverheadRate { get; set; }

    /// <summary>この工程を終えた時点の状態 (仕掛 / 半製品 / 製品)。</summary>
    public string OutputState { get; set; } = Codes.StockWip;

    public string? Description { get; set; }
    public int DisplayOrder { get; set; } = 100;
    public bool IsActive { get; set; } = true;

    public string OutputStateName => Codes.StockStateName(OutputState);

    /// <summary>1 時間あたりの加工費 (賃率 + 製造経費率)。</summary>
    public decimal TotalRate => HourlyRate + OverheadRate;

    public override string ToString() => $"{ProcessCode} {ProcessName}";
}

/// <summary>製品ごとの標準工順。</summary>
public sealed class ProductProcess
{
    public int ProductProcessId { get; set; }
    public string ProductCode { get; set; } = "";
    public int LineNo { get; set; }
    public string ProcessCode { get; set; } = "";
    public string? ProcessName { get; set; }
    public decimal StandardHours { get; set; }
    public string? Remarks { get; set; }

    public override string ToString() => $"{LineNo}. {ProcessName ?? ProcessCode} {StandardHours:0.##}h";
}

/// <summary>
/// 製造ロット。
///
/// 材料を投入し、工程を進めながら原価を積む。工程の出力状態に応じて
/// 仕掛 → 半製品 → 製品 と状態が変わり、完成すると製品在庫へ受け入れる。
/// </summary>
public sealed class Lot
{
    public int LotId { get; set; }
    public string LotNo { get; set; } = "";
    public string ProductCode { get; set; } = "";
    public string? ProductName { get; set; }
    public string? UnitName { get; set; }
    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }

    public decimal PlannedQty { get; set; } = 1m;
    public decimal CompletedQty { get; set; }
    public decimal DefectQty { get; set; }

    public DateTime PlanDate { get; set; } = DateTime.Today;
    public DateTime? StartDate { get; set; }
    public DateTime? FinishDate { get; set; }
    public string Status { get; set; } = Codes.LotPlanned;

    public decimal MaterialCost { get; set; }
    public decimal LaborCost { get; set; }
    public decimal OverheadCost { get; set; }
    public decimal TotalCost { get; set; }
    public decimal UnitCost { get; set; }

    public int? JournalId { get; set; }
    public string? JournalNo { get; set; }
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    public List<LotProcess> Processes { get; set; } = new();
    public List<LotMaterial> Materials { get; set; } = new();

    public string StatusName => Codes.LotStatusName(Status);

    /// <summary>編集できる状態か。</summary>
    public bool IsEditable => Status is Codes.LotPlanned or Codes.LotReleased;

    /// <summary>製造を進められる状態か。</summary>
    public bool IsRunning => Status is Codes.LotReleased or Codes.LotWip or Codes.LotSemi;

    public bool IsFinished => Status == Codes.LotFinished;

    /// <summary>良品率 (%)。</summary>
    public decimal YieldRate =>
        PlannedQty == 0m ? 0m
        : Math.Round(CompletedQty * 100m / PlannedQty, 1, MidpointRounding.AwayFromZero);

    /// <summary>工程の進捗 (完了した工程数 / 全工程数)。</summary>
    public string ProcessProgress =>
        Processes.Count == 0 ? "-"
        : $"{Processes.Count(p => p.Status is Codes.ProcDone or Codes.ProcSkipped)} / {Processes.Count}";

    /// <summary>次に着手する工程。</summary>
    public LotProcess? NextProcess =>
        Processes.OrderBy(p => p.LineNo)
                 .FirstOrDefault(p => p.Status is Codes.ProcWaiting or Codes.ProcRunning);
}

/// <summary>ロットの工程実績。</summary>
public sealed class LotProcess
{
    public int LotProcessId { get; set; }
    public int LotId { get; set; }
    public int LineNo { get; set; }
    public string ProcessCode { get; set; } = "";
    public string? ProcessName { get; set; }
    public string Status { get; set; } = Codes.ProcWaiting;
    public decimal PlanHours { get; set; }
    public decimal ActualHours { get; set; }
    public int? UserId { get; set; }
    public string? UserName { get; set; }
    public DateTime? StartAt { get; set; }
    public DateTime? FinishAt { get; set; }
    public decimal LaborCost { get; set; }
    public decimal OverheadCost { get; set; }
    public string OutputState { get; set; } = Codes.StockWip;
    public string? Remarks { get; set; }

    public string StatusName => Codes.ProcessStatusName(Status);
    public string OutputStateName => Codes.StockStateName(OutputState);
    public decimal TotalCost => LaborCost + OverheadCost;

    /// <summary>標準時間との差。プラスなら余計にかかった。</summary>
    public decimal HourDifference => ActualHours - PlanHours;
}

/// <summary>ロットへの材料投入。</summary>
public sealed class LotMaterial
{
    public int LotMaterialId { get; set; }
    public int LotId { get; set; }
    public int LineNo { get; set; }
    public string ProductCode { get; set; } = "";
    public string? ProductName { get; set; }
    public string? UnitName { get; set; }
    public decimal Quantity { get; set; } = 1m;
    public decimal UnitCost { get; set; }
    public decimal Amount { get; set; }
    public DateTime? IssuedDate { get; set; }
    public string? Remarks { get; set; }

    /// <summary>在庫から払い出し済みか。</summary>
    public bool IsIssued => IssuedDate is not null;
}

/// <summary>在庫。商品と状態 (材料 / 仕掛品 / 半製品 / 製品) の組で持つ。</summary>
public sealed class InventoryItem
{
    public string ProductCode { get; set; } = "";
    public string? ProductName { get; set; }
    public string? UnitName { get; set; }
    public string StockState { get; set; } = Codes.StockMaterial;
    public decimal Quantity { get; set; }

    /// <summary>移動平均単価 (税抜)。</summary>
    public decimal UnitCost { get; set; }

    public decimal Amount { get; set; }
    public DateTime UpdatedAt { get; set; }

    public string StockStateName => Codes.StockStateName(StockState);

    public override string ToString() => $"{ProductName ?? ProductCode} {StockStateName} {Quantity:N0}";
}

/// <summary>入出庫の履歴。</summary>
public sealed class InventoryMove
{
    public int MoveId { get; set; }
    public DateTime MoveDate { get; set; } = DateTime.Today;
    public string ProductCode { get; set; } = "";
    public string? ProductName { get; set; }
    public string StockState { get; set; } = Codes.StockMaterial;
    public string MoveType { get; set; } = Codes.MoveIn;

    /// <summary>符号付きの数量。出庫は負。</summary>
    public decimal Quantity { get; set; }

    public decimal UnitCost { get; set; }
    public decimal Amount { get; set; }
    public decimal BalanceQty { get; set; }
    public string? SourceType { get; set; }
    public int? SourceId { get; set; }
    public string? Description { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public string? CreatedByName { get; set; }

    public string StockStateName => Codes.StockStateName(StockState);
    public string MoveTypeName => Codes.MoveTypeName(MoveType);
}

/// <summary>製造・在庫の検索条件。</summary>
public sealed class ManufacturingFilter
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Status { get; set; }
    public string? ProductCode { get; set; }
    public string? StockState { get; set; }
    public string? DeptCode { get; set; }
    public string? Keyword { get; set; }
}
