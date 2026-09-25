using System.Reflection;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Filters;

namespace ExpenseAccounting.Web.Infrastructure;

/// <summary>
/// すべての画面の前に動く。
///  1. Cookie から会社と利用者を復元する (無効化された利用者はここで締め出す)
///  2. 画面の [Feature] と、利用者に見えている機能 (m_feature × m_user_feature) を突き合わせる
/// </summary>
public sealed class KikanPageFilter : IAsyncPageFilter
{
    public Task OnPageHandlerSelectionAsync(PageHandlerSelectedContext context) => Task.CompletedTask;

    public async Task OnPageHandlerExecutionAsync(PageHandlerExecutingContext context, PageHandlerExecutionDelegate next)
    {
        var http = context.HttpContext;
        var type = context.HandlerInstance.GetType();
        var anonymous = type.GetCustomAttribute<AnonymousPageAttribute>() is not null;

        if (!anonymous)
        {
            var s = http.RequestServices.GetRequiredService<KikanSession>();

            bool restored;
            try
            {
                restored = s.Restore(http.User);
            }
            catch (Exception)
            {
                restored = false;
            }

            if (!restored)
            {
                await http.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
                context.Result = new RedirectToPageResult("/Login", new { expired = 1 });
                return;
            }

            if (type.GetCustomAttribute<FeatureAttribute>() is { } feature
                && feature.Keys.Length > 0
                && !feature.Keys.Any(s.CanSee))
            {
                context.Result = new RedirectToPageResult("/Denied");
                return;
            }
        }

        await next();
    }
}
