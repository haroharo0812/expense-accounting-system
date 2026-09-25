namespace ExpenseAccounting.Core.Models;

/*==================================================================
 * 導入開始前の残高
 *
 *   使い始める日の朝の残高を入れる。
 *   科目 × 部門の残高だけでは足りないので、その下に補助明細を置く。
 *   補助明細の合計と科目残高が合っているかを、確定する前に検算する。
 *================================================================*/

/// <summary>導入残高の登録 1 回ぶん。</summary>
public sealed class OpeningBatch
{
    public int OpeningId { get; set; }
    public string OpeningNo { get; set; } = "";
    public string Title { get; set; } = "";
    public int FiscalYear { get; set; } = DateTime.Today.Year;
    public DateTime OpeningDate { get; set; } = DateTime.Today;
    public string Status { get; set; } = Codes.OpeningDraft;
    public DateTime? FixedAt { get; set; }
    public string? FixedByName { get; set; }
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public string? CreatedByName { get; set; }

    public string StatusName => Codes.OpeningStatusName(Status);
    public bool IsEditable => Status == Codes.OpeningDraft;

    public override string ToString() => $"{OpeningNo} {Title} ({StatusName})";
}

/// <summary>科目 × 部門の残高 1 行。</summary>
public sealed class OpeningAccountLine
{
    public int LineId { get; set; }
    public int OpeningId { get; set; }
    public int LineNo { get; set; }
    public string AccountCode { get; set; } = "";
    public string? AccountName { get; set; }
    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }
    public decimal DebitAmount { get; set; }
    public decimal CreditAmount { get; set; }
    public string? Remarks { get; set; }

    /// <summary>借方 − 貸方。科目の性質にかかわらず、この向きで足し合わせる。</summary>
    public decimal NetAmount => DebitAmount - CreditAmount;

    public override string ToString() => $"{AccountName ?? AccountCode} {DeptName ?? DeptCode} {NetAmount:N0}";
}

/// <summary>売掛金 / 買掛金の取引先別明細 1 行。</summary>
public sealed class OpeningPartnerLine
{
    public int LineId { get; set; }
    public int OpeningId { get; set; }
    public int LineNo { get; set; }

    /// <summary>AR (売掛金) か AP (買掛金) か。</summary>
    public string Section { get; set; } = Codes.OpeningAr;

    public string PartnerCode { get; set; } = "";
    public string? PartnerName { get; set; }

    /// <summary>前のシステムでの請求番号 / 仕入番号。</summary>
    public string? DocumentNo { get; set; }
    public DateTime? DocumentDate { get; set; }
    public DateTime? DueDate { get; set; }

    public string AccountCode { get; set; } = "";
    public string? AccountName { get; set; }
    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }
    public decimal Amount { get; set; }
    public string? Remarks { get; set; }

    /// <summary>期日を過ぎているか (基準日で見る)。移行直後の督促の手がかりになる。</summary>
    public bool IsOverdueOn(DateTime baseDate) => DueDate is { } d && d.Date < baseDate.Date;

    public override string ToString() => $"{PartnerName ?? PartnerCode} {Amount:N0}";
}

/// <summary>在庫の品目別明細 1 行。</summary>
public sealed class OpeningStockLine
{
    public int LineId { get; set; }
    public int OpeningId { get; set; }
    public int LineNo { get; set; }

    public string ProductCode { get; set; } = "";
    public string? ProductName { get; set; }
    public string StockState { get; set; } = Codes.StockFinished;
    public string? StoreCode { get; set; }
    public string? StoreName { get; set; }

    public decimal Quantity { get; set; }
    public decimal UnitCost { get; set; }
    public decimal Amount { get; set; }

    public string AccountCode { get; set; } = "";
    public string? AccountName { get; set; }
    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }
    public string? Remarks { get; set; }

    public string StockStateName => Codes.StockStateName(StockState);
    public string PlaceLabel => string.IsNullOrWhiteSpace(StoreCode) ? "本部" : (StoreName ?? StoreCode!);

    /// <summary>数量 × 単価。入力した金額との食い違いを見つけるために使う。</summary>
    public decimal CalculatedAmount => Math.Round(Quantity * UnitCost, 2);

    public override string ToString() => $"{ProductName ?? ProductCode} {Quantity:N0} × {UnitCost:N2}";
}

