using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Sales;

/// <summary>
/// 販売見積の作成・編集 (WinForms 版 SalesQuotationEditForm)。
///
/// 1 行に「いくらで売るか」と「どこからいくらで仕入れるか」を並べ、明細ごとの粗利を出す。
/// 商品を選ぶと売価・原価・仕入先が商品マスタから入る (その場で上書きもできる)。
///
/// Web 版では、商品を選ぶとサーバーで商品マスタの内容を明細に写して出し直す
/// (WinForms 版 ApplyProduct と同じ SalesQuotationService.BuildLine を使う)。
/// 金額・原価・粗利の表示は画面の中でも同じ式で計算し直す。
/// 「発注を作成」「請求書を作成」は、WinForms 版の確認ダイアログの代わりに
/// 作成される内容をこの画面の中に出して確かめてから作成する (?confirm=orders / invoice)。
/// </summary>
[Feature(Codes.Features.SalesQuote)]
public sealed class QuotationEditModel : KikanPageModel
{
    public sealed class LineInput
    {
        /// <summary>行の識別 (商品を選んだ行を見分けるため)。</summary>
        public string? Key { get; set; }
        public string? ProductCode { get; set; }
        public string? ItemName { get; set; }
        public string? Spec { get; set; }
        public string? Quantity { get; set; }
        public string? UnitName { get; set; }
        public string? UnitPrice { get; set; }
        public string? TaxCode { get; set; }
        public string? SupplierPartnerCode { get; set; }
        public string? CostUnitPrice { get; set; }
        public string? Remarks { get; set; }

