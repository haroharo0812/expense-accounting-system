using System.Text.Encodings.Web;
using System.Text.Unicode;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Web.Infrastructure;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.OpenIdConnect;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.IdentityModel.Protocols.OpenIdConnect;

var builder = WebApplication.CreateBuilder(args);

/*--------------------------------------------------------------------
 * 設定
 *
 * WinForms 版の appsettings.json と同じ中身を "kikan" セクションに書く
 * (接続文字列・統制データベース名・Entra ID・SMTP)。
 * Web 版だけの設定は "web" セクション。
 *------------------------------------------------------------------*/
var settings = KikanSettings.Load(builder.Configuration, builder.Environment.ContentRootPath);
var web = builder.Configuration.GetSection("web").Get<WebSettings>() ?? new WebSettings();

builder.Services.AddSingleton(settings);
builder.Services.AddSingleton(web);
builder.Services.AddScoped(sp => new KikanSession(sp.GetRequiredService<AppSettings>()));

/* 日本語を &#x...; に変えずにそのまま HTML に出す (ソースが読みやすく、容量も減る) */
builder.Services.AddSingleton(HtmlEncoder.Create(UnicodeRanges.All));

/* Cookie を暗号化する鍵。再起動してもログインが切れないようにファイルに置く */
builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(Path.Combine(builder.Environment.ContentRootPath, "keys")))
    .SetApplicationName("WorkflowKikan.Web");

/* 証憑の取込 (最大 50MB) と EB ファイルを受けるため、本文の上限を広げる */
builder.Services.Configure<KestrelServerOptions>(o => o.Limits.MaxRequestBodySize = 60L * 1024 * 1024);
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o =>
{
    o.MultipartBodyLengthLimit = 60L * 1024 * 1024;
    o.ValueCountLimit = 20_000;   // 予算 (科目 × 12 か月) などの大きな入力表のため
});

/*--------------------------------------------------------------------
 * 認証
 *
 * ・本体は Cookie (会社コード + 利用者 ID を持つ)
 * ・Entra ID は OpenID Connect で受け、いったん "entra" の Cookie に置いてから
 *   /Login/EntraCallback で利用者に突き合わせる (WinForms 版の LoginWithEntra と同じ)
 *------------------------------------------------------------------*/
var auth = builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(CookieAuthenticationDefaults.AuthenticationScheme, o =>
    {
        o.Cookie.Name = "kikan.auth";
        o.Cookie.HttpOnly = true;
        o.Cookie.SameSite = SameSiteMode.Lax;
        o.LoginPath = "/Login";
        o.LogoutPath = "/Logout";
        o.AccessDeniedPath = "/Denied";
        o.ExpireTimeSpan = TimeSpan.FromMinutes(web.SessionMinutes);
        o.SlidingExpiration = true;
    })
    .AddCookie(EntraAuth.ExternalScheme, o =>
    {
        o.Cookie.Name = "kikan.entra";
        o.ExpireTimeSpan = TimeSpan.FromMinutes(10);
    });

if (EntraAuth.IsWebConfigured(settings, web))
{
    auth.AddOpenIdConnect(EntraAuth.OidcScheme, o =>
    {
        o.SignInScheme = EntraAuth.ExternalScheme;
        o.Authority = $"https://login.microsoftonline.com/{settings.EntraId.TenantId}/v2.0";
        o.ClientId = settings.EntraId.ClientId;
        o.ClientSecret = web.EntraClientSecret;
        o.ResponseType = OpenIdConnectResponseType.Code;
        o.UsePkce = true;

        /* Entra ID から GET で戻す (query)。form_post だとサイトをまたぐ POST になり、
           http のままでは SameSite の制限で相関用の Cookie が届かず「Correlation failed」になる
           (ブラウザ版 workflow-kikan-web でも同じ理由で query にしている)。 */
        o.ResponseMode = OpenIdConnectResponseMode.Query;
        o.CorrelationCookie.SameSite = SameSiteMode.Lax;
        o.NonceCookie.SameSite = SameSiteMode.Lax;
        o.CallbackPath = web.EntraCallbackPath;
        o.Scope.Clear();
        o.Scope.Add("openid");
        o.Scope.Add("profile");
        o.Scope.Add("email");
        o.SaveTokens = false;
        o.MapInboundClaims = false;   // oid / preferred_username をそのままの名前で受ける
        o.TokenValidationParameters.ValidAudience = settings.EntraId.ClientId;
    });
}

builder.Services.AddAuthorization();

builder.Services.AddRazorPages(o =>
{
    o.Conventions.AuthorizeFolder("/");
    o.Conventions.AllowAnonymousToPage("/Login");
    o.Conventions.AllowAnonymousToPage("/EntraLink");
    o.Conventions.AllowAnonymousToPage("/Error");
    o.Conventions.AllowAnonymousToPage("/Denied");
})
.AddMvcOptions(o => o.Filters.Add<KikanPageFilter>());

builder.Services.AddAntiforgery(o => o.HeaderName = "X-CSRF-TOKEN");

/* EDI のスケジュール実行 (WinForms 版のアプリ内タイマーに当たる) */
if (web.EdiScheduler) builder.Services.AddHostedService<EdiSchedulerService>();

if (!string.IsNullOrWhiteSpace(web.Urls)) builder.WebHost.UseUrls(web.Urls);

var app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error");
}

app.UseStaticFiles();
app.UseRouting();
app.UseAuthentication();
app.UseAuthorization();

app.MapGet("/", () => Results.Redirect("/Dashboard"));
app.MapRazorPages();

/* Entra ID へのサインイン開始 (会社は先に選んでおく) */
app.MapGet("/Login/Entra", (HttpContext http, string? company) =>
{
    if (!EntraAuth.IsWebConfigured(settings, web)) return Results.Redirect("/Login");

    var props = new Microsoft.AspNetCore.Authentication.AuthenticationProperties
    {
        RedirectUri = "/EntraLink/Callback",
    };
    props.Items["company"] = company ?? "";
    return Results.Challenge(props, new[] { EntraAuth.OidcScheme });
}).AllowAnonymous();

app.Run();

/// <summary>統合テストから WebApplicationFactory で起動するため。</summary>
public partial class Program { }