/// <summary>手形・でんさいの証書別明細 1 行。</summary>
public sealed class OpeningNoteLine
{
    public int LineId { get; set; }
    public int OpeningId { get; set; }
    public int LineNo { get; set; }

    public string NoteDirection { get; set; } = Codes.NoteReceive;
    public string NoteType { get; set; } = "PROMISSORY";
    public string NoteNo { get; set; } = "";
    public string PartnerCode { get; set; } = "";
    public string? PartnerName { get; set; }
    public DateTime? IssueDate { get; set; }
    public DateTime DueDate { get; set; } = DateTime.Today;
    public string? BankName { get; set; }

    public string AccountCode { get; set; } = "";
    public string? AccountName { get; set; }
    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }
    public decimal Amount { get; set; }
    public string? Remarks { get; set; }

    public string DirectionName => Codes.NoteDirectionName(NoteDirection);

    /// <summary>基準日から期日までの日数。資金繰りの見通しに使う。</summary>
    public int DaysToDue(DateTime baseDate) => (DueDate.Date - baseDate.Date).Days;

    public override string ToString() => $"{DirectionName} {NoteNo} {DueDate:yyyy-MM-dd} {Amount:N0}";
}

/// <summary>進行中の工事 1 件。</summary>
public sealed class OpeningProjectLine
{
    public int LineId { get; set; }
    public int OpeningId { get; set; }
    public int LineNo { get; set; }

    public string ProjectCode { get; set; } = "";
    public string ProjectName { get; set; } = "";
    public string? PartnerCode { get; set; }
    public string? PartnerName { get; set; }
    public string? ConstTypeCode { get; set; }
    public string? ConstTypeName { get; set; }
    public DateTime? StartDate { get; set; }
    public DateTime? EndDate { get; set; }

    public decimal ContractAmount { get; set; }
    public decimal BudgetAmount { get; set; }
    public decimal CostToDate { get; set; }
    public decimal ProgressAmount { get; set; }
    public decimal BilledAmount { get; set; }

    public string AccountCode { get; set; } = "";
    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }
    public string? Remarks { get; set; }

    /// <summary>原価の消化率 (%)。実行予算に対して、いくら使ったか。</summary>
    public decimal CostRate =>
        BudgetAmount == 0 ? 0 : Math.Round(CostToDate * 100m / BudgetAmount, 1);

    /// <summary>出来高の進み (%)。受注金額に対して、いくら計上したか。</summary>
    public decimal ProgressRate =>
        ContractAmount == 0 ? 0 : Math.Round(ProgressAmount * 100m / ContractAmount, 1);

    /// <summary>まだ請求していない出来高。移行直後の請求漏れを防ぐ。</summary>
    public decimal UnbilledAmount => ProgressAmount - BilledAmount;

    /// <summary>
    /// 原価の進みが出来高の進みより大きいか。
    /// 予算どおりなら 2 つはおおむね揃う。原価だけ先に進んでいると赤字の兆候になる。
    /// </summary>
    public bool IsCostAhead => BudgetAmount > 0 && ContractAmount > 0 && CostRate > ProgressRate + 10m;

    public override string ToString() => $"{ProjectCode} {ProjectName} 出来高 {ProgressRate:N1}%";
}

/// <summary>仕掛の製造ロット 1 件。</summary>
public sealed class OpeningLotLine
{
    public int LineId { get; set; }
    public int OpeningId { get; set; }
    public int LineNo { get; set; }

    public string LotNo { get; set; } = "";
    public string ProductCode { get; set; } = "";
    public string? ProductName { get; set; }

    public decimal PlannedQty { get; set; }
    public decimal CompletedQty { get; set; }

    public decimal MaterialCost { get; set; }
    public decimal LaborCost { get; set; }
    public decimal OverheadCost { get; set; }

