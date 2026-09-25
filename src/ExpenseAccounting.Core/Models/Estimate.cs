namespace ExpenseAccounting.Core.Models;

/*====================================================================
 * 積算
 *==================================================================*/

/// <summary>積算科目 (内訳書の階層)。</summary>
public sealed class CostItem
{
    public string CostItemCode { get; set; } = "";
    public string CostItemName { get; set; } = "";
    public string? ParentCode { get; set; }
    public int ItemLevel { get; set; } = 1;
    public string CostType { get; set; } = Codes.CostMaterial;
    public string? UnitName { get; set; }
    public string? AccountCode { get; set; }
    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public string CostTypeName => Codes.CostTypeName(CostType);
    public string Indented => new string('　', Math.Max(0, ItemLevel - 1)) + CostItemName;
}

/// <summary>単価マスタ。</summary>
public sealed class UnitPrice
{
    public int UnitPriceId { get; set; }
    public string PriceCode { get; set; } = "";
    public string PriceName { get; set; } = "";
    public string? Spec { get; set; }
    public string CostType { get; set; } = Codes.CostMaterial;
    public string UnitName { get; set; } = "式";
    public decimal Price { get; set; }
    public string AreaCode { get; set; } = "STD";
    public DateTime EffectiveFrom { get; set; } = new(2020, 4, 1);
    public DateTime? EffectiveTo { get; set; }
    public string? SourceName { get; set; }
    public bool IsActive { get; set; } = true;

    public string CostTypeName => Codes.CostTypeName(CostType);
    public string Display => string.IsNullOrWhiteSpace(Spec) ? PriceName : $"{PriceName} ({Spec})";

    public bool IsEffectiveAt(DateTime date) =>
        EffectiveFrom.Date <= date.Date && (EffectiveTo is null || date.Date <= EffectiveTo.Value.Date);
}

/// <summary>複合単価 (歩掛)。1 単位あたりの材料・労務・機械の内訳を持つ。</summary>
public sealed class CompositePrice
{
    public int CompositeId { get; set; }
    public string CompositeCode { get; set; } = "";
    public string CompositeName { get; set; } = "";
    public string? Spec { get; set; }
    public string UnitName { get; set; } = "m2";
    public decimal MaterialCost { get; set; }
    public decimal LaborCost { get; set; }
    public decimal MachineCost { get; set; }
    public decimal OtherCost { get; set; }
    public decimal TotalCost { get; set; }
    public DateTime EffectiveFrom { get; set; } = new(2020, 4, 1);
    public string? Remarks { get; set; }
    public bool IsActive { get; set; } = true;

    public List<CompositeLine> Lines { get; set; } = new();

    public string Display => string.IsNullOrWhiteSpace(Spec)
        ? CompositeName : $"{CompositeName} ({Spec})";

    /// <summary>明細から 1 単位あたりの原価を求め直す。</summary>
    public void Recalculate()
    {
        foreach (var l in Lines) l.Amount = Math.Round(l.Quantity * l.UnitPrice, 0, MidpointRounding.AwayFromZero);

        MaterialCost = Lines.Where(l => l.CostType == Codes.CostMaterial).Sum(l => l.Amount);
        LaborCost = Lines.Where(l => l.CostType == Codes.CostLabor).Sum(l => l.Amount);
        MachineCost = Lines.Where(l => l.CostType == Codes.CostMachine).Sum(l => l.Amount);
        OtherCost = Lines.Where(l => l.CostType is Codes.CostSubcon or Codes.CostExpense).Sum(l => l.Amount);
        TotalCost = MaterialCost + LaborCost + MachineCost + OtherCost;
    }
}

public sealed class CompositeLine
{
    public int CompositeLineId { get; set; }
    public int CompositeId { get; set; }
    public int LineNo { get; set; }
    public string? PriceCode { get; set; }
    public string ItemName { get; set; } = "";
    public string CostType { get; set; } = Codes.CostMaterial;
    public string? UnitName { get; set; }

    /// <summary>歩掛 (1 単位あたりの数量)。</summary>
    public decimal Quantity { get; set; }

    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }

    public string CostTypeName => Codes.CostTypeName(CostType);
}

