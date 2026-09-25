using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Accounting;

/// <summary>
/// 証書に対する操作 — 決済・割引・裏書譲渡・ファクタリング・不渡・期日の延期 (WinForms 版 NoteActionForm)。
///
/// やることごとに聞く項目が違うだけで流れは同じなので、1 つの画面にまとめ、
/// 必要な入力だけを出す。
/// </summary>
[Feature(Codes.Features.FinNote)]
public sealed class NoteActionModel : KikanPageModel
{
    public enum ActionMode { Settle, Discount, Endorse, Factor, Dishonor, Jump }

    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public ActionMode Mode { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public DateTime? EventDate { get; set; }
    [BindProperty] public string? BankAccount { get; set; }
    [BindProperty] public decimal Fee { get; set; }
    [BindProperty] public string? Counter { get; set; }

    /// <summary>消し込む債務 (0 = 消し込まない)。</summary>
    [BindProperty] public int PayableId { get; set; }
    [BindProperty] public DateTime? NewDueDate { get; set; }
    [BindProperty] public string? Remarks { get; set; }

    public Note? N { get; private set; }
    public List<Account> BankAccounts { get; private set; } = new();
    public List<Partner> Partners { get; private set; } = new();
    public List<NoteTarget> Payables { get; private set; } = new();

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? $"/Accounting/Notes?sel={Id}" : ReturnUrl;

    public string Title => Mode switch
    {
        ActionMode.Settle => "決済",
        ActionMode.Discount => "割引",
        ActionMode.Endorse => "裏書譲渡",
        ActionMode.Factor => "ファクタリング (債権譲渡)",
        ActionMode.Dishonor => "不渡",
        ActionMode.Jump => "期日の延期",
        _ => "操作",
    };

    public bool NeedBank => Mode is ActionMode.Settle or ActionMode.Discount or ActionMode.Factor;
    public bool NeedFee => Mode is ActionMode.Discount or ActionMode.Factor;
    public bool NeedCounter => Mode is ActionMode.Endorse or ActionMode.Factor;
    public bool NeedPayable => Mode == ActionMode.Endorse;
    public bool NeedNewDue => Mode == ActionMode.Jump;

    public IActionResult OnGet()
    {
        if (!LoadNote()) return Redirect(Back);

        EventDate = Mode == ActionMode.Settle ? N!.DueDate : DateTime.Today;
        NewDueDate = N!.DueDate.AddMonths(1);
        LoadLists();
        return Page();
    }

    /// <summary>裏書の相手先を変えたとき : 消し込む債務を読み直す。</summary>
    public IActionResult OnPostReload()
    {
        if (!LoadNote()) return Redirect(Back);
        ModelState.Remove(nameof(PayableId));
        PayableId = 0;
        LoadLists();
        return Page();
    }

    private bool LoadNote()
    {
        N = TryGet(() => S.Notes.Get(Id));
        if (N is null)
        {
            FlashError ??= "対象の証書が見つかりません。";
            return false;
        }
        return true;
    }

    private void LoadLists()
    {
        try
        {
            /* 入出金に使う口座 (現金・普通預金・当座預金) */
            BankAccounts = S.Master.ListAccounts()
                .Where(a => a.AccountCode is "1110" or "1120" or "1130")
                .ToList();
            if (string.IsNullOrEmpty(BankAccount) || !BankAccounts.Any(a => a.AccountCode == BankAccount))
                BankAccount = BankAccounts.FirstOrDefault()?.AccountCode;

            if (NeedCounter)
            {
                Partners = S.Master.ListPartners();
                if (string.IsNullOrEmpty(Counter) || !Partners.Any(p => p.PartnerCode == Counter))
                    Counter = Partners.FirstOrDefault()?.PartnerCode;

                if (NeedPayable) Payables = S.Notes.OpenPayables(Counter);
            }
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
        }
    }

    /// <summary>[実行]</summary>
    public IActionResult OnPost()
    {
        if (!LoadNote()) return Redirect(Back);

        var bank = string.IsNullOrEmpty(BankAccount) ? null : BankAccount;
        var counter = string.IsNullOrEmpty(Counter) ? null : Counter;
        var payableId = Mode == ActionMode.Endorse && PayableId > 0 ? PayableId : (int?)null;
        var remarks = string.IsNullOrWhiteSpace(Remarks) ? null : Remarks.Trim();
        var user = Me;
        var date = (EventDate ?? DateTime.Today).Date;

        try
        {
            switch (Mode)
            {
                case ActionMode.Settle:
                    S.Notes.Settle(user, Id, date, bank, remarks);
                    break;
                case ActionMode.Discount:
                    S.Notes.Discount(user, Id, date, bank, Fee, remarks);
                    break;
                case ActionMode.Endorse:
                    S.Notes.Endorse(user, Id, date, counter ?? "", payableId, remarks);
                    break;
                case ActionMode.Factor:
                    S.Notes.Factor(user, Id, date, bank, Fee, counter, remarks);
                    break;
                case ActionMode.Dishonor:
                    S.Notes.Dishonor(user, Id, date, remarks);
                    break;
                case ActionMode.Jump:
                    S.Notes.Jump(user, Id, date, (NewDueDate ?? N!.DueDate.AddMonths(1)).Date, remarks);
                    break;
            }
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            LoadLists();
            return Page();
        }

        return Redirect(Back);
    }
}
