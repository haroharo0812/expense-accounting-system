using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Procurement;

/// <summary>
/// 見積の入力 (WinForms 版 QuotationEditForm)。明細は数量 × 税込単価で計算する。
///
/// WinForms 版はセルの編集を終えるたびに再計算したが、Web 版は明細の金額 (数量 × 単価) だけを
/// 画面で即時に出し、税抜・消費税・合計は [再計算] でサーバーの QuotationService.Recalculate を通して出す。
/// 保存のときも必ず同じ計算と入力チェック (QuotationService.Validate) を通す。
/// </summary>
[Feature(Codes.Features.ProcQuotation)]
public sealed class QuotationEditModel : KikanPageModel
{
    public sealed class LineInput
    {
        public int LineId { get; set; }
        public string? ItemName { get; set; }
        public string? Spec { get; set; }
        public string? Qty { get; set; }
        public string? UnitName { get; set; }
        public string? Price { get; set; }
        public string? TaxCode { get; set; }
        public string? Note { get; set; }

        /// <summary>計算結果 (表示用)。</summary>
        public decimal Amount { get; set; }
    }

    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public string? PartnerCode { get; set; }
    [BindProperty] public string? PartnerQuoteNo { get; set; }
    [BindProperty] public string? Title { get; set; }
    [BindProperty] public DateTime QuotationDate { get; set; } = DateTime.Today;
    [BindProperty] public bool HasValid { get; set; }
    [BindProperty] public DateTime ValidUntil { get; set; } = DateTime.Today.AddDays(30);
    [BindProperty] public int DeliveryDays { get; set; }
    [BindProperty] public string? PaymentTerms { get; set; }
    [BindProperty] public int? RequestId { get; set; }
    [BindProperty] public string? Remarks { get; set; }
    [BindProperty] public string? RowVer { get; set; }
    [BindProperty] public List<LineInput> Lines { get; set; } = new();
    [BindProperty] public List<IFormFile> EvidenceFiles { get; set; } = new();
    [BindProperty] public bool WarningsConfirmed { get; set; }

    public Quotation Q { get; private set; } = new();
    public List<Partner> Partners { get; private set; } = new();
    public List<TaxClass> Taxes { get; private set; } = new();
    public List<GeneralRequest> Requests { get; private set; } = new();
    public string TotalsText { get; private set; } = "";
    public List<ValidationIssue>? PendingWarnings { get; private set; }

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Procurement/Quotations" : ReturnUrl;

    public string PageTitle => Id == 0 ? "見積の登録" : $"見積の編集 - {Q.QuotationNo}";

    /// <summary>明細を追加したときの税区分 (T10 があればそれ、なければ先頭)。</summary>
    public string DefaultTax => Taxes.FirstOrDefault(t => t.TaxCode == "T10")?.TaxCode ?? Taxes.FirstOrDefault()?.TaxCode ?? "";

    private void LoadMasters()
    {
        Partners = S.Master.ListPartners();
        Taxes = S.Master.ListTaxClasses();
        Requests = S.General.Search(new GeneralRequestFilter
        {
            From = DateTime.Today.AddYears(-1),
            To = DateTime.Today.AddYears(1),
        });
    }

    public IActionResult OnGet()
    {
        LoadMasters();

        if (Id > 0)
        {
            var q = S.Quotation.Get(Id);
            if (q is null)
            {
                FlashWarn = "対象の見積を選択してください。";
                return Redirect(Back);
            }
            if (!q.IsEditable)
            {
                FlashWarn = $"ステータスが「{q.StatusName}」の見積は編集できません。先に判断を取り消してください。";
                return Redirect(Back);
            }
            Q = q;
        }
        else
        {
            Q = new Quotation { QuotationDate = DateTime.Today, Status = Codes.QuoReceived };
        }

        FromModel(Q);
        Recalculate(Collect(out _), showErrors: false);
        return Page();
    }