/// <summary>積算書。</summary>
public sealed class Estimate
{
    public int EstimateId { get; set; }
    public string EstimateNo { get; set; } = "";
    public int? ProjectId { get; set; }
    public string? ProjectCode { get; set; }
    public string? ProjectName { get; set; }
    public string? PartnerCode { get; set; }
    public string? PartnerName { get; set; }
    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }
    public string Title { get; set; } = "";
    public string? ConstTypeCode { get; set; }
    public string? ConstTypeName { get; set; }
    public string? SiteAddress { get; set; }
    public DateTime EstimateDate { get; set; } = DateTime.Today;
    public string Status { get; set; } = Codes.EstDraft;

    /*--- 直接工事費 (明細から集計) ---*/
    public decimal MaterialCost { get; set; }
    public decimal LaborCost { get; set; }
    public decimal SubconCost { get; set; }
    public decimal MachineCost { get; set; }
    public decimal OtherCost { get; set; }
    public decimal DirectCost { get; set; }

    /*--- 諸経費 ---*/
    public decimal CommonTempRate { get; set; }
    public decimal CommonTempCost { get; set; }
    public decimal SiteMgmtRate { get; set; }
    public decimal SiteMgmtCost { get; set; }
    public decimal GeneralAdminRate { get; set; }
    public decimal GeneralAdminCost { get; set; }

    /*--- 工事価格 ---*/
    public decimal NetAmount { get; set; }
    public string? TaxCode { get; set; }
    public decimal TaxAmount { get; set; }
    public decimal TotalAmount { get; set; }
    public decimal QuotedAmount { get; set; }

    public int? SalesQuotationId { get; set; }
    public int? ProjectBudgetId { get; set; }
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    public List<EstimateLine> Lines { get; set; } = new();

    public string StatusName => Codes.EstimateStatusName(Status);
    public bool IsEditable => Status == Codes.EstDraft;

    /// <summary>純工事費 = 直接工事費 + 共通仮設費。</summary>
    public decimal NetConstructionCost => DirectCost + CommonTempCost;

    /// <summary>工事原価 = 純工事費 + 現場管理費。</summary>
    public decimal ConstructionCost => NetConstructionCost + SiteMgmtCost;

    /// <summary>提出金額 (値引き後)。0 なら工事費そのまま。</summary>
    public decimal SubmitAmount => QuotedAmount > 0 ? QuotedAmount : TotalAmount;

    /// <summary>値引額。</summary>
    public decimal Discount => QuotedAmount > 0 ? TotalAmount - QuotedAmount : 0m;

    /// <summary>予定粗利 (提出金額 − 工事原価。いずれも税抜換算)。</summary>
    public decimal GrossProfit => NetAmount - ConstructionCost;

    public decimal GrossMarginRate =>
        NetAmount == 0 ? 0m : Math.Round(GrossProfit * 100m / NetAmount, 1);

    /// <summary>
    /// 明細から金額を積み上げ、諸経費と工事価格を求め直す。
    ///
    ///   直接工事費 ─ 共通仮設費 ─ 現場管理費 ─ 一般管理費等 ─ 工事価格
    ///
    /// 共通仮設費は直接工事費に対する率、現場管理費は純工事費に対する率、
    /// 一般管理費等は工事原価に対する率で計算する。
    /// </summary>
    public void Recalculate(decimal taxRate)
    {
        foreach (var l in Lines.Where(l => l.ItemLevel >= 3))
            l.Amount = Math.Round(l.Quantity * l.UnitPrice, 0, MidpointRounding.AwayFromZero);

        var detail = Lines.Where(l => l.ItemLevel >= 3).ToList();

        MaterialCost = detail.Where(l => l.CostType == Codes.CostMaterial).Sum(l => l.Amount);
        LaborCost = detail.Where(l => l.CostType == Codes.CostLabor).Sum(l => l.Amount);
        SubconCost = detail.Where(l => l.CostType == Codes.CostSubcon).Sum(l => l.Amount);
        MachineCost = detail.Where(l => l.CostType == Codes.CostMachine).Sum(l => l.Amount);
        OtherCost = detail.Where(l => l.CostType == Codes.CostExpense).Sum(l => l.Amount);
        DirectCost = MaterialCost + LaborCost + SubconCost + MachineCost + OtherCost;

        CommonTempCost = Math.Round(DirectCost * CommonTempRate / 100m, 0, MidpointRounding.AwayFromZero);
        SiteMgmtCost = Math.Round(NetConstructionCost * SiteMgmtRate / 100m, 0, MidpointRounding.AwayFromZero);
        GeneralAdminCost = Math.Round(ConstructionCost * GeneralAdminRate / 100m, 0, MidpointRounding.AwayFromZero);

        NetAmount = ConstructionCost + GeneralAdminCost;
        TaxAmount = Math.Round(NetAmount * taxRate, 0, MidpointRounding.AwayFromZero);
        TotalAmount = NetAmount + TaxAmount;

        // 上位の階層には配下の合計を入れる
        RollUp();
    }

    /// <summary>大科目・中科目に、その配下の細目の合計を入れる。</summary>
    private void RollUp()
    {
        var ordered = Lines.OrderBy(l => l.LineNo).ToList();

        for (var i = 0; i < ordered.Count; i++)
        {
            var head = ordered[i];
            if (head.ItemLevel >= 3) continue;

            decimal sum = 0;
            for (var j = i + 1; j < ordered.Count; j++)
            {
                if (ordered[j].ItemLevel <= head.ItemLevel) break;
                if (ordered[j].ItemLevel >= 3) sum += ordered[j].Amount;
            }
            head.Amount = sum;
        }
    }
}

