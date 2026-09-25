namespace ExpenseAccounting.Core.Models;

/*====================================================================
 * 連結決算
 *
 * 各社の残高はそれぞれのデータベースから読み出して t_consol_balance に
 * 写す。そのうえで消去仕訳を足し、精算表を組む。
 *==================================================================*/

/// <summary>連結で使う共通の勘定科目。</summary>
public sealed class ConsolAccount
{
    public string ConsolAccountCode { get; set; } = "";
    public string ConsolAccountName { get; set; } = "";

    /// <summary>BS / PL。</summary>
    public string StatementType { get; set; } = "BS";

    /// <summary>ASSET / LIABILITY / EQUITY / REVENUE / EXPENSE。</summary>
    public string AccountType { get; set; } = "ASSET";

    public string SectionName { get; set; } = "";

    /// <summary>正常残高。D = 借方 / C = 貸方。</summary>
    public char NormalBalance { get; set; } = 'D';

    /// <summary>消去仕訳でしか動かない科目 (のれん・非支配株主持分など)。</summary>
    public bool IsEliminationOnly { get; set; }

    public int DisplayOrder { get; set; }
    public bool IsActive { get; set; } = true;

    public bool IsBs => StatementType == "BS";
    public bool IsPl => StatementType == "PL";
    public bool IsDebitNormal => NormalBalance == 'D';

    /// <summary>借方・貸方から、正常残高側を正とした金額を求める。</summary>
    public decimal SignedBalance(decimal debit, decimal credit) =>
        IsDebitNormal ? debit - credit : credit - debit;
}

public sealed class ConsolMapping
{
    public int ConsolMappingId { get; set; }

    /// <summary>null なら「どの会社にも当てはまる既定の対応」。</summary>
    public string? CompanyCode { get; set; }

    public string AccountCode { get; set; } = "";
    public string ConsolAccountCode { get; set; } = "";
    public string? ConsolAccountName { get; set; }
    public string? Remarks { get; set; }

    public bool IsDefault => string.IsNullOrEmpty(CompanyCode);
}

/// <summary>連結パッケージ (1 決算期に 1 つ)。</summary>
public sealed class Consolidation
{
    public int ConsolidationId { get; set; }
    public string ConsolNo { get; set; } = "";
    public int FiscalYear { get; set; }

    /// <summary>13 = 年度末。</summary>
    public int PeriodNo { get; set; } = 13;

    public string Title { get; set; } = "";
    public DateTime BaseDate { get; set; } = DateTime.Today;
    public string Status { get; set; } = Codes.CnsDraft;
    public DateTime? ImportedAt { get; set; }
    public DateTime? FixedAt { get; set; }
    public int? FixedByUserId { get; set; }
    public string? Remarks { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    public List<ConsolCompany> Companies { get; set; } = new();

    public string StatusName => Codes.ConsolStatusName(Status);
    public string PeriodText => PeriodNo >= 13 ? $"{FiscalYear}年度 通期" : $"{FiscalYear}年度 第{PeriodNo}期";

    public bool IsEditable => Status != Codes.CnsFixed;
    public bool CanEliminate => Status is Codes.CnsImported or Codes.CnsEliminated;
}

/// <summary>連結の対象になった会社と、その取込状況。</summary>
public sealed class ConsolCompany
{
    public int ConsolCompanyId { get; set; }
    public int ConsolidationId { get; set; }
    public string CompanyCode { get; set; } = "";
    public string CompanyName { get; set; } = "";
    public bool IsParent { get; set; }
    public decimal OwnershipRatio { get; set; } = 100m;
    public string ConsolidationScope { get; set; } = Codes.ConsolFull;
    public string ImportStatus { get; set; } = Codes.ImpPending;
    public DateTime? ImportedAt { get; set; }
    public int AccountCount { get; set; }
    public decimal TotalDebit { get; set; }
    public decimal TotalCredit { get; set; }
    public string? ErrorMessage { get; set; }

