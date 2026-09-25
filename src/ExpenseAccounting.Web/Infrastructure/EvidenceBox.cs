namespace ExpenseAccounting.Web.Infrastructure;

/// <summary>_Evidence (証憑の一覧と操作) に渡すもの。</summary>
/// <param name="SourceType">EvidenceSource の値 (EXPENSE_REQUEST など)。</param>
/// <param name="SourceId">申請・見積などの ID。</param>
/// <param name="ReadOnly">追加・登録解除をさせない (詳細画面・編集できない状態)。</param>
/// <param name="ReturnUrl">操作のあとに戻る画面。</param>
public sealed record EvidenceBox(string SourceType, int SourceId, bool ReadOnly, string ReturnUrl);
