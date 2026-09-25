using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Accounting;

/// <summary>
/// 仕訳の入力・修正 (WinForms 版 JournalEditForm)。転記済みの場合は参照のみ。
///
/// 明細は 1 行 = 1 明細 (貸借・勘定科目・部門・取引先・金額・税区分・うち消費税・摘要)。
/// 借方・貸方の合計と差額は入力中に画面で出し、保存のときはサーバーで同じ組み立てをやり直す。
/// ほかの画面からの入口は /Accounting/Voucher?id= に揃えてあり、そこから [仕訳形式で開く] でここへ来る。
/// </summary>
[Feature(Codes.Features.AccJournal, Codes.Features.AccVoucher, Codes.Features.RepLedger)]
public sealed class JournalEditModel : KikanPageModel
{
    public sealed class LineInput
    {
        public string? DrCr { get; set; }
        public string? Account { get; set; }
        public string? Dept { get; set; }
        public string? Partner { get; set; }
        public decimal? Amount { get; set; }
        public string? Tax { get; set; }
        public decimal? TaxAmount { get; set; }
        public string? Description { get; set; }
    }

    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    /// <summary>変更できる仕訳でも参照だけにする (元帳などから開いたとき)。</summary>
    [BindProperty(SupportsGet = true, Name = "readOnly")] public bool ReadOnlyView { get; set; }

    [BindProperty] public DateTime JournalDate { get; set; } = DateTime.Today;
    [BindProperty] public string? JournalType { get; set; }
    [BindProperty] public string? Description { get; set; }
    [BindProperty] public List<LineInput> Lines { get; set; } = new();

    public Journal J { get; private set; } = new();
    public bool ReadOnly { get; private set; }

    public List<CodeItem> Accounts { get; private set; } = new();
    public List<CodeItem> Departments { get; private set; } = new();
    public List<CodeItem> Partners { get; private set; } = new();
    public List<CodeItem> Taxes { get; private set; } = new();

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Accounting/Journals" : ReturnUrl;

    /// <summary>種別を変えられるか (自動起票された仕訳の種別は変更させない)。</summary>
    public bool TypeEditable => !ReadOnly && J.SourceType is null;

    private void LoadMasters()
    {
        Accounts = S.Master.ListAccounts(activeOnly: true, includeSummary: true).Select(CodeItem.From).ToList();
        Departments = S.Master.ListDepartments(activeOnly: true, includeCommon: true).Select(CodeItem.From).ToList();
        Partners = S.Master.ListPartners().Select(CodeItem.From).ToList();
        Taxes = S.Master.ListTaxClasses().Select(CodeItem.From).ToList();
    }

    public IActionResult OnGet()
    {
        LoadMasters();

        if (Id > 0)
        {
            var j = TryGet(() => S.Journal.Get(Id));
            if (j is null)
            {
                FlashError ??= "対象の仕訳が見つかりません。";
                return Redirect(Back);
            }
            J = j;
        }
        else
        {
            J = new Journal { JournalDate = DateTime.Today, JournalType = Codes.JnlNormal, Status = Codes.JnlDraft };
        }

        ReadOnly = ReadOnlyView || !J.IsEditable;
        FromModel();
        return Page();
    }

    public IActionResult OnGetPeriod(DateTime date)
    {
        var (text, bad) = AccountingUi.PeriodInfo(S, date);
        return new JsonResult(new { text, bad });
    }

    public IActionResult OnPostSave() => Save(post: false);

    public IActionResult OnPostSavePost() => Save(post: true);

    private IActionResult Save(bool post)
    {
        LoadMasters();

        if (Id > 0)
        {
            var current = S.Journal.Get(Id);
            if (current is null)
            {
                FlashError = "対象の仕訳が見つかりません。";
                return Redirect(Back);
            }
            J = current;
            if (!J.IsEditable)
            {
                FlashError = "転記済み・取消済みの仕訳は変更できません。修正が必要な場合は取消 (赤伝) を作成してください。";
                return Redirect(Back);
            }
        }
        else
        {
            J = new Journal { Status = Codes.JnlDraft };
        }

        J.JournalDate = JournalDate.Date;
        J.Description = Description?.Trim() ?? "";
        if (J.SourceType is null) J.JournalType = AccountingUi.NormalizeType(JournalType);

        var lines = new List<JournalLine>();
        for (var i = 0; i < Lines.Count; i++)
        {
            var row = Lines[i];
            var accountText = row.Account?.Trim();
            var accountCode = AccountingUi.Resolve(Accounts, accountText);
            var amount = row.Amount ?? 0m;

            if (string.IsNullOrEmpty(accountText) && amount == 0m) continue;

            if (accountCode is null)
            {
                return Fail($"{i + 1} 行目 : 勘定科目を選択してください。");
            }

            lines.Add(new JournalLine
            {
                DrCr = row.DrCr == "C" ? Codes.Credit : Codes.Debit,
                AccountCode = accountCode,
                DeptCode = AccountingUi.Resolve(Departments, row.Dept) ?? Codes.DeptCommon,
                PartnerCode = AccountingUi.Resolve(Partners, row.Partner),
                Amount = amount,
                TaxCode = string.IsNullOrEmpty(row.Tax) ? null : row.Tax,
                TaxAmount = row.TaxAmount ?? 0m,
                Description = row.Description,
            });
        }

        J.Lines = lines;
        J.Recalculate();

        try
        {
            if (J.JournalId == 0) J.JournalId = S.Journal.Create(Me, J);
            else S.Journal.Update(Me, J);

            if (post) S.Journal.Post(Me, J.JournalId);
        }
        catch (Exception ex)
        {
            return Fail(Describe(ex));
        }

        FlashInfo = post ? "仕訳を保存して転記しました。" : "仕訳を保存しました。(未転記)";
        return Redirect(Back);
    }

    /// <summary>入力内容を残したまま、理由を出して画面に戻す。</summary>
    private IActionResult Fail(string message)
    {
        ViewData["Error"] = message;
        ReadOnly = false;
        return Page();
    }

    /// <summary>仕訳 → 画面の入力欄。</summary>
    private void FromModel()
    {
        JournalDate = J.JournalDate == default ? DateTime.Today : J.JournalDate;
        JournalType = AccountingUi.NormalizeType(J.JournalType);
        Description = J.Description;
        Lines = J.Lines.Select(l => new LineInput
        {
            DrCr = l.IsDebit ? "D" : "C",
            Account = l.AccountCode,
            Dept = l.DeptCode,
            Partner = l.PartnerCode,
            Amount = l.Amount,
            Tax = l.TaxCode,
            TaxAmount = l.TaxAmount,
            Description = l.Description,
        }).ToList();

        /* 新規は空の行を 2 行 (借方・貸方) 出しておく (WinForms 版の「新しい行」に当たる) */
        if (Lines.Count == 0 && !ReadOnly)
        {
            Lines.Add(new LineInput { DrCr = "D", Dept = Codes.DeptCommon });
            Lines.Add(new LineInput { DrCr = "C", Dept = Codes.DeptCommon });
        }
        ModelState.Clear();
    }

    public (string Text, bool Bad) Period => AccountingUi.PeriodInfo(S, JournalDate);
}
