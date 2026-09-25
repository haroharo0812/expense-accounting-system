namespace ExpenseAccounting.Web.Pages.Reports;

/// <summary>
/// 帳票レイアウトの設定 (メニューから開くほう。WinForms 版 ReportLayoutView)。
/// こちらは帳票を選べる。まとめて整えたいときに使う。
/// </summary>
[Feature(Codes.Features.RepLayout)]
public sealed class LayoutModel : LayoutEditorBase
{
    public override bool ReportFixed => false;

    public Microsoft.AspNetCore.Mvc.IActionResult OnGet() => ShowEditor();
}
