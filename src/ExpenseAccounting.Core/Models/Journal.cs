namespace ExpenseAccounting.Core.Models;

public sealed class Journal
{
    public int JournalId { get; set; }
    public string JournalNo { get; set; } = "";
    public int FiscalYear { get; set; }
    public int PeriodNo { get; set; }
    public DateTime JournalDate { get; set; } = DateTime.Today;
    public string JournalType { get; set; } = Codes.JnlNormal;
    public string Description { get; set; } = "";
    public decimal TotalDebit { get; set; }
    public decimal TotalCredit { get; set; }
    public string Status { get; set; } = Codes.JnlDraft;

    /// <summary>消費税の端数処理 : LINE=明細単位 (既定) / VOUCHER=伝票単位。</summary>
    public string TaxCalcMode { get; set; } = TaxCodes.CalcLine;

    /// <summary>伝票単位で計算し直したときの、明細合計との差額。</summary>
    public decimal TaxAdjustment { get; set; }

    public string? SourceType { get; set; }
    public int? SourceId { get; set; }
    public int? ReversalOfId { get; set; }
    public DateTime? PostedAt { get; set; }
    public int? PostedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
    public int CreatedByUserId { get; set; }
    public string? CreatedByName { get; set; }
    public DateTime UpdatedAt { get; set; }
    public int UpdatedByUserId { get; set; }
    public byte[]? RowVer { get; set; }

    public List<JournalLine> Lines { get; set; } = new();

    public string TypeName => Codes.JournalTypeName(JournalType);
    public string StatusName => Codes.JournalStatusName(Status);

    public bool IsEditable => Status == Codes.JnlDraft;
    public bool IsBalanced => TotalDebit == TotalCredit;

    public string TaxCalcModeName => TaxCodes.CalcModeName(TaxCalcMode);

    /// <summary>明細に付いている消費税額の合計。</summary>
    public decimal TotalTax => Lines.Sum(l => l.TaxAmount);

    /// <summary>明細から借方・貸方合計を再計算する。</summary>
    public void Recalculate()
    {
        TotalDebit = Lines.Where(l => l.DrCr == Codes.Debit).Sum(l => l.Amount);
        TotalCredit = Lines.Where(l => l.DrCr == Codes.Credit).Sum(l => l.Amount);
    }
}

public sealed class JournalLine
{
    public int JournalLineId { get; set; }
    public int JournalId { get; set; }
    public int LineNo { get; set; }
    public char DrCr { get; set; } = Codes.Debit;
    public string AccountCode { get; set; } = "";
    public string? AccountName { get; set; }
    public string DeptCode { get; set; } = Codes.DeptCommon;
    public string? DeptName { get; set; }
    public string? PartnerCode { get; set; }
    public string? PartnerName { get; set; }

    /// <summary>原価を集める工事 (工事業)。指定すると工事別の原価集計に載る。</summary>
    public int? ProjectId { get; set; }
    public string? ProjectCode { get; set; }
    public string? ProjectName { get; set; }

    public decimal Amount { get; set; }
    public string? TaxCode { get; set; }
    public decimal TaxAmount { get; set; }
    public string? Description { get; set; }

    public bool IsDebit => DrCr == Codes.Debit;
    public decimal DebitAmount => IsDebit ? Amount : 0m;
    public decimal CreditAmount => IsDebit ? 0m : Amount;
    public string DrCrName => IsDebit ? "借方" : "貸方";

    public JournalLine Clone() => (JournalLine)MemberwiseClone();
}

public sealed class OpeningBalance
{
    public int FiscalYear { get; set; }
    public string AccountCode { get; set; } = "";
    public string? AccountName { get; set; }
    public string DeptCode { get; set; } = Codes.DeptCommon;
    public decimal DebitAmount { get; set; }
    public decimal CreditAmount { get; set; }
}
