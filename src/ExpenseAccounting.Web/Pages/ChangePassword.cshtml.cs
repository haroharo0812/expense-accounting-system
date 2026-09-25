using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages;

/// <summary>パスワード変更 (WinForms 版 ChangePasswordForm)。強度の判定は AuthService.ChangePassword。</summary>
public sealed class ChangePasswordModel : KikanPageModel
{
    [BindProperty] public string? Current { get; set; }
    [BindProperty] public string? NewPassword { get; set; }
    [BindProperty] public string? Confirm { get; set; }

    public string? Message { get; set; }

    public void OnGet() { }

    public IActionResult OnPost()
    {
        if (NewPassword != Confirm)
        {
            Message = "新しいパスワードが一致しません。";
            return Page();
        }

        try
        {
            var error = S.Auth.ChangePassword(Me, Current ?? "", NewPassword ?? "");
            if (error is not null)
            {
                Message = error;
                return Page();
            }
        }
        catch (Exception ex)
        {
            Message = Describe(ex);
            return Page();
        }

        FlashInfo = "パスワードを変更しました。";
        return Redirect("/Dashboard");
    }
}