    /// <summary>[再計算] (保存しない)。</summary>
    public IActionResult OnPostRecalc()
    {
        if (!Prepare(out var result)) return result!;
        Recalculate(Collect(out _), showErrors: true);
        return Page();
    }

    public IActionResult OnPostSave()
    {
        if (!Prepare(out var result)) return result!;
        var q = Collect(out _);

        try
        {
            S.Quotation.Recalculate(q);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            Recalculate(q, showErrors: false);
            return Page();
        }
        Recalculate(q, showErrors: false);

        var issues = S.Quotation.Validate(q);
        var errors = issues.Where(i => i.IsError).ToList();
        if (errors.Count > 0)
        {
            ViewData["Error"] = "入力を確認してください\n\n" + string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}"));
            return Page();
        }

        /* 警告は内容を見せて確かめてから保存する (WinForms 版の確認ダイアログと同じ) */
        var warnings = issues.Where(i => !i.IsError).ToList();
        if (warnings.Count > 0 && !WarningsConfirmed)
        {
            PendingWarnings = warnings;
            return Page();
        }

        try
        {
            var id = S.Quotation.Save(Me, q);
            var failures = RegisterEvidence(id);
            if (failures.Count > 0)
                FlashWarn = "一部の証憑を登録できませんでした。\n\n" + string.Join("\n", failures);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        return Redirect(Back);
    }

    /*================================================================
     * 入力 → モデル
     *==============================================================*/

    /// <summary>POST のときに、元の見積 (状態・番号・登録者) を読み直す。</summary>
    private bool Prepare(out IActionResult? result)
    {
        result = null;
        LoadMasters();

        if (Id > 0)
        {
            var q = S.Quotation.Get(Id);
            if (q is null)
            {
                FlashWarn = "対象の見積を選択してください。";
                result = Redirect(Back);
                return false;
            }
            Q = q;
        }
        else
        {
            Q = new Quotation { QuotationDate = DateTime.Today, Status = Codes.QuoReceived };
        }
        return true;
    }

    /// <summary>
    /// 画面の入力内容をモデルに写す (WinForms 版 Collect)。
    /// 品名が空で単価が 0 の行は読み飛ばす。<paramref name="used"/> は明細になった入力行の位置。
    /// </summary>
    private Quotation Collect(out List<int> used)
    {
        var partner = Partners.FirstOrDefault(p => p.PartnerCode == PartnerCode);
        var q = new Quotation
        {
            QuotationId = Q.QuotationId,
            QuotationNo = Q.QuotationNo,
            Status = Q.Status,
            CreatedByUserId = Q.CreatedByUserId,
            RowVer = Id > 0 ? DecodeRowVer(RowVer) ?? Q.RowVer : null,
            PartnerCode = partner?.PartnerCode ?? "",
            PartnerName = partner?.PartnerName,
            PartnerQuoteNo = Blank(PartnerQuoteNo),
            Title = Title?.Trim() ?? "",
            QuotationDate = QuotationDate.Date,
            ValidUntil = HasValid ? ValidUntil.Date : null,
            DeliveryDays = DeliveryDays > 0 ? Math.Min(DeliveryDays, 3650) : null,
            PaymentTerms = Blank(PaymentTerms),
            Remarks = Blank(Remarks),
            RequestId = RequestId is > 0 ? RequestId : null,
        };

        used = new List<int>();
        for (var i = 0; i < Lines.Count; i++)
        {
            var row = Lines[i];
            var name = row.ItemName?.Trim() ?? "";
            var price = ParseDecimal(row.Price);
            var qty = ParseDecimal(row.Qty);

            if (string.IsNullOrEmpty(name) && price == 0m) continue;

            q.Lines.Add(new QuotationLine
            {
                QuotationLineId = row.LineId,
                ItemName = name,
                Spec = Blank(row.Spec),
                Quantity = qty <= 0 ? 1m : qty,
                UnitName = Blank(row.UnitName),
                UnitPrice = price,
                TaxCode = row.TaxCode ?? "",
                Remarks = Blank(row.Note),
            });
            used.Add(i);
        }

        return q;
    }

