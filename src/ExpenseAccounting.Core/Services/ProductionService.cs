using System.Diagnostics;
using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 工場型の生産管理。自社工場と委託 (外注加工) の両方を扱う。
///
///   生産計画 (MPS) ─→ 所要量計算 (MRP) ─┬─→ 製造ロット   (自社)
///                                        ├─→ 発注         (購買)
///                                        └─→ 外注加工     (委託)
///
///   生産計画 ─→ 工順の展開 ─→ 作業区ごとの負荷 (山積み)
/// </summary>
public sealed class ProductionService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;
    private readonly ProductService _product;
    private readonly InventoryService _inventory;

    public ProductionService(Database db, AuditService audit, MasterService master,
                             ProductService product, InventoryService inventory)
    {
        _db = db;
        _audit = audit;
        _master = master;
        _product = product;
        _inventory = inventory;
    }

    /*================================================================
     * 作業区
     *==============================================================*/

    public List<Workcenter> ListWorkcenters(bool activeOnly = true) => _db.Query(@"
SELECT w.WorkcenterCode, w.WorkcenterName, w.DeptCode, d.DeptName, w.IsSubcontract,
       w.PartnerCode, p.PartnerName, w.DailyHours, w.ParallelCount, w.Efficiency,
       w.HourlyRate, w.Description, w.DisplayOrder, w.IsActive
FROM dbo.m_workcenter w
LEFT JOIN dbo.m_department d ON d.DeptCode = w.DeptCode
LEFT JOIN dbo.m_partner p ON p.PartnerCode = w.PartnerCode
WHERE (@ActiveOnly = 0 OR w.IsActive = 1)
ORDER BY w.DisplayOrder, w.WorkcenterCode;",
        r => new Workcenter
        {
            WorkcenterCode = Database.GetString(r, "WorkcenterCode"),
            WorkcenterName = Database.GetString(r, "WorkcenterName"),
            DeptCode = Database.GetStringOrNull(r, "DeptCode"),
            DeptName = Database.GetStringOrNull(r, "DeptName"),
            IsSubcontract = Database.GetBool(r, "IsSubcontract"),
            PartnerCode = Database.GetStringOrNull(r, "PartnerCode"),
            PartnerName = Database.GetStringOrNull(r, "PartnerName"),
            DailyHours = Database.GetDecimal(r, "DailyHours"),
            ParallelCount = Database.GetInt(r, "ParallelCount"),
            Efficiency = Database.GetDecimal(r, "Efficiency"),
            HourlyRate = Database.GetDecimal(r, "HourlyRate"),
            Description = Database.GetStringOrNull(r, "Description"),
            DisplayOrder = Database.GetInt(r, "DisplayOrder"),
            IsActive = Database.GetBool(r, "IsActive"),
        }, ("@ActiveOnly", activeOnly));

    public void SaveWorkcenter(User actor, Workcenter w)
    {
        if (string.IsNullOrWhiteSpace(w.WorkcenterCode) || string.IsNullOrWhiteSpace(w.WorkcenterName))
            throw new BusinessException("作業区のコードと名称を入力してください。");
        if (w.IsSubcontract && string.IsNullOrWhiteSpace(w.PartnerCode))
            throw new BusinessException("委託の作業区には委託先を指定してください。");
        if (w.DailyHours is <= 0 or > 24)
            throw new BusinessException("1 日の稼働時間は 0 より大きく 24 以下で入力してください。");

        _db.Execute(@"
MERGE dbo.m_workcenter WITH (HOLDLOCK) AS t
USING (SELECT @Code AS WorkcenterCode) AS s ON t.WorkcenterCode = s.WorkcenterCode
WHEN MATCHED THEN UPDATE SET
    WorkcenterName = @Name, DeptCode = @Dept, IsSubcontract = @Sub, PartnerCode = @Partner,
    DailyHours = @Hours, ParallelCount = @Par, Efficiency = @Eff, HourlyRate = @Rate,
    Description = @Desc, DisplayOrder = @Order, IsActive = @Active
WHEN NOT MATCHED THEN INSERT
    (WorkcenterCode, WorkcenterName, DeptCode, IsSubcontract, PartnerCode, DailyHours,
     ParallelCount, Efficiency, HourlyRate, Description, DisplayOrder, IsActive)
    VALUES (@Code, @Name, @Dept, @Sub, @Partner, @Hours, @Par, @Eff, @Rate, @Desc, @Order, @Active);",
            ("@Code", w.WorkcenterCode), ("@Name", w.WorkcenterName),
            ("@Dept", string.IsNullOrWhiteSpace(w.DeptCode) ? null : w.DeptCode),
            ("@Sub", w.IsSubcontract),
            ("@Partner", string.IsNullOrWhiteSpace(w.PartnerCode) ? null : w.PartnerCode),
            ("@Hours", w.DailyHours), ("@Par", w.ParallelCount), ("@Eff", w.Efficiency),
            ("@Rate", w.HourlyRate), ("@Desc", w.Description),
            ("@Order", w.DisplayOrder), ("@Active", w.IsActive));

        _audit.Log(actor, "WORKCENTER_SAVE", "WORKCENTER", w.WorkcenterCode,
            $"{w.WorkcenterName} ({w.KindName}) 能力 {w.DailyCapacity:N1}h/日");
    }

    /*================================================================
     * 生産計画
     *==============================================================*/

    private const string PlanSelect = @"
SELECT p.PlanId, p.PlanNo, p.Title, p.DeptCode, d.DeptName, p.PlanFrom, p.PlanTo,
       p.Bucket, p.Status, p.FixedAt, p.FixedByUserId, p.Remarks,
       p.CreatedAt, p.CreatedByUserId, p.UpdatedAt, p.UpdatedByUserId, p.RowVer
