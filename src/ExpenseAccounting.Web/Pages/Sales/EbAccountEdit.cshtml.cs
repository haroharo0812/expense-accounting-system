using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Sales;

/// <summary>
/// 取引先の振込依頼人名を、手で登録・編集する (WinForms 版 EbAccountEditForm)。
/// id 無しは新規登録。
/// </summary>
[Feature(Codes.Features.ArEbImport)]
public sealed class EbAccountEditModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public string? PartnerCode { get; set; }
    [BindProperty] public string? PayerName { get; set; }
    [BindProperty] public string? BankCode { get; set; }
    [BindProperty] public string? BranchCode { get; set; }

    /// <summary>預金種目。"" = 指定なし / "1" = 普通 / "2" = 当座。</summary>
    [BindProperty] public string? AccountType { get; set; }
    [BindProperty] public string? AccountNo { get; set; }
    [BindProperty] public bool IsActive { get; set; } = true;

    public List<Partner> Partners { get; private set; } = new();

    public bool IsNew => Id == 0;

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Sales/EbImport?Tab=accounts" : ReturnUrl;

    /// <summary>入力しながら、突合に使う形を見せる。落ちすぎに気づけるようにするため。</summary>
    public static string NormalizedText(string? payerName)
    {
        var normalized = PayerNameMatcher.Normalize(payerName);
        return normalized.Length == 0
            ? "突合に使う形 : (突き合わせに使える文字がありません)"
            : $"突合に使う形 : {normalized}";
    }

    private PartnerAccount? Find(int id) =>
        S.EbImport.ListAccounts().FirstOrDefault(a => a.AccountId == id) ?? S.EbImport.GetAccount(id);

    public IActionResult OnGet()
    {
        Partners = S.Master.ListPartners();
        if (Id == 0) return Page();

        var a = Find(Id);
        if (a is null)
        {
            FlashWarn = "名義を選んでください。";
            return Redirect(Back);
        }

        PartnerCode = a.PartnerCode;
        PayerName = a.PayerName;
        BankCode = a.BankCode ?? "";
        BranchCode = a.BranchCode ?? "";
        AccountNo = a.AccountNo ?? "";
        AccountType = a.AccountType switch { "1" => "1", "2" => "2", _ => "" };
        IsActive = a.IsActive;
        return Page();
    }

    /// <summary>突合に使う形を返す (入力中に画面から呼ぶ。データベースは変えない)。</summary>
    public IActionResult OnGetNormalize(string? name) => Content(NormalizedText(name), "text/plain; charset=utf-8");

    public IActionResult OnPost()
    {
        Partners = S.Master.ListPartners();

        var account = Id == 0 ? new PartnerAccount() : Find(Id);
        if (account is null)
        {
            FlashWarn = "名義を選んでください。";
            return Redirect(Back);
        }

        var code = PartnerCode?.Trim() ?? "";
        account.PartnerCode = Partners.Any(p => p.PartnerCode == code) ? code : "";
        account.PayerName = PayerName?.Trim() ?? "";
        account.BankCode = Blank(BankCode);
        account.BranchCode = Blank(BranchCode);
        account.AccountNo = Blank(AccountNo);
        account.AccountType = AccountType is "1" or "2" ? AccountType : null;
        account.IsActive = IsActive;

        try
        {
            S.EbImport.SaveAccount(Me, account);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        FlashInfo = "振込依頼人名を保存しました。";
        return Redirect(Back);
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
