using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Expense;

/// <summary>
/// 経費申請の作成・編集 (WinForms 版 ExpenseEditForm + ExpenseLineForm)。
///
/// WinForms 版は明細を 1 行ずつダイアログで入れたが、Web 版は明細を表の中で直接入力する。
/// 消費税・費用計上額・入力チェックは、[再計算・入力チェック] を押すとサーバーで
/// WinForms 版と同じサービス (TaxCalculator.Apply → ExpenseService.Recalculate / Validate) を通して出す。
/// 保存・申請のときも必ず同じ計算を通すので、画面の数字が古いまま保存されることはない。
/// </summary>
[Feature(Codes.Features.ExpenseList, Codes.Features.ExpenseNew)]
public sealed class EditModel : KikanPageModel
{
    public sealed class LineInput
    {
        public int LineId { get; set; }
        public DateTime? ExpenseDate { get; set; }
        public string? CategoryCode { get; set; }
        public string? DeptCode { get; set; }
        public string? PartnerCode { get; set; }
        public string? Description { get; set; }
        public string? Attendees { get; set; }
        public decimal Amount { get; set; }
        public string? TaxCode { get; set; }
        public bool HasReceipt { get; set; }
        public bool HasInvoiceReg { get; set; }
        public string? InvoiceRegNo { get; set; }
        public string? ReceiptFileName { get; set; }
        public IFormFile? ReceiptUpload { get; set; }

        /* 計算結果 (表示用。保存時はサーバーで計算し直す) */
        public decimal TaxAmount { get; set; }
        public decimal NetAmount { get; set; }
        public decimal NonDeductibleTax { get; set; }
    }

    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public DateTime RequestDate { get; set; } = DateTime.Today;
    [BindProperty] public string? Title { get; set; }
    [BindProperty] public string? DeptCode { get; set; }
    [BindProperty] public string PaymentMethod { get; set; } = Codes.PayReimburse;
    [BindProperty] public decimal AdvanceAmount { get; set; }
    [BindProperty] public string? CardPartnerCode { get; set; }
    [BindProperty] public string? Remarks { get; set; }
    [BindProperty] public List<LineInput> Lines { get; set; } = new();
    [BindProperty] public List<IFormFile> EvidenceFiles { get; set; } = new();
    [BindProperty] public bool WarningsConfirmed { get; set; }

    public ExpenseRequest Req { get; private set; } = new();
    public List<ValidationIssue> Issues { get; private set; } = new();
    public bool IssuesChecked { get; private set; }
    public List<ValidationIssue>? PendingWarnings { get; private set; }