FROM dbo.t_production_plan p
LEFT JOIN dbo.m_department d ON d.DeptCode = p.DeptCode";

    private static ProductionPlan MapPlan(SqlDataReader r) => new()
    {
        PlanId = Database.GetInt(r, "PlanId"),
        PlanNo = Database.GetString(r, "PlanNo"),
        Title = Database.GetString(r, "Title"),
        DeptCode = Database.GetString(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        PlanFrom = Database.GetDate(r, "PlanFrom"),
        PlanTo = Database.GetDate(r, "PlanTo"),
        Bucket = Database.GetString(r, "Bucket"),
        Status = Database.GetString(r, "Status"),
        FixedAt = Database.GetDateOrNull(r, "FixedAt"),
        FixedByUserId = Database.GetIntOrNull(r, "FixedByUserId"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    public List<ProductionPlan> ListPlans(string? status = null) =>
        _db.Query(PlanSelect + @"
WHERE (@Status IS NULL OR p.Status = @Status)
ORDER BY p.PlanFrom DESC, p.PlanId DESC;", MapPlan,
            ("@Status", string.IsNullOrWhiteSpace(status) ? null : status));

    public ProductionPlan? GetPlan(int planId)
    {
        var p = _db.QueryFirst(PlanSelect + " WHERE p.PlanId = @Id;", MapPlan, ("@Id", planId));
        if (p is null) return null;
        p.Lines = ListPlanLines(planId);
        return p;
    }

    public List<ProductionPlanLine> ListPlanLines(int planId) => _db.Query(@"
SELECT l.PlanLineId, l.PlanId, l.[LineNo], l.ProductCode, pr.ProductName, pr.UnitName,
       l.DueDate, l.PlanQty, l.DemandType, l.SalesQuotationId, l.ReleasedQty, l.Remarks
FROM dbo.t_production_plan_line l
LEFT JOIN dbo.m_product pr ON pr.ProductCode = l.ProductCode
WHERE l.PlanId = @Id ORDER BY l.[LineNo];",
        r => new ProductionPlanLine
        {
            PlanLineId = Database.GetInt(r, "PlanLineId"),
            PlanId = Database.GetInt(r, "PlanId"),
            LineNo = Database.GetInt(r, "LineNo"),
            ProductCode = Database.GetString(r, "ProductCode"),
            ProductName = Database.GetStringOrNull(r, "ProductName"),
            UnitName = Database.GetStringOrNull(r, "UnitName"),
            DueDate = Database.GetDate(r, "DueDate"),
            PlanQty = Database.GetDecimal(r, "PlanQty"),
            DemandType = Database.GetString(r, "DemandType"),
            SalesQuotationId = Database.GetIntOrNull(r, "SalesQuotationId"),
            ReleasedQty = Database.GetDecimal(r, "ReleasedQty"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
        }, ("@Id", planId));

    public int SavePlan(User actor, ProductionPlan p)
    {
        if (string.IsNullOrWhiteSpace(p.Title)) throw new BusinessException("計画の名称を入力してください。");
        if (string.IsNullOrWhiteSpace(p.DeptCode)) throw new BusinessException("部門を選んでください。");
        if (p.PlanTo < p.PlanFrom) throw new BusinessException("計画期間の終了日は開始日以降にしてください。");
        if (p.PlanId > 0 && !p.IsEditable) throw new BusinessException("確定した計画は変更できません。");

        foreach (var l in p.Lines)
        {
            if (l.PlanQty <= 0) throw new BusinessException($"{l.ProductName ?? l.ProductCode} : 数量は 1 以上で入力してください。");
            if (l.DueDate < p.PlanFrom || l.DueDate > p.PlanTo)
                throw new BusinessException($"{l.ProductName ?? l.ProductCode} : 完成希望日が計画期間の外です。");
        }

        return _db.InTransaction((con, tx) =>
        {
            if (p.PlanId > 0)
            {
                Database.Execute(con, tx, @"
UPDATE dbo.t_production_plan
SET Title = @Title, DeptCode = @Dept, PlanFrom = @From, PlanTo = @To, Bucket = @Bucket,
    Remarks = @Remarks, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE PlanId = @Id;",
                    ("@Id", p.PlanId), ("@Title", p.Title), ("@Dept", p.DeptCode),
                    ("@From", p.PlanFrom.Date), ("@To", p.PlanTo.Date), ("@Bucket", p.Bucket),
                    ("@Remarks", p.Remarks), ("@User", actor.UserId));

                Database.Execute(con, tx, "DELETE FROM dbo.t_production_plan_line WHERE PlanId = @Id;",
                    ("@Id", p.PlanId));
            }
            else
            {
                p.PlanNo = NumberGenerator.NextProductionPlanNo(con, tx, p.PlanFrom);
                p.PlanId = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_production_plan
 (PlanNo, Title, DeptCode, PlanFrom, PlanTo, Bucket, Status, Remarks, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.PlanId
VALUES (@No, @Title, @Dept, @From, @To, @Bucket, @Status, @Remarks, @User, @User);",
                    ("@No", p.PlanNo), ("@Title", p.Title), ("@Dept", p.DeptCode),
                    ("@From", p.PlanFrom.Date), ("@To", p.PlanTo.Date), ("@Bucket", p.Bucket),
                    ("@Status", Codes.PlanDraft), ("@Remarks", p.Remarks), ("@User", actor.UserId)));
            }

            var no = 0;
            foreach (var l in p.Lines)
            {
                no++;
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_production_plan_line
 (PlanId, [LineNo], ProductCode, DueDate, PlanQty, DemandType, SalesQuotationId, ReleasedQty, Remarks)
VALUES (@Id, @No, @Product, @Due, @Qty, @Type, @Quote, @Released, @Remarks);",
                    ("@Id", p.PlanId), ("@No", no), ("@Product", l.ProductCode),
                    ("@Due", l.DueDate.Date), ("@Qty", l.PlanQty), ("@Type", l.DemandType),
                    ("@Quote", l.SalesQuotationId), ("@Released", l.ReleasedQty), ("@Remarks", l.Remarks));
            }

            AuditService.Log(con, tx, actor, "PLAN_SAVED", "PRODUCTION_PLAN", p.PlanId.ToString(),
                $"{p.PlanNo} {p.Title} 明細 {p.Lines.Count} 件");
            return p.PlanId;
        });
    }

    public void FixPlan(User actor, int planId)
    {
        var p = GetPlan(planId) ?? throw new BusinessException("生産計画が見つかりません。");
        if (p.Status != Codes.PlanDraft) throw new BusinessException("作成中の計画だけ確定できます。");
        if (p.Lines.Count == 0) throw new BusinessException("明細が 1 行もありません。");

        _db.Execute(@"
UPDATE dbo.t_production_plan
SET Status = @Status, FixedAt = SYSDATETIME(), FixedByUserId = @User,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE PlanId = @Id;",
            ("@Id", planId), ("@Status", Codes.PlanFixed), ("@User", actor.UserId));

        _audit.Log(actor, "PLAN_FIXED", "PRODUCTION_PLAN", planId.ToString(), p.PlanNo);
    }

    public void DeletePlan(User actor, int planId)
    {
        var p = GetPlan(planId) ?? throw new BusinessException("生産計画が見つかりません。");
        if (p.Status != Codes.PlanDraft) throw new BusinessException("作成中の計画だけ削除できます。");
        _db.Execute("DELETE FROM dbo.t_production_plan WHERE PlanId = @Id;", ("@Id", planId));
        _audit.Log(actor, "PLAN_DELETED", "PRODUCTION_PLAN", planId.ToString(), p.PlanNo);
    }

    /*================================================================
     * 所要量計算 (MRP)
     *==============================================================*/

    /// <summary>部品表を展開したときの 1 行。</summary>
    private sealed record BomNode(string ProductCode, int Level, decimal Qty, DateTime DueDate);

    /// <summary>
    /// 所要量計算を実行する。
    ///
    ///   1. 生産計画の各行を、部品表に沿って下位の品目へ展開する
    ///   2. 品目ごとに、総所要量から在庫と入荷予定を引いて正味所要量を出す
    ///   3. ロットサイズで丸め、リードタイムだけ前倒しして着手日を決める
    ///   4. 品目の手配区分に応じて、製造 / 購買 / 外注へ振り分ける
    ///
    /// productFilter を渡すと、その品目だけを処理する。
    /// 分散処理では品目をいくつかに分けて、シャードごとに呼ぶ。
    /// </summary>
    public MrpRun RunMrp(User actor, int planId, int? jobId = null, IEnumerable<string>? productFilter = null)
    {
        var plan = GetPlan(planId) ?? throw new BusinessException("生産計画が見つかりません。");
        if (!plan.CanRunMrp) throw new BusinessException("確定した生産計画だけ所要量計算にかけられます。");

        var watch = Stopwatch.StartNew();

        var runId = _db.InTransaction((con, tx) =>
        {
            var no = NumberGenerator.NextMrpRunNo(con, tx, DateTime.Today);
            return Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_mrp_run (PlanId, RunNo, RunByUserId, JobId, Status)
OUTPUT INSERTED.MrpRunId
VALUES (@Plan, @No, @User, @Job, @Status);",
                ("@Plan", planId), ("@No", no), ("@User", actor.UserId),
                ("@Job", jobId), ("@Status", Codes.MrpRunning)));
        });

        try
        {
            var filter = productFilter?.ToHashSet(StringComparer.OrdinalIgnoreCase);

            /*--- 1. 部品表の展開 ---*/
            var bom = LoadBom();
            var demands = new List<BomNode>();

            foreach (var line in plan.Lines)
            {
                var remaining = line.RemainingQty;
                if (remaining <= 0) continue;
                Explode(bom, line.ProductCode, remaining, line.DueDate, 0, demands);
            }

            /*--- 2. 品目 × 期日ごとに総所要量をまとめる ---*/
            var products = LoadProductPlanning();
            var grouped = demands
                .Where(d => filter is null || filter.Contains(d.ProductCode))
                .GroupBy(d => (d.ProductCode, d.DueDate))
                .Select(g => new
                {
                    g.Key.ProductCode,
                    g.Key.DueDate,
                    Level = demands.Where(d => d.ProductCode == g.Key.ProductCode).Max(d => d.Level),
                    Qty = g.Sum(d => d.Qty),
                })
                .OrderBy(x => x.Level).ThenBy(x => x.ProductCode).ThenBy(x => x.DueDate)
                .ToList();

            var onHand = LoadOnHand();
            var scheduled = LoadScheduled();
            var used = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);
            var shortage = 0;

            var results = new List<MrpResult>();

            foreach (var g in grouped)
            {
                var info = products.GetValueOrDefault(g.ProductCode);
                var stock = onHand.GetValueOrDefault(g.ProductCode);
                var incoming = scheduled.GetValueOrDefault(g.ProductCode);
                var already = used.GetValueOrDefault(g.ProductCode);

                var available = stock + incoming - already;
                var safety = info?.SafetyStock ?? 0m;
                var net = g.Qty - available + safety;
                if (net < 0) net = 0m;

                var lotSize = info?.LotSize ?? 1m;
                var orderQty = net <= 0 ? 0m
                    : lotSize <= 1m ? net
                    : Math.Ceiling(net / lotSize) * lotSize;

                used[g.ProductCode] = already + Math.Min(g.Qty, Math.Max(0m, available));

                var lead = info?.LeadTimeDays ?? 0;
                var source = info?.SourceType ?? Codes.SourceBuy;

                if (net > 0) shortage++;

                results.Add(new MrpResult
                {
                    MrpRunId = runId,
                    ProductCode = g.ProductCode,
                    BomLevel = g.Level,
                    DueDate = g.DueDate,
                    GrossQty = g.Qty,
                    OnHandQty = stock,
                    ScheduledQty = incoming,
                    SafetyQty = safety,
                    NetQty = net,
                    OrderQty = orderQty,
                    SourceType = source,
                    LeadTimeDays = lead,
                    StartDate = g.DueDate.AddDays(-lead),
                    PartnerCode = info?.PartnerCode,
                });
            }

            /*--- 3. 保存 ---*/
            _db.InTransaction((con, tx) =>
            {
                foreach (var r in results)
                {
                    Database.Execute(con, tx, @"
INSERT INTO dbo.t_mrp_result
 (MrpRunId, ProductCode, BomLevel, DueDate, GrossQty, OnHandQty, ScheduledQty, SafetyQty,
  NetQty, OrderQty, SourceType, LeadTimeDays, StartDate, PartnerCode)
VALUES (@Run, @Product, @Level, @Due, @Gross, @OnHand, @Sched, @Safety,
        @Net, @Order, @Source, @Lead, @Start, @Partner);",
                        ("@Run", runId), ("@Product", r.ProductCode), ("@Level", r.BomLevel),
                        ("@Due", r.DueDate.Date), ("@Gross", r.GrossQty), ("@OnHand", r.OnHandQty),
                        ("@Sched", r.ScheduledQty), ("@Safety", r.SafetyQty), ("@Net", r.NetQty),
                        ("@Order", r.OrderQty), ("@Source", r.SourceType), ("@Lead", r.LeadTimeDays),
                        ("@Start", r.StartDate?.Date), ("@Partner", r.PartnerCode));
                }
            });

            watch.Stop();

            _db.Execute(@"
UPDATE dbo.t_mrp_run
SET Status = @Status, ProductCount = @Count, ShortageCount = @Short, ElapsedMs = @Ms
WHERE MrpRunId = @Id;",
                ("@Id", runId), ("@Status", Codes.MrpDone),
                ("@Count", results.Select(r => r.ProductCode).Distinct().Count()),
                ("@Short", shortage), ("@Ms", (int)watch.ElapsedMilliseconds));

            _audit.Log(actor, "MRP_RUN", "MRP", runId.ToString(),
                $"{plan.PlanNo} 品目 {results.Count} 行 / 手配要 {shortage} 件 / {watch.ElapsedMilliseconds} ミリ秒");

            return GetMrpRun(runId)!;
        }
        catch (Exception ex)
        {
            _db.Execute("UPDATE dbo.t_mrp_run SET Status = @Status, ErrorMessage = @Msg WHERE MrpRunId = @Id;",
                ("@Id", runId), ("@Status", Codes.MrpFailed),
                ("@Msg", ex.Message.Length > 1000 ? ex.Message[..1000] : ex.Message));
            throw;
        }
    }

    /// <summary>部品表を展開して、下位の品目の所要量を積む。</summary>
    private void Explode(Dictionary<string, List<(string Child, decimal Qty, decimal LossRate)>> bom,
                         string productCode, decimal qty, DateTime dueDate, int level,
                         List<BomNode> into)
    {
        if (level > 10) return;   // 部品表が輪になっている場合の歯止め

        into.Add(new BomNode(productCode, level, qty, dueDate.Date));

        if (!bom.TryGetValue(productCode, out var children)) return;

        foreach (var (child, childQty, loss) in children)
        {
            var need = qty * childQty * (1m + loss / 100m);
            Explode(bom, child, need, dueDate, level + 1, into);
        }
    }

    private Dictionary<string, List<(string Child, decimal Qty, decimal LossRate)>> LoadBom()
    {
        var dict = new Dictionary<string, List<(string, decimal, decimal)>>(StringComparer.OrdinalIgnoreCase);

        foreach (var (parent, child, qty, loss) in _db.Query(@"
SELECT ParentProductCode, ChildProductCode, Quantity, LossRate
FROM dbo.m_product_component ORDER BY ParentProductCode, [LineNo];",
            r => (Database.GetString(r, "ParentProductCode"),
                  Database.GetString(r, "ChildProductCode"),
                  Database.GetDecimal(r, "Quantity"),
                  Database.GetDecimal(r, "LossRate"))))
        {
            if (!dict.TryGetValue(parent, out var list))
            {
                list = new List<(string, decimal, decimal)>();
                dict[parent] = list;
            }
            list.Add((child, qty, loss));
        }
        return dict;
    }

    private sealed record ProductPlanning(string SourceType, int LeadTimeDays, decimal SafetyStock,
                                          decimal LotSize, string? PartnerCode);

    private Dictionary<string, ProductPlanning> LoadProductPlanning() => _db.Query(@"
SELECT p.ProductCode, p.SourceType, p.LeadTimeDays, p.SafetyStock, p.LotSize,
       (SELECT TOP 1 s.PartnerCode FROM dbo.m_product_supplier s
        WHERE s.ProductCode = p.ProductCode AND s.IsActive = 1
        ORDER BY s.IsPrimary DESC, s.Priority) AS PartnerCode
FROM dbo.m_product p WHERE p.IsActive = 1;",
        r => (Code: Database.GetString(r, "ProductCode"),
              Info: new ProductPlanning(
                  Database.GetString(r, "SourceType"),
                  Database.GetInt(r, "LeadTimeDays"),
                  Database.GetDecimal(r, "SafetyStock"),
                  Database.GetDecimal(r, "LotSize"),
                  Database.GetStringOrNull(r, "PartnerCode"))))
        .ToDictionary(x => x.Code, x => x.Info, StringComparer.OrdinalIgnoreCase);

    private Dictionary<string, decimal> LoadOnHand() => _db.Query(@"
SELECT ProductCode, SUM(Quantity) AS Qty FROM dbo.t_inventory GROUP BY ProductCode;",
        r => (Code: Database.GetString(r, "ProductCode"), Qty: Database.GetDecimal(r, "Qty")))
        .ToDictionary(x => x.Code, x => x.Qty, StringComparer.OrdinalIgnoreCase);

    /// <summary>入荷・完成の予定 (発注済みで未検収、製造中のロット)。</summary>
    private Dictionary<string, decimal> LoadScheduled()
    {
        var dict = new Dictionary<string, decimal>(StringComparer.OrdinalIgnoreCase);

        foreach (var (code, qty) in _db.Query(@"
SELECT l.ProductCode, SUM(l.Quantity) AS Qty
FROM dbo.t_purchase_order_line l
INNER JOIN dbo.t_purchase_order o ON o.PurchaseOrderId = l.PurchaseOrderId
WHERE o.Status = N'ORDERED' AND l.ProductCode IS NOT NULL
GROUP BY l.ProductCode;",
            r => (Database.GetString(r, "ProductCode"), Database.GetDecimal(r, "Qty"))))
        {
            dict[code] = dict.GetValueOrDefault(code) + qty;
        }

        foreach (var (code, qty) in _db.Query(@"
SELECT ProductCode, SUM(PlannedQty - CompletedQty) AS Qty
FROM dbo.t_lot WHERE Status IN (N'PLANNED', N'RELEASED', N'WIP', N'SEMI')
GROUP BY ProductCode;",
            r => (Database.GetString(r, "ProductCode"), Database.GetDecimal(r, "Qty"))))
        {
            dict[code] = dict.GetValueOrDefault(code) + qty;
        }

        return dict;
    }

    public List<MrpRun> ListMrpRuns(int? planId = null) => _db.Query(@"
SELECT r.MrpRunId, r.PlanId, p.PlanNo, r.RunNo, r.RunAt, r.RunByUserId, u.UserName,
       r.JobId, r.Status, r.ProductCount, r.ShortageCount, r.ElapsedMs, r.ErrorMessage
FROM dbo.t_mrp_run r
INNER JOIN dbo.t_production_plan p ON p.PlanId = r.PlanId
LEFT JOIN dbo.m_user u ON u.UserId = r.RunByUserId
WHERE (@Plan IS NULL OR r.PlanId = @Plan)
ORDER BY r.MrpRunId DESC;",
        r => new MrpRun
        {
            MrpRunId = Database.GetInt(r, "MrpRunId"),
            PlanId = Database.GetInt(r, "PlanId"),
            PlanNo = Database.GetStringOrNull(r, "PlanNo"),
            RunNo = Database.GetString(r, "RunNo"),
            RunAt = Database.GetDate(r, "RunAt"),
            RunByUserId = Database.GetInt(r, "RunByUserId"),
            RunByName = Database.GetStringOrNull(r, "UserName"),
            JobId = Database.GetIntOrNull(r, "JobId"),
            Status = Database.GetString(r, "Status"),
            ProductCount = Database.GetInt(r, "ProductCount"),
            ShortageCount = Database.GetInt(r, "ShortageCount"),
            ElapsedMs = Database.GetInt(r, "ElapsedMs"),
            ErrorMessage = Database.GetStringOrNull(r, "ErrorMessage"),
        }, ("@Plan", planId));

    public MrpRun? GetMrpRun(int runId)
    {
        var run = ListMrpRuns().FirstOrDefault(r => r.MrpRunId == runId);
        if (run is null) return null;
        run.Results = ListMrpResults(runId);
        return run;
    }

    public List<MrpResult> ListMrpResults(int runId, bool shortageOnly = false) => _db.Query(@"
SELECT r.MrpResultId, r.MrpRunId, r.ProductCode, p.ProductName, p.UnitName, r.BomLevel,
       r.DueDate, r.GrossQty, r.OnHandQty, r.ScheduledQty, r.SafetyQty, r.NetQty, r.OrderQty,
       r.SourceType, r.LeadTimeDays, r.StartDate, r.PartnerCode, pt.PartnerName,
       r.IsReleased, r.LotId, r.PurchaseOrderId, r.SubcontractId, r.Remarks
FROM dbo.t_mrp_result r
LEFT JOIN dbo.m_product p ON p.ProductCode = r.ProductCode
LEFT JOIN dbo.m_partner pt ON pt.PartnerCode = r.PartnerCode
WHERE r.MrpRunId = @Id AND (@ShortageOnly = 0 OR r.NetQty > 0)
ORDER BY r.BomLevel, r.ProductCode, r.DueDate;",
        r => new MrpResult
        {
            MrpResultId = Database.GetInt(r, "MrpResultId"),
            MrpRunId = Database.GetInt(r, "MrpRunId"),
            ProductCode = Database.GetString(r, "ProductCode"),
            ProductName = Database.GetStringOrNull(r, "ProductName"),
            UnitName = Database.GetStringOrNull(r, "UnitName"),
            BomLevel = Database.GetInt(r, "BomLevel"),
            DueDate = Database.GetDate(r, "DueDate"),
            GrossQty = Database.GetDecimal(r, "GrossQty"),
            OnHandQty = Database.GetDecimal(r, "OnHandQty"),
            ScheduledQty = Database.GetDecimal(r, "ScheduledQty"),
            SafetyQty = Database.GetDecimal(r, "SafetyQty"),
            NetQty = Database.GetDecimal(r, "NetQty"),
            OrderQty = Database.GetDecimal(r, "OrderQty"),
            SourceType = Database.GetString(r, "SourceType"),
            LeadTimeDays = Database.GetInt(r, "LeadTimeDays"),
            StartDate = Database.GetDateOrNull(r, "StartDate"),
            PartnerCode = Database.GetStringOrNull(r, "PartnerCode"),
            PartnerName = Database.GetStringOrNull(r, "PartnerName"),
            IsReleased = Database.GetBool(r, "IsReleased"),
            LotId = Database.GetIntOrNull(r, "LotId"),
            PurchaseOrderId = Database.GetIntOrNull(r, "PurchaseOrderId"),
            SubcontractId = Database.GetIntOrNull(r, "SubcontractId"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
        }, ("@Id", runId), ("@ShortageOnly", shortageOnly));

    /// <summary>
    /// 所要量計算の結果から、自社製造の分だけ製造ロットを起こす。
    /// 購買と外注は、それぞれの画面から手配する。
    /// </summary>
    public int ReleaseMakeOrders(User actor, int runId, string deptCode)
    {
        var targets = ListMrpResults(runId, shortageOnly: true)
            .Where(r => r.SourceType == Codes.SourceMake && !r.IsReleased && r.OrderQty > 0)
            .ToList();

        if (targets.Count == 0) throw new BusinessException("製造の手配が必要な品目がありません。");

        return _db.InTransaction((con, tx) =>
        {
            var made = 0;
            foreach (var r in targets)
            {
                var lotNo = NumberGenerator.NextLotNo(con, tx, r.StartDate ?? DateTime.Today);

                var lotId = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_lot
 (LotNo, ProductCode, DeptCode, PlannedQty, PlanDate, Status, MrpResultId, Remarks,
  CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.LotId
VALUES (@No, @Product, @Dept, @Qty, @Date, @Status, @Mrp, @Remarks, @User, @User);",
                    ("@No", lotNo), ("@Product", r.ProductCode), ("@Dept", deptCode),
                    ("@Qty", r.OrderQty), ("@Date", (r.StartDate ?? DateTime.Today).Date),
                    ("@Status", Codes.LotPlanned), ("@Mrp", r.MrpResultId),
                    ("@Remarks", $"所要量計算 {runId} から自動作成 (完成希望 {r.DueDate:yyyy/MM/dd})"),
                    ("@User", actor.UserId)));

                Database.Execute(con, tx,
                    "UPDATE dbo.t_mrp_result SET IsReleased = 1, LotId = @Lot WHERE MrpResultId = @Id;",
                    ("@Id", r.MrpResultId), ("@Lot", lotId));
                made++;
            }

            AuditService.Log(con, tx, actor, "MRP_RELEASED", "MRP", runId.ToString(),
                $"製造ロットを {made} 件作成");
            return made;
        });
    }

    /*================================================================
     * 外注加工 (委託生産)
     *==============================================================*/

    private const string SubSelect = @"