    public string ScopeName => Codes.ConsolScopeName(ConsolidationScope);
    public string ImportStatusName => Codes.ImportStatusName(ImportStatus);

    /// <summary>非支配株主に帰属する割合 (%)。</summary>
    public decimal MinorityRatio => IsParent ? 0m : Math.Max(0m, 100m - OwnershipRatio);

    public bool IsBalanced => TotalDebit == TotalCredit;
}

/// <summary>取り込んだ 1 社 1 科目の残高。</summary>
public sealed class ConsolBalance
{
    public int ConsolBalanceId { get; set; }
    public int ConsolidationId { get; set; }
    public string CompanyCode { get; set; } = "";
    public string ConsolAccountCode { get; set; } = "";
    public string? SourceAccountCode { get; set; }
    public string? DeptCode { get; set; }
    public decimal DebitAmount { get; set; }
    public decimal CreditAmount { get; set; }
    public decimal Balance { get; set; }
}

/// <summary>消去仕訳。</summary>
public sealed class ConsolElimination
{
    public int ElimId { get; set; }
    public int ConsolidationId { get; set; }
    public int ElimNo { get; set; }
    public string ElimType { get; set; } = Codes.ElimOther;
    public string Description { get; set; } = "";
    public bool IsAuto { get; set; }
    public string? CompanyCodeA { get; set; }
    public string? CompanyCodeB { get; set; }
    public decimal TotalDebit { get; set; }
    public decimal TotalCredit { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }

    public List<ConsolElimLine> Lines { get; set; } = new();

    public string TypeName => Codes.ElimTypeName(ElimType);
    public bool IsBalanced => TotalDebit == TotalCredit;

    public void Recalculate()
    {
        TotalDebit = Lines.Where(l => l.DrCr == 'D').Sum(l => l.Amount);
        TotalCredit = Lines.Where(l => l.DrCr == 'C').Sum(l => l.Amount);
    }
}

public sealed class ConsolElimLine
{
    public int ElimLineId { get; set; }
    public int ElimId { get; set; }
    public int LineNo { get; set; }
    public char DrCr { get; set; } = 'D';
    public string ConsolAccountCode { get; set; } = "";
    public string? ConsolAccountName { get; set; }
    public decimal Amount { get; set; }
    public string? Description { get; set; }

    public bool IsDebit => DrCr == 'D';
    public string DrCrName => IsDebit ? "借方" : "貸方";
    public decimal DebitAmount => IsDebit ? Amount : 0m;
    public decimal CreditAmount => IsDebit ? 0m : Amount;
}

/// <summary>内部取引の照合結果。</summary>
public sealed class ConsolInterco
{
    public int IntercoId { get; set; }
    public int ConsolidationId { get; set; }
    public string CompanyCode { get; set; } = "";
    public string CounterCompanyCode { get; set; } = "";
    public string IntercoType { get; set; } = Codes.IcSales;
    public string ConsolAccountCode { get; set; } = "";
    public string? ConsolAccountName { get; set; }
    public decimal Amount { get; set; }
    public decimal CounterAmount { get; set; }
    public decimal Difference { get; set; }
    public bool IsEliminated { get; set; }
    public string? Remarks { get; set; }

    public string TypeName => Codes.IntercoTypeName(IntercoType);

    /// <summary>相手側と食い違っていて、消去する前に調べたほうがよい。</summary>
    public bool NeedsCheck => Math.Abs(Difference) >= 1m;
}

/*====================================================================
 * 精算表と財務諸表
 *==================================================================*/

/// <summary>連結精算表の 1 行。個別合算 → 消去 → 連結の並び。</summary>
public sealed class ConsolWorksheetRow
{
    public string ConsolAccountCode { get; set; } = "";
    public string ConsolAccountName { get; set; } = "";
    public string StatementType { get; set; } = "BS";

