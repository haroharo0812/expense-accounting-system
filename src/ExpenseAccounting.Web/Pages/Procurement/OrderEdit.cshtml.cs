using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Procurement;

/// <summary>
/// 発注の入力 (WinForms 版 PurchaseOrderEditForm)。明細ごとに検収時の計上科目を指定する。
///
/// 一覧の「発注を作成」からの新規、見積一覧の「発注を作成」(採用した見積の内容を引き写す。?fromQuotation=)、
/// 既存の発注の編集の 3 通りで開く。
/// 明細の金額 (数量 × 単価) は画面で即時に出し、税抜・消費税・合計は [再計算] で
/// サーバーの PurchaseOrderService.Recalculate を通して出す。保存のときも必ず同じ計算と入力チェックを通す。
/// </summary>
[Feature(Codes.Features.ProcOrder, Codes.Features.ProcQuotation)]
public sealed class OrderEditModel : KikanPageModel
{
    public sealed class LineInput
    {
        public int LineId { get; set; }
        public string? ItemName { get; set; }
        public string? Spec { get; set; }
        public string? Qty { get; set; }
        public string? UnitName { get; set; }
        public string? Price { get; set; }
        public string? AccountCode { get; set; }
        public string? TaxCode { get; set; }
        public string? Note { get; set; }

        /// <summary>計算結果 (表示用)。</summary>
        public decimal Amount { get; set; }
    }

    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    /// <summary>採用した見積から作るとき、その見積 (WinForms 版 QuotationListView.CreateOrder)。</summary>
    [BindProperty(SupportsGet = true)] public int? FromQuotation { get; set; }

    [BindProperty] public string? PartnerCode { get; set; }
    [BindProperty] public string? DeptCode { get; set; }
    [BindProperty] public string? Title { get; set; }
    [BindProperty] public DateTime OrderDate { get; set; } = DateTime.Today;
    [BindProperty] public bool HasDelivery { get; set; }
    [BindProperty] public DateTime DeliveryDate { get; set; } = DateTime.Today.AddDays(14);
    [BindProperty] public string? DeliveryPlace { get; set; }
    [BindProperty] public string? PaymentTerms { get; set; }
    [BindProperty] public int? RequestId { get; set; }
    [BindProperty] public string? Remarks { get; set; }
    [BindProperty] public int? QuotationId { get; set; }
    [BindProperty] public string? QuotationNo { get; set; }
    [BindProperty] public string? RowVer { get; set; }
    [BindProperty] public List<LineInput> Lines { get; set; } = new();
    [BindProperty] public List<IFormFile> EvidenceFiles { get; set; } = new();
    [BindProperty] public bool WarningsConfirmed { get; set; }