    public DateTime? StartDate { get; set; }
    public DateTime? PlanDate { get; set; }

    public string AccountCode { get; set; } = "";
    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }
    public string? Remarks { get; set; }

    public decimal TotalCost => MaterialCost + LaborCost + OverheadCost;

    /// <summary>できている数での単価。0 個なら計算できないので 0。</summary>
    public decimal UnitCost =>
        CompletedQty == 0 ? 0 : Math.Round(TotalCost / CompletedQty, 4);

    public decimal ProgressRate =>
        PlannedQty == 0 ? 0 : Math.Round(CompletedQty * 100m / PlannedQty, 1);

    public override string ToString() => $"{LotNo} {ProductName ?? ProductCode} {TotalCost:N0}";
}

/// <summary>
/// 科目残高と補助明細の突き合わせ 1 行。
///
/// 「売掛金 1,000 万円」と入れたのに、取引先別明細の合計が 980 万円なら
/// 20 万円ぶんの請求先が分からないということになる。
/// 確定する前にここで気づけるようにする。
/// </summary>
public sealed class OpeningCheckRow
{
    public string Section { get; set; } = "";
    public string AccountCode { get; set; } = "";
    public string AccountName { get; set; } = "";

    /// <summary>科目残高 (借方 − 貸方の絶対値ではなく、その科目の残高の向きで見た額)。</summary>
    public decimal AccountAmount { get; set; }
    /// <summary>補助明細の合計。</summary>
    public decimal DetailAmount { get; set; }
    public int DetailCount { get; set; }

    public decimal Diff => AccountAmount - DetailAmount;

    public string SectionName => Codes.OpeningSectionName(Section);

    /// <summary>許容差の範囲に収まっているか。</summary>
    public bool IsMatched(decimal tolerance) => Math.Abs(Diff) <= tolerance;

    public override string ToString() => $"{SectionName} {AccountName} 差 {Diff:N0}";
}

/// <summary>導入残高の検算結果。</summary>
public sealed class OpeningCheckResult
{
    public decimal Tolerance { get; set; }
    public bool Strict { get; set; } = true;

    public decimal TotalDebit { get; set; }
    public decimal TotalCredit { get; set; }

    public List<OpeningCheckRow> Rows { get; set; } = new();

    /// <summary>貸借の差。開始残高は必ず貸借が一致していなければならない。</summary>
    public decimal BalanceDiff => TotalDebit - TotalCredit;

    public bool IsBalanced => BalanceDiff == 0;

    public List<OpeningCheckRow> Mismatched =>
        Rows.Where(r => !r.IsMatched(Tolerance)).ToList();

    /// <summary>確定してよい状態か。</summary>
    public bool CanFix => IsBalanced && (!Strict || Mismatched.Count == 0);

    /// <summary>画面にそのまま出せる説明。</summary>
    public string Summary
    {
        get
        {
            if (!IsBalanced) return $"貸借が {Math.Abs(BalanceDiff):N0} 円ずれています。";
            if (Mismatched.Count > 0)
                return $"科目残高と合わない補助明細が {Mismatched.Count} 件あります。";
            return "貸借も補助明細も一致しています。";
        }
    }
}

/// <summary>導入残高をまとめて持つ入れ物 (画面が 1 回で受け取る形)。</summary>
public sealed class OpeningDetail
{
    public OpeningBatch Batch { get; set; } = new();
    public List<OpeningAccountLine> Accounts { get; set; } = new();
    public List<OpeningPartnerLine> Receivables { get; set; } = new();
    public List<OpeningPartnerLine> Payables { get; set; } = new();
    public List<OpeningStockLine> Stocks { get; set; } = new();
    public List<OpeningNoteLine> Notes { get; set; } = new();
    public List<OpeningProjectLine> Projects { get; set; } = new();
    public List<OpeningLotLine> Lots { get; set; } = new();

    public int TotalLineCount =>
        Accounts.Count + Receivables.Count + Payables.Count +
        Stocks.Count + Notes.Count + Projects.Count + Lots.Count;
}
