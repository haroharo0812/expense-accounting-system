using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Sales;

/// <summary>
/// 相手の分からない入金に、取引先を割り当てる (WinForms 版 EbCandidateForm)。
///
/// 上に明細の内容、下に候補を出す。候補は
///   ・登録済みの名義に似ているか
///   ・取引先名・カナに似ているか
///   ・同じ金額の未入金があるか
/// の 3 つで並べる。候補に無ければ、下の欄から直接選べる。
///
/// [次回から自動で一致させる] を入れたまま確定すると、
/// この名義を取引先に覚えさせる (m_partner_account)。
/// WinForms 版はダイアログを閉じたあと呼び出し元が EbImportService.Confirm を呼んだ。
/// Web 版はこの画面で同じ引数のまま呼び、戻り先 (取込の画面) へ戻る。
/// </summary>
[Feature(Codes.Features.ArEbImport)]
public sealed class EbCandidateModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int LineId { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public string? PartnerCode { get; set; }
    [BindProperty] public bool Learn { get; set; } = true;

    public EbLine Line { get; private set; } = new();
    public List<Partner> Partners { get; private set; } = new();
    public List<EbCandidate> Candidates { get; private set; } = new();
    public GridModel Grid { get; } = new();

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Sales/EbImport" : ReturnUrl;

    public IActionResult OnGet()
    {
        if (!LoadLine(out var r)) return r!;

        try
        {
            Candidates = S.EbImport.Candidates(Line);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            Candidates = new List<EbCandidate>();
        }

        Grid.Col("Score", "似ている度", 90, rightAlign: true).Col("PartnerCode", "取引先", 90)
            .Col("PartnerName", "取引先名", 230).Col("KnownName", "登録済みの名義", 200)
            .Money("OpenAmount", "未入金の残額", 130).Col("AmountMatch", "同額", 60).Col("Reason", "根拠", 300);

        foreach (var c in Candidates)
        {
            var row = Grid.Add(c.PartnerCode,
                c.Score, c.PartnerCode, c.PartnerName, c.KnownName,
                c.OpenAmount == 0m ? null : c.OpenAmount,
                c.AmountMatches ? "○" : "", c.Reason);

            if (c.Score >= 80 || c.AmountMatches) row.RowClass = "bold";
        }

        /* 先頭の候補を選んでおく */
        if (Candidates.Count > 0)
        {
            Grid.SelectedKey = Candidates[0].PartnerCode;
            PartnerCode = Candidates[0].PartnerCode;
        }
        return Page();
    }

    private bool LoadLine(out IActionResult? result)
    {
        result = null;
        var line = S.EbImport.GetLine(LineId);
        if (line is null)
        {
            FlashWarn = "明細を選んでください。";
            result = Redirect(Back);
            return false;
        }

        if (line.ReceiptId is not null)
        {
            FlashWarn = "入金伝票を作成済みのため、取引先を変えられません。";
            result = Redirect(Back);
            return false;
        }

        Line = line;
        Partners = S.Master.ListPartners();
        return true;
    }

    /// <summary>この取引先で確定 (WinForms 版 Accept → EbImportView.ConfirmSelected)。</summary>
    public IActionResult OnPost()
    {
        if (!LoadLine(out var r)) return r!;

        var code = PartnerCode?.Trim();
        if (string.IsNullOrWhiteSpace(code) || Partners.All(p => p.PartnerCode != code))
        {
            FlashWarn = "取引先を選んでください。";
            return ReturnToSelf();
        }

        if (!TryRun(() => S.EbImport.Confirm(Me, LineId, code, Learn))) return ReturnToSelf();

        FlashInfo = "取引先を確定しました。";
        return Redirect(Back);
    }
}
