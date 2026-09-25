namespace ExpenseAccounting.Web.Pages.Expense;

/// <summary>明細 1 行ぶんの入力欄 (_ExpenseLine) に渡すもの。</summary>
public sealed record ExpenseLineRow(EditModel Page, string Key, int No, EditModel.LineInput Line);