SELECT s.SubcontractId, s.SubcontractNo, s.PartnerCode, p.PartnerName,
       s.WorkcenterCode, w.WorkcenterName, s.DeptCode, d.DeptName,
       s.ProductCode, pr.ProductName, s.ProcessCode, pc.ProcessName,
       s.LotId, l.LotNo, s.OrderQty, s.ReceivedQty, s.DefectQty,
       s.OrderDate, s.DueDate, s.ReceivedDate, s.SupplyType, s.ProcessingFee, s.SupplyAmount,
       s.Status, s.PurchaseOrderId, o.OrderNo, s.Remarks,
       s.CreatedAt, s.CreatedByUserId, s.UpdatedAt, s.UpdatedByUserId, s.RowVer
FROM dbo.t_subcontract_order s
LEFT JOIN dbo.m_partner p ON p.PartnerCode = s.PartnerCode
LEFT JOIN dbo.m_workcenter w ON w.WorkcenterCode = s.WorkcenterCode
LEFT JOIN dbo.m_department d ON d.DeptCode = s.DeptCode
LEFT JOIN dbo.m_product pr ON pr.ProductCode = s.ProductCode
LEFT JOIN dbo.m_process pc ON pc.ProcessCode = s.ProcessCode
LEFT JOIN dbo.t_lot l ON l.LotId = s.LotId
LEFT JOIN dbo.t_purchase_order o ON o.PurchaseOrderId = s.PurchaseOrderId";

    private static SubcontractOrder MapSub(SqlDataReader r) => new()
    {
        SubcontractId = Database.GetInt(r, "SubcontractId"),
        SubcontractNo = Database.GetString(r, "SubcontractNo"),
        PartnerCode = Database.GetString(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        WorkcenterCode = Database.GetStringOrNull(r, "WorkcenterCode"),
        WorkcenterName = Database.GetStringOrNull(r, "WorkcenterName"),
        DeptCode = Database.GetString(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        ProductCode = Database.GetString(r, "ProductCode"),
        ProductName = Database.GetStringOrNull(r, "ProductName"),
        ProcessCode = Database.GetStringOrNull(r, "ProcessCode"),
        ProcessName = Database.GetStringOrNull(r, "ProcessName"),
        LotId = Database.GetIntOrNull(r, "LotId"),
        LotNo = Database.GetStringOrNull(r, "LotNo"),
        OrderQty = Database.GetDecimal(r, "OrderQty"),
        ReceivedQty = Database.GetDecimal(r, "ReceivedQty"),
        DefectQty = Database.GetDecimal(r, "DefectQty"),
        OrderDate = Database.GetDate(r, "OrderDate"),
        DueDate = Database.GetDateOrNull(r, "DueDate"),
        ReceivedDate = Database.GetDateOrNull(r, "ReceivedDate"),
        SupplyType = Database.GetString(r, "SupplyType"),
        ProcessingFee = Database.GetDecimal(r, "ProcessingFee"),
        SupplyAmount = Database.GetDecimal(r, "SupplyAmount"),
        Status = Database.GetString(r, "Status"),
        PurchaseOrderId = Database.GetIntOrNull(r, "PurchaseOrderId"),
        PurchaseOrderNo = Database.GetStringOrNull(r, "OrderNo"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    public List<SubcontractOrder> SearchSubcontracts(SubcontractFilter f) => _db.Query(SubSelect + @"
WHERE (@Status IS NULL OR s.Status = @Status)
  AND (@Partner IS NULL OR s.PartnerCode = @Partner)
  AND (@From IS NULL OR s.OrderDate >= @From)
  AND (@To IS NULL OR s.OrderDate <= @To)
  AND (@OverdueOnly = 0 OR (s.Status IN (@Ordered, @Supplied) AND s.DueDate < CAST(GETDATE() AS DATE)))
ORDER BY s.SubcontractId DESC;", MapSub,
        ("@Status", string.IsNullOrWhiteSpace(f.Status) ? null : f.Status),
        ("@Partner", string.IsNullOrWhiteSpace(f.PartnerCode) ? null : f.PartnerCode),
        ("@From", f.From?.Date), ("@To", f.To?.Date), ("@OverdueOnly", f.OverdueOnly),
        ("@Ordered", Codes.SbcOrdered), ("@Supplied", Codes.SbcSupplied));

    public SubcontractOrder? GetSubcontract(int id)
    {
        var s = _db.QueryFirst(SubSelect + " WHERE s.SubcontractId = @Id;", MapSub, ("@Id", id));
        if (s is null) return null;
        s.Lines = _db.Query(@"
SELECT l.SubcontractLineId, l.SubcontractId, l.[LineNo], l.ProductCode, p.ProductName, p.UnitName,
       l.SupplyQty, l.UnitPrice, l.Amount, l.SuppliedDate, l.InventoryMoveId, l.Remarks
FROM dbo.t_subcontract_line l
LEFT JOIN dbo.m_product p ON p.ProductCode = l.ProductCode
WHERE l.SubcontractId = @Id ORDER BY l.[LineNo];",
            r => new SubcontractLine
            {
                SubcontractLineId = Database.GetInt(r, "SubcontractLineId"),
                SubcontractId = Database.GetInt(r, "SubcontractId"),
                LineNo = Database.GetInt(r, "LineNo"),
                ProductCode = Database.GetString(r, "ProductCode"),
                ProductName = Database.GetStringOrNull(r, "ProductName"),
                UnitName = Database.GetStringOrNull(r, "UnitName"),
                SupplyQty = Database.GetDecimal(r, "SupplyQty"),
                UnitPrice = Database.GetDecimal(r, "UnitPrice"),
                Amount = Database.GetDecimal(r, "Amount"),
                SuppliedDate = Database.GetDateOrNull(r, "SuppliedDate"),
                InventoryMoveId = Database.GetIntOrNull(r, "InventoryMoveId"),
                Remarks = Database.GetStringOrNull(r, "Remarks"),
            }, ("@Id", id));
        return s;
    }

    public int SaveSubcontract(User actor, SubcontractOrder s)
    {
        if (string.IsNullOrWhiteSpace(s.PartnerCode)) throw new BusinessException("委託先を選んでください。");
        if (string.IsNullOrWhiteSpace(s.ProductCode)) throw new BusinessException("加工する品目を選んでください。");
        if (s.OrderQty <= 0) throw new BusinessException("委託数量は 1 以上で入力してください。");
        if (s.DueDate is { } d && d.Date < s.OrderDate.Date)
            throw new BusinessException("納期は委託日以降の日付にしてください。");
        if (s.SubcontractId > 0 && !s.IsEditable)
            throw new BusinessException("発注済みの外注加工は変更できません。");

        foreach (var l in s.Lines)
            l.Amount = Math.Round(l.SupplyQty * l.UnitPrice, 0, MidpointRounding.AwayFromZero);

        s.SupplyAmount = s.SupplyType == Codes.SupplyPaid ? s.Lines.Sum(l => l.Amount) : 0m;

        return _db.InTransaction((con, tx) =>
        {
            var args = new (string, object?)[]
            {
                ("@Id", s.SubcontractId), ("@Partner", s.PartnerCode),
                ("@Wc", string.IsNullOrWhiteSpace(s.WorkcenterCode) ? null : s.WorkcenterCode),
                ("@Dept", s.DeptCode), ("@Product", s.ProductCode),
                ("@Process", string.IsNullOrWhiteSpace(s.ProcessCode) ? null : s.ProcessCode),
                ("@Lot", s.LotId), ("@Qty", s.OrderQty),
                ("@OrderDate", s.OrderDate.Date), ("@Due", s.DueDate?.Date),
                ("@Supply", s.SupplyType), ("@Fee", s.ProcessingFee), ("@SupplyAmt", s.SupplyAmount),
                ("@Remarks", s.Remarks), ("@User", actor.UserId),
            };

            if (s.SubcontractId > 0)
            {
                Database.Execute(con, tx, @"
UPDATE dbo.t_subcontract_order
SET PartnerCode = @Partner, WorkcenterCode = @Wc, DeptCode = @Dept, ProductCode = @Product,
    ProcessCode = @Process, LotId = @Lot, OrderQty = @Qty, OrderDate = @OrderDate, DueDate = @Due,
    SupplyType = @Supply, ProcessingFee = @Fee, SupplyAmount = @SupplyAmt, Remarks = @Remarks,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE SubcontractId = @Id;", args);

                Database.Execute(con, tx, "DELETE FROM dbo.t_subcontract_line WHERE SubcontractId = @Id;",
                    ("@Id", s.SubcontractId));
            }
            else
            {
                s.SubcontractNo = NumberGenerator.NextSubcontractNo(con, tx, s.OrderDate);
                s.SubcontractId = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_subcontract_order
 (SubcontractNo, PartnerCode, WorkcenterCode, DeptCode, ProductCode, ProcessCode, LotId,
  OrderQty, OrderDate, DueDate, SupplyType, ProcessingFee, SupplyAmount, Status, Remarks,
  CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.SubcontractId
VALUES (@No, @Partner, @Wc, @Dept, @Product, @Process, @Lot, @Qty, @OrderDate, @Due,
        @Supply, @Fee, @SupplyAmt, @Status, @Remarks, @User, @User);",
                    args.Append(("@No", (object?)s.SubcontractNo))
                        .Append(("@Status", (object?)Codes.SbcDraft)).ToArray()));
            }

            var no = 0;
            foreach (var l in s.Lines)
            {
                no++;
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_subcontract_line
 (SubcontractId, [LineNo], ProductCode, SupplyQty, UnitPrice, Amount, Remarks)
VALUES (@Id, @No, @Product, @Qty, @Price, @Amount, @Remarks);",
                    ("@Id", s.SubcontractId), ("@No", no), ("@Product", l.ProductCode),
                    ("@Qty", l.SupplyQty), ("@Price", l.UnitPrice), ("@Amount", l.Amount),
                    ("@Remarks", l.Remarks));
            }

            AuditService.Log(con, tx, actor, "SUBCONTRACT_SAVED", "SUBCONTRACT", s.SubcontractId.ToString(),
                $"{s.SubcontractNo} {s.PartnerName} {s.OrderQty:N0} ({Codes.SupplyTypeName(s.SupplyType)})");
            return s.SubcontractId;
        });
    }

    public void PlaceSubcontract(User actor, int id)
    {
        var s = GetSubcontract(id) ?? throw new BusinessException("外注加工が見つかりません。");
        if (s.Status != Codes.SbcDraft) throw new BusinessException("作成中のものだけ発注できます。");
        if (s.SupplyType != Codes.SupplyNone && s.Lines.Count == 0)
            throw new BusinessException("支給する材料を 1 行以上入れてください。支給しない場合は「支給なし」を選んでください。");

        _db.Execute(@"
UPDATE dbo.t_subcontract_order SET Status = @Status, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE SubcontractId = @Id;",
            ("@Id", id), ("@Status", Codes.SbcOrdered), ("@User", actor.UserId));

        _audit.Log(actor, "SUBCONTRACT_ORDERED", "SUBCONTRACT", id.ToString(), s.SubcontractNo);
    }

    /// <summary>
    /// 材料を支給する。在庫を減らし、支給済みにする。
    /// 有償支給でも無償支給でも、自社の在庫からは出ていく。
    /// </summary>
    public void Supply(User actor, int id, DateTime suppliedDate)
    {
        var s = GetSubcontract(id) ?? throw new BusinessException("外注加工が見つかりません。");
        if (!s.CanSupply) throw new BusinessException("発注済みで、支給のあるものだけ支給できます。");

        foreach (var l in s.Lines.Where(l => l.SuppliedDate is null))
        {
            // 在庫の増減と移動平均の計算は在庫サービスに任せる。
            // ここで直接テーブルを触ると、単価の計算が二重になってしまう。
            _inventory.Issue(actor, l.ProductCode, Codes.StockMaterial, l.SupplyQty,
                suppliedDate.Date, "SUBCONTRACT", s.SubcontractId,
                $"外注支給 {s.SubcontractNo} ({s.PartnerName})");

            _db.Execute("UPDATE dbo.t_subcontract_line SET SuppliedDate = @Date WHERE SubcontractLineId = @Id;",
                ("@Id", l.SubcontractLineId), ("@Date", suppliedDate.Date));
        }

        _db.Execute(@"
UPDATE dbo.t_subcontract_order SET Status = @Status, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE SubcontractId = @Id;",
            ("@Id", id), ("@Status", Codes.SbcSupplied), ("@User", actor.UserId));

        _audit.Log(actor, "SUBCONTRACT_SUPPLIED", "SUBCONTRACT", id.ToString(),
            $"{s.SubcontractNo} 材料を支給 ({Codes.SupplyTypeName(s.SupplyType)})");
    }

    /// <summary>
    /// 加工品を受け入れる。在庫を増やし、加工賃の発注を作る。
    /// 有償支給の場合は、支給額も含めた額で買い戻す。
    /// </summary>
    public void ReceiveSubcontract(User actor, int id, DateTime receivedDate,
                                   decimal goodQty, decimal defectQty, string? note)
    {
        var s = GetSubcontract(id) ?? throw new BusinessException("外注加工が見つかりません。");
        if (!s.CanReceive) throw new BusinessException("発注済みまたは支給済みのものだけ受け入れられます。");
        if (goodQty < 0 || defectQty < 0) throw new BusinessException("数量は 0 以上で入力してください。");
        if (goodQty + defectQty > s.OrderQty)
            throw new BusinessException($"受入数と不良数の合計が委託数量 {s.OrderQty:N0} を超えています。");
        if (receivedDate.Date < s.OrderDate.Date)
            throw new BusinessException("受入日は委託日以降の日付にしてください。");

        if (goodQty > 0)
        {
            // 加工後の 1 個あたりの原価 = (支給した材料 + 加工賃) ÷ 良品数
            var materialCost = s.Lines.Sum(l => l.Amount);
            var unitCost = Math.Round((s.ProcessingFee + materialCost) / goodQty, 4, MidpointRounding.AwayFromZero);

            // 工程を委託した場合は半製品、完成品を委託した場合は製品として受け入れる
            var state = string.IsNullOrWhiteSpace(s.ProcessCode) ? Codes.StockFinished : Codes.StockSemi;

            _inventory.Receive(actor, s.ProductCode, state, goodQty, unitCost,
                receivedDate.Date, "SUBCONTRACT", s.SubcontractId,
                $"外注受入 {s.SubcontractNo} ({s.PartnerName})");
        }

        _db.Execute(@"
UPDATE dbo.t_subcontract_order
SET ReceivedQty = ReceivedQty + @Good, DefectQty = DefectQty + @Defect,
    ReceivedDate = @Date, Status = @Status, Remarks = ISNULL(Remarks + CHAR(13) + CHAR(10), N'') + @Note,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE SubcontractId = @Id;",
            ("@Id", id), ("@Good", goodQty), ("@Defect", defectQty),
            ("@Date", receivedDate.Date), ("@Status", Codes.SbcReceived),
            ("@Note", string.IsNullOrWhiteSpace(note) ? "" : $"[受入 {receivedDate:MM/dd}] {note}"),
            ("@User", actor.UserId));

        _audit.Log(actor, "SUBCONTRACT_RECEIVED", "SUBCONTRACT", id.ToString(),
            $"{s.SubcontractNo} 受入 {goodQty:N0} / 不良 {defectQty:N0}");
    }

    public void CancelSubcontract(User actor, int id, string reason)
    {
        _db.Execute(@"
UPDATE dbo.t_subcontract_order
SET Status = @Status, Remarks = ISNULL(Remarks + CHAR(13) + CHAR(10), N'') + @Reason,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE SubcontractId = @Id;",
            ("@Id", id), ("@Status", Codes.SbcCanceled),
            ("@Reason", $"[取消] {reason}"), ("@User", actor.UserId));
        _audit.Log(actor, "SUBCONTRACT_CANCELED", "SUBCONTRACT", id.ToString(), reason);
    }

    /*================================================================
     * 設備負荷 (山積み)
     *==============================================================*/

    /// <summary>
    /// 生産計画を工順に展開し、作業区ごと・日ごとの必要時間を積む。
    ///
    /// 必要時間 = 段取時間 + 標準時間 × 数量。
    /// 完成希望日から逆算して、工程を 1 日ずつさかのぼって割り当てる。
    /// 能力を超えた日は「山崩し」が必要な日として印を付ける。
    /// </summary>
    public int CalculateLoad(User actor, int planId)
    {
        var plan = GetPlan(planId) ?? throw new BusinessException("生産計画が見つかりません。");
        var workcenters = ListWorkcenters().ToDictionary(w => w.WorkcenterCode, StringComparer.OrdinalIgnoreCase);

        var routes = _db.Query(@"
SELECT pp.ProductCode, pp.[LineNo], pp.ProcessCode, pp.StandardHours, pp.SetupHours,
       pp.WorkcenterCode, pp.IsSubcontract
FROM dbo.m_product_process pp
WHERE pp.WorkcenterCode IS NOT NULL
ORDER BY pp.ProductCode, pp.[LineNo];",
            r => (Product: Database.GetString(r, "ProductCode"),
                  LineNo: Database.GetInt(r, "LineNo"),
                  Hours: Database.GetDecimal(r, "StandardHours"),
                  Setup: Database.GetDecimal(r, "SetupHours"),
                  Workcenter: Database.GetString(r, "WorkcenterCode")));

        var byProduct = routes.GroupBy(r => r.Product)
            .ToDictionary(g => g.Key, g => g.OrderBy(x => x.LineNo).ToList(), StringComparer.OrdinalIgnoreCase);

        // 部品表も展開して、下位の品目の工程も積む
        var bom = LoadBom();
        var demands = new List<BomNode>();
        foreach (var line in plan.Lines)
            Explode(bom, line.ProductCode, line.PlanQty, line.DueDate, 0, demands);

        var load = new Dictionary<(string Wc, DateTime Day), decimal>();

        foreach (var d in demands)
        {
            if (!byProduct.TryGetValue(d.ProductCode, out var route)) continue;

            // 最終工程を完成希望日に置き、前の工程を 1 稼働日ずつ前へ。
            // 土日に積むと必ず能力超過になってしまうため、稼働日だけを使う。
            var day = PreviousWorkday(d.DueDate, includeSelf: true);

            foreach (var step in Enumerable.Reverse(route))
            {
                var hours = step.Setup + step.Hours * d.Qty;
                if (hours <= 0) continue;

                var key = (step.Workcenter, day.Date);
                load[key] = load.GetValueOrDefault(key) + hours;
                day = PreviousWorkday(day.AddDays(-1), includeSelf: true);
            }
        }

        return _db.InTransaction((con, tx) =>
        {
            Database.Execute(con, tx, "DELETE FROM dbo.t_workcenter_load WHERE PlanId = @Id;",
                ("@Id", planId));

            var n = 0;
            foreach (var ((wcCode, day), hours) in load.OrderBy(x => x.Key.Wc).ThenBy(x => x.Key.Day))
            {
                if (!workcenters.TryGetValue(wcCode, out var wc)) continue;

                var capacity = IsWorkday(day) ? wc.DailyCapacity : 0m;
                var rate = capacity == 0 ? (hours > 0 ? 999m : 0m)
                    : Math.Round(hours * 100m / capacity, 4);

                Database.Execute(con, tx, @"
INSERT INTO dbo.t_workcenter_load
 (PlanId, WorkcenterCode, LoadDate, CapacityHours, LoadHours, LoadRate, IsOverload)
VALUES (@Plan, @Wc, @Date, @Cap, @Load, @Rate, @Over);",
                    ("@Plan", planId), ("@Wc", wcCode), ("@Date", day),
                    ("@Cap", capacity), ("@Load", Math.Round(hours, 2)),
                    ("@Rate", rate), ("@Over", hours > capacity));
                n++;
            }

            AuditService.Log(con, tx, actor, "LOAD_CALCULATED", "PRODUCTION_PLAN", planId.ToString(),
                $"{plan.PlanNo} 山積み {n} 行");
            return n;
        });
    }

    /// <summary>土日は稼働しないものとする。祝日カレンダーは持っていない。</summary>
    private static bool IsWorkday(DateTime d) =>
        d.DayOfWeek is not (DayOfWeek.Saturday or DayOfWeek.Sunday);

    /// <summary>その日を含めて、直前の稼働日までさかのぼる。</summary>
    private static DateTime PreviousWorkday(DateTime date, bool includeSelf)
    {
        var d = includeSelf ? date.Date : date.Date.AddDays(-1);
        var guard = 0;
        while (!IsWorkday(d) && guard++ < 14) d = d.AddDays(-1);
        return d;
    }

    public List<WorkcenterLoadSummary> GetLoadSummary(int planId)
    {
        var rows = _db.Query(@"
SELECT l.LoadId, l.PlanId, l.WorkcenterCode, w.WorkcenterName, w.IsSubcontract,
       l.LoadDate, l.CapacityHours, l.LoadHours, l.LoadRate, l.IsOverload
FROM dbo.t_workcenter_load l
INNER JOIN dbo.m_workcenter w ON w.WorkcenterCode = l.WorkcenterCode
WHERE l.PlanId = @Id
ORDER BY w.DisplayOrder, l.LoadDate;",
            r => (Load: new WorkcenterLoad
            {
                LoadId = Database.GetInt(r, "LoadId"),
                PlanId = Database.GetInt(r, "PlanId"),
                WorkcenterCode = Database.GetString(r, "WorkcenterCode"),
                WorkcenterName = Database.GetStringOrNull(r, "WorkcenterName"),
                LoadDate = Database.GetDate(r, "LoadDate"),
                CapacityHours = Database.GetDecimal(r, "CapacityHours"),
                LoadHours = Database.GetDecimal(r, "LoadHours"),
                LoadRate = Database.GetDecimal(r, "LoadRate"),
                IsOverload = Database.GetBool(r, "IsOverload"),
            },
            IsSub: Database.GetBool(r, "IsSubcontract")), ("@Id", planId));

        return rows.GroupBy(x => x.Load.WorkcenterCode).Select(g => new WorkcenterLoadSummary
        {
            WorkcenterCode = g.Key,
            WorkcenterName = g.First().Load.WorkcenterName ?? g.Key,
            IsSubcontract = g.First().IsSub,
            TotalCapacity = g.Sum(x => x.Load.CapacityHours),
            TotalLoad = g.Sum(x => x.Load.LoadHours),
            OverloadDays = g.Count(x => x.Load.IsOverload),
            Days = g.Select(x => x.Load).OrderBy(l => l.LoadDate).ToList(),
        }).ToList();
    }
}
