using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Manufacturing;

/// <summary>
/// 外注加工の受入 (WinForms 版 SubcontractReceiveForm)。
/// WinForms 版は小さなダイアログ。Web 版は別ページにし、受入れたら一覧へ戻る。
/// </summary>
[Feature(Codes.Features.MfgSubcontract)]
public sealed class SubcontractReceiveModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public DateTime ReceivedDate { get; set; } = DateTime.Today;
    [BindProperty] public decimal GoodQty { get; set; }
    [BindProperty] public decimal DefectQty { get; set; }
    [BindProperty] public string? Note { get; set; }

    public SubcontractOrder Order { get; private set; } = new();

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Manufacturing/Subcontract" : ReturnUrl;

    public string Head => $"{Order.SubcontractNo}　{Order.PartnerName}　{Order.ProductName}　委託 {Order.OrderQty:N0}";

    public string Info => Order.SupplyType == Codes.SupplyPaid
        ? "有償支給のため、受入時の原価は「支給額 + 加工賃」になります。"
        : "受入れた良品を、加工賃と支給した材料の原価で在庫に入れます。";

    /// <summary>対象を読み、受け入れられる状態か確かめる。</summary>
    private IActionResult? Load()
    {
        var s = S.Production.GetSubcontract(Id);
        if (s is null)
        {
            FlashWarn = "外注加工を選んでください。";
            return Redirect(Back);
        }
        if (!s.CanReceive)
        {
            FlashWarn = "発注済みまたは支給済みのものだけ受け入れられます。";
            return Redirect(Back);
        }
        Order = s;
        return null;
    }

    public IActionResult OnGet()
    {
        if (Load() is { } r) return r;

        ReceivedDate = DateTime.Today;
        GoodQty = Math.Clamp(Order.RemainingQty, 0, 9_999_999m);
        DefectQty = 0;
        return Page();
    }

    public IActionResult OnPostReceive()
    {
        if (Load() is { } r) return r;

        GoodQty = Math.Clamp(GoodQty, 0, 9_999_999m);
        DefectQty = Math.Clamp(DefectQty, 0, 9_999_999m);

        if (GoodQty + DefectQty <= 0)
        {
            ViewData["Error"] = "良品数か不良数を入力してください。";
            return Page();
        }

        var note = string.IsNullOrWhiteSpace(Note) ? null : Note.Trim();
        try
        {
            S.Production.ReceiveSubcontract(Me, Order.SubcontractId, ReceivedDate.Date, GoodQty, DefectQty, note);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }
        return Redirect(Back);
    }
}
