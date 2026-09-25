using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 建設業の積算。
///
///   内訳書 (大科目 / 中科目 / 細目)
///     細目 = 数量 × 単価。単価は単価マスタか複合単価 (歩掛) から引く
///     直接工事費 ─ 共通仮設費 ─ 現場管理費 ─ 一般管理費等 ─ 工事価格
///
/// 確定した積算は、販売見積 (受注のための提出) と
/// 工事実行予算 (受注後の原価の目標) の両方へ渡せる。
/// </summary>
public sealed class EstimateService
{
    private readonly Database _db;
    private readonly AuditService _audit;
    private readonly MasterService _master;

    public EstimateService(Database db, AuditService audit, MasterService master)
    {
        _db = db;
        _audit = audit;
        _master = master;
    }

    /*================================================================
     * 積算科目・単価・歩掛
     *==============================================================*/

    public List<CostItem> ListCostItems() => _db.Query(@"
SELECT CostItemCode, CostItemName, ParentCode, ItemLevel, CostType, UnitName,
       AccountCode, DisplayOrder, IsActive
FROM dbo.m_cost_item WHERE IsActive = 1 ORDER BY DisplayOrder, CostItemCode;",
        r => new CostItem
        {
            CostItemCode = Database.GetString(r, "CostItemCode"),
            CostItemName = Database.GetString(r, "CostItemName"),
            ParentCode = Database.GetStringOrNull(r, "ParentCode"),
            ItemLevel = Database.GetByte(r, "ItemLevel"),
            CostType = Database.GetString(r, "CostType"),
            UnitName = Database.GetStringOrNull(r, "UnitName"),
            AccountCode = Database.GetStringOrNull(r, "AccountCode"),
            DisplayOrder = Database.GetInt(r, "DisplayOrder"),
            IsActive = Database.GetBool(r, "IsActive"),
        });

    public List<UnitPrice> ListUnitPrices(string? keyword = null, string? costType = null) => _db.Query(@"
SELECT UnitPriceId, PriceCode, PriceName, Spec, CostType, UnitName, UnitPrice,
       AreaCode, EffectiveFrom, EffectiveTo, SourceName, IsActive
FROM dbo.m_unit_price
WHERE IsActive = 1
  AND (@Kw IS NULL OR PriceName LIKE @Kw OR PriceCode LIKE @Kw OR Spec LIKE @Kw)
  AND (@Type IS NULL OR CostType = @Type)
ORDER BY CostType, PriceName;",
        r => new UnitPrice
        {
            UnitPriceId = Database.GetInt(r, "UnitPriceId"),
            PriceCode = Database.GetString(r, "PriceCode"),
            PriceName = Database.GetString(r, "PriceName"),
            Spec = Database.GetStringOrNull(r, "Spec"),
            CostType = Database.GetString(r, "CostType"),
            UnitName = Database.GetString(r, "UnitName"),
            Price = Database.GetDecimal(r, "UnitPrice"),
            AreaCode = Database.GetString(r, "AreaCode"),
            EffectiveFrom = Database.GetDate(r, "EffectiveFrom"),
            EffectiveTo = Database.GetDateOrNull(r, "EffectiveTo"),
            SourceName = Database.GetStringOrNull(r, "SourceName"),
            IsActive = Database.GetBool(r, "IsActive"),
        },
        ("@Kw", string.IsNullOrWhiteSpace(keyword) ? null : $"%{keyword}%"),
        ("@Type", string.IsNullOrWhiteSpace(costType) ? null : costType));