        /* 計算結果 (表示用) */
        public decimal Amount { get; set; }
        public decimal CostAmount { get; set; }
        public decimal Profit { get; set; }
        public decimal Rate { get; set; }
    }

    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public int? CopyFrom { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    /// <summary>orders = 発注の作成確認 / invoice = 請求書の作成確認。</summary>
    [BindProperty(SupportsGet = true)] public string? Confirm { get; set; }

    [BindProperty] public string? PartnerCode { get; set; }
    [BindProperty] public string? DeptCode { get; set; }
    [BindProperty] public string? Title { get; set; }
    [BindProperty] public DateTime QuoteDate { get; set; } = DateTime.Today;
    [BindProperty] public DateTime ExpiryDate { get; set; } = DateTime.Today.AddDays(30);
    [BindProperty] public DateTime DeliveryDate { get; set; } = DateTime.Today.AddDays(14);
    [BindProperty] public string? DeliveryPlace { get; set; }
    [BindProperty] public string? PaymentTerms { get; set; }
    [BindProperty] public string? Remarks { get; set; }
    [BindProperty] public List<LineInput> Lines { get; set; } = new();

    /// <summary>商品を選び直した行 (その行に商品マスタの内容を入れる)。</summary>
    [BindProperty] public string? ApplyKey { get; set; }
    [BindProperty] public bool WarningsConfirmed { get; set; }

    /// <summary>保存済みの見積 (新規・複製では既定値入りの新しい見積)。</summary>
    public SalesQuotation Quote { get; private set; } = new();

    public List<Partner> Partners { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public List<Product> Products { get; private set; } = new();
    public List<TaxClass> Taxes { get; private set; } = new();

    public bool ReadOnly { get; private set; }
    public string LinkedText { get; private set; } = "";
    public List<ValidationIssue>? PendingWarnings { get; private set; }

    /// <summary>発注の作成確認 (仕入先ごとの発注)。</summary>
    public List<PurchaseOrder>? OrdersPreview { get; private set; }

    /// <summary>請求書の作成確認。</summary>
    public Invoice? InvoicePreview { get; private set; }

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Sales/Quotations" : ReturnUrl;

    /// <summary>この画面 (保存済みの見積) の URL。</summary>
    public string SelfUrl => $"/Sales/QuotationEdit?id={Id}&returnUrl={Uri.EscapeDataString(Back)}";

    private void LoadMasters()
    {
        Partners = S.Master.ListPartners();
        Products = S.Product.ListProducts();
        Taxes = S.Master.ListTaxClasses();
        Departments = S.Master.ListDepartments();
    }

    /*================================================================
     * 表示
     *==============================================================*/

    public IActionResult OnGet()
    {
        LoadMasters();

        if (Id > 0)
        {
            var q = TryGet(() => S.SalesQuote.Get(Id));
            if (q is null)
            {
                FlashWarn ??= "見積が見つかりません。";
                return Redirect(Back);
            }
            Quote = q;
        }
        else if (CopyFrom is > 0)
        {
            var src = TryGet(() => S.SalesQuote.Get(CopyFrom.Value));
            if (src is null)
            {
                FlashWarn ??= "見積が見つかりません。";
                return Redirect(Back);
            }

            src.SalesQuotationId = 0;
            src.QuoteNo = "";
            src.Status = Codes.SqDraft;
            src.QuoteDate = DateTime.Today;
            src.ExpiryDate = DateTime.Today.AddDays(30);
            src.DecidedAt = null;
            src.DecidedByUserId = null;
            src.ResultReason = null;
            src.RowVer = null;
            foreach (var l in src.Lines) { l.SalesQuotationLineId = 0; l.SalesQuotationId = 0; }
            Quote = src;
        }
        else
        {
            Quote = S.SalesQuote.CreateNew(Me);
        }

        ReadOnly = Quote.SalesQuotationId != 0 && !Quote.IsEditable;
        FromModel(Quote);
        LoadLinked();
        RecalculateAll();

        if (Quote.SalesQuotationId != 0 && Confirm == "orders")
        {
            OrdersPreview = TryBuild(() => S.SalesQuote.BuildOrders(Quote.SalesQuotationId));
        }
        else if (Quote.SalesQuotationId != 0 && Confirm == "invoice")
        {
            InvoicePreview = TryBuild(() => S.SalesQuote.BuildInvoice(Quote.SalesQuotationId));
        }

        return Page();
    }

    private T? TryBuild<T>(Func<T> func) where T : class
    {
        try { return func(); }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return null;
        }
    }

    /// <summary>モデル → 画面の入力欄 (WinForms 版 LoadQuote)。</summary>
    private void FromModel(SalesQuotation q)
    {
        Id = q.SalesQuotationId;
        PartnerCode = Partners.Any(p => p.PartnerCode == q.PartnerCode) ? q.PartnerCode : null;
        DeptCode = Departments.Any(d => d.DeptCode == q.DeptCode) ? q.DeptCode : Me.DeptCode;
        Title = q.Title;
        QuoteDate = q.QuoteDate;
        ExpiryDate = q.ExpiryDate ?? q.QuoteDate.AddDays(30);
        DeliveryDate = q.DeliveryDate ?? q.QuoteDate.AddDays(14);
        DeliveryPlace = q.DeliveryPlace;
        PaymentTerms = q.PaymentTerms;
        Remarks = q.Remarks;

        var i = 0;
        Lines = q.Lines.Select(l => new LineInput
        {
            Key = "k" + i++,
            ProductCode = Products.Any(p => p.ProductCode == l.ProductCode) ? l.ProductCode : "",
            ItemName = l.ItemName,
            Spec = l.Spec,
            Quantity = l.Quantity.ToString("0.###"),
            UnitName = l.UnitName,
            UnitPrice = l.UnitPrice.ToString("0.##"),
            TaxCode = Taxes.Any(t => t.TaxCode == l.TaxCode) ? l.TaxCode : "",
            SupplierPartnerCode = Partners.Any(p => p.PartnerCode == l.SupplierPartnerCode) ? l.SupplierPartnerCode : "",
            CostUnitPrice = l.CostUnitPrice.ToString("0.##"),
            Remarks = l.Remarks,
        }).ToList();

        ModelState.Clear();
    }

    /// <summary>展開済みの発注・請求 (WinForms 版の「展開済み : …」)。</summary>
    private void LoadLinked()
    {
        LinkedText = "";
        if (Quote.SalesQuotationId == 0) return;

        try
        {
            var (orders, invoices) = S.SalesQuote.ListLinked(Quote.SalesQuotationId);
            var parts = new List<string>();
            if (orders.Count > 0) parts.Add("発注 " + string.Join(", ", orders.Select(o => o.No)));
            if (invoices.Count > 0) parts.Add("請求 " + string.Join(", ", invoices.Select(i => i.No)));
            LinkedText = parts.Count == 0 ? "" : "展開済み : " + string.Join("   ", parts);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
        }
    }

    /*================================================================
     * 明細の計算 (WinForms 版 RecalculateRow / UpdateTotals と同じ式)
     *==============================================================*/

    private static void RecalculateRow(LineInput row)
    {
        var qty = ParseDecimal(row.Quantity);
        var price = ParseDecimal(row.UnitPrice);
        var cost = ParseDecimal(row.CostUnitPrice);

        var amount = Math.Round(qty * price, 0, MidpointRounding.AwayFromZero);
        var costAmount = Math.Round(qty * cost, 0, MidpointRounding.AwayFromZero);

        // 画面では税込どうしの差で概算を出す。正確な粗利は保存時に税抜で計算し直す
        var profit = amount - costAmount;
        var rate = amount == 0m ? 0m : Math.Round(profit * 100m / amount, 1, MidpointRounding.AwayFromZero);

        row.Amount = amount;
        row.CostAmount = costAmount;
        row.Profit = profit;
        row.Rate = rate;
    }

    private void RecalculateAll()
    {
        foreach (var l in Lines) RecalculateRow(l);
    }

    public string TotalsText
    {
        get
        {
            var amount = Lines.Sum(l => l.Amount);
            var cost = Lines.Sum(l => l.CostAmount);
            return $"売価合計 {amount:N0} 円 (税込)   原価合計 {cost:N0} 円 (税込)";
        }
    }

    public (string Text, bool Negative) MarginText
    {
        get
        {
            var amount = Lines.Sum(l => l.Amount);
            var cost = Lines.Sum(l => l.CostAmount);
            var profit = amount - cost;
            var rate = amount == 0m ? 0m : Math.Round(profit * 100m / amount, 1, MidpointRounding.AwayFromZero);
            return ($"粗利 (税込ベースの概算) {profit:N0} 円   粗利率 {rate:0.#}%"
                + (Quote.SalesQuotationId == 0 ? "" : $"   ※ 保存済みの税抜粗利 {Quote.GrossProfit:N0} 円"),
                profit < 0);
        }
    }

    public string StatusCss => Quote.Status switch
    {
        Codes.SqAccepted => "text-accent",
        Codes.SqLost or Codes.SqCanceled => "text-sub",
        Codes.SqSubmitted => "text-warning",
        _ => "",
    };

    /*================================================================
     * POST : 入力の読み直し
     *==============================================================*/

    /// <summary>POST の入力と、保存済みの見積を読み直す。</summary>
    private bool Prepare(out IActionResult? result)
    {
        result = null;
        LoadMasters();

        if (Id > 0)
        {
            var q = TryGet(() => S.SalesQuote.Get(Id));
            if (q is null)
            {
                FlashWarn ??= "見積が見つかりません。";
                result = Redirect(Back);
                return false;
            }
            Quote = q;
        }
        else
        {
            Quote = S.SalesQuote.CreateNew(Me);
        }

        ReadOnly = Quote.SalesQuotationId != 0 && !Quote.IsEditable;
        if (ReadOnly)
        {
            /* 編集できない見積は保存済みの内容を出す (入力は受け付けない) */
            FromModel(Quote);
        }
        else
        {
            var i = 0;
            foreach (var l in Lines) l.Key ??= "p" + i++;
            ModelState.Clear();
        }

        LoadLinked();
        RecalculateAll();
        return true;
    }

    /// <summary>[再計算]</summary>
    public IActionResult OnPostRecalc()
    {
        if (!Prepare(out var r)) return r!;
        return Page();
    }

    /// <summary>商品を選んだ行に、売価・原価・仕入先・税区分を商品マスタから入れる (WinForms 版 ApplyProduct)。</summary>
    public IActionResult OnPostApplyProduct()
    {
        if (!Prepare(out var r)) return r!;

        var row = Lines.FirstOrDefault(l => l.Key == ApplyKey);
        if (row is null || string.IsNullOrWhiteSpace(row.ProductCode) || ReadOnly) return Page();

        var dept = !string.IsNullOrEmpty(DeptCode) ? DeptCode : Me.DeptCode;

        try
        {
            var qty = ParseDecimal(row.Quantity);
            var line = S.SalesQuote.BuildLine(row.ProductCode, qty <= 0 ? 1m : qty, dept);

            row.ItemName = line.ItemName;
            row.Spec = line.Spec ?? "";
            row.Quantity = line.Quantity.ToString("0.###");
            row.UnitName = line.UnitName ?? "";
            row.UnitPrice = line.UnitPrice.ToString("0.##");
            row.CostUnitPrice = line.CostUnitPrice.ToString("0.##");

            if (Taxes.FirstOrDefault(t => t.TaxCode == line.TaxCode) is { } tax) row.TaxCode = tax.TaxCode;

            var supplier = Partners.FirstOrDefault(p => p.PartnerCode == line.SupplierPartnerCode);
            row.SupplierPartnerCode = supplier?.PartnerCode ?? "";
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
        }

        RecalculateRow(row);
        return Page();
    }

    /*================================================================
     * 保存と状態変更
     *==============================================================*/

    /// <summary>入力を見積に写す (WinForms 版 CollectInto)。入力の不備は文言を返す。</summary>
    private string? CollectInto(SalesQuotation q)
    {
        var partner = Partners.FirstOrDefault(p => p.PartnerCode == PartnerCode);
        if (partner is null) return "得意先を選択してください。";

        q.PartnerCode = partner.PartnerCode;
        q.PartnerName = partner.PartnerName;
        q.DeptCode = Departments.FirstOrDefault(d => d.DeptCode == DeptCode)?.DeptCode ?? Me.DeptCode;
        q.Title = (Title ?? "").Trim();
        q.QuoteDate = QuoteDate.Date;
        q.ExpiryDate = ExpiryDate.Date;
        q.DeliveryDate = DeliveryDate.Date;
        q.DeliveryPlace = Blank(DeliveryPlace);
        q.PaymentTerms = Blank(PaymentTerms);
        q.Remarks = Blank(Remarks);

        q.Lines.Clear();
        var no = 1;

        foreach (var r in Lines)
        {
            var item = r.ItemName?.Trim();
            if (string.IsNullOrWhiteSpace(item)) continue;

            var taxCode = Taxes.FirstOrDefault(t => t.TaxCode == r.TaxCode)?.TaxCode;
            if (taxCode is null) return $"明細 {no} の税区分を選択してください。";

            var productCode = string.IsNullOrWhiteSpace(r.ProductCode) ? null : r.ProductCode;
            q.Lines.Add(new SalesQuotationLine
            {
                LineNo = no++,
                ProductCode = productCode,
                ItemName = item,
                Spec = Blank(r.Spec),
                Quantity = ParseDecimal(r.Quantity) is var qty && qty > 0 ? qty : 1m,
                UnitName = Blank(r.UnitName),
                UnitPrice = ParseDecimal(r.UnitPrice),
                TaxCode = taxCode,
                SupplierPartnerCode = string.IsNullOrWhiteSpace(r.SupplierPartnerCode) ? null : r.SupplierPartnerCode,
                CostUnitPrice = ParseDecimal(r.CostUnitPrice),
                AccountCode = ResolveAccount(productCode),
                DeptCode = q.DeptCode,
                Remarks = Blank(r.Remarks),
            });
        }

        return null;
    }

    private string ResolveAccount(string? productCode)
    {
        if (productCode is not null && Products.FirstOrDefault(p => p.ProductCode == productCode) is { } p)
            return p.SalesAccountCode;
        return S.Master.GetConfig(Codes.CfgAccSales, "4120");
    }

    public IActionResult OnPostSave()
    {
        if (!Prepare(out var r)) return r!;
        if (ReadOnly)
        {
            ViewData["Error"] = $"ステータスが「{Quote.StatusName}」の見積は編集できません。";
            return Page();
        }

        try
        {
            var error = CollectInto(Quote);
            if (error is not null)
            {
                ViewData["Warn"] = error;
                return Page();
            }

            var issues = S.SalesQuote.Validate(Quote);
            if (issues.Any(i => i.IsError))
            {
                ViewData["Warn"] = string.Join("\n",
                    issues.Where(i => i.IsError).Select(i => $"[{i.Target}] {i.Message}"));
                return Page();
            }

            var warnings = issues.Where(i => !i.IsError).ToList();
            if (warnings.Count > 0 && !WarningsConfirmed)
            {
                PendingWarnings = warnings;
                return Page();
            }

            S.SalesQuote.Save(Me, Quote);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        return Redirect(Back);
    }

    /// <summary>状態を変えて一覧に戻る (WinForms 版 ChangeStatus)。</summary>
    private IActionResult ChangeStatus(Action action, string message)
    {
        if (Id == 0)
        {
            FlashWarn = "先に見積を保存してください。";
            return Redirect(Back);
        }

        if (TryRun(action))
        {
            FlashInfo = message;
            return Redirect(Back);
        }
        return Redirect(SelfUrl);
    }

    public IActionResult OnPostSubmit() =>
        ChangeStatus(() => S.SalesQuote.Submit(Me, Id), "提出済にしました。");

    /// <summary>受注 (メモは任意。有効期限切れの場合は理由が必要)。</summary>
    public IActionResult OnPostAccept(string? comment) =>
        ChangeStatus(() => S.SalesQuote.Accept(Me, Id, (comment ?? "").Trim()), "受注にしました。発注・請求へ展開できます。");

    /// <summary>失注 (理由必須)。</summary>
    public IActionResult OnPostLose(string? comment)
    {
        if (string.IsNullOrWhiteSpace(comment)) return Redirect(SelfUrl);
        return ChangeStatus(() => S.SalesQuote.Lose(Me, Id, comment.Trim()), "失注にしました。");
    }

    public IActionResult OnPostResetDecision() =>
        ChangeStatus(() => S.SalesQuote.ResetDecision(Me, Id), "提出済に戻しました。");

    /*================================================================
     * 発注・請求への展開
     *==============================================================*/

    /// <summary>仕入先ごとの発注 (未発注) を作成する (WinForms 版 CreateOrders)。</summary>
    public IActionResult OnPostCreateOrders()
    {
        if (Id == 0)
        {
            FlashWarn = "先に見積を保存してください。";
            return Redirect(Back);
        }

        var created = new List<string>();
        var ok = TryRun(() =>
        {
            var orders = S.SalesQuote.BuildOrders(Id);
            foreach (var o in orders)
            {
                S.Order.Save(Me, o);
                created.Add(o.OrderNo);
            }
        });

        if (ok) FlashInfo = "発注を作成しました。\n" + string.Join("\n", created);
        else if (created.Count > 0) FlashWarn = "作成済みの発注 : " + string.Join(", ", created);
        return Redirect(SelfUrl);
    }

    /// <summary>この見積から請求書 (未発行) を作成する (WinForms 版 CreateInvoice)。</summary>
    public IActionResult OnPostCreateInvoice()
    {
        if (Id == 0)
        {
            FlashWarn = "先に見積を保存してください。";
            return Redirect(Back);
        }

        TryRun(() =>
        {
            var inv =S.SalesQuote.BuildInvoice(Id);
            var id = S.Invoice.Save(Me, inv);
            var saved = S.Invoice.Get(id);
            FlashInfo = $"請求書 {saved?.InvoiceNo} を作成しました。\n請求業務の画面で内容を確認して発行してください。";
        });
        return Redirect(SelfUrl);
    }

    /*================================================================
     * 補助
     *==============================================================*/

    public static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}
