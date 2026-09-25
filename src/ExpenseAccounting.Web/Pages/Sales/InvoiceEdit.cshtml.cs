using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Sales;

/// <summary>
/// 請求書の入力 (WinForms 版 InvoiceEditForm)。明細は数量 × 税込単価で計算する。
///
/// 得意先・請求日を変えると、得意先の支払条件から入金期日を計算し直す (WinForms 版 ApplyDueDate)。
/// 金額・消費税の合計は、WinForms 版と同じ InvoiceService.Recalculate をサーバーで通して出す
/// ([再計算] を押したとき・得意先や請求日を変えたとき・保存するとき)。
/// 証憑 (請求書控え・検収書など) は、保存済みの請求書なら画面の下で登録・解除でき、
/// 新規作成中は保存と同時に登録する (WinForms 版 EvidencePanel.CommitPending)。
/// </summary>
[Feature(Codes.Features.ArInvoice)]
public sealed class InvoiceEditModel : KikanPageModel
{
    public sealed class LineInput
    {
        public int InvoiceLineId { get; set; }
        public string? ItemName { get; set; }
        public string? Spec { get; set; }
        public string? Quantity { get; set; }
        public string? UnitName { get; set; }
        public string? UnitPrice { get; set; }
        public string? AccountCode { get; set; }
        public string? TaxCode { get; set; }
        public string? Remarks { get; set; }

        /// <summary>
        /// 商品コードと仕入単価 (原価)。画面には出さないが、見積から作った請求書や、その複製で
        /// 原価・粗利を失わないよう持ち回る。保存済みの明細はここではなく DB の値を使う (Collect)。
        /// </summary>
        public string? ProductCode { get; set; }
        public string? CostUnitPrice { get; set; }