    public int SaveUnitPrice(User actor, UnitPrice p)
    {
        if (string.IsNullOrWhiteSpace(p.PriceCode) || string.IsNullOrWhiteSpace(p.PriceName))
            throw new BusinessException("単価コードと名称を入力してください。");
        if (p.Price < 0) throw new BusinessException("単価は 0 以上で入力してください。");

        var args = new (string, object?)[]
        {
            ("@Id", p.UnitPriceId), ("@Code", p.PriceCode), ("@Name", p.PriceName),
            ("@Spec", p.Spec), ("@Type", p.CostType), ("@Unit", p.UnitName),
            ("@Price", p.Price), ("@Area", p.AreaCode), ("@From", p.EffectiveFrom.Date),
            ("@To", p.EffectiveTo?.Date), ("@Source", p.SourceName), ("@Active", p.IsActive),
        };

        if (p.UnitPriceId > 0)
        {
            _db.Execute(@"
UPDATE dbo.m_unit_price
SET PriceCode = @Code, PriceName = @Name, Spec = @Spec, CostType = @Type, UnitName = @Unit,
    UnitPrice = @Price, AreaCode = @Area, EffectiveFrom = @From, EffectiveTo = @To,
    SourceName = @Source, IsActive = @Active
WHERE UnitPriceId = @Id;", args);
        }
        else
        {
            p.UnitPriceId = Convert.ToInt32(_db.Scalar(@"
INSERT INTO dbo.m_unit_price
 (PriceCode, PriceName, Spec, CostType, UnitName, UnitPrice, AreaCode, EffectiveFrom, EffectiveTo, SourceName, IsActive)
OUTPUT INSERTED.UnitPriceId
VALUES (@Code, @Name, @Spec, @Type, @Unit, @Price, @Area, @From, @To, @Source, @Active);", args));
        }

        _audit.Log(actor, "UNIT_PRICE_SAVE", "UNIT_PRICE", p.UnitPriceId.ToString(),
            $"{p.PriceName} {p.Price:N0}円/{p.UnitName}");
        return p.UnitPriceId;
    }

    public List<CompositePrice> ListComposites(bool withLines = false)
    {
        var list = _db.Query(@"
SELECT CompositeId, CompositeCode, CompositeName, Spec, UnitName,
       MaterialCost, LaborCost, MachineCost, OtherCost, TotalCost,
       EffectiveFrom, Remarks, IsActive
FROM dbo.m_composite_price WHERE IsActive = 1 ORDER BY CompositeCode;",
            r => new CompositePrice
            {
                CompositeId = Database.GetInt(r, "CompositeId"),
                CompositeCode = Database.GetString(r, "CompositeCode"),
                CompositeName = Database.GetString(r, "CompositeName"),
                Spec = Database.GetStringOrNull(r, "Spec"),
                UnitName = Database.GetString(r, "UnitName"),
                MaterialCost = Database.GetDecimal(r, "MaterialCost"),
                LaborCost = Database.GetDecimal(r, "LaborCost"),
                MachineCost = Database.GetDecimal(r, "MachineCost"),
                OtherCost = Database.GetDecimal(r, "OtherCost"),
                TotalCost = Database.GetDecimal(r, "TotalCost"),
                EffectiveFrom = Database.GetDate(r, "EffectiveFrom"),
                Remarks = Database.GetStringOrNull(r, "Remarks"),
                IsActive = Database.GetBool(r, "IsActive"),
            });

        if (!withLines || list.Count == 0) return list;

        var lines = _db.Query(@"
SELECT CompositeLineId, CompositeId, [LineNo], PriceCode, ItemName, CostType,
       UnitName, Quantity, UnitPrice, Amount
FROM dbo.m_composite_line ORDER BY CompositeId, [LineNo];",
            r => new CompositeLine
            {
                CompositeLineId = Database.GetInt(r, "CompositeLineId"),
                CompositeId = Database.GetInt(r, "CompositeId"),
                LineNo = Database.GetInt(r, "LineNo"),
                PriceCode = Database.GetStringOrNull(r, "PriceCode"),
                ItemName = Database.GetString(r, "ItemName"),
                CostType = Database.GetString(r, "CostType"),
                UnitName = Database.GetStringOrNull(r, "UnitName"),
                Quantity = Database.GetDecimal(r, "Quantity"),
                UnitPrice = Database.GetDecimal(r, "UnitPrice"),
                Amount = Database.GetDecimal(r, "Amount"),
            });

        foreach (var c in list)
            c.Lines = lines.Where(l => l.CompositeId == c.CompositeId).ToList();

        return list;
    }

    /// <summary>
    /// 複合単価を保存する。明細の金額と合計は、単価マスタの最新値で組み立て直す。
    /// </summary>
    public int SaveComposite(User actor, CompositePrice c)
    {
        if (string.IsNullOrWhiteSpace(c.CompositeCode) || string.IsNullOrWhiteSpace(c.CompositeName))
            throw new BusinessException("複合単価のコードと名称を入力してください。");
        if (c.Lines.Count == 0)
            throw new BusinessException("内訳を 1 行以上入力してください。");

        // 単価マスタを参照している行は、最新の単価で置き換える
        var prices = ListUnitPrices().ToDictionary(p => p.PriceCode, StringComparer.OrdinalIgnoreCase);
        foreach (var l in c.Lines)
        {
            if (!string.IsNullOrWhiteSpace(l.PriceCode) && prices.TryGetValue(l.PriceCode!, out var p))
            {
                l.UnitPrice = p.Price;
                l.CostType = p.CostType;
                if (string.IsNullOrWhiteSpace(l.UnitName)) l.UnitName = p.UnitName;
            }
        }
        c.Recalculate();

        return _db.InTransaction((con, tx) =>
        {
            if (c.CompositeId > 0)
            {
                Database.Execute(con, tx, @"
UPDATE dbo.m_composite_price
SET CompositeCode = @Code, CompositeName = @Name, Spec = @Spec, UnitName = @Unit,
    MaterialCost = @Mat, LaborCost = @Lab, MachineCost = @Mac, OtherCost = @Oth,
    TotalCost = @Total, Remarks = @Remarks, IsActive = @Active
WHERE CompositeId = @Id;",
                    ("@Id", c.CompositeId), ("@Code", c.CompositeCode), ("@Name", c.CompositeName),
                    ("@Spec", c.Spec), ("@Unit", c.UnitName),
                    ("@Mat", c.MaterialCost), ("@Lab", c.LaborCost), ("@Mac", c.MachineCost),
                    ("@Oth", c.OtherCost), ("@Total", c.TotalCost),
                    ("@Remarks", c.Remarks), ("@Active", c.IsActive));

                Database.Execute(con, tx, "DELETE FROM dbo.m_composite_line WHERE CompositeId = @Id;",
                    ("@Id", c.CompositeId));
            }
            else
            {
                c.CompositeId = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.m_composite_price
 (CompositeCode, CompositeName, Spec, UnitName, MaterialCost, LaborCost, MachineCost,
  OtherCost, TotalCost, EffectiveFrom, Remarks, IsActive)
OUTPUT INSERTED.CompositeId
VALUES (@Code, @Name, @Spec, @Unit, @Mat, @Lab, @Mac, @Oth, @Total, @From, @Remarks, @Active);",
                    ("@Code", c.CompositeCode), ("@Name", c.CompositeName), ("@Spec", c.Spec),
                    ("@Unit", c.UnitName), ("@Mat", c.MaterialCost), ("@Lab", c.LaborCost),
                    ("@Mac", c.MachineCost), ("@Oth", c.OtherCost), ("@Total", c.TotalCost),
                    ("@From", c.EffectiveFrom.Date), ("@Remarks", c.Remarks), ("@Active", c.IsActive)));
            }

            var no = 0;
            foreach (var l in c.Lines)
            {
                no++;
                Database.Execute(con, tx, @"
INSERT INTO dbo.m_composite_line
 (CompositeId, [LineNo], PriceCode, ItemName, CostType, UnitName, Quantity, UnitPrice, Amount)
VALUES (@Id, @No, @Price, @Name, @Type, @Unit, @Qty, @Up, @Amount);",
                    ("@Id", c.CompositeId), ("@No", no), ("@Price", l.PriceCode),
                    ("@Name", l.ItemName), ("@Type", l.CostType), ("@Unit", l.UnitName),
                    ("@Qty", l.Quantity), ("@Up", l.UnitPrice), ("@Amount", l.Amount));
            }

            AuditService.Log(con, tx, actor, "COMPOSITE_SAVE", "COMPOSITE", c.CompositeId.ToString(),
                $"{c.CompositeName} {c.TotalCost:N0}円/{c.UnitName}");
            return c.CompositeId;
        });
    }

    /*================================================================
     * 積算書
     *==============================================================*/

    private const string EstimateSelect = @"
SELECT e.EstimateId, e.EstimateNo, e.ProjectId, p.ProjectCode, p.ProjectName,
       e.PartnerCode, pt.PartnerName, e.DeptCode, d.DeptName, e.Title,
       e.ConstTypeCode, ct.ConstTypeName, e.SiteAddress, e.EstimateDate, e.Status,
       e.MaterialCost, e.LaborCost, e.SubconCost, e.MachineCost, e.OtherCost, e.DirectCost,
       e.CommonTempRate, e.CommonTempCost, e.SiteMgmtRate, e.SiteMgmtCost,
       e.GeneralAdminRate, e.GeneralAdminCost,
       e.NetAmount, e.TaxCode, e.TaxAmount, e.TotalAmount, e.QuotedAmount,
       e.SalesQuotationId, e.ProjectBudgetId, e.Remarks,
       e.CreatedAt, e.CreatedByUserId, e.UpdatedAt, e.UpdatedByUserId, e.RowVer
FROM dbo.t_estimate e
LEFT JOIN dbo.m_project p ON p.ProjectId = e.ProjectId
LEFT JOIN dbo.m_partner pt ON pt.PartnerCode = e.PartnerCode
LEFT JOIN dbo.m_department d ON d.DeptCode = e.DeptCode
LEFT JOIN dbo.m_construction_type ct ON ct.ConstTypeCode = e.ConstTypeCode";

    private static Estimate MapEstimate(SqlDataReader r) => new()
    {
        EstimateId = Database.GetInt(r, "EstimateId"),
        EstimateNo = Database.GetString(r, "EstimateNo"),
        ProjectId = Database.GetIntOrNull(r, "ProjectId"),
        ProjectCode = Database.GetStringOrNull(r, "ProjectCode"),
        ProjectName = Database.GetStringOrNull(r, "ProjectName"),
        PartnerCode = Database.GetStringOrNull(r, "PartnerCode"),
        PartnerName = Database.GetStringOrNull(r, "PartnerName"),
        DeptCode = Database.GetString(r, "DeptCode"),
        DeptName = Database.GetStringOrNull(r, "DeptName"),
        Title = Database.GetString(r, "Title"),
        ConstTypeCode = Database.GetStringOrNull(r, "ConstTypeCode"),
        ConstTypeName = Database.GetStringOrNull(r, "ConstTypeName"),
        SiteAddress = Database.GetStringOrNull(r, "SiteAddress"),
        EstimateDate = Database.GetDate(r, "EstimateDate"),
        Status = Database.GetString(r, "Status"),
        MaterialCost = Database.GetDecimal(r, "MaterialCost"),
        LaborCost = Database.GetDecimal(r, "LaborCost"),
        SubconCost = Database.GetDecimal(r, "SubconCost"),
        MachineCost = Database.GetDecimal(r, "MachineCost"),
        OtherCost = Database.GetDecimal(r, "OtherCost"),
        DirectCost = Database.GetDecimal(r, "DirectCost"),
        CommonTempRate = Database.GetDecimal(r, "CommonTempRate"),
        CommonTempCost = Database.GetDecimal(r, "CommonTempCost"),
        SiteMgmtRate = Database.GetDecimal(r, "SiteMgmtRate"),
        SiteMgmtCost = Database.GetDecimal(r, "SiteMgmtCost"),
        GeneralAdminRate = Database.GetDecimal(r, "GeneralAdminRate"),
        GeneralAdminCost = Database.GetDecimal(r, "GeneralAdminCost"),
        NetAmount = Database.GetDecimal(r, "NetAmount"),
        TaxCode = Database.GetStringOrNull(r, "TaxCode"),
        TaxAmount = Database.GetDecimal(r, "TaxAmount"),
        TotalAmount = Database.GetDecimal(r, "TotalAmount"),
        QuotedAmount = Database.GetDecimal(r, "QuotedAmount"),
        SalesQuotationId = Database.GetIntOrNull(r, "SalesQuotationId"),
        ProjectBudgetId = Database.GetIntOrNull(r, "ProjectBudgetId"),
        Remarks = Database.GetStringOrNull(r, "Remarks"),
        CreatedAt = Database.GetDate(r, "CreatedAt"),
        CreatedByUserId = Database.GetInt(r, "CreatedByUserId"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
        UpdatedByUserId = Database.GetInt(r, "UpdatedByUserId"),
        RowVer = Database.GetBytes(r, "RowVer"),
    };

    public List<Estimate> Search(EstimateFilter f) => _db.Query(EstimateSelect + @"
WHERE (@From IS NULL OR e.EstimateDate >= @From)
  AND (@To IS NULL OR e.EstimateDate <= @To)
  AND (@Status IS NULL OR e.Status = @Status)
  AND (@ProjectId IS NULL OR e.ProjectId = @ProjectId)
  AND (@Kw IS NULL OR e.Title LIKE @Kw OR e.EstimateNo LIKE @Kw)
ORDER BY e.EstimateId DESC;", MapEstimate,
        ("@From", f.From?.Date), ("@To", f.To?.Date),
        ("@Status", string.IsNullOrWhiteSpace(f.Status) ? null : f.Status),
        ("@ProjectId", f.ProjectId),
        ("@Kw", string.IsNullOrWhiteSpace(f.Keyword) ? null : $"%{f.Keyword}%"));

    public Estimate? Get(int id)
    {
        var e = _db.QueryFirst(EstimateSelect + " WHERE e.EstimateId = @Id;", MapEstimate, ("@Id", id));
        if (e is null) return null;
        e.Lines = ListLines(id);
        return e;
    }

    public List<EstimateLine> ListLines(int estimateId) => _db.Query(@"
SELECT EstimateLineId, EstimateId, [LineNo], ItemLevel, CostItemCode, CompositeCode, PriceCode,
       ItemName, Spec, CostType, UnitName, Quantity, UnitPrice, Amount, Remarks
FROM dbo.t_estimate_line WHERE EstimateId = @Id ORDER BY [LineNo];",
        r => new EstimateLine
        {
            EstimateLineId = Database.GetInt(r, "EstimateLineId"),
            EstimateId = Database.GetInt(r, "EstimateId"),
            LineNo = Database.GetInt(r, "LineNo"),
            ItemLevel = Database.GetByte(r, "ItemLevel"),
            CostItemCode = Database.GetStringOrNull(r, "CostItemCode"),
            CompositeCode = Database.GetStringOrNull(r, "CompositeCode"),
            PriceCode = Database.GetStringOrNull(r, "PriceCode"),
            ItemName = Database.GetString(r, "ItemName"),
            Spec = Database.GetStringOrNull(r, "Spec"),
            CostType = Database.GetString(r, "CostType"),
            UnitName = Database.GetStringOrNull(r, "UnitName"),
            Quantity = Database.GetDecimal(r, "Quantity"),
            UnitPrice = Database.GetDecimal(r, "UnitPrice"),
            Amount = Database.GetDecimal(r, "Amount"),
            Remarks = Database.GetStringOrNull(r, "Remarks"),
        }, ("@Id", estimateId));

    /// <summary>諸経費率の既定値をシステム設定から読む。</summary>
    public (decimal CommonTemp, decimal SiteMgmt, decimal General) DefaultRates()
    {
        decimal Read(string key, decimal fallback) =>
            decimal.TryParse(_master.GetConfig(key, fallback.ToString()), out var v) ? v : fallback;

        return (Read("ESTIMATE_COMMON_TEMP_RATE", 6.5m),
                Read("ESTIMATE_SITE_MGMT_RATE", 12.0m),
                Read("ESTIMATE_GENERAL_RATE", 8.0m));
    }

    private decimal TaxRateOf(string? taxCode)
    {
        if (string.IsNullOrWhiteSpace(taxCode)) return 0.10m;
        return _master.ListTaxClasses(activeOnly: false)
                      .FirstOrDefault(t => t.TaxCode == taxCode)?.TaxRate ?? 0.10m;
    }

    public int Save(User actor, Estimate e)
    {
        if (string.IsNullOrWhiteSpace(e.Title)) throw new BusinessException("件名を入力してください。");
        if (string.IsNullOrWhiteSpace(e.DeptCode)) throw new BusinessException("部門を選んでください。");
        if (e.EstimateId > 0 && !e.IsEditable)
            throw new BusinessException("確定した積算は変更できません。取消してから作り直してください。");

        foreach (var l in e.Lines.Where(l => l.IsDetail))
        {
            if (l.Quantity < 0) throw new BusinessException($"{l.ItemName} : 数量は 0 以上で入力してください。");
            if (l.UnitPrice < 0) throw new BusinessException($"{l.ItemName} : 単価は 0 以上で入力してください。");
        }

        e.Recalculate(TaxRateOf(e.TaxCode));

        return _db.InTransaction((con, tx) =>
        {
            if (e.EstimateId > 0)
            {
                Database.Execute(con, tx, @"
UPDATE dbo.t_estimate
SET ProjectId = @ProjectId, PartnerCode = @Partner, DeptCode = @Dept, Title = @Title,
    ConstTypeCode = @Type, SiteAddress = @Site, EstimateDate = @Date,
    MaterialCost = @Mat, LaborCost = @Lab, SubconCost = @Sub, MachineCost = @Mac, OtherCost = @Oth,
    DirectCost = @Direct, CommonTempRate = @CtR, CommonTempCost = @CtC,
    SiteMgmtRate = @SmR, SiteMgmtCost = @SmC, GeneralAdminRate = @GaR, GeneralAdminCost = @GaC,
    NetAmount = @Net, TaxCode = @Tax, TaxAmount = @TaxAmt, TotalAmount = @Total,
    QuotedAmount = @Quoted, Remarks = @Remarks,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User
WHERE EstimateId = @Id;", EstimateParams(e, actor));

                Database.Execute(con, tx, "DELETE FROM dbo.t_estimate_line WHERE EstimateId = @Id;",
                    ("@Id", e.EstimateId));
            }
            else
            {
                var no = NumberGenerator.NextEstimateNo(con, tx, e.EstimateDate);
                e.EstimateNo = no;

                e.EstimateId = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.t_estimate
 (EstimateNo, ProjectId, PartnerCode, DeptCode, Title, ConstTypeCode, SiteAddress, EstimateDate, Status,
  MaterialCost, LaborCost, SubconCost, MachineCost, OtherCost, DirectCost,
  CommonTempRate, CommonTempCost, SiteMgmtRate, SiteMgmtCost, GeneralAdminRate, GeneralAdminCost,
  NetAmount, TaxCode, TaxAmount, TotalAmount, QuotedAmount, Remarks, CreatedByUserId, UpdatedByUserId)
OUTPUT INSERTED.EstimateId
VALUES (@No, @ProjectId, @Partner, @Dept, @Title, @Type, @Site, @Date, @Status,
        @Mat, @Lab, @Sub, @Mac, @Oth, @Direct, @CtR, @CtC, @SmR, @SmC, @GaR, @GaC,
        @Net, @Tax, @TaxAmt, @Total, @Quoted, @Remarks, @User, @User);",
                    EstimateParams(e, actor).Append(("@No", (object?)no))
                                            .Append(("@Status", (object?)Codes.EstDraft)).ToArray()));
            }

            var lineNo = 0;
            foreach (var l in e.Lines)
            {
                lineNo++;
                Database.Execute(con, tx, @"
INSERT INTO dbo.t_estimate_line
 (EstimateId, [LineNo], ItemLevel, CostItemCode, CompositeCode, PriceCode, ItemName, Spec,
  CostType, UnitName, Quantity, UnitPrice, Amount, Remarks)
VALUES (@Id, @No, @Level, @Item, @Comp, @Price, @Name, @Spec, @Type, @Unit, @Qty, @Up, @Amount, @Remarks);",
                    ("@Id", e.EstimateId), ("@No", lineNo), ("@Level", (byte)l.ItemLevel),
                    ("@Item", l.CostItemCode), ("@Comp", l.CompositeCode), ("@Price", l.PriceCode),
                    ("@Name", l.ItemName), ("@Spec", l.Spec), ("@Type", l.CostType),
                    ("@Unit", l.UnitName), ("@Qty", l.Quantity), ("@Up", l.UnitPrice),
                    ("@Amount", l.Amount), ("@Remarks", l.Remarks));
            }

            AuditService.Log(con, tx, actor, "ESTIMATE_SAVED", "ESTIMATE", e.EstimateId.ToString(),
                $"{e.EstimateNo} {e.Title} 工事価格 {e.NetAmount:N0}");
            return e.EstimateId;
        });
    }

    private static (string, object?)[] EstimateParams(Estimate e, User actor) => new (string, object?)[]
    {
        ("@Id", e.EstimateId),
        ("@ProjectId", e.ProjectId),
        ("@Partner", string.IsNullOrWhiteSpace(e.PartnerCode) ? null : e.PartnerCode),
        ("@Dept", e.DeptCode),
        ("@Title", e.Title),
        ("@Type", string.IsNullOrWhiteSpace(e.ConstTypeCode) ? null : e.ConstTypeCode),
        ("@Site", e.SiteAddress),
        ("@Date", e.EstimateDate.Date),
        ("@Mat", e.MaterialCost), ("@Lab", e.LaborCost), ("@Sub", e.SubconCost),
        ("@Mac", e.MachineCost), ("@Oth", e.OtherCost), ("@Direct", e.DirectCost),
        ("@CtR", e.CommonTempRate), ("@CtC", e.CommonTempCost),
        ("@SmR", e.SiteMgmtRate), ("@SmC", e.SiteMgmtCost),
        ("@GaR", e.GeneralAdminRate), ("@GaC", e.GeneralAdminCost),
        ("@Net", e.NetAmount), ("@Tax", e.TaxCode), ("@TaxAmt", e.TaxAmount),
        ("@Total", e.TotalAmount), ("@Quoted", e.QuotedAmount),
        ("@Remarks", e.Remarks), ("@User", actor.UserId),
    };

    public void Fix(User actor, int id)
    {
        var e = Get(id) ?? throw new BusinessException("積算が見つかりません。");
        if (e.Status != Codes.EstDraft) throw new BusinessException("作成中の積算だけ確定できます。");
        if (e.Lines.Count(l => l.IsDetail) == 0)
            throw new BusinessException("細目が 1 行もありません。");
        if (e.DirectCost <= 0)
            throw new BusinessException("直接工事費が 0 です。数量と単価を入れてください。");

        _db.Execute("UPDATE dbo.t_estimate SET Status = @Status, UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User WHERE EstimateId = @Id;",
            ("@Id", id), ("@Status", Codes.EstFixed), ("@User", actor.UserId));
        _audit.Log(actor, "ESTIMATE_FIXED", "ESTIMATE", id.ToString(), $"{e.EstimateNo} を確定");
    }

    public void Cancel(User actor, int id, string reason)
    {
        _db.Execute(@"
UPDATE dbo.t_estimate SET Status = @Status, Remarks = ISNULL(Remarks + CHAR(13) + CHAR(10), N'') + @Reason,
    UpdatedAt = SYSDATETIME(), UpdatedByUserId = @User WHERE EstimateId = @Id;",
            ("@Id", id), ("@Status", Codes.EstCanceled), ("@Reason", $"[取消] {reason}"), ("@User", actor.UserId));
        _audit.Log(actor, "ESTIMATE_CANCELED", "ESTIMATE", id.ToString(), reason);
    }

    public void Delete(User actor, int id)
    {
        var e = Get(id) ?? throw new BusinessException("積算が見つかりません。");
        if (e.Status != Codes.EstDraft) throw new BusinessException("作成中の積算だけ削除できます。");
        _db.Execute("DELETE FROM dbo.t_estimate WHERE EstimateId = @Id;", ("@Id", id));
        _audit.Log(actor, "ESTIMATE_DELETED", "ESTIMATE", id.ToString(), e.EstimateNo);
    }

    /*================================================================
     * 複合単価の展開
     *==============================================================*/

    /// <summary>
    /// 複合単価を細目 1 行に展開する。
    /// 単価は歩掛から求めた 1 単位あたりの原価をそのまま使う。
    /// </summary>
    public EstimateLine ExpandComposite(CompositePrice c, decimal quantity)
    {
        return new EstimateLine
        {
            ItemLevel = 3,
            CompositeCode = c.CompositeCode,
            ItemName = c.CompositeName,
            Spec = c.Spec,
            CostType = DominantCostType(c),
            UnitName = c.UnitName,
            Quantity = quantity,
            UnitPrice = c.TotalCost,
            Amount = Math.Round(quantity * c.TotalCost, 0, MidpointRounding.AwayFromZero),
            Remarks = "複合単価から展開",
        };
    }

    /// <summary>複合単価のうち、いちばん大きい原価区分を代表にする。</summary>
    private static string DominantCostType(CompositePrice c)
    {
        var pairs = new[]
        {
            (Codes.CostMaterial, c.MaterialCost),
            (Codes.CostLabor, c.LaborCost),
            (Codes.CostMachine, c.MachineCost),
            (Codes.CostExpense, c.OtherCost),
        };
        return pairs.OrderByDescending(p => p.Item2).First().Item1;
    }

    /*================================================================
     * 見積・実行予算への連携
     *==============================================================*/

    /// <summary>
    /// 積算から販売見積を組み立てる (提出用)。
    /// 明細は大科目ごとに 1 行へまとめる。細目をそのまま出すと
    /// 原価の内訳が相手に見えてしまうため。
    /// </summary>
    public SalesQuotation BuildSalesQuote(int estimateId)
    {
        var e = Get(estimateId) ?? throw new BusinessException("積算が見つかりません。");
        if (e.Status != Codes.EstFixed) throw new BusinessException("確定した積算だけ見積へ出せます。");

        var quote = new SalesQuotation
        {
            PartnerCode = e.PartnerCode ?? "",
            DeptCode = e.DeptCode,
            Title = e.Title,
            QuoteDate = DateTime.Today,
            ExpiryDate = DateTime.Today.AddDays(30),
            DeliveryPlace = e.SiteAddress,
            Status = Codes.SqDraft,
            Remarks = $"積算 {e.EstimateNo} から作成",
        };

        // 値引きがあれば、その比率を各行に配る
        var ratio = e.TotalAmount == 0 ? 1m : e.SubmitAmount / e.TotalAmount;
        var taxRate = TaxRateOf(e.TaxCode);
        var no = 0;

        foreach (var head in e.Lines.Where(l => l.ItemLevel == 1).OrderBy(l => l.LineNo))
        {
            if (head.Amount <= 0) continue;
            no++;

            // 直接工事費に対する諸経費を按分して、提出金額に見合う額にする
            var share = e.DirectCost == 0 ? 0m : head.Amount / e.DirectCost;
            var withOverhead = head.Amount
                + Math.Round((e.CommonTempCost + e.SiteMgmtCost + e.GeneralAdminCost) * share, 0,
                             MidpointRounding.AwayFromZero);
            var net = Math.Round(withOverhead * ratio, 0, MidpointRounding.AwayFromZero);
            var gross = Math.Round(net * (1m + taxRate), 0, MidpointRounding.AwayFromZero);

            quote.Lines.Add(new SalesQuotationLine
            {
                LineNo = no,
                ItemName = head.ItemName,
                Spec = head.Spec,
                Quantity = 1m,
                UnitName = "式",
                UnitPrice = gross,
                Amount = gross,
                CostUnitPrice = head.Amount,
                CostAmount = head.Amount,
                TaxCode = e.TaxCode ?? "T10",
            });
        }

        return quote;
    }

    /// <summary>
    /// 積算から工事実行予算の明細を組み立てる (受注後の原価の目標)。
    /// 原価区分ごとにまとめる。
    /// </summary>
    public List<ProjectBudgetLine> BuildBudgetLines(int estimateId)
    {
        var e = Get(estimateId) ?? throw new BusinessException("積算が見つかりません。");
        if (e.Status != Codes.EstFixed) throw new BusinessException("確定した積算だけ実行予算へ出せます。");

        var items = ListCostItems().ToDictionary(i => i.CostItemCode, StringComparer.OrdinalIgnoreCase);
        var lines = new List<ProjectBudgetLine>();
        var no = 0;

        var groups = e.Lines
            .Where(l => l.IsDetail && l.Amount != 0)
            .GroupBy(l => l.CostType);

        foreach (var g in groups.OrderBy(g => g.Key))
        {
            no++;
            var accountCode = g
                .Select(l => l.CostItemCode is null ? null : items.GetValueOrDefault(l.CostItemCode)?.AccountCode)
                .FirstOrDefault(a => !string.IsNullOrWhiteSpace(a)) ?? "5110";

            var amount = g.Sum(l => l.Amount);
            lines.Add(new ProjectBudgetLine
            {
                LineNo = no,
                CostCategory = g.Key,
                ItemName = Codes.CostTypeName(g.Key),
                Quantity = 1m,
                UnitName = "式",
                UnitPrice = amount,
                Amount = amount,
                Remarks = $"積算 {e.EstimateNo} から ({accountCode})",
            });
        }

        // 諸経費は経費としてまとめて 1 行にする
        var overhead = e.CommonTempCost + e.SiteMgmtCost + e.GeneralAdminCost;
        if (overhead > 0)
        {
            lines.Add(new ProjectBudgetLine
            {
                LineNo = no + 1,
                CostCategory = Codes.CostExpense,
                ItemName = "現場経費・一般管理費",
                Quantity = 1m,
                UnitName = "式",
                UnitPrice = overhead,
                Amount = overhead,
                Remarks = $"積算 {e.EstimateNo} の諸経費",
            });
        }

        return lines;
    }

    /// <summary>積算に、連携した先を書き戻す。</summary>
    public void LinkSalesQuote(User actor, int estimateId, int salesQuotationId)
    {
        _db.Execute("UPDATE dbo.t_estimate SET SalesQuotationId = @Q WHERE EstimateId = @Id;",
            ("@Id", estimateId), ("@Q", salesQuotationId));
        _audit.Log(actor, "ESTIMATE_LINKED", "ESTIMATE", estimateId.ToString(),
            $"販売見積 {salesQuotationId} へ連携");
    }

    public void LinkProjectBudget(User actor, int estimateId, int projectBudgetId)
    {
        _db.Execute("UPDATE dbo.t_estimate SET ProjectBudgetId = @B WHERE EstimateId = @Id;",
            ("@Id", estimateId), ("@B", projectBudgetId));
        _audit.Log(actor, "ESTIMATE_LINKED", "ESTIMATE", estimateId.ToString(),
            $"実行予算 {projectBudgetId} へ連携");
    }
}
