using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Group;

/// <summary>
/// 消去仕訳の入力 (WinForms 版 ConsolEliminationForm)。
///
/// 連結パッケージ画面の [消去仕訳を追加] と、消去仕訳の行のダブルクリックから開く。
/// WinForms 版は表の中で行を直接入力した (末尾の空行に入れると行が増える)。
/// Web 版も表の中で直接入力し、[行を追加] で行を増やす。
/// 借方・貸方の合計は入力のたびに画面で出し直す (WinForms 版の UpdateBalance と同じ式)。
/// 保存のときの行の拾い方 (科目が空・金額が 0 以下の行は捨てる) も WinForms 版と同じ。
/// </summary>
[Feature(Codes.Features.ConsolPackage)]
public sealed class EliminationModel : KikanPageModel
{
    public sealed class LineInput
    {
        /// <summary>"借方" / "貸方"</summary>
        public string? DrCr { get; set; }
        public string? Account { get; set; }
        public decimal? Amount { get; set; }
        public string? Desc { get; set; }
    }

    [BindProperty(SupportsGet = true)] public int ConsolidationId { get; set; }

    /// <summary>消去仕訳の ID。0 なら追加。</summary>
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public string? ElimType { get; set; }
    [BindProperty] public string? Description { get; set; }
    [BindProperty] public List<LineInput> Lines { get; set; } = new();

    public static readonly (string Code, string Name)[] Types =
    {
        (Codes.ElimInterco, "内部取引高の消去"),
        (Codes.ElimReceivable, "内部債権債務の消去"),
        (Codes.ElimCapital, "投資と資本の消去"),
        (Codes.ElimUnrealized, "未実現利益の消去"),
        (Codes.ElimDividend, "受取配当金の消去"),
        (Codes.ElimOther, "その他"),
    };

    public List<ConsolAccount> Accounts { get; private set; } = new();
    public ConsolElimination Elim { get; private set; } = new();

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl)
        ? $"/Group/Consolidation?id={ConsolidationId}&tab=elims"
        : ReturnUrl;

    public string Title => Elim.ElimId > 0 ? $"消去仕訳の編集 - No.{Elim.ElimNo}" : "消去仕訳の追加";

    public IActionResult OnGet()
    {
        if (!Prepare(out var result)) return result!;

        ElimType = Array.FindIndex(Types, t => t.Code == Elim.ElimType) >= 0 ? Elim.ElimType : Codes.ElimOther;
        Description = Elim.Description;
        Lines = Elim.Lines.Select(l => new LineInput
        {
            DrCr = l.IsDebit ? "借方" : "貸方",
            Account = Accounts.Any(a => a.ConsolAccountCode == l.ConsolAccountCode) ? l.ConsolAccountCode : null,
            Amount = l.Amount,
            Desc = l.Description,
        }).ToList();

        /* WinForms 版の「末尾の空行」に当たる入力行 */
        Lines.Add(new LineInput { DrCr = "借方" });
        return Page();
    }

    public IActionResult OnPostSave()
    {
        if (!Prepare(out var result)) return result!;

        try
        {
            var ti = Array.FindIndex(Types, t => t.Code == ElimType);
            Elim.ElimType = Types[Math.Max(0, ti < 0 ? Types.Length - 1 : ti)].Code;
            Elim.Description = Description?.Trim() ?? "";
            Elim.Lines.Clear();

            foreach (var row in Lines)
            {
                if (string.IsNullOrWhiteSpace(row.Account)) continue;
                if (row.Amount is not { } amount || amount <= 0) continue;

                Elim.Lines.Add(new ConsolElimLine
                {
                    DrCr = row.DrCr == "貸方" ? 'C' : 'D',
                    ConsolAccountCode = row.Account.Split(' ')[0],
                    Amount = amount,
                    Description = string.IsNullOrWhiteSpace(row.Desc) ? null : row.Desc,
                });
            }

            S.Consolidation.SaveElimination(Me, Elim);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        FlashInfo = "消去仕訳を保存しました。";
        return Redirect(Back);
    }

    /// <summary>連結パッケージと消去仕訳を読み、変更できる状態かを確かめる。</summary>
    private bool Prepare(out IActionResult? result)
    {
        result = null;
        Accounts = S.Consolidation.ListAccounts();

        var c = ConsolidationId > 0 ? S.Consolidation.Get(ConsolidationId) : null;
        if (c is null)
        {
            FlashWarn = "連結パッケージを選んでください。";
            result = Redirect("/Group/Consolidation");
            return false;
        }
        if (!c.IsEditable)
        {
            FlashWarn = "確定済みの連結は変更できません。";
            result = Redirect(Back);
            return false;
        }

        if (Id > 0)
        {
            var e = S.Consolidation.ListEliminations(c.ConsolidationId).FirstOrDefault(x => x.ElimId == Id);
            if (e is null)
            {
                FlashWarn = "消去仕訳を選んでください。";
                result = Redirect(Back);
                return false;
            }
            Elim = e;
        }
        else
        {
            Elim = new ConsolElimination { ConsolidationId = c.ConsolidationId };
        }
        return true;
    }

    /*================================================================
     * 表示用
     *==============================================================*/

    public decimal DebitTotal => Lines.Where(l => l.DrCr != "貸方").Sum(l => l.Amount ?? 0m);
    public decimal CreditTotal => Lines.Where(l => l.DrCr == "貸方").Sum(l => l.Amount ?? 0m);

    /// <summary>WinForms 版の UpdateBalance と同じ文言。</summary>
    public string BalanceText =>
        $"借方 {DebitTotal:N0} / 貸方 {CreditTotal:N0}" + (DebitTotal == CreditTotal ? "  (一致)" : "  ★不一致");

    public bool BalanceOk => DebitTotal == CreditTotal && DebitTotal > 0;
}
