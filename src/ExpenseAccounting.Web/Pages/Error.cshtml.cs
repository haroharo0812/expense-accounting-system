using System.Diagnostics;

namespace ExpenseAccounting.Web.Pages;

[AnonymousPage]
[Microsoft.AspNetCore.Mvc.IgnoreAntiforgeryToken]
public sealed class ErrorModel : Microsoft.AspNetCore.Mvc.RazorPages.PageModel
{
    public string? RequestId { get; private set; }

    public void OnGet() => RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier;
}
