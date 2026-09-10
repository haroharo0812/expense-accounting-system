using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 製造。工程マスタと製造ロットを扱う。
///
///   ロット発行 → 材料の払出 → 工程を順に進める → 完成入庫
///
/// 原価は「材料費 + 労務費 + 製造経費」で積み上げる。
/// 労務費と製造経費は、工程マスタの賃率・製造経費率に実績時間を掛けて求める。
/// 工程の出力状態 (仕掛 / 半製品 / 製品) に応じてロットの状態が変わる。
/// </summary>
public sealed class ManufacturingService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;
    private readonly ProductService _product;

    public ManufacturingService(Database db, AuditService audit, MasterService master, ProductService product)
    {
        _db = db;
        _audit = audit;
        _master = master;
        _product = product;
    }

    /*================================================================
     * 工程マスタ
     *==============================================================*/

    private static Process MapProcess(SqlDataReader r) => new()
    {
        ProcessCode = Database.GetString(r, "ProcessCode"),
        ProcessName = Database.GetString(r, "ProcessName"),
        DeptCode = Database.GetStringOrNull(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        HourlyRate = Database.GetDecimal(r, "HourlyRate"),
        OverheadRate = Database.GetDecimal(r, "OverheadRate"),
        OutputState = Database.GetString(r, "OutputState"),
        Description = Database.GetStringOrNull(r, "Description"),
        DisplayOrder = Database.GetInt(r, "DisplayOrder"),
        IsActive = Database.GetBool(r, "IsActive"),
    };

    public List<Process> ListProcesses(bool activeOnly = true) => _db.Query(@"
SELECT p.ProcessCode, p.ProcessName, p.DeptCode, d.DeptName, p.HourlyRate, p.OverheadRate,
       p.OutputState, p.Description, p.DisplayOrder, p.IsActive
FROM dbo.m_process p
LEFT JOIN dbo.m_department d ON d.DeptCode = p.DeptCode
WHERE (@ActiveOnly = 0 OR p.IsActive = 1)
ORDER BY p.DisplayOrder, p.ProcessCode;", MapProcess, ("@ActiveOnly", activeOnly));

    public Process? GetProcess(string processCode) =>
        ListProcesses(activeOnly: false).FirstOrDefault(p =>
            string.Equals(p.ProcessCode, processCode, StringComparison.OrdinalIgnoreCase));

    public void SaveProcess(User actor, Process p, bool isNew)
    {
        RequirePermission(actor);

        if (string.IsNullOrWhiteSpace(p.ProcessCode))
            throw new BusinessException("工程コードを入力してください。");
        if (string.IsNullOrWhiteSpace(p.ProcessName))
            throw new BusinessException("工程名を入力してください。");
        if (p.HourlyRate < 0 || p.OverheadRate < 0)
            throw new BusinessException("賃率・製造経費率に負の値は入力できません。");

        var ps = new (string, object?)[]
        {
            ("@Code", p.ProcessCode), ("@Name", p.ProcessName), ("@Dept", NullIfBlank(p.DeptCode)),
            ("@Rate", p.HourlyRate), ("@Overhead", p.OverheadRate), ("@State", p.OutputState),
            ("@Desc", p.Description), ("@Order", p.DisplayOrder), ("@Active", p.IsActive),
        };

        if (isNew)
        {
            if (GetProcess(p.ProcessCode) is not null)
                throw new BusinessException($"工程コード '{p.ProcessCode}' は既に登録されています。");

            _db.Execute(@"
INSERT INTO dbo.m_process
 (ProcessCode, ProcessName, DeptCode, HourlyRate, OverheadRate, OutputState, Description, DisplayOrder, IsActive)
VALUES (@Code, @Name, @Dept, @Rate, @Overhead, @State, @Desc, @Order, @Active);", ps);
        }
        else
        {
            _db.Execute(@"
UPDATE dbo.m_process
SET ProcessName = @Name, DeptCode = @Dept, HourlyRate = @Rate, OverheadRate = @Overhead,
    OutputState = @State, Description = @Desc, DisplayOrder = @Order, IsActive = @Active
WHERE ProcessCode = @Code;", ps);
        }

        _audit.Log(actor, isNew ? "PROCESS_CREATED" : "PROCESS_UPDATED", "PROCESS",
            p.ProcessCode, $"{p.ProcessName} 賃率 {p.HourlyRate:N0}/時");
    }

    public void DeleteProcess(User actor, string processCode)
    {
        RequirePermission(actor);

        var used = Convert.ToInt32(_db.Scalar(@"
SELECT (SELECT COUNT(*) FROM dbo.m_product_process WHERE ProcessCode = @C)
     + (SELECT COUNT(*) FROM dbo.t_lot_process WHERE ProcessCode = @C);", ("@C", processCode)));

        if (used > 0)
            throw new BusinessException($"この工程は {used} 件で使われているため削除できません。無効にしてください。");

        _db.Execute("DELETE FROM dbo.m_process WHERE ProcessCode = @C;", ("@C", processCode));
        _audit.Log(actor, "PROCESS_DELETED", "PROCESS", processCode, null);
    }

    /*================================================================
     * 標準工順
     *==============================================================*/

    public List<ProductProcess> ListProductProcesses(string productCode) => _db.Query(@"
SELECT pp.ProductProcessId, pp.ProductCode, pp.[LineNo], pp.ProcessCode, p.ProcessName,
       pp.StandardHours, pp.Remarks
FROM dbo.m_product_process pp
INNER JOIN dbo.m_process p ON p.ProcessCode = pp.ProcessCode
WHERE pp.ProductCode = @C ORDER BY pp.[LineNo];",
        r => new ProductProcess
        {
            ProductProcessId = Database.GetInt(r, "ProductProcessId"),
            ProductCode = Database.GetString(r, "ProductCode"),
            LineNo = Database.GetInt(r, "LineNo"),
            ProcessCode = Database.GetString(r, "ProcessCode"),
            ProcessName = Database.GetStringOrNull(r, "ProcessName"),
            StandardHours = Database.GetDecimal(r, "StandardHours"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
        }, ("@C", productCode));

    public void SaveProductProcesses(User actor, string productCode, List<ProductProcess> processes)
    {
        RequirePermission(actor);

        _db.InTransaction((con, tx) =>
        {
            Database.Execute(con, tx,
                "DELETE FROM dbo.m_product_process WHERE ProductCode = @C;", ("@C", productCode));

            var no = 1;
            foreach (var p in processes)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.m_product_process (ProductCode, [LineNo], ProcessCode, StandardHours, Remarks)
VALUES (@Product, @No, @Process, @Hours, @Remarks);",
                    ("@Product", productCode), ("@No", no++), ("@Process", p.ProcessCode),
                    ("@Hours", p.StandardHours), ("@Remarks", p.Remarks));
            }

            AuditService.Log(con, tx, actor, "PRODUCT_PROCESS_SAVED", "PRODUCT", productCode,
                $"標準工順 {processes.Count} 工程");
        });
    }

    /*================================================================
     * 製造ロット
     *==============================================================*/

    private const string LotSelect = @"
SELECT l.LotId, l.LotNo, l.ProductCode, p.ProductName, p.UnitName, l.DeptCode, d.DeptName,
       l.PlannedQty, l.CompletedQty, l.DefectQty, l.PlanDate, l.StartDate, l.FinishDate, l.Status,
       l.MaterialCost, l.LaborCost, l.OverheadCost, l.TotalCost, l.UnitCost,
       l.JournalId, j.JournalNo, l.Remarks,
       l.CreatedAt, l.CreatedByUserId, l.UpdatedAt, l.UpdatedByUserId, l.RowVer
FROM dbo.t_lot l
INNER JOIN dbo.m_product p ON p.ProductCode = l.ProductCode
INNER JOIN dbo.m_department d ON d.DeptCode = l.DeptCode
LEFT JOIN dbo.t_journal j ON j.JournalId = l.JournalId";

    private static Lot MapLot(SqlDataReader r) => new()
    {
        LotId = Database.GetInt(r, "LotId"),
        LotNo = Database.GetString(r, "LotNo"),
        ProductCode = Database.GetString(r, "ProductCode"),
        ProductName = Database.GetStringOrNull(r, "ProductName"),
        UnitName = Database.GetStringOrNull(r, "UnitName"),
        DeptCode = Database.GetString(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        PlannedQty = Database.GetDecimal(r, "PlannedQty"),
        CompletedQty = Database.GetDecimal(r, "CompletedQty"),
        DefectQty = Database.GetDecimal(r, "DefectQty"),
        PlanDate = Database.GetDate(r, "PlanDate"),
        StartDate = Database.GetDateOrNull(r, "StartDate"),
        FinishDate = Database.GetDateOrNull(r, "FinishDate"),
        Status = Database.GetString(r, "Status"),
        MaterialCost = Database.GetDecimal(r, "MaterialCost"),
        LaborCost = Database.GetDecimal(r, "LaborCost"),
        OverheadCost = Database.GetDecimal(r, "OverheadCost"),
        TotalCost = Database.GetDecimal(r, "TotalCost"),
        UnitCost = Database.GetDecimal(r, "UnitCost"),
        JournalId = Database.GetIntOrNull(r, "JournalId"),
        JournalNo = Database.GetStringOrNull(r, "JournalNo"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    public Lot? GetLot(int lotId, bool withDetails = true)
    {
        var lot = _db.QueryFirst(LotSelect + " WHERE l.LotId = @Id;", MapLot, ("@Id", lotId));
        if (lot is null) return null;

        if (withDetails)
        {
            lot.Processes = ListLotProcesses(lotId);
            lot.Materials = ListLotMaterials(lotId);
        }
        return lot;
    }

    public List<Lot> SearchLots(ManufacturingFilter f) => _db.Query(LotSelect + @"
WHERE (@From IS NULL OR l.PlanDate >= @From)
  AND (@To IS NULL OR l.PlanDate <= @To)
  AND (@Status IS NULL OR l.Status = @Status)
  AND (@Product IS NULL OR l.ProductCode = @Product)
  AND (@Dept IS NULL OR l.DeptCode = @Dept)
  AND (@Keyword IS NULL OR l.LotNo LIKE @Keyword OR p.ProductName LIKE @Keyword)
ORDER BY l.PlanDate DESC, l.LotNo DESC;",
        MapLot,
        ("@From", f.From?.Date), ("@To", f.To?.Date), ("@Status", f.Status),
        ("@Product", f.ProductCode), ("@Dept", f.DeptCode),
        ("@Keyword", string.IsNullOrWhiteSpace(f.Keyword) ? null : $"%{f.Keyword.Trim()}%"));

    public List<LotProcess> ListLotProcesses(int lotId) => _db.Query(@"
SELECT lp.LotProcessId, lp.LotId, lp.[LineNo], lp.ProcessCode, p.ProcessName, lp.Status,
       lp.PlanHours, lp.ActualHours, lp.UserId, u.UserName, lp.StartAt, lp.FinishAt,
       lp.LaborCost, lp.OverheadCost, lp.OutputState, lp.Remarks
FROM dbo.t_lot_process lp
INNER JOIN dbo.m_process p ON p.ProcessCode = lp.ProcessCode
LEFT JOIN dbo.m_user u ON u.UserId = lp.UserId
WHERE lp.LotId = @Id ORDER BY lp.[LineNo];",
        r => new LotProcess
        {
            LotProcessId = Database.GetInt(r, "LotProcessId"),
            LotId = Database.GetInt(r, "LotId"),
            LineNo = Database.GetInt(r, "LineNo"),
            ProcessCode = Database.GetString(r, "ProcessCode"),
            ProcessName = Database.GetStringOrNull(r, "ProcessName"),
            Status = Database.GetString(r, "Status"),
            PlanHours = Database.GetDecimal(r, "PlanHours"),
            ActualHours = Database.GetDecimal(r, "ActualHours"),
            UserId = Database.GetIntOrNull(r, "UserId"),
            UserName = Database.GetStringOrNull(r, "UserName"),
            StartAt = Database.GetDateOrNull(r, "StartAt"),
            FinishAt = Database.GetDateOrNull(r, "FinishAt"),
            LaborCost = Database.GetDecimal(r, "LaborCost"),
            OverheadCost = Database.GetDecimal(r, "OverheadCost"),
            OutputState = Database.GetString(r, "OutputState"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
        }, ("@Id", lotId));

    public List<LotMaterial> ListLotMaterials(int lotId) => _db.Query(@"
SELECT m.LotMaterialId, m.LotId, m.[LineNo], m.ProductCode, p.ProductName, p.UnitName,
       m.Quantity, m.UnitCost, m.Amount, m.IssuedDate, m.Remarks
FROM dbo.t_lot_material m
INNER JOIN dbo.m_product p ON p.ProductCode = m.ProductCode
WHERE m.LotId = @Id ORDER BY m.[LineNo];",
        r => new LotMaterial
        {
            LotMaterialId = Database.GetInt(r, "LotMaterialId"),
            LotId = Database.GetInt(r, "LotId"),
            LineNo = Database.GetInt(r, "LineNo"),
            ProductCode = Database.GetString(r, "ProductCode"),
            ProductName = Database.GetStringOrNull(r, "ProductName"),
            UnitName = Database.GetStringOrNull(r, "UnitName"),
            Quantity = Database.GetDecimal(r, "Quantity"),
            UnitCost = Database.GetDecimal(r, "UnitCost"),
            Amount = Database.GetDecimal(r, "Amount"),
            IssuedDate = Database.GetDateOrNull(r, "IssuedDate"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
        }, ("@Id", lotId));

    /*================================================================
     * ロットの作成
     *==============================================================*/

    /// <summary>
    /// 製品と数量から、標準工順と構成品 (BOM) を写した製造ロットを組み立てる。
    /// 商品マスタのセット品・加工品の構成をそのまま材料として使う。
    /// </summary>
    public Lot BuildLot(string productCode, decimal quantity, string deptCode, DateTime planDate)
    {
        var product = _product.Get(productCode)
            ?? throw new BusinessException($"商品 '{productCode}' が見つかりません。");

        if (quantity <= 0m) throw new BusinessException("計画数量は 0 より大きい値にしてください。");

        var lot = new Lot
        {
            ProductCode = product.ProductCode,
            ProductName = product.ProductName,
            UnitName = product.UnitName,
            DeptCode = deptCode,
            PlannedQty = quantity,
            PlanDate = planDate,
            Status = Codes.LotPlanned,
        };

        var no = 1;
        foreach (var c in product.Components)
        {
            var child = _product.Get(c.ChildProductCode, withDetails: false);
            lot.Materials.Add(new LotMaterial
            {
                LineNo = no++,
                ProductCode = c.ChildProductCode,
                ProductName = child?.ProductName,
                UnitName = child?.UnitName,
                Quantity = c.Quantity * quantity,
                Remarks = "構成品から",
            });
        }

        no = 1;
        foreach (var pp in ListProductProcesses(productCode))
        {
            var process = GetProcess(pp.ProcessCode);
            lot.Processes.Add(new LotProcess
            {
                LineNo = no++,
                ProcessCode = pp.ProcessCode,
                ProcessName = pp.ProcessName,
                Status = Codes.ProcWaiting,
                PlanHours = pp.StandardHours * quantity,
                OutputState = process?.OutputState ?? Codes.StockWip,
            });
        }

        return lot;
    }

    public int SaveLot(User actor, Lot lot)
    {
        if (lot.PlannedQty <= 0m) throw new BusinessException("計画数量は 0 より大きい値にしてください。");
        if (string.IsNullOrWhiteSpace(lot.ProductCode)) throw new BusinessException("製品を選択してください。");

        return _db.InTransaction((con, tx) =>
        {
            if (lot.LotId == 0)
            {
                lot.LotNo = NumberGenerator.NextLotNo(con, tx, lot.PlanDate);

                var id = Database.Scalar(con, tx, @"
INSERT INTO dbo.t_lot
 (LotNo, ProductCode, DeptCode, PlannedQty, PlanDate, Status, Remarks, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.LotId
VALUES (@No, @Product, @Dept, @Qty, @Date, @Status, @Remarks, @User, @User);",
                    ("@No", lot.LotNo), ("@Product", lot.ProductCode), ("@Dept", lot.DeptCode),
                    ("@Qty", lot.PlannedQty), ("@Date", lot.PlanDate.Date),
                    ("@Status", Codes.LotPlanned), ("@Remarks", lot.Remarks), ("@User", actor.UserId));

                lot.LotId = Convert.ToInt32(id);
                AuditService.Log(con, tx, actor, "LOT_CREATED", "LOT", lot.LotId.ToString(),
                    $"{lot.LotNo} {lot.ProductCode} {lot.PlannedQty:N0}");
            }
            else
            {
                var cur = Database.QueryFirst(con, tx,
                    "SELECT Status, RowVer FROM dbo.t_lot WITH (UPDLOCK) WHERE LotId = @Id;",
                    r => new { Status = r.GetString(0), RowVer = (byte[])r[1] }, ("@Id", lot.LotId))
                    ?? throw new BusinessException("対象のロットが見つかりません。");

                if (cur.Status is not (Codes.LotPlanned or Codes.LotReleased))
                    throw new BusinessException($"ステータスが「{Codes.LotStatusName(cur.Status)}」のロットは編集できません。");

                if (lot.RowVer is not null && !cur.RowVer.SequenceEqual(lot.RowVer))
                    throw new BusinessException("他の利用者がこのロットを更新しました。画面を再表示してからやり直してください。");

                Database.Execute(con, tx, @"
UPDATE dbo.t_lot
SET ProductCode = @Product, DeptCode = @Dept, PlannedQty = @Qty, PlanDate = @Date,
    Remarks = @Remarks, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE LotId = @Id;",
                    ("@Id", lot.LotId), ("@Product", lot.ProductCode), ("@Dept", lot.DeptCode),
                    ("@Qty", lot.PlannedQty), ("@Date", lot.PlanDate.Date),
                    ("@Remarks", lot.Remarks), ("@User", actor.UserId));

                Database.Execute(con, tx, "DELETE FROM dbo.t_lot_process WHERE LotId = @Id;", ("@Id", lot.LotId));
                Database.Execute(con, tx,
                    "DELETE FROM dbo.t_lot_material WHERE LotId = @Id AND IssuedDate IS NULL;", ("@Id", lot.LotId));

                AuditService.Log(con, tx, actor, "LOT_UPDATED", "LOT", lot.LotId.ToString(), lot.LotNo);
            }

            var no = 1;
            foreach (var p in lot.Processes)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_lot_process
 (LotId, [LineNo], ProcessCode, Status, PlanHours, ActualHours, UserId, LaborCost, OverheadCost, OutputState, Remarks)
VALUES (@Lot, @No, @Process, @Status, @Plan, @Actual, @User, @Labor, @Overhead, @State, @Remarks);",
                    ("@Lot", lot.LotId), ("@No", no++), ("@Process", p.ProcessCode),
                    ("@Status", p.Status), ("@Plan", p.PlanHours), ("@Actual", p.ActualHours),
                    ("@User", p.UserId), ("@Labor", p.LaborCost), ("@Overhead", p.OverheadCost),
                    ("@State", p.OutputState), ("@Remarks", p.Remarks));
            }

            var mno = ListLotMaterials(lot.LotId).Count(m => m.IsIssued) + 1;
            foreach (var m in lot.Materials.Where(m => !m.IsIssued))
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_lot_material (LotId, [LineNo], ProductCode, Quantity, UnitCost, Amount, Remarks)
VALUES (@Lot, @No, @Product, @Qty, @Unit, @Amount, @Remarks);",
                    ("@Lot", lot.LotId), ("@No", mno++), ("@Product", m.ProductCode),
                    ("@Qty", m.Quantity), ("@Unit", m.UnitCost), ("@Amount", m.Amount),
                    ("@Remarks", m.Remarks));
            }

            return lot.LotId;
        });
    }

    /// <summary>製造指示を出す (計画 → 製造指示済)。</summary>
    public void ReleaseLot(User actor, int lotId)
    {
        _db.InTransaction((con, tx) =>
        {
            var lot = LoadLot(con, tx, lotId);

            if (lot.Status != Codes.LotPlanned)
                throw new BusinessException($"ステータスが「{Codes.LotStatusName(lot.Status)}」のロットは指示できません。");

            var processes = Convert.ToInt32(Database.Scalar(con, tx,
                "SELECT COUNT(*) FROM dbo.t_lot_process WHERE LotId = @Id;", ("@Id", lotId)));

            if (processes == 0)
                throw new BusinessException("工程が登録されていません。製品の標準工順を登録してください。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_lot SET Status = @Status, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE LotId = @Id;",
                ("@Id", lotId), ("@Status", Codes.LotReleased), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "LOT_RELEASED", "LOT", lotId.ToString(), lot.LotNo);
        });
    }

    /*================================================================
     * 材料の払出
     *==============================================================*/

    /// <summary>材料を在庫から払い出し、ロットの材料費に積む。</summary>
    public void IssueMaterials(User actor, int lotId, DateTime issueDate)
    {
        _db.InTransaction((con, tx) =>
        {
            var lot = LoadLot(con, tx, lotId);

            if (lot.Status is Codes.LotPlanned)
                throw new BusinessException("製造指示を出してから材料を払い出してください。");
            if (lot.Status is Codes.LotFinished or Codes.LotCanceled)
                throw new BusinessException($"ステータスが「{Codes.LotStatusName(lot.Status)}」のロットには払い出せません。");

            var pending = Database.Query(con, tx, @"
SELECT LotMaterialId, ProductCode, Quantity FROM dbo.t_lot_material
WHERE LotId = @Id AND IssuedDate IS NULL ORDER BY [LineNo];",
                r => new { Id = r.GetInt32(0), Product = r.GetString(1), Qty = r.GetDecimal(2) },
                ("@Id", lotId));

            if (pending.Count == 0)
                throw new BusinessException("払い出す材料がありません。");

            decimal total = 0m;

            foreach (var m in pending)
            {
                var unitCost = InventoryService.IssueInternal(con, tx, actor, m.Product,
                    Codes.StockMaterial, m.Qty, issueDate, "LOT", lotId,
                    $"{lot.LotNo} へ払出");

                var amount = decimal.Round(m.Qty * unitCost, 0, MidpointRounding.AwayFromZero);

                Database.Execute(con, tx, @"
UPDATE dbo.t_lot_material SET UnitCost = @Unit, Amount = @Amount, IssuedDate = @Date
WHERE LotMaterialId = @Id;",
                    ("@Id", m.Id), ("@Unit", unitCost), ("@Amount", amount), ("@Date", issueDate.Date));

                total += amount;
            }

            Database.Execute(con, tx, @"
UPDATE dbo.t_lot
SET MaterialCost = MaterialCost + @Amount,
    Status = CASE WHEN Status = N'RELEASED' THEN N'WIP' ELSE Status END,
    StartDate = ISNULL(StartDate, @Date),
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE LotId = @Id;",
                ("@Id", lotId), ("@Amount", total), ("@Date", issueDate.Date), ("@User", actor.UserId));

            RecalculateCost(con, tx, lotId);

            AuditService.Log(con, tx, actor, "LOT_MATERIAL_ISSUED", "LOT", lotId.ToString(),
                $"{lot.LotNo} 材料 {pending.Count} 件 / {total:N0}円");
        });
    }

    /*================================================================
     * 工程の進行
     *==============================================================*/

    /// <summary>
    /// 工程を完了する。実績時間から労務費と製造経費を計算し、
    /// 工程の出力状態に応じてロットの状態を進める。
    /// </summary>
    public void CompleteProcess(User actor, int lotProcessId, decimal actualHours, int? workerUserId, string? remarks)
    {
        if (actualHours < 0m) throw new BusinessException("実績時間に負の値は入力できません。");

        _db.InTransaction((con, tx) =>
        {
            var lp = Database.QueryFirst(con, tx, @"
SELECT lp.LotId, lp.[LineNo], lp.ProcessCode, lp.Status, lp.OutputState, l.LotNo, l.Status AS LotStatus
FROM dbo.t_lot_process lp
INNER JOIN dbo.t_lot l ON l.LotId = lp.LotId
WHERE lp.LotProcessId = @Id;",
                r => new
                {
                    LotId = r.GetInt32(0),
                    LineNo = r.GetInt32(1),
                    ProcessCode = r.GetString(2),
                    Status = r.GetString(3),
                    OutputState = r.GetString(4),
                    LotNo = r.GetString(5),
                    LotStatus = r.GetString(6),
                }, ("@Id", lotProcessId))
                ?? throw new BusinessException("対象の工程が見つかりません。");

            if (lp.Status == Codes.ProcDone)
                throw new BusinessException("この工程は既に完了しています。");
            if (lp.LotStatus is Codes.LotPlanned)
                throw new BusinessException("製造指示を出してから工程を進めてください。");
            if (lp.LotStatus is Codes.LotFinished or Codes.LotCanceled)
                throw new BusinessException($"ステータスが「{Codes.LotStatusName(lp.LotStatus)}」のロットは進められません。");

            var process = GetProcess(lp.ProcessCode)
                ?? throw new BusinessException($"工程 '{lp.ProcessCode}' が見つかりません。");

            var labor = decimal.Round(actualHours * process.HourlyRate, 0, MidpointRounding.AwayFromZero);
            var overhead = decimal.Round(actualHours * process.OverheadRate, 0, MidpointRounding.AwayFromZero);

            Database.Execute(con, tx, @"
UPDATE dbo.t_lot_process
SET Status = @Status, ActualHours = @Hours, UserId = @Worker, FinishAt = SYSDATETIME(),
    StartAt = ISNULL(StartAt, SYSDATETIME()), LaborCost = @Labor, OverheadCost = @Overhead,
    Remarks = @Remarks
WHERE LotProcessId = @Id;",
                ("@Id", lotProcessId), ("@Status", Codes.ProcDone), ("@Hours", actualHours),
                ("@Worker", workerUserId), ("@Labor", labor), ("@Overhead", overhead),
                ("@Remarks", remarks));

            // ロットの状態は、完了した工程の出力状態に合わせる
            var newStatus = lp.OutputState switch
            {
                Codes.StockSemi => Codes.LotSemi,
                Codes.StockFinished => Codes.LotSemi,   // 完成入庫は別操作。ここでは半製品まで
                _ => Codes.LotWip,
            };

            Database.Execute(con, tx, @"
UPDATE dbo.t_lot
SET LaborCost = LaborCost + @Labor, OverheadCost = OverheadCost + @Overhead,
    Status = @Status, StartDate = ISNULL(StartDate, CAST(SYSDATETIME() AS DATE)),
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE LotId = @Id;",
                ("@Id", lp.LotId), ("@Labor", labor), ("@Overhead", overhead),
                ("@Status", newStatus), ("@User", actor.UserId));

            RecalculateCost(con, tx, lp.LotId);

            AuditService.Log(con, tx, actor, "LOT_PROCESS_DONE", "LOT", lp.LotId.ToString(),
                $"{lp.LotNo} 工程{lp.LineNo} {process.ProcessName} {actualHours:0.##}h / {labor + overhead:N0}円");
        });
    }

    /*================================================================
     * 完成入庫
     *==============================================================*/

    /// <summary>
    /// ロットを完成させ、製品を在庫に受け入れる。
    ///   借) 製品 / 貸) 仕掛品   (積み上げた原価を振り替える)
    /// </summary>
    public int CompleteLot(User actor, int lotId, decimal completedQty, decimal defectQty,
        DateTime finishDate, bool postJournal)
    {
        if (completedQty <= 0m) throw new BusinessException("完成数量は 0 より大きい値にしてください。");
        if (defectQty < 0m) throw new BusinessException("不良数量に負の値は入力できません。");

        return _db.InTransaction((con, tx) =>
        {
            var lot = LoadLot(con, tx, lotId);

            if (lot.Status is Codes.LotFinished)
                throw new BusinessException("このロットは既に完成しています。");
            if (lot.Status is Codes.LotPlanned or Codes.LotCanceled)
                throw new BusinessException($"ステータスが「{Codes.LotStatusName(lot.Status)}」のロットは完成できません。");

            var pending = Convert.ToInt32(Database.Scalar(con, tx,
                "SELECT COUNT(*) FROM dbo.t_lot_process WHERE LotId = @Id AND Status IN (N'WAITING', N'RUNNING');",
                ("@Id", lotId)));

            if (pending > 0)
                throw new BusinessException($"未完了の工程が {pending} 件あります。先に工程を完了してください。");

            RecalculateCost(con, tx, lotId);

            var cost = Database.QueryFirst(con, tx,
                "SELECT MaterialCost, LaborCost, OverheadCost, TotalCost FROM dbo.t_lot WHERE LotId = @Id;",
                r => new
                {
                    Material = r.GetDecimal(0),
                    Labor = r.GetDecimal(1),
                    Overhead = r.GetDecimal(2),
                    Total = r.GetDecimal(3),
                }, ("@Id", lotId))!;

            var unitCost = completedQty > 0m
                ? decimal.Round(cost.Total / completedQty, 4, MidpointRounding.AwayFromZero)
                : 0m;

            // 製品として在庫へ受け入れる
            InventoryService.ReceiveInternal(con, tx, actor, lot.ProductCode, Codes.StockFinished,
                completedQty, unitCost, finishDate, "LOT", lotId, $"{lot.LotNo} 完成入庫");

            // 仕掛品 → 製品 の振替仕訳
            var wip = _master.GetConfig(Codes.CfgAccWip, "1330");
            var finished = _master.GetConfig(Codes.CfgAccFinished, "1350");

            var journalId = 0;
            if (cost.Total > 0m)
            {
                var journal = new Journal
                {
                    JournalDate = finishDate.Date,
                    JournalType = Codes.JnlTransfer,
                    Description = $"製造完成 {lot.LotNo} {lot.ProductCode} ({completedQty:N0})",
                    Status = Codes.JnlDraft,
                };

                journal.Lines.Add(new JournalLine
                {
                    LineNo = 1, DrCr = Codes.Debit, AccountCode = finished,
                    DeptCode = lot.DeptCode, Amount = cost.Total, Description = "製品への振替",
                });
                journal.Lines.Add(new JournalLine
                {
                    LineNo = 2, DrCr = Codes.Credit, AccountCode = wip,
                    DeptCode = lot.DeptCode, Amount = cost.Total, Description = "仕掛品の取崩",
                });
                journal.Recalculate();

                journalId = JournalService.CreateInternal(con, tx, actor, journal);
                if (postJournal) JournalService.PostInternal(con, tx, actor, journalId);
            }

            Database.Execute(con, tx, @"
UPDATE dbo.t_lot
SET Status = @Status, CompletedQty = @Done, DefectQty = @Ng, FinishDate = @Date,
    UnitCost = @Unit, JournalId = @Journal, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE LotId = @Id;",
                ("@Id", lotId), ("@Status", Codes.LotFinished), ("@Done", completedQty),
                ("@Ng", defectQty), ("@Date", finishDate.Date), ("@Unit", unitCost),
                ("@Journal", journalId == 0 ? null : journalId), ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "LOT_COMPLETED", "LOT", lotId.ToString(),
                $"{lot.LotNo} 完成 {completedQty:N0} / 原価 {cost.Total:N0}円 (単価 {unitCost:N2})");

            return journalId;
        });
    }

    public void CancelLot(User actor, int lotId, string reason)
    {
        if (string.IsNullOrWhiteSpace(reason)) throw new BusinessException("中止の理由を入力してください。");

        _db.InTransaction((con, tx) =>
        {
            var lot = LoadLot(con, tx, lotId);

            if (lot.Status == Codes.LotFinished)
                throw new BusinessException("完成したロットは中止できません。");

            Database.Execute(con, tx, @"
UPDATE dbo.t_lot SET Status = @Status, Remarks = @Reason,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User WHERE LotId = @Id;",
                ("@Id", lotId), ("@Status", Codes.LotCanceled), ("@Reason", reason.Trim()),
                ("@User", actor.UserId));

            AuditService.Log(con, tx, actor, "LOT_CANCELED", "LOT", lotId.ToString(),
                $"{lot.LotNo} : {reason.Trim()}");
        });
    }

    public void DeleteLot(User actor, int lotId)
    {
        _db.InTransaction((con, tx) =>
        {
            var lot = LoadLot(con, tx, lotId);

            if (lot.Status is not (Codes.LotPlanned or Codes.LotCanceled))
                throw new BusinessException("計画中か中止したロットだけ削除できます。");

            var issued = Convert.ToInt32(Database.Scalar(con, tx,
                "SELECT COUNT(*) FROM dbo.t_lot_material WHERE LotId = @Id AND IssuedDate IS NOT NULL;",
                ("@Id", lotId)));

            if (issued > 0)
                throw new BusinessException("材料を払い出したロットは削除できません。");

            Database.Execute(con, tx, "DELETE FROM dbo.t_lot WHERE LotId = @Id;", ("@Id", lotId));
            AuditService.Log(con, tx, actor, "LOT_DELETED", "LOT", lotId.ToString(), lot.LotNo);
        });
    }

    /*================================================================
     * 補助
     *==============================================================*/

    /// <summary>材料費・労務費・製造経費を実績から集計し直す。</summary>
    private static void RecalculateCost(SqlConnection con, SqlTransaction tx, int lotId)
    {
        Database.Execute(con, tx, @"
UPDATE l
SET MaterialCost = ISNULL(m.Amount, 0),
    LaborCost = ISNULL(p.Labor, 0),
    OverheadCost = ISNULL(p.Overhead, 0),
    TotalCost = ISNULL(m.Amount, 0) + ISNULL(p.Labor, 0) + ISNULL(p.Overhead, 0)
FROM dbo.t_lot l
OUTER APPLY (SELECT SUM(Amount) AS Amount FROM dbo.t_lot_material WHERE LotId = l.LotId) m
OUTER APPLY (SELECT SUM(LaborCost) AS Labor, SUM(OverheadCost) AS Overhead
             FROM dbo.t_lot_process WHERE LotId = l.LotId) p
WHERE l.LotId = @Id;", ("@Id", lotId));
    }

    private static Lot LoadLot(SqlConnection con, SqlTransaction tx, int lotId) =>
        Database.QueryFirst(con, tx, @"
SELECT LotId, LotNo, ProductCode, DeptCode, Status, PlannedQty
FROM dbo.t_lot WITH (UPDLOCK) WHERE LotId = @Id;",
            r => new Lot
            {
                LotId = r.GetInt32(0),
                LotNo = r.GetString(1),
                ProductCode = r.GetString(2),
                DeptCode = r.GetString(3),
                Status = r.GetString(4),
                PlannedQty = r.GetDecimal(5),
            }, ("@Id", lotId))
        ?? throw new BusinessException("対象のロットが見つかりません。");

    private static object? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;

    private static void RequirePermission(User actor)
    {
        if (!actor.IsAccountingStaff && actor.RoleCode != Codes.RoleManager)
            throw new BusinessException("工程マスタを更新できるのは、部門長・経理・システム管理者だけです。");
    }
}
