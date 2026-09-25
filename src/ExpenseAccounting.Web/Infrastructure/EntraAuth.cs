using System.Security.Claims;
using ExpenseAccounting.Core.Data;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;

namespace ExpenseAccounting.Web.Infrastructure;

/// <summary>ログインの確定 (Cookie の発行) と、Entra ID の受け口。</summary>
public static class EntraAuth
{
    public const string OidcScheme = "entra-oidc";
    public const string ExternalScheme = "entra";

    /// <summary>Web 版で Entra ID サインインを出せるか (WinForms 版の設定 + Web 用のシークレット)。</summary>
    public static bool IsWebConfigured(AppSettings s, WebSettings web) =>
        s.EntraId.IsConfigured && !string.IsNullOrWhiteSpace(web.EntraClientSecret);

    /// <summary>
    /// 有効にしたのに足りない設定があれば、その説明。黙って隠さず画面に出す
    /// (WinForms 版のログイン画面と同じ方針)。
    /// </summary>
    public static string? Problem(AppSettings s, WebSettings web)
    {
        if (!s.EntraId.Enabled) return null;
        if (!s.EntraId.IsConfigured) return s.EntraId.Describe();
        if (string.IsNullOrWhiteSpace(web.EntraClientSecret))
            return "Web 版用のクライアントシークレット (web.entraClientSecret) が設定されていません。";
        return null;
    }

    /// <summary>Entra ID から受け取った内容を、Core の EntraSignIn に直す。</summary>
    public static EntraSignIn? ToSignIn(ClaimsPrincipal external)
    {
        var oid = external.FindFirstValue("oid");
        if (string.IsNullOrEmpty(oid)) return null;

        return new EntraSignIn
        {
            ObjectId = oid,
            UserPrincipalName = external.FindFirstValue("preferred_username")
                                ?? external.FindFirstValue("upn")
                                ?? external.FindFirstValue("email") ?? "",
            DisplayName = external.FindFirstValue("name"),
            TenantId = external.FindFirstValue("tid"),
        };
    }

    /// <summary>ログインを確定する。会社コードと利用者 ID だけを Cookie に入れる。</summary>
    public static Task SignInAsync(HttpContext http, KikanSession s, User user)
    {
        var claims = new List<Claim>
        {
            new(KikanSession.ClaimUserId, user.UserId.ToString()),
            new(ClaimTypes.Name, user.LoginId),
        };
        if (s.CurrentCompany is { } c) claims.Add(new Claim(KikanSession.ClaimCompany, c.CompanyCode));

        var principal = new ClaimsPrincipal(new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme));
        return http.SignInAsync(CookieAuthenticationDefaults.AuthenticationScheme, principal);
    }
}