    /// <summary>ASSET / LIABILITY / EQUITY / REVENUE / EXPENSE。</summary>
    public string AccountType { get; set; } = "ASSET";

    public string SectionName { get; set; } = "";
    public char NormalBalance { get; set; } = 'D';
    public int DisplayOrder { get; set; }

    /// <summary>会社ごとの個別残高 (正常残高側を正とする)。</summary>
    public Dictionary<string, decimal> ByCompany { get; set; } = new();

    /// <summary>個別合算。</summary>
    public decimal Simple { get; set; }

    /// <summary>消去仕訳の借方・貸方。</summary>
    public decimal ElimDebit { get; set; }
    public decimal ElimCredit { get; set; }

    /// <summary>消去の純額 (正常残高側を正とする)。</summary>
    public decimal ElimNet => NormalBalance == 'D' ? ElimDebit - ElimCredit : ElimCredit - ElimDebit;

    /// <summary>連結後の残高。</summary>
    public decimal Consolidated => Simple + ElimNet;

    public bool HasAnyValue => Simple != 0m || ElimDebit != 0m || ElimCredit != 0m;

    /// <summary>
    /// 財務諸表に載せるときの金額。
    ///
    /// 資産と費用は借方を正、負債・純資産・収益は貸方を正とする。
    /// 減価償却累計額のように、区分と正常残高が逆の科目 (控除科目) は
    /// 自動的にマイナスで出るため、区分ごとの合計をそのまま足せる。
    /// </summary>
    public decimal StatementAmount
    {
        get
        {
            var debitSide = AccountType is "ASSET" or "EXPENSE";
            var isDebitNormal = NormalBalance == 'D';
            return debitSide == isDebitNormal ? Consolidated : -Consolidated;
        }
    }

    /// <summary>個別合算の段階での、財務諸表に載せる金額。</summary>
    public decimal SimpleStatementAmount
    {
        get
        {
            var debitSide = AccountType is "ASSET" or "EXPENSE";
            var isDebitNormal = NormalBalance == 'D';
            return debitSide == isDebitNormal ? Simple : -Simple;
        }
    }

    /// <summary>区分と正常残高が逆の科目 (減価償却累計額など)。</summary>
    public bool IsContraAccount =>
        (AccountType is "ASSET" or "EXPENSE") != (NormalBalance == 'D');
}

/// <summary>連結 BS / PL の 1 行。</summary>
public sealed class ConsolStatementRow
{
    public string SectionName { get; set; } = "";
    public string ConsolAccountCode { get; set; } = "";
    public string ConsolAccountName { get; set; } = "";
    public decimal Amount { get; set; }

    /// <summary>小計・合計の行なら true (科目ではない)。</summary>
    public bool IsSubtotal { get; set; }

    public int Indent { get; set; }
}

/// <summary>連結損益計算書の要約。</summary>
public sealed class ConsolProfitSummary
{
    public decimal Sales { get; set; }
    public decimal CostOfSales { get; set; }
    public decimal Sga { get; set; }
    public decimal NonOperatingIncome { get; set; }
    public decimal NonOperatingExpense { get; set; }
    public decimal ExtraordinaryIncome { get; set; }
    public decimal ExtraordinaryExpense { get; set; }
    public decimal IncomeTax { get; set; }
    public decimal MinorityProfit { get; set; }

    public decimal GrossProfit => Sales - CostOfSales;
    public decimal OperatingProfit => GrossProfit - Sga;
    public decimal OrdinaryProfit => OperatingProfit + NonOperatingIncome - NonOperatingExpense;
    public decimal PretaxProfit => OrdinaryProfit + ExtraordinaryIncome - ExtraordinaryExpense;
    public decimal NetProfit => PretaxProfit - IncomeTax;

    /// <summary>親会社株主に帰属する当期純利益。</summary>
    public decimal ParentNetProfit => NetProfit - MinorityProfit;

