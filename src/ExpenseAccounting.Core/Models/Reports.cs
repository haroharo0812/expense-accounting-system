namespace ExpenseAccounting.Core.Models;

/// <summary>合計残高試算表の1行。</summary>
public sealed class TrialBalanceRow
{
    public string AccountCode { get; set; } = "";
    public string AccountName { get; set; } = "";
    public byte AccountType { get; set; }
    public char NormalBalance { get; set; }
    public string StatementType { get; set; } = "";
    public string? BsCategory { get; set; }
    public string? PlCategory { get; set; }
    public int DisplayOrder { get; set; }

    public decimal OpeningDebit { get; set; }
    public decimal OpeningCredit { get; set; }
    public decimal PeriodDebit { get; set; }
    public decimal PeriodCredit { get; set; }

    /// <summary>期首を含む借方累計。</summary>
    public decimal TotalDebit => OpeningDebit + PeriodDebit;
    public decimal TotalCredit => OpeningCredit + PeriodCredit;

    /// <summary>期首残高 (借方残ならプラス)。</summary>
    public decimal OpeningBalance => OpeningDebit - OpeningCredit;

    /// <summary>差引残高 (借方 − 貸方)。</summary>
    public decimal RawBalance => TotalDebit - TotalCredit;

    /// <summary>借方に表示する残高。</summary>
    public decimal BalanceDebit => RawBalance > 0 ? RawBalance : 0m;

    /// <summary>貸方に表示する残高。</summary>
    public decimal BalanceCredit => RawBalance < 0 ? -RawBalance : 0m;

    /// <summary>科目の正常残高側で見た残高 (貸方科目なら符号反転)。</summary>
    public decimal NaturalBalance => NormalBalance == Codes.Debit ? RawBalance : -RawBalance;

    public bool HasActivity =>
        OpeningDebit != 0 || OpeningCredit != 0 || PeriodDebit != 0 || PeriodCredit != 0;
}

/// <summary>総勘定元帳の1行。</summary>
public sealed class LedgerRow
{
    public DateTime JournalDate { get; set; }
    public int JournalId { get; set; }
    public string JournalNo { get; set; } = "";
    public string JournalType { get; set; } = "";
    public int LineNo { get; set; }
    public string Description { get; set; } = "";
    public string CounterAccount { get; set; } = "";
    public string DeptCode { get; set; } = "";
    public string? DeptName { get; set; }
    public string? PartnerName { get; set; }
    public decimal DebitAmount { get; set; }
    public decimal CreditAmount { get; set; }

    /// <summary>累計残高 (借方 − 貸方)。ReportService で設定する。</summary>
    public decimal RunningBalance { get; set; }

    /// <summary>科目の正常残高側で見た累計残高。</summary>
    public decimal DisplayBalance { get; set; }
}

/// <summary>損益計算書 / 貸借対照表の1行。</summary>
public sealed class StatementRow
{
    public StatementRow() { }

    public StatementRow(string label, decimal amount, StatementRowKind kind, int indent = 0)
    {
        Label = label;
        Amount = amount;
        Kind = kind;
        Indent = indent;
    }

    public string? AccountCode { get; set; }
    public string Label { get; set; } = "";
    public decimal Amount { get; set; }
    public StatementRowKind Kind { get; set; } = StatementRowKind.Detail;
    public int Indent { get; set; }

    public bool IsBold => Kind is StatementRowKind.Subtotal or StatementRowKind.Total or StatementRowKind.Section;

    public string IndentedLabel => new string('　', Indent) + Label;
}

public enum StatementRowKind
{
    /// <summary>区分見出し。</summary>
    Section,
    /// <summary>勘定科目の明細行。</summary>
    Detail,
    /// <summary>区分小計。</summary>
    Subtotal,
    /// <summary>利益段階などの合計。</summary>
    Total,
    /// <summary>空行。</summary>
    Blank,
}

/// <summary>補助元帳 (部門別 / 取引先別) の1行。</summary>
public sealed class SubLedgerRow
{
    public string KeyCode { get; set; } = "";
    public string KeyName { get; set; } = "";
    public string AccountCode { get; set; } = "";
    public string AccountName { get; set; } = "";
    public decimal DebitAmount { get; set; }
    public decimal CreditAmount { get; set; }
    public decimal Balance => DebitAmount - CreditAmount;
}

/// <summary>ダッシュボードの集計値。</summary>
public sealed class DashboardSummary
{
    public int MyDraftCount { get; set; }
    public int MyPendingCount { get; set; }
    public int MyReturnedCount { get; set; }
    public int ApprovalWaitingCount { get; set; }
    public int GeneralApprovalWaitingCount { get; set; }
    public int MyGeneralPendingCount { get; set; }
    public int MyGeneralDraftCount { get; set; }

    /// <summary>経費・汎用をあわせた承認待ち件数。</summary>
    public int TotalApprovalWaitingCount => ApprovalWaitingCount + GeneralApprovalWaitingCount;
    public int UnjournalizedCount { get; set; }
    public decimal UnjournalizedAmount { get; set; }
    public int UnpostedJournalCount { get; set; }
    public int OpenPayableCount { get; set; }
    public decimal OpenPayableAmount { get; set; }
    public int OverduePayableCount { get; set; }
    public decimal MonthExpenseAmount { get; set; }
    public string CurrentPeriodLabel { get; set; } = "";
}
