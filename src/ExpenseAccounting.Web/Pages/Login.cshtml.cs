using ExpenseAccounting.Core.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ExpenseAccounting.Web.Pages;

/// <summary>
/// ログイン。WinForms 版 LoginForm と同じ手順:
///  1. 会社を選ぶ (業務データは会社ごとに別のデータベース)
///  2. その会社のデータベースへ切り替えて認証する (5 回失敗で 15 分ロックはサービス側)
/// </summary>
[AnonymousPage]
public sealed class LoginModel : PageModel
{
    private readonly KikanSession _s;
    private readonly WebSettings _web;

    public LoginModel(KikanSession s, WebSettings web)
    {
        _s = s;
        _web = web;
    }

    public List<Company> Companies { get; private set; } = new();

    [BindProperty] public string? Company { get; set; }
    [BindProperty] public string? LoginId { get; set; }
    [BindProperty] public string? Password { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    public string? Error { get; set; }
    public string? Warning { get; set; }
    public bool EntraAvailable => EntraAuth.IsWebConfigured(_s.Settings, _web);
    public string? EntraProblem => EntraAuth.Problem(_s.Settings, _web);
    public bool AllowPassword => !EntraAvailable || _s.Settings.EntraId.AllowPasswordLogin;

    public void OnGet(int? expired, string? error)
    {
        LoadCompanies();
        if (expired == 1) Warning = "ログインの有効期限が切れたか、利用者の状態が変わりました。もう一度ログインしてください。";
        if (!string.IsNullOrEmpty(error)) Error = error;
    }

    public async Task<IActionResult> OnPostAsync()
    {
        LoadCompanies();

        if (!AllowPassword)
        {
            Error = "このシステムは Microsoft アカウントでのサインインのみ有効です。";
            return Page();
        }

        try
        {
            if (!SwitchToSelectedCompany()) return Page();

            var result = _s.Auth.Login(LoginId ?? "", Password ?? "");
            if (!result.Success || result.User is null)
            {
                Error = result.ErrorMessage;
                Password = null;
                return Page();
            }

            await EntraAuth.SignInAsync(HttpContext, _s, result.User);
        }
        catch (Exception ex)
        {
            Error = "接続エラー : " + ex.Message;
            return Page();
        }

        return !string.IsNullOrEmpty(ReturnUrl) && Url.IsLocalUrl(ReturnUrl)
            ? Redirect(ReturnUrl)
            : Redirect("/Dashboard");
    }

    /// <summary>
    /// 統制データベースから会社の一覧を読む。読めない場合は、既定の接続を 1 社として扱う
    /// (グループ会社を使わない従来どおりの動き)。
    /// </summary>
    private void LoadCompanies()
    {
        try
        {
            Companies = _s.Companies.ListCompanies();
        }
        catch (Exception ex)
        {
            Companies = new List<Company>();
            Warning = "会社の一覧を読めませんでした。単独のデータベースとして開きます。\n" + ex.Message;
        }

        if (string.IsNullOrEmpty(Company) && Companies.Count > 0)
        {
            var def = _s.Settings.DefaultCompanyCode;
            Company = Companies.FirstOrDefault(c => string.Equals(c.CompanyCode, def, StringComparison.OrdinalIgnoreCase))?.CompanyCode
                      ?? Companies[0].CompanyCode;
        }
    }

    private bool SwitchToSelectedCompany()
    {
        if (Companies.Count == 0) return true;

        var company = Companies.FirstOrDefault(c => c.CompanyCode == Company);
        if (company is null)
        {
            Error = "会社を選んでください。";
            return false;
        }

        var error = _s.Companies.TestCompany(company);
        if (error is not null)
        {
            Error = $"{company.CompanyName} のデータベースに接続できません。\n{error}";
            return false;
        }

        _s.SwitchCompany(company);
        return true;
    }
}
