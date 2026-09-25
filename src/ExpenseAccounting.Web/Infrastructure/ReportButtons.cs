namespace ExpenseAccounting.Web.Infrastructure;

/// <summary>_ReportButtons に渡すもの。</summary>
/// <param name="ReportKey">帳票の種類 (ReportCatalog のキー)。レイアウト画面を開くのに使う。</param>
/// <param name="Which">1 つの画面に表が複数あるとき、どの表か (GetReport の引数になる)。</param>
public sealed record ReportButtons(string ReportKey, string? Which = null);