    /// <summary>金額を計算し直して画面に出す (WinForms 版 Recalculate)。</summary>
    private void Recalculate(Quotation q, bool showErrors)
    {
        Collect(out var used);
        try
        {
            S.Quotation.Recalculate(q);
        }
        catch (BusinessException ex)
        {
            if (showErrors) ViewData["Error"] = ex.Message;
            return;
        }

        foreach (var l in Lines) l.Amount = 0m;
        for (var i = 0; i < used.Count && i < q.Lines.Count; i++)
            Lines[used[i]].Amount = q.Lines[i].Amount;

        TotalsText = $"税込合計 {q.Amount:N0} 円   (税抜 {q.NetAmount:N0} 円 / 消費税 {q.TaxAmount:N0} 円)";
    }

    /// <summary>モデル → 画面の入力欄。</summary>
    private void FromModel(Quotation q)
    {
        Id = q.QuotationId;
        PartnerCode = q.PartnerCode;
        PartnerQuoteNo = q.PartnerQuoteNo;
        Title = q.Title;
        QuotationDate = q.QuotationDate == default ? DateTime.Today : q.QuotationDate;
        HasValid = q.ValidUntil is not null;
        ValidUntil = q.ValidUntil ?? DateTime.Today.AddDays(30);
        DeliveryDays = q.DeliveryDays ?? 0;
        PaymentTerms = q.PaymentTerms;
        Remarks = q.Remarks;
        RequestId = q.RequestId;
        RowVer = q.RowVer is null ? null : Convert.ToBase64String(q.RowVer);

        Lines = q.Lines.Select(l => new LineInput
        {
            LineId = l.QuotationLineId,
            ItemName = l.ItemName,
            Spec = l.Spec,
            Qty = FormatQuantity(l.Quantity),
            UnitName = l.UnitName,
            Price = l.UnitPrice.ToString("#,##0"),
            TaxCode = l.TaxCode,
            Note = l.Remarks,
            Amount = l.Amount,
        }).ToList();
        if (Lines.Count == 0) Lines.Add(NewLine());

        ModelState.Clear();
    }

    public LineInput NewLine() => new() { Qty = "1", Price = "0", TaxCode = DefaultTax };

    /// <summary>保存時に添付する証憑を登録する (WinForms 版 EvidencePanel.CommitPending)。</summary>
    private List<string> RegisterEvidence(int id)
    {
        var failures = new List<string>();
        foreach (var f in EvidenceFiles.Where(f => f.Length > 0))
        {
            try
            {
                EvidenceUpload.Register(S, Me, EvidenceSource.Quotation, id, f, null);
            }
            catch (Exception ex)
            {
                failures.Add($"{f.FileName} : {Describe(ex)}");
            }
        }
        return failures;
    }

    /*================================================================
     * 表示用
     *==============================================================*/

    /// <summary>取引先が適格請求書発行事業者でないときの注意 (WinForms 版 UpdateInvoiceNote)。</summary>
    public static string InvoiceNote(Partner? partner) =>
        partner is null || partner.HasInvoiceReg
            ? ""
            : $"※ {partner.PartnerName} は適格請求書発行事業者として登録されていません。仕入税額控除は経過措置の割合が適用されます。";

    /*================================================================
     * ヘルパー
     *==============================================================*/

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    public static decimal ParseDecimal(string? value)
    {
        var s = value?.Replace(",", "").Trim();
        return decimal.TryParse(s, out var d) ? d : 0m;
    }

    private static string FormatQuantity(decimal q) =>
        q == Math.Floor(q) ? q.ToString("0") : q.ToString("0.##");

    private static byte[]? DecodeRowVer(string? s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        try { return Convert.FromBase64String(s); } catch { return null; }
    }
}

/// <summary>見積明細 1 行ぶんの入力欄 (_QuotationLine) に渡すもの。</summary>
public sealed record QuotationLineRow(QuotationEditModel Page, string Key, QuotationEditModel.LineInput Line);