    public PurchaseOrder O { get; private set; } = new();
    public List<Partner> Partners { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public List<TaxClass> Taxes { get; private set; } = new();
    public List<Account> Accounts { get; private set; } = new();
    public List<GeneralRequest> Requests { get; private set; } = new();
    public string TotalsText { get; private set; } = "";
    public List<ValidationIssue>? PendingWarnings { get; private set; }

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Procurement/Orders" : ReturnUrl;

    public string PageTitle => Id == 0 ? "発注の作成" : $"発注の編集 - {O.OrderNo}";

    public string DefaultTax => Taxes.FirstOrDefault(t => t.TaxCode == "T10")?.TaxCode ?? Taxes.FirstOrDefault()?.TaxCode ?? "";

    /// <summary>明細を追加したときの計上科目 (費用科目の先頭。画面では直前の行の科目を引き継ぐ)。</summary>
    public string DefaultAccount => Accounts.FirstOrDefault(a => a.AccountType == Codes.TypeExpense)?.AccountCode
        ?? Accounts.FirstOrDefault()?.AccountCode ?? "";

    private void LoadMasters()
    {
        Partners = S.Master.ListPartners();
        Departments = S.Master.ListDepartments();
        Taxes = S.Master.ListTaxClasses();
        Accounts = S.Master.ListAccounts().Where(a => !a.IsControl).ToList();

        // 承認済みを先頭に並べる。未承認でも紐づけ自体は許し、発注確定の時点で承認済みかを判定する
        Requests = S.General.Search(new GeneralRequestFilter
            {
                From = DateTime.Today.AddYears(-1),
                To = DateTime.Today.AddYears(1),
            })
            .OrderByDescending(r => r.Status == Codes.ReqApproved)
            .ThenByDescending(r => r.RequestDate)
            .ToList();
    }

    public IActionResult OnGet()
    {
        LoadMasters();

        if (Id > 0)
        {
            var o = S.Order.Get(Id);
            if (o is null)
            {
                FlashWarn = "対象の発注を選択してください。";
                return Redirect(Back);
            }
            if (!o.IsEditable)
            {
                FlashWarn = $"ステータスが「{o.StatusName}」の発注は編集できません。"
                    + (o.Status == Codes.PoOrdered ? "\n内容を直すには、先に「発注を戻す」を実行してください。" : "");
                return Redirect(Back);
            }
            O = o;
        }
        else if (FromQuotation is { } qid)
        {
            var q = S.Quotation.Get(qid, withLines: false);
            if (q is null)
            {
                FlashWarn = "対象の見積を選択してください。";
                return Redirect(Back);
            }
            if (!q.IsAdopted)
            {
                FlashWarn = "採用した見積からのみ発注を作成できます。先に「採用」を実行してください。";
                return Redirect(Back);
            }

            var order = TryGet(() => S.Order.CreateFromQuotation(Me, qid, DefaultExpenseAccount()));
            if (order is null) return Redirect(Back);
            O = order;
        }
        else
        {
            O = new PurchaseOrder
            {
                DeptCode = Me.DeptCode,
                DeptName = Me.DeptName,
                OrderDate = DateTime.Today,
                Status = Codes.PoDraft,
            };
        }

        FromModel(O);
        Recalculate(Collect(out _), showErrors: false);
        return Page();
    }

    /// <summary>発注明細の計上科目の初期値 (消耗品費があればそれ、なければ最初の費用科目)。WinForms 版 QuotationListView と同じ。</summary>
    private string DefaultExpenseAccount()
    {
        var accounts = S.Master.ListAccounts();
        var candidate = accounts.FirstOrDefault(a => a.AccountCode == "6250")
            ?? accounts.FirstOrDefault(a => a.AccountType == Codes.TypeExpense && !a.IsControl);
        return candidate?.AccountCode ?? "";
    }

    public IActionResult OnPostRecalc()
    {
        if (!Prepare(out var result)) return result!;
        Recalculate(Collect(out _), showErrors: true);
        return Page();
    }

    public IActionResult OnPostSave()
    {
        if (!Prepare(out var result)) return result!;
        var o = Collect(out _);

        try
        {
            S.Order.Recalculate(o);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            Recalculate(o, showErrors: false);
            return Page();
        }
        Recalculate(o, showErrors: false);

        var issues = S.Order.Validate(o);
        var errors = issues.Where(i => i.IsError).ToList();
        if (errors.Count > 0)
        {
            ViewData["Error"] = "入力を確認してください\n\n" + string.Join("\n", errors.Select(e => $"[{e.Target}] {e.Message}"));
            return Page();
        }

        var warnings = issues.Where(i => !i.IsError).ToList();
        if (warnings.Count > 0 && !WarningsConfirmed)
        {
            PendingWarnings = warnings;
            return Page();
        }

        var notes = new List<string>();
        if (o.RequestId is null && o.Amount >= S.Order.RequestRequiredAmount)
        {
            notes.Add($"{S.Order.RequestRequiredAmount:N0} 円以上の発注は、承認済みの申請に紐づけないと発注確定できません。\n"
                + "下書きとしては保存できます。");
        }

        try
        {
            var id = S.Order.Save(Me, o);
            var failures = RegisterEvidence(id);
            if (failures.Count > 0)
                notes.Add("一部の証憑を登録できませんでした。\n\n" + string.Join("\n", failures));
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        if (notes.Count > 0) FlashWarn = string.Join("\n\n", notes);

        /* 見積から作った発注は、保存したら発注管理の画面へ進む (WinForms 版 RequestNavigate) */
        if (Id == 0 && FromQuotation is not null)
        {
            FlashInfo = "発注を作成しました。発注管理の画面で確定・検収を行います。";
            return Redirect(FeatureRoutes.PathOf(Codes.Features.ProcOrder) ?? "/Procurement/Orders");
        }
        return Redirect(Back);
    }

    /*================================================================
     * 入力 → モデル
     *==============================================================*/

    private bool Prepare(out IActionResult? result)
    {
        result = null;
        LoadMasters();

        if (Id > 0)
        {
            var o = S.Order.Get(Id);
            if (o is null)
            {
                FlashWarn = "対象の発注を選択してください。";
                result = Redirect(Back);
                return false;
            }
            O = o;
        }
        else
        {
            O = new PurchaseOrder
            {
                Status = Codes.PoDraft,
                QuotationId = QuotationId is > 0 ? QuotationId : null,
                QuotationNo = QuotationId is > 0 ? QuotationNo : null,
            };
        }
        return true;
    }

    /// <summary>画面の入力内容をモデルに写す (WinForms 版 Collect)。</summary>
    private PurchaseOrder Collect(out List<int> used)
    {
        var deptCode = Departments.FirstOrDefault(d => d.DeptCode == DeptCode)?.DeptCode ?? Me.DeptCode;
        var partner = Partners.FirstOrDefault(p => p.PartnerCode == PartnerCode);

        var o = new PurchaseOrder
        {
            PurchaseOrderId = O.PurchaseOrderId,
            OrderNo = O.OrderNo,
            Status = O.Status,
            CreatedByUserId = O.CreatedByUserId,
            RowVer = Id > 0 ? DecodeRowVer(RowVer) ?? O.RowVer : null,
            QuotationId = O.QuotationId,
            QuotationNo = O.QuotationNo,
            PartnerCode = partner?.PartnerCode ?? "",
            PartnerName = partner?.PartnerName,
            DeptCode = deptCode,
            Title = Title?.Trim() ?? "",
            OrderDate = OrderDate.Date,
            DeliveryDate = HasDelivery ? DeliveryDate.Date : null,
            DeliveryPlace = Blank(DeliveryPlace),
            PaymentTerms = Blank(PaymentTerms),
            Remarks = Blank(Remarks),
            RequestId = RequestId is > 0 ? RequestId : null,
        };

        used = new List<int>();
        for (var i = 0; i < Lines.Count; i++)
        {
            var row = Lines[i];
            var name = row.ItemName?.Trim() ?? "";
            var price = QuotationEditModel.ParseDecimal(row.Price);
            var qty = QuotationEditModel.ParseDecimal(row.Qty);

            if (string.IsNullOrEmpty(name) && price == 0m) continue;

            o.Lines.Add(new PurchaseOrderLine
            {
                OrderLineId = row.LineId,
                ItemName = name,
                Spec = Blank(row.Spec),
                Quantity = qty <= 0 ? 1m : qty,
                UnitName = Blank(row.UnitName),
                UnitPrice = price,
                AccountCode = row.AccountCode ?? "",
                DeptCode = deptCode,
                TaxCode = row.TaxCode ?? "",
                Remarks = Blank(row.Note),
            });
            used.Add(i);
        }

        return o;
    }

    private void Recalculate(PurchaseOrder o, bool showErrors)
    {
        Collect(out var used);
        try
        {
            S.Order.Recalculate(o);
        }
        catch (BusinessException ex)
        {
            if (showErrors) ViewData["Error"] = ex.Message;
            return;
        }

        foreach (var l in Lines) l.Amount = 0m;
        for (var i = 0; i < used.Count && i < o.Lines.Count; i++)
            Lines[used[i]].Amount = o.Lines[i].Amount;

        var text = $"税込合計 {o.Amount:N0} 円   (税抜 {o.NetAmount:N0} 円 / 消費税 {o.TaxAmount:N0} 円)";
        if (o.NonDeductibleTax > 0)
            text += $"   ※ 控除対象外 {o.NonDeductibleTax:N0} 円は費用算入";
        TotalsText = text;
    }

    private void FromModel(PurchaseOrder o)
    {
        Id = o.PurchaseOrderId;
        PartnerCode = o.PartnerCode;
        var deptCode = string.IsNullOrEmpty(o.DeptCode) ? Me.DeptCode : o.DeptCode;
        DeptCode = Departments.FirstOrDefault(d => d.DeptCode == deptCode)?.DeptCode ?? Departments.FirstOrDefault()?.DeptCode;
        Title = o.Title;
        OrderDate = o.OrderDate == default ? DateTime.Today : o.OrderDate;
        HasDelivery = o.DeliveryDate is not null;
        DeliveryDate = o.DeliveryDate ?? DateTime.Today.AddDays(14);
        DeliveryPlace = o.DeliveryPlace;
        PaymentTerms = o.PaymentTerms;
        Remarks = o.Remarks;
        RequestId = o.RequestId;
        QuotationId = o.QuotationId;
        QuotationNo = o.QuotationNo;
        RowVer = o.RowVer is null ? null : Convert.ToBase64String(o.RowVer);

        Lines = new List<LineInput>();
        foreach (var l in o.Lines)
        {
            Lines.Add(new LineInput
            {
                LineId = l.OrderLineId,
                ItemName = l.ItemName,
                Spec = l.Spec,
                Qty = l.Quantity == Math.Floor(l.Quantity) ? l.Quantity.ToString("0") : l.Quantity.ToString("0.##"),
                UnitName = l.UnitName,
                Price = l.UnitPrice.ToString("#,##0"),
                AccountCode = string.IsNullOrEmpty(l.AccountCode) ? (Lines.LastOrDefault()?.AccountCode ?? DefaultAccount) : l.AccountCode,
                TaxCode = l.TaxCode,
                Note = l.Remarks,
                Amount = l.Amount,
            });
        }
        if (Lines.Count == 0) Lines.Add(NewLine());

        ModelState.Clear();
    }

    public LineInput NewLine() => new() { Qty = "1", Price = "0", TaxCode = DefaultTax, AccountCode = DefaultAccount };

    private List<string> RegisterEvidence(int id)
    {
        var failures = new List<string>();
        foreach (var f in EvidenceFiles.Where(f => f.Length > 0))
        {
            try
            {
                EvidenceUpload.Register(S, Me, EvidenceSource.PurchaseOrder, id, f, null);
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

    /// <summary>発注先の支払条件・インボイス登録の注意 (WinForms 版 UpdateNote)。</summary>
    public static (string Text, bool Warn) PartnerNote(Partner? partner)
    {
        if (partner is null) return ("", false);

        var terms = partner.HasPaymentTerms
            ? $"支払条件 {partner.PaymentTermsText} → 検収日基準の支払期日は自動で計算されます。"
            : "支払条件が未設定のため、支払期日は翌月末になります。";

        return partner.HasInvoiceReg
            ? (terms, false)
            : ($"※ {partner.PartnerName} は適格請求書発行事業者ではありません。控除できない消費税は費用に算入されます。   {terms}", true);
    }

    private static string? Blank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static byte[]? DecodeRowVer(string? s)
    {
        if (string.IsNullOrEmpty(s)) return null;
        try { return Convert.FromBase64String(s); } catch { return null; }
    }
}

/// <summary>発注明細 1 行ぶんの入力欄 (_OrderLine) に渡すもの。</summary>
public sealed record OrderLineRow(OrderEditModel Page, string Key, OrderEditModel.LineInput Line);
