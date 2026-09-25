using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Reports;

/// <summary>
/// 帳票レイアウトの設定 (帳票の画面から開くほう。WinForms 版 ReportLayoutForm)。
/// 開いた画面の帳票に固定して出すので、帳票の選択は動かせない。
///
/// 共通の [レイアウト] ボタン (_ReportButtons) の行き先 : /Reports/LayoutEdit?key=帳票のキー&amp;returnUrl=戻り先。
/// 帳票を出せる画面ならどこからでも開くので、機能 (メニュー) による制限は掛けない (ログインしていれば開ける)。
/// 全社の設定として保存できるかどうかは、WinForms 版と同じくサービス (LayoutService) が判定する。
/// </summary>
public sealed class LayoutEditModel : LayoutEditorBase
{
    public override bool ReportFixed => true;

    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Dashboard" : ReturnUrl;

    public IActionResult OnGet() => ShowEditor();
}