public sealed class EstimateLine
{
    public int EstimateLineId { get; set; }
    public int EstimateId { get; set; }
    public int LineNo { get; set; }

    /// <summary>1 = 大科目 / 2 = 中科目 / 3 = 細目。</summary>
    public int ItemLevel { get; set; } = 3;

    public string? CostItemCode { get; set; }
    public string? CompositeCode { get; set; }
    public string? PriceCode { get; set; }
    public string ItemName { get; set; } = "";
    public string? Spec { get; set; }
    public string CostType { get; set; } = Codes.CostMaterial;
    public string? UnitName { get; set; }
    public decimal Quantity { get; set; }
    public decimal UnitPrice { get; set; }
    public decimal Amount { get; set; }
    public string? Remarks { get; set; }

    public string CostTypeName => Codes.CostTypeName(CostType);
    public bool IsDetail => ItemLevel >= 3;
    public string Indented => new string('　', Math.Max(0, ItemLevel - 1)) + ItemName;
}

/// <summary>積算の一覧検索。</summary>
public sealed class EstimateFilter
{
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
    public string? Status { get; set; }
    public int? ProjectId { get; set; }
    public string? Keyword { get; set; }
}

/*====================================================================
 * 発注書と請書
 *==================================================================*/

/// <summary>注文請書の受領管理。</summary>
public sealed class OrderAcceptance
{
    public int AcceptanceId { get; set; }
    public int PurchaseOrderId { get; set; }

    /*--- 発注側の情報 (一覧に出すために持つ) ---*/
    public string? OrderNo { get; set; }
    public string? PartnerCode { get; set; }
    public string? PartnerName { get; set; }
    public string? OrderTitle { get; set; }
    public DateTime? OrderDate { get; set; }
    public decimal OrderAmount { get; set; }

    public string SendMethod { get; set; } = Codes.SendPrint;
    public DateTime? SentDate { get; set; }
    public int? SentByUserId { get; set; }
    public string Status { get; set; } = Codes.AccWaiting;
    public DateTime? DueDate { get; set; }
    public DateTime? ReceivedDate { get; set; }
    public int? ReceivedByUserId { get; set; }
    public string? ReceiveMethod { get; set; }
    public decimal AcceptedAmount { get; set; }
    public decimal AmountDiff { get; set; }
    public int? EvidenceId { get; set; }
    public int ReminderCount { get; set; }
    public DateTime? LastReminderAt { get; set; }
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    public string StatusName => Codes.AcceptanceStatusName(Status);
    public string SendMethodName => Codes.SendMethodName(SendMethod);
    public string ReceiveMethodName => Codes.ReceiveMethodName(ReceiveMethod);

    /// <summary>返送期限を過ぎているか。</summary>
    public bool IsOverdue =>
        Status == Codes.AccWaiting && DueDate is { } d && d.Date < DateTime.Today;

    public int OverdueDays =>
        !IsOverdue || DueDate is null ? 0 : (DateTime.Today - DueDate.Value.Date).Days;

    /// <summary>請書の金額が発注額と違う。</summary>
    public bool HasAmountGap => Status == Codes.AccReceived && Math.Abs(AmountDiff) >= 1m;

    public string DueText => DueDate is null ? "" :
        IsOverdue ? $"{DueDate:yyyy/MM/dd} ({OverdueDays}日超過)" : $"{DueDate:yyyy/MM/dd}";
}

public sealed class AcceptanceFilter
{
    public string? Status { get; set; }
    public string? PartnerCode { get; set; }
    public bool OverdueOnly { get; set; }
    public DateTime? From { get; set; }
    public DateTime? To { get; set; }
}