    public List<ExpenseCategory> Categories { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public List<Partner> Partners { get; private set; } = new();
    public List<TaxClass> Taxes { get; private set; } = new();

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Expense" : ReturnUrl;

    public bool ReadOnly => Req.RequestId != 0 && !Req.IsEditable;

    private void LoadMasters()
    {
        Categories = S.Master.ListCategories();
        Departments = S.Master.ListDepartments();
        Partners = S.Master.ListPartners();
        Taxes = S.Master.ListTaxClasses();
    }

    public IActionResult OnGet(int? copyFrom)
    {
        LoadMasters();
        var user = Me;

        if (Id > 0)
        {
            var r = S.Expense.Get(Id);
            if (r is null)
            {
                FlashError = "対象の申請が見つかりません。";
                return Redirect(Back);
            }
            if (!r.IsEditable)
            {
                FlashError = $"ステータスが「{r.StatusName}」の申請は編集できません。";
                return Redirect(Back);
            }
            if (r.ApplicantUserId != user.UserId && !user.IsAdmin)
            {
                FlashError = "他の利用者の申請は編集できません。";
                return Redirect(Back);
            }
            Req = r;
        }
        else if (copyFrom is > 0 && S.Expense.Get(copyFrom.Value) is { } src)
        {
            Req = new ExpenseRequest
            {
                ApplicantUserId = user.UserId,
                ApplicantName = user.UserName,
                DeptCode = user.DeptCode,
                DeptName = user.DeptName,
                RequestDate = DateTime.Today,
                Title = src.Title + " (複製)",
                PaymentMethod = src.PaymentMethod,
                PartnerCode = src.PartnerCode,
                Remarks = src.Remarks,
                Lines = src.Lines.Select(l =>
                {
                    var c = l.Clone();
                    c.LineId = 0;
                    c.RequestId = 0;
                    c.ReceiptFileName = null;
                    c.HasReceipt = false;
                    return c;
                }).ToList(),
            };
        }
        else
        {
            Req = new ExpenseRequest
            {
                ApplicantUserId = user.UserId,
                ApplicantName = user.UserName,
                DeptCode = user.DeptCode,
                DeptName = user.DeptName,
                RequestDate = DateTime.Today,
                Status = Codes.ReqDraft,
            };
        }

        FromModel(Req);
        Recompute(showIssues: false);
        return Page();
    }

    /// <summary>再計算と入力チェック (保存しない)。</summary>
    public IActionResult OnPostCheck()
    {
        if (!Prepare(out var result)) return result!;
        Recompute(showIssues: true);

        var errors = Issues.Count(i => i.IsError);
        var warns = Issues.Count - errors;
        if (errors == 0 && warns == 0) ViewData["Info"] = "入力内容に問題はありません。";
        else if (errors == 0) ViewData["Info"] = $"警告が {warns} 件あります。内容を確認のうえ申請してください。";
        else ViewData["Error"] = $"エラーが {errors} 件あります。修正しないと申請できません。";
        return Page();
    }

    public IActionResult OnPostSave() => Save(submit: false);

    public IActionResult OnPostSubmit() => Save(submit: true);

    private IActionResult Save(bool submit)
    {
        if (!Prepare(out var result)) return result!;
        Recompute(showIssues: true);

        if (string.IsNullOrWhiteSpace(Req.Title))
        {
            ViewData["Error"] = "件名を入力してください。";
            return Page();
        }

        /* 下書きは件名だけあれば保存できる (WinForms 版と同じ)。止めるのは、明細として保存できない入力
           (費目・部門・税区分が未選択など、WinForms 版では明細ダイアログが受け付けなかったもの) だけ。
           「明細を1件以上」などサービスの入力チェックは申請のときに見る。 */
        var lineErrors = _lineIssues.Where(i => i.IsError).ToList();
        if (!submit && lineErrors.Count > 0)
        {
            ViewData["Error"] = "明細を修正してください。\n\n" + string.Join("\n", lineErrors.Select(e => $"・{e.Target} : {e.Message}"));
            return Page();
        }

        if (submit)
        {
            var errors = Issues.Where(i => i.IsError).ToList();
            if (errors.Count > 0)
            {
                ViewData["Error"] = "次の内容を修正してください。\n\n" +
                    string.Join("\n", errors.Select(e => $"・{e.Target} : {e.Message}"));
                return Page();
            }

            /* 警告は、内容を見せて確かめてから申請する (WinForms 版の確認ダイアログと同じ) */
            var warns = Issues.Where(i => !i.IsError).ToList();
            if (warns.Count > 0 && !WarningsConfirmed)
            {
                PendingWarnings = warns;
                return Page();
            }
        }

        try
        {
            var id = S.Expense.Save(Me, Req);
            var failures = RegisterEvidence(id);
            if (submit) S.Expense.Submit(Me, id);

            var saved = S.Expense.Get(id);
            FlashInfo = submit
                ? $"申請しました。\n申請番号 : {saved?.RequestNo}"
                : $"下書きを保存しました。\n申請番号 : {saved?.RequestNo}";
            if (failures.Count > 0)
                FlashWarn = "一部の証憑を登録できませんでした。\n\n" + string.Join("\n", failures);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            // C# 版の不具合を修正: 下書きの保存は済んで申請 (Submit) だけ失敗したとき、画面の Id が 0 のままだったため、
            // 直してもう一度押すと同じ内容の下書きがもう 1 件できていた。保存できた申請の番号と RowVer を画面に戻す。
            if (Req.RequestId != 0) FromModel(Req);
            return Page();
        }

        return Redirect(Back);
    }

    /*================================================================
     * 入力 → モデル
     *==============================================================*/

    /// <summary>POST の内容から申請を組み立てる。編集権限もここで確かめる。</summary>
    private bool Prepare(out IActionResult? result)
    {
        result = null;
        LoadMasters();
        var user = Me;

        if (Id > 0)
        {
            var current = S.Expense.Get(Id);
            if (current is null)
            {
                FlashError = "対象の申請が見つかりません。";
                result = Redirect(Back);
                return false;
            }
            if (!current.IsEditable || (current.ApplicantUserId != user.UserId && !user.IsAdmin))
            {
                FlashError = $"この申請は編集できません (状態 : {current.StatusName})。";
                result = Redirect(Back);
                return false;
            }
            Req = current;
        }
        else
        {
            Req = new ExpenseRequest
            {
                ApplicantUserId = user.UserId,
                ApplicantName = user.UserName,
                Status = Codes.ReqDraft,
            };
        }

        Req.RequestDate = RequestDate.Date;
        Req.Title = Title?.Trim() ?? "";
        Req.DeptCode = string.IsNullOrEmpty(DeptCode) ? user.DeptCode : DeptCode;
        Req.DeptName = Departments.FirstOrDefault(d => d.DeptCode == Req.DeptCode)?.DeptName;
        Req.PaymentMethod = PaymentMethod is Codes.PayAdvance or Codes.PayCard ? PaymentMethod : Codes.PayReimburse;
        Req.AdvanceAmount = Req.PaymentMethod == Codes.PayAdvance ? AdvanceAmount : 0m;
        Req.PartnerCode = Req.PaymentMethod == Codes.PayCard && !string.IsNullOrEmpty(CardPartnerCode) ? CardPartnerCode : null;
        Req.Remarks = string.IsNullOrWhiteSpace(Remarks) ? null : Remarks.Trim();

        var transitions = S.Master.ListInvoiceTransitions();
        var rounding = TaxCalculator.ParseRounding(S.Master.GetConfig(Codes.CfgTaxRounding, "FLOOR"));

        _lineIssues.Clear();
        Req.Lines = new List<ExpenseLine>();
        var no = 1;
        foreach (var input in Lines)
        {
            var line = new ExpenseLine
            {
                LineId = input.LineId,
                RequestId = Req.RequestId,
                LineNo = no,
                ExpenseDate = (input.ExpenseDate ?? DateTime.Today).Date,
                Description = input.Description?.Trim() ?? "",
                Attendees = string.IsNullOrWhiteSpace(input.Attendees) ? null : input.Attendees.Trim(),
                Amount = input.Amount,
                HasReceipt = input.HasReceipt,
                HasInvoiceReg = input.HasInvoiceReg,
                InvoiceRegNo = input.HasInvoiceReg && !string.IsNullOrWhiteSpace(input.InvoiceRegNo) ? input.InvoiceRegNo.Trim() : null,
                ReceiptFileName = string.IsNullOrWhiteSpace(input.ReceiptFileName) ? null : input.ReceiptFileName,
            };

            /* 領収書ファイル : WinForms 版と同じく領収書フォルダへ「日時_元の名前」で置く */
            if (input.ReceiptUpload is { Length: > 0 } file)
            {
                try
                {
                    Directory.CreateDirectory(S.Settings.ReceiptFolder);
                    var name = $"{DateTime.Now:yyyyMMddHHmmssfff}_{Path.GetFileName(file.FileName)}";
                    using var fs = System.IO.File.Create(Path.Combine(S.Settings.ReceiptFolder, name));
                    file.CopyTo(fs);
                    line.ReceiptFileName = name;
                    line.HasReceipt = true;
                }
                catch (Exception ex)
                {
                    _lineIssues.Add(new ValidationIssue(true, $"明細{no}", "領収書ファイルを保存できません : " + ex.Message));
                }
            }

            var cat = Categories.FirstOrDefault(c => c.CategoryCode == input.CategoryCode);
            var dept = Departments.FirstOrDefault(d => d.DeptCode == input.DeptCode);
            var partner = Partners.FirstOrDefault(p => p.PartnerCode == input.PartnerCode);
            var tax = Taxes.FirstOrDefault(t => t.TaxCode == input.TaxCode);

            if (cat is null) _lineIssues.Add(new ValidationIssue(true, $"明細{no}", "費目を選択してください。"));
            if (dept is null) _lineIssues.Add(new ValidationIssue(true, $"明細{no}", "部門を選択してください。"));
            if (tax is null) _lineIssues.Add(new ValidationIssue(true, $"明細{no}", "税区分を選択してください。"));
            if (string.IsNullOrWhiteSpace(line.Description)) _lineIssues.Add(new ValidationIssue(true, $"明細{no}", "摘要を入力してください。"));
            if (line.Amount <= 0) _lineIssues.Add(new ValidationIssue(true, $"明細{no}", "金額を入力してください。"));

            line.CategoryCode = cat?.CategoryCode ?? input.CategoryCode ?? "";
            line.CategoryName = cat?.CategoryName;
            line.AccountCode = cat?.AccountCode ?? "";
            line.AccountName = cat?.AccountName;
            line.DeptCode = dept?.DeptCode ?? input.DeptCode ?? "";
            line.DeptName = dept?.DeptName;
            line.PartnerCode = partner?.PartnerCode;
            line.PartnerName = partner?.PartnerName;
            line.TaxCode = tax?.TaxCode ?? input.TaxCode ?? "";
            line.TaxName = tax?.TaxName;

            if (tax is not null)
            {
                var rate = TaxCalculator.FindTransitionRate(transitions, line.ExpenseDate);
                TaxCalculator.Apply(line, tax, line.HasInvoiceReg, rate, rounding);
            }

            Req.Lines.Add(line);
            no++;
        }

        return true;
    }

    private readonly List<ValidationIssue> _lineIssues = new();

    /// <summary>合計の再計算と入力チェック。</summary>
    private void Recompute(bool showIssues)
    {
        try
        {
            S.Expense.Recalculate(Req);
            Issues = _lineIssues.Concat(S.Expense.Validate(Req)).ToList();
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            Issues = _lineIssues.ToList();
        }
        IssuesChecked = showIssues || Req.RequestId != 0 || Req.Lines.Count > 0;
        FromModel(Req);
    }

    /// <summary>モデル → 画面の入力欄。</summary>
    private void FromModel(ExpenseRequest r)
    {
        Id = r.RequestId;
        RequestDate = r.RequestDate == default ? DateTime.Today : r.RequestDate;
        Title = r.Title;
        DeptCode = string.IsNullOrEmpty(r.DeptCode) ? Me.DeptCode : r.DeptCode;
        PaymentMethod = r.PaymentMethod;
        AdvanceAmount = r.AdvanceAmount;
        CardPartnerCode = r.PartnerCode;
        Remarks = r.Remarks;
        Lines = r.Lines.Select(l => new LineInput
        {
            LineId = l.LineId,
            ExpenseDate = l.ExpenseDate,
            CategoryCode = l.CategoryCode,
            DeptCode = l.DeptCode,
            PartnerCode = l.PartnerCode,
            Description = l.Description,
            Attendees = l.Attendees,
            Amount = l.Amount,
            TaxCode = l.TaxCode,
            HasReceipt = l.HasReceipt,
            HasInvoiceReg = l.HasInvoiceReg,
            InvoiceRegNo = l.InvoiceRegNo,
            ReceiptFileName = l.ReceiptFileName,
            TaxAmount = l.TaxAmount,
            NetAmount = l.NetAmount,
            NonDeductibleTax = l.NonDeductibleTax,
        }).ToList();

        /* 入力し直した値を画面に出すため、POST の値より計算結果を優先させる */
        ModelState.Clear();
    }

    /// <summary>添付した証憑を、保存した申請に登録する (WinForms 版 EvidencePanel.CommitPending)。</summary>
    private List<string> RegisterEvidence(int requestId)
    {
        var failures = new List<string>();
        foreach (var f in EvidenceFiles.Where(f => f.Length > 0))
        {
            try
            {
                EvidenceUpload.Register(S, Me, EvidenceSource.ExpenseRequest, requestId, f, null);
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

    public string TotalsText
    {
        get
        {
            var r = Req;
            var nonDeductible = r.Lines.Sum(l => l.NonDeductibleTax);
            var text = $"件数 {r.Lines.Count} 件      税込合計 {r.TotalAmount:N0} 円      " +
                       $"費用計上額 {r.TotalNet:N0} 円      控除対象消費税 {r.TotalTax:N0} 円" +
                       (nonDeductible > 0 ? $"      控除対象外消費税 {nonDeductible:N0} 円 (費用算入)" : "");
            if (r.PaymentMethod == Codes.PayAdvance && r.AdvanceAmount > 0)
            {
                var diff = r.TotalAmount - r.AdvanceAmount;
                text += diff >= 0
                    ? $"\n仮払 {r.AdvanceAmount:N0} 円 → 追加支給 {diff:N0} 円"
                    : $"\n仮払 {r.AdvanceAmount:N0} 円 → 返金 {-diff:N0} 円";
            }
            return text;
        }
    }
}