        /// <summary>金額 (税込)。表示用。</summary>
        public decimal Amount { get; set; }
    }

    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public int? CopyFrom { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public string? PartnerCode { get; set; }
    [BindProperty] public string? DeptCode { get; set; }
    [BindProperty] public string? Title { get; set; }
    [BindProperty] public DateTime InvoiceDate { get; set; } = DateTime.Today;
    [BindProperty] public DateTime DueDate { get; set; } = DateTime.Today.AddMonths(1);
    [BindProperty] public bool HasPeriod { get; set; }
    [BindProperty] public DateTime PeriodFrom { get; set; } = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    [BindProperty] public DateTime PeriodTo { get; set; } = DateTime.Today;
    [BindProperty] public string? Remarks { get; set; }
    [BindProperty] public List<LineInput> Lines { get; set; } = new();
    [BindProperty] public List<IFormFile> EvidenceFiles { get; set; } = new();

    /// <summary>得意先・請求日を変えたとき : 入金期日を計算し直す。</summary>
    [BindProperty] public bool ApplyDue { get; set; }
    [BindProperty] public bool WarningsConfirmed { get; set; }

    /// <summary>保存済みの請求書 (新規では既定値入りの新しい請求書)。</summary>
    public Invoice Current { get; private set; } = new();

    public List<Partner> Partners { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public List<TaxClass> Taxes { get; private set; } = new();
    public List<Account> Accounts { get; private set; } = new();

    public string TotalsText { get; private set; } = "";
    public List<ValidationIssue>? PendingWarnings { get; private set; }

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Sales/Invoices" : ReturnUrl;

    /// <summary>新しい行の既定の税区分 (T10S が無ければ先頭)。</summary>
    public string DefaultTax => Taxes.FirstOrDefault(t => t.TaxCode == "T10S")?.TaxCode ?? Taxes.FirstOrDefault()?.TaxCode ?? "";

    /// <summary>新しい行の既定の売上科目 (直前の行の科目、無ければ設定の売上科目)。</summary>
    public string DefaultAccount => Lines.LastOrDefault()?.AccountCode is { Length: > 0 } a ? a : S.Master.GetConfig(Codes.CfgAccSales, "4120");

    /// <summary>得意先の支払条件の説明 (WinForms 版 UpdateNote)。</summary>
    public string PartnerNote
    {
        get
        {
            if (Partners.FirstOrDefault(x => x.PartnerCode == PartnerCode) is not { } p) return "";
            return p.HasPaymentTerms
                ? $"{p.PartnerName} の支払条件 : {p.PaymentTermsText} → 請求日から入金期日を自動計算します。"
                : $"{p.PartnerName} は支払条件が未設定のため、入金期日は翌月末を初期値にしています。";
        }
    }

    private void LoadMasters()
    {
        Partners = S.Master.ListPartners();
        Departments = S.Master.ListDepartments();
        Taxes = S.Master.ListTaxClasses();
        Accounts = S.Master.ListAccounts().Where(a => !a.IsControl).ToList();
    }

    /*================================================================
     * 表示
     *==============================================================*/

    public IActionResult OnGet()
    {
        LoadMasters();
        var user = Me;

        if (Id > 0)
        {
            var inv = TryGet(() => S.Invoice.Get(Id));
            if (inv is null)
            {
                FlashWarn ??= "対象の請求書を選択してください。";
                return Redirect(Back);
            }
            if (!inv.IsEditable)
            {
                FlashWarn = $"ステータスが「{inv.StatusName}」の請求書は編集できません。"
                    + (inv.Status == Codes.InvIssued ? "\n内容を直すには、先に「発行取消」を実行してください。" : "");
                return Redirect(Back);
            }
            Current = inv;
        }
        else if (CopyFrom is > 0)
        {
            /* 同じ内容の請求書を新規で起こす (月次の定額請求などを想定) */
            var src = TryGet(() => S.Invoice.Get(CopyFrom.Value));
            if (src is null)
            {
                FlashWarn ??= "対象の請求書を選択してください。";
                return Redirect(Back);
            }

            var copy = new Invoice
            {
                PartnerCode = src.PartnerCode,
                PartnerName = src.PartnerName,
                DeptCode = src.DeptCode,
                DeptName = src.DeptName,
                Title = src.Title,
                InvoiceDate = DateTime.Today,
                DueDate = S.Invoice.CalculateDueDate(src.PartnerCode, DateTime.Today),
                Remarks = src.Remarks,
                Status = Codes.InvDraft,
            };
            foreach (var l in src.Lines)
            {
                copy.Lines.Add(new InvoiceLine
                {
                    /* 商品と仕入単価も写す (毎月の定額請求を複製しても原価・粗利が出るように) */
                    ProductCode = l.ProductCode,
                    CostUnitPrice = l.CostUnitPrice,
                    ItemName = l.ItemName,
                    Spec = l.Spec,
                    Quantity = l.Quantity,
                    UnitName = l.UnitName,
                    UnitPrice = l.UnitPrice,
                    AccountCode = l.AccountCode,
                    DeptCode = l.DeptCode,
                    TaxCode = l.TaxCode,
                    Remarks = l.Remarks,
                });
            }
            Current = copy;
        }
        else
        {
            Current = new Invoice
            {
                DeptCode = user.DeptCode,
                DeptName = user.DeptName,
                InvoiceDate = DateTime.Today,
                DueDate = DateTime.Today.AddMonths(1),
                Status = Codes.InvDraft,
            };
        }

        FromModel(Current);
        if (Current.InvoiceId == 0) ApplyDueDate();
        Recalculate();
        return Page();
    }

    /// <summary>モデル → 画面の入力欄 (WinForms 版 LoadData)。</summary>
    private void FromModel(Invoice inv)
    {
        Id = inv.InvoiceId;
        PartnerCode = Partners.Any(p => p.PartnerCode == inv.PartnerCode) ? inv.PartnerCode : null;

        var deptCode = string.IsNullOrEmpty(inv.DeptCode) ? Me.DeptCode : inv.DeptCode;
        DeptCode = Departments.Any(d => d.DeptCode == deptCode) ? deptCode : Departments.FirstOrDefault()?.DeptCode;

        Title = inv.Title;
        InvoiceDate = inv.InvoiceDate == default ? DateTime.Today : inv.InvoiceDate;
        DueDate = inv.DueDate == default ? DateTime.Today.AddMonths(1) : inv.DueDate;
        HasPeriod = inv.PeriodFrom is not null;
        PeriodFrom = inv.PeriodFrom ?? new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        PeriodTo = inv.PeriodTo ?? DateTime.Today;
        Remarks = inv.Remarks;

        Lines = new List<LineInput>();
        foreach (var l in inv.Lines)
        {
            Lines.Add(new LineInput
            {
                InvoiceLineId = l.InvoiceLineId,
                ItemName = l.ItemName,
                Spec = l.Spec,
                Quantity = FormatQuantity(l.Quantity),
                UnitName = l.UnitName,
                UnitPrice = l.UnitPrice.ToString("0.##"),
                AccountCode = l.AccountCode,
                TaxCode = l.TaxCode,
                Remarks = l.Remarks,
                ProductCode = l.ProductCode,
                CostUnitPrice = l.CostUnitPrice == 0m ? null : l.CostUnitPrice.ToString("0.####"),
                Amount = l.Amount,
            });
        }
        if (Lines.Count == 0) Lines.Add(NewLine());

        ModelState.Clear();
    }

    /// <summary>空の明細 1 行 (WinForms 版 AddLine の既定値)。</summary>
    public LineInput NewLine() => new()
    {
        Quantity = "1",
        UnitPrice = "0",
        AccountCode = DefaultAccount,
        TaxCode = DefaultTax,
    };

    /// <summary>得意先の支払条件から入金期日を補完する (WinForms 版 ApplyDueDate)。</summary>
    private void ApplyDueDate()
    {
        if (Partners.FirstOrDefault(p => p.PartnerCode == PartnerCode) is not { } p) return;
        DueDate = S.Invoice.CalculateDueDate(p.PartnerCode, InvoiceDate.Date);
    }

    /// <summary>金額の再計算と合計の表示 (WinForms 版 Recalculate)。</summary>
    private void Recalculate()
    {
        var inv = Collect();
        try
        {
            S.Invoice.Recalculate(inv);
        }
        catch (BusinessException)
        {
            return;
        }

        /* 入力の行と、金額のある行 (Collect で空行を除いたもの) を突き合わせる */
        var i = 0;
        foreach (var row in Lines)
        {
            if (IsBlank(row)) { row.Amount = 0m; continue; }
            if (i < inv.Lines.Count) row.Amount = inv.Lines[i++].Amount;
        }

        TotalsText = $"請求金額 (税込) {inv.Amount:N0} 円   (税抜 {inv.NetAmount:N0} 円 / 消費税 {inv.TaxAmount:N0} 円)"
            + (inv.HasCost ? $"   原価 (税抜) {inv.CostNetAmount:N0} 円 / 粗利 {inv.GrossProfit:N0} 円" : "");
    }

    private static bool IsBlank(LineInput row) =>
        string.IsNullOrEmpty(row.ItemName?.Trim()) && ParseDecimal(row.UnitPrice) == 0m;

    /// <summary>画面の入力から請求書を組み立てる (WinForms 版 Collect)。</summary>
    private Invoice Collect()
    {
        var deptCode = Departments.FirstOrDefault(d => d.DeptCode == DeptCode)?.DeptCode ?? Me.DeptCode;
        var partner = Partners.FirstOrDefault(p => p.PartnerCode == PartnerCode);

        var inv = new Invoice
        {
            InvoiceId = Current.InvoiceId,
            InvoiceNo = Current.InvoiceNo,
            Status = Current.Status,
            CreatedByUserId = Current.CreatedByUserId,
            RowVer = Current.RowVer,
            PartnerCode = partner?.PartnerCode ?? "",
            PartnerName = partner?.PartnerName,
            DeptCode = deptCode,
            Title = (Title ?? "").Trim(),
            InvoiceDate = InvoiceDate.Date,
            DueDate = DueDate.Date,
            PeriodFrom = HasPeriod ? PeriodFrom.Date : null,
            PeriodTo = HasPeriod ? PeriodTo.Date : null,
            Remarks = Blank(Remarks),

            /* 販売見積から作った請求書は、その見積とのつながりを保つ (粗利管理の突き合わせに使う) */
            SalesQuotationId = Current.SalesQuotationId,
        };

        foreach (var row in Lines)
        {
            var name = row.ItemName?.Trim() ?? "";
            var price = ParseDecimal(row.UnitPrice);
            var qty = ParseDecimal(row.Quantity);

            if (string.IsNullOrEmpty(name) && price == 0m) continue;

            /* 保存済みの明細は、原価の情報を DB の元の明細から引き継ぐ (画面から送られた値は使わない)。
               新しい行 (複製したものを含む) は画面が持ち回った値を使う。
               原価の金額は数量 × 仕入単価で計算し直す (数量を直しても原価が合う) */
            var source = row.InvoiceLineId > 0
                ? Current.Lines.FirstOrDefault(x => x.InvoiceLineId == row.InvoiceLineId)
                : null;

            inv.Lines.Add(new InvoiceLine
            {
                InvoiceLineId = row.InvoiceLineId,
                ProductCode = source is not null ? source.ProductCode : Blank(row.ProductCode),
                CostUnitPrice = source is not null ? source.CostUnitPrice : Math.Max(0m, ParseDecimal(row.CostUnitPrice)),
                ItemName = name,
                Spec = Blank(row.Spec),
                Quantity = qty <= 0 ? 1m : qty,
                UnitName = Blank(row.UnitName),
                UnitPrice = price,
                AccountCode = row.AccountCode ?? "",
                DeptCode = deptCode,
                TaxCode = row.TaxCode ?? "",
                Remarks = Blank(row.Remarks),
            });
        }

        return inv;
    }

    /*================================================================
     * POST
     *==============================================================*/

    /// <summary>保存済みの請求書を読み直す (編集できるかもここで確かめる)。</summary>
    private bool Prepare(out IActionResult? result)
    {
        result = null;
        LoadMasters();

        if (Id > 0)
        {
            var inv = TryGet(() => S.Invoice.Get(Id));
            if (inv is null)
            {
                FlashWarn ??= "対象の請求書を選択してください。";
                result = Redirect(Back);
                return false;
            }
            if (!inv.IsEditable)
            {
                FlashWarn = $"ステータスが「{inv.StatusName}」の請求書は編集できません。";
                result = Redirect(Back);
                return false;
            }
            Current = inv;
        }
        else
        {
            Current = new Invoice { Status = Codes.InvDraft };
        }

        if (Lines.Count == 0) Lines.Add(NewLine());
        ModelState.Clear();
        return true;
    }

    /// <summary>[再計算] / 得意先・請求日の変更。</summary>
    public IActionResult OnPostRecalc()
    {
        if (!Prepare(out var r)) return r!;
        if (ApplyDue) ApplyDueDate();
        ApplyDue = false;
        Recalculate();
        return Page();
    }

    public IActionResult OnPostSave()
    {
        if (!Prepare(out var r)) return r!;
        Recalculate();

        var inv = Collect();
        try
        {
            S.Invoice.Recalculate(inv);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        var issues = S.Invoice.Validate(inv);
        var errors = issues.Where(i => i.IsError).ToList();
        if (errors.Count > 0)
        {
            ViewData["Warn"] = "入力を確認してください\n\n" + string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}"));
            return Page();
        }

        var warnings = issues.Where(i => !i.IsError).ToList();
        if (warnings.Count > 0 && !WarningsConfirmed)
        {
            PendingWarnings = warnings;
            return Page();
        }

        try
        {
            var id = S.Invoice.Save(Me, inv);
            var failures = new List<string>();
            foreach (var f in EvidenceFiles.Where(f => f.Length > 0))
            {
                try { EvidenceUpload.Register(S, Me, EvidenceSource.Invoice, id, f, null); }
                catch (Exception ex) { failures.Add($"{f.FileName} : {Describe(ex)}"); }
            }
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
     * ヘルパー
     *==============================================================*/

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static decimal ParseDecimal(string? value)
    {
        var s = value?.Replace(",", "").Trim();
        return decimal.TryParse(s, out var d) ? d : 0m;
    }

    private static string FormatQuantity(decimal q) =>
        q == Math.Floor(q) ? q.ToString("0") : q.ToString("0.##");
}
