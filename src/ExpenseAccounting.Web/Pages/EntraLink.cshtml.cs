using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ExpenseAccounting.Web.Pages;

/// <summary>
/// Entra ID から戻ってきたあとの突き合わせ (/Login/EntraCallback) と、
/// 対応する利用者がいない場合の紐づけ (/EntraLink)。
///
/// WinForms 版の LoginForm.TryEntraLoginAsync と EntraLinkForm に当たる。
/// 紐づけはログイン ID とパスワードで本人確認してから行う (他人の Entra アカウントは奪えない。
/// 判定は AuthService.LinkAndLogin)。
/// </summary>
[AnonymousPage]
public sealed class EntraLinkModel : PageModel
{
    private readonly KikanSession _s;

    public EntraLinkModel(KikanSession s) { _s = s; }

    [BindProperty] public string? LoginId { get; set; }
    [BindProperty] public string? Password { get; set; }

    public EntraSignIn? Account { get; private set; }
    public string? CompanyName { get; private set; }
    public string? Error { get; set; }
    public string? Message { get; set; }

    /// <summary>Entra ID からの戻り。利用者に突き合わせてログインを確定する。</summary>
    public async Task<IActionResult> OnGetCallbackAsync()
    {
        if (!await LoadAsync()) return RedirectToPage("/Login", new { error = "Entra ID のサインイン情報を受け取れませんでした。もう一度お試しください。" });

        try
        {
            var result = _s.Auth.LoginWithEntra(Account!, _s.Settings.EntraId.AutoLinkByEmail);

            if (result.NeedsLink)
            {
                Message = result.ErrorMessage;
                return Page();
            }

            if (!result.Success || result.User is null)
            {
                await HttpContext.SignOutAsync(EntraAuth.ExternalScheme);
                return RedirectToPage("/Login", new { error = result.ErrorMessage });
            }

            await HttpContext.SignOutAsync(EntraAuth.ExternalScheme);
            await EntraAuth.SignInAsync(HttpContext, _s, result.User);
            return Redirect("/Dashboard");
        }
        catch (Exception ex)
        {
            await HttpContext.SignOutAsync(EntraAuth.ExternalScheme);
            return RedirectToPage("/Login", new { error = "サインインに失敗しました : " + KikanPageModel.Describe(ex) });
        }
    }

    public async Task<IActionResult> OnGetAsync()
    {
        if (!await LoadAsync()) return RedirectToPage("/Login");
        return Page();
    }

    /// <summary>ログイン ID とパスワードで本人確認して、Entra ID のアカウントを紐づける。</summary>
    public async Task<IActionResult> OnPostAsync()
    {
        if (!await LoadAsync()) return RedirectToPage("/Login");

        try
        {
            var result = _s.Auth.LinkAndLogin(LoginId ?? "", Password ?? "", Account!);
            if (!result.Success || result.User is null)
            {
                Error = result.ErrorMessage;
                return Page();
            }

            await HttpContext.SignOutAsync(EntraAuth.ExternalScheme);
            await EntraAuth.SignInAsync(HttpContext, _s, result.User);
            return Redirect("/Dashboard");
        }
        catch (Exception ex)
        {
            Error = KikanPageModel.Describe(ex);
            return Page();
        }
    }

    public async Task<IActionResult> OnPostCancelAsync()
    {
        await HttpContext.SignOutAsync(EntraAuth.ExternalScheme);
        return RedirectToPage("/Login");
    }

    /// <summary>一時 Cookie から、Entra ID の結果と選んでいた会社を取り出す。</summary>
    private async Task<bool> LoadAsync()
    {
        var external = await HttpContext.AuthenticateAsync(EntraAuth.ExternalScheme);
        if (!external.Succeeded || external.Principal is null) return false;

        Account = EntraAuth.ToSignIn(external.Principal);
        if (Account is null) return false;

        if (external.Properties?.Items.TryGetValue("company", out var code) == true && !string.IsNullOrEmpty(code))
        {
            var company = _s.Companies.Get(code);
            if (company is null) return false;
            _s.SwitchCompany(company);
            CompanyName = company.CompanyName;
        }
        return true;
    }
}