    public decimal GrossMarginRate => Sales == 0 ? 0m : Math.Round(GrossProfit * 100m / Sales, 1);
    public decimal OperatingMarginRate => Sales == 0 ? 0m : Math.Round(OperatingProfit * 100m / Sales, 1);
}

/// <summary>統合 BI の 1 行 (会社ごとの実績)。</summary>
public sealed class GroupPerformanceRow
{
    public string CompanyCode { get; set; } = "";
    public string CompanyName { get; set; } = "";
    public decimal Sales { get; set; }
    public decimal CostOfSales { get; set; }
    public decimal Sga { get; set; }
    public decimal BudgetSales { get; set; }
    public string? Error { get; set; }

    public decimal GrossProfit => Sales - CostOfSales;
    public decimal OperatingProfit => GrossProfit - Sga;
    public decimal GrossMarginRate => Sales == 0 ? 0m : Math.Round(GrossProfit * 100m / Sales, 1);
    public decimal OperatingMarginRate => Sales == 0 ? 0m : Math.Round(OperatingProfit * 100m / Sales, 1);

    public decimal SalesAchievementRate =>
        BudgetSales == 0 ? 0m : Math.Round(Sales * 100m / BudgetSales, 1);

    public decimal SalesVariance => Sales - BudgetSales;
}

/// <summary>統合 BI の月次推移 (グループ合計)。</summary>
public sealed class GroupMonthlyRow
{
    public int FiscalYear { get; set; }
    public int Month { get; set; }
    public string Label => $"{Month}月";
    public Dictionary<string, decimal> SalesByCompany { get; set; } = new();
    public decimal TotalSales { get; set; }
    public decimal TotalProfit { get; set; }
}

/*====================================================================
 * 連結税務 (グループ通算の試算)
 *==================================================================*/

/// <summary>グループ通算の 1 社分。</summary>
public sealed class GroupTaxRow
{
    public string CompanyCode { get; set; } = "";
    public string CompanyName { get; set; } = "";

    /// <summary>税引前当期純利益。</summary>
    public decimal PretaxProfit { get; set; }

    /// <summary>加算・減算した後の所得金額 (欠損は負)。</summary>
    public decimal TaxableIncome { get; set; }

    /// <summary>繰越欠損金の残高 (期首)。</summary>
    public decimal CarriedLoss { get; set; }

    /// <summary>通算で他社へ渡した (もらった) 損金。</summary>
    public decimal AllocatedLoss { get; set; }

    /// <summary>通算後の課税所得。</summary>
    public decimal AdjustedIncome { get; set; }

    /// <summary>法人税額 (試算)。</summary>
    public decimal CorporateTax { get; set; }

    public string? Error { get; set; }

    public bool IsLoss => TaxableIncome < 0m;
}

/// <summary>グループ通算の試算結果。</summary>
public sealed class GroupTaxResult
{
    public int FiscalYear { get; set; }
    public decimal TaxRate { get; set; }
    public List<GroupTaxRow> Rows { get; set; } = new();

    public decimal TotalProfitIncome => Rows.Where(r => r.TaxableIncome > 0).Sum(r => r.TaxableIncome);
    public decimal TotalLossIncome => Rows.Where(r => r.TaxableIncome < 0).Sum(r => -r.TaxableIncome);
    public decimal TotalAdjustedIncome => Rows.Sum(r => r.AdjustedIncome);
    public decimal TotalTax => Rows.Sum(r => r.CorporateTax);

    /// <summary>通算しなかった場合の税額 (黒字会社だけで計算)。</summary>
    public decimal TaxWithoutGrouping =>
        Math.Round(Rows.Where(r => r.TaxableIncome > 0).Sum(r => r.TaxableIncome) * TaxRate / 100m, 0,
                   MidpointRounding.AwayFromZero);

    /// <summary>通算による差額 (節税になる額)。</summary>
    public decimal TaxSaving => TaxWithoutGrouping - TotalTax;
}
