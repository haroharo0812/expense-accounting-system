using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages;

/// <summary>ログアウト。監査ログに残してからログイン画面へ戻す (WinForms 版 MainForm.Logout)。</summary>
public sealed class LogoutModel : KikanPageModel
{
    public IActionResult OnGet() => Redirect("/Dashboard");

    public async Task<IActionResult> OnPostAsync()
    {
        try { S.Auth.Logout(Me); } catch { /* 記録失敗は無視 */ }

        await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
        return RedirectToPage("/Login");
    }
}
