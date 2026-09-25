using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Accounting;

/// <summary>
/// 証書の登録 — 受取と振出 (WinForms 版 NoteEditForm)。
///
/// 上半分に券面の内容、下半分に消し込む請求書 / 債務を出す。
/// 消し込む額は一覧の中で直接入れる。
/// 受取と振出で聞く項目がわずかに違うだけなので、1 つの画面にしている。
/// </summary>
[Feature(Codes.Features.FinNote)]
public sealed class NoteEditModel : KikanPageModel
{
    public sealed class ApplyInput
    {
        public string? TargetType { get; set; }
        public int TargetId { get; set; }
        public decimal? Applied { get; set; }
    }

    /// <summary>RECEIVABLE = 受取 / PAYABLE = 振出</summary>
    [BindProperty(SupportsGet = true)] public string? Kind { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    /// <summary>0=手形 / 1=でんさい (電子記録債権) / 2=ファクタリング / 3=小切手</summary>
    [BindProperty] public int Instrument { get; set; }
    [BindProperty(SupportsGet = true)] public string? PartnerCode { get; set; }
    [BindProperty] public string? DraftNo { get; set; }
    [BindProperty] public DateTime IssueDate { get; set; } = DateTime.Today;
    [BindProperty] public DateTime DueDate { get; set; } = DateTime.Today.AddMonths(3);
    [BindProperty] public decimal Amount { get; set; }
    [BindProperty] public string? DrawerName { get; set; }
    [BindProperty] public string? BankName { get; set; }
    [BindProperty] public string? BranchName { get; set; }
    [BindProperty] public string? Remarks { get; set; }
    [BindProperty] public List<ApplyInput> Apps { get; set; } = new();

    public static readonly string[] Instruments = { "手形", "でんさい (電子記録債権)", "ファクタリング", "小切手" };

    public bool IsReceive => Kind != Codes.NotePayable;

    public List<Partner> Partners { get; private set; } = new();
    public List<NoteTarget> Targets { get; private set; } = new();

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Accounting/Notes" : ReturnUrl;

    public void OnGet() => LoadLists();

    /// <summary>取引先を変えたとき : 消し込む請求書 / 債務を読み直す (入れた券面の内容はそのまま)。</summary>
    public IActionResult OnPostReload()
    {
        foreach (var key in ModelState.Keys.Where(k => k.StartsWith("Apps", StringComparison.OrdinalIgnoreCase)).ToList())
            ModelState.Remove(key);
        Apps = new();
        LoadLists();
        return Page();
    }

    private void LoadLists()
    {
        try
        {
            Partners = S.Master.ListPartners();
            if (string.IsNullOrEmpty(PartnerCode) || !Partners.Any(p => p.PartnerCode == PartnerCode))
                PartnerCode = Partners.FirstOrDefault()?.PartnerCode;

            Targets = IsReceive
                ? S.Notes.OpenInvoices(PartnerCode)
                : S.Notes.OpenPayables(PartnerCode);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
        }
    }

    /// <summary>[登録]</summary>
    public IActionResult OnPost()
    {
        Partners = S.Master.ListPartners();
        if (string.IsNullOrEmpty(PartnerCode) || !Partners.Any(p => p.PartnerCode == PartnerCode))
        {
            ViewData["Error"] = "取引先を選んでください。";
            LoadLists();
            return Page();
        }

        var note = new Note
        {
            NoteKind = IsReceive ? Codes.NoteReceivable : Codes.NotePayable,
            InstrumentType = Instrument switch
            {
                1 => Codes.InstDensai,
                2 => Codes.InstFactoring,
                3 => Codes.InstCheck,
                _ => Codes.InstBill,
            },
            PartnerCode = PartnerCode!,
            DraftNo = Trim(DraftNo),
            IssueDate = IssueDate.Date,
            DueDate = DueDate.Date,
            Amount = Amount,
            DrawerName = IsReceive ? Trim(DrawerName) : null,
            PayerBankName = IsReceive ? Trim(BankName) : null,
            PayerBranchName = IsReceive ? Trim(BranchName) : null,
            Remarks = Trim(Remarks),
        };

        /* 一覧に入れた充当額を拾う */
        var apps = Apps
            .Where(a => a.Applied is > 0m && !string.IsNullOrEmpty(a.TargetType))
            .Select(a => new NoteApplication { TargetType = a.TargetType!, TargetId = a.TargetId, AppliedAmount = a.Applied!.Value })
            .ToList();

        try
        {
            if (IsReceive) S.Notes.Receive(Me, note, apps);
            else S.Notes.Issue(Me, note, apps);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            Targets = IsReceive ? S.Notes.OpenInvoices(PartnerCode) : S.Notes.OpenPayables(PartnerCode);
            return Page();
        }

        return Redirect(Back);
    }

    /// <summary>画面に出す充当額 (入れ直した値を残す)。</summary>
    public decimal? AppliedOf(NoteTarget t) =>
        Apps.FirstOrDefault(a => a.TargetType == t.TargetType && a.TargetId == t.TargetId)?.Applied;

    private static string? Trim(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
