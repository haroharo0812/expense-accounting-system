using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Accounting;

/// <summary>
/// 紙の振替伝票と同じ形式の仕訳入力画面 (WinForms 版 VoucherEntryForm)。
///
/// 1 行に「借方科目・借方金額・摘要・貸方金額・貸方科目」を並べ、
/// 借方だけ / 貸方だけの行も入力できるため、複合仕訳 (多対多) をそのまま起票できる。
///
/// ほかの画面から既存の仕訳を開く入口はこのページ (/Accounting/Voucher?id=&amp;returnUrl=) に揃えている。
/// WinForms 版では、仕訳一覧の [開く]・元帳のダブルクリックは JournalEditForm (1 行 1 明細)、
/// [伝票形式で開く]・メニューの「振替伝票」は VoucherEntryForm を使っていた。
/// Web 版はどちらもこのページで表示でき、1 行 1 明細の形で見たいときは
/// [仕訳形式で開く] (または ?mode=journal) で /Accounting/JournalEdit へ振り分ける。
/// </summary>
[Feature(Codes.Features.AccVoucher, Codes.Features.AccJournal, Codes.Features.AccJournalize, Codes.Features.RepLedger,
    Codes.Features.RepTrial, Codes.Features.RepDetail, Codes.Features.AccPayable, Codes.Features.FinNote,
    Codes.Features.HrPayroll, Codes.Features.ArInvoice, Codes.Features.ArReceipt, Codes.Features.ProcOrder, Codes.Features.Closing)]
public sealed class VoucherModel : KikanPageModel
{
    public const int InitialRows = 6;
    public const int MaxRows = 40;

    /// <summary>伝票の 1 行 (借方と貸方を横に並べる)。</summary>
    public sealed class RowInput
    {
        public string? DrAccount { get; set; }
        public string? DrDept { get; set; }
        public string? DrPartner { get; set; }
        public string? DrTax { get; set; }
        public string? DrAmount { get; set; }
        public string? Description { get; set; }
        public string? CrAmount { get; set; }
        public string? CrTax { get; set; }
        public string? CrPartner { get; set; }
        public string? CrDept { get; set; }
        public string? CrAccount { get; set; }
    }

    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    /// <summary>変更できる伝票でも参照だけにする。</summary>
    [BindProperty(SupportsGet = true, Name = "readOnly")] public bool ReadOnlyView { get; set; }

    [BindProperty] public DateTime JournalDate { get; set; } = DateTime.Today;
    [BindProperty] public string? JournalType { get; set; }
    [BindProperty] public string? Description { get; set; }
    [BindProperty] public List<RowInput> Rows { get; set; } = new();

    /// <summary>消費税の計算単位 (LINE / VOUCHER)。[消費税を伝票単位で計算] で切り替える。</summary>
    [BindProperty] public string TaxCalcMode { get; set; } = TaxCodes.CalcLine;
    [BindProperty] public decimal TaxAdjustment { get; set; }

    public Journal J { get; private set; } = new();
    public bool ReadOnly { get; private set; }

    public List<CodeItem> Accounts { get; private set; } = new();
    public List<CodeItem> Departments { get; private set; } = new();
    public List<CodeItem> Partners { get; private set; } = new();
    public List<CodeItem> Taxes { get; private set; } = new();

    /// <summary>科目の種類 (既定の税区分を補うのに使う)。</summary>
    public Dictionary<string, byte> AccountTypes { get; private set; } = new();

    /// <summary>伝票単位の消費税計算の確認 (表示中なら内訳の文言)。</summary>
    public string? VoucherTaxConfirm { get; private set; }

    /// <summary>画面に出すお知らせ (保存せずに画面に戻すとき)。</summary>
    public string? Notice { get; private set; }

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Accounting/Journals" : ReturnUrl;

    public bool TypeEditable => !ReadOnly && J.SourceType is null;

    private void LoadMasters()
    {
        var accounts = S.Master.ListAccounts(activeOnly: true, includeSummary: true).Where(a => !a.IsControl).ToList();
        Accounts = accounts.Select(CodeItem.From).ToList();
        AccountTypes = accounts.GroupBy(a => a.AccountCode).ToDictionary(g => g.Key, g => g.First().AccountType);
        Departments = S.Master.ListDepartments(activeOnly: true, includeCommon: true).Select(CodeItem.From).ToList();
        Partners = S.Master.ListPartners().Select(CodeItem.From).ToList();
        Taxes = S.Master.ListTaxClasses().Select(CodeItem.From).ToList();
    }

    public IActionResult OnGet(string? mode)
    {
        if (Id > 0 && string.Equals(mode, "journal", StringComparison.OrdinalIgnoreCase))
            return Redirect($"/Accounting/JournalEdit?id={Id}&readOnly={ReadOnlyView}&returnUrl={Uri.EscapeDataString(Back)}");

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

    /*================================================================
     * 消費税を伝票単位で計算
     *==============================================================*/

    /// <summary>
    /// 消費税の端数処理を、明細単位と伝票単位で切り替える。
    ///
    /// 取引先の請求書が「税抜の合計に税率を掛けて 1 回だけ端数処理する」形の場合、
    /// 明細ごとに切り捨てた合計と 1 円ずれることがある。その差をここで吸収する。
    /// </summary>
    public IActionResult OnPostVoucherTax()
    {
        if (!Prepare(out var redirect)) return redirect!;

        var journal = BuildJournalForTax();
        if (journal is null) return Page();

        if (TaxCalcMode == TaxCodes.CalcVoucher)
        {
            TaxCalcMode = TaxCodes.CalcLine;
            TaxAdjustment = 0m;
            ForgetTaxState();
            Notice = "消費税を明細単位の計算に戻しました。";
            return Page();
        }

        try
        {
            // C# 版の不具合を修正: 明細の税額 0 のまま計算していたため、税額全体が調整額になっていた。
            // 明細単位 (金額 × 税率 の切り捨て) の税額を基準に、伝票単位との差を求める
            S.Journal.ResetLineTax(journal);
            var result = S.Journal.PreviewVoucherTax(journal);
            if (result.Groups.Count == 0)
            {
                ViewData["Error"] = "税区分が設定された明細がありません。";
                return Page();
            }

            var detail = string.Join("\n", result.Groups.Select(g =>
                $"　{g.TaxName} : 税抜 {g.NetAmount:N0} 円 → 消費税 {g.VoucherTax:N0} 円"
                + $" (明細単位の合計 {g.LineTax:N0} 円 / 差 {g.Difference:N0} 円)"));

            VoucherTaxConfirm = "消費税を伝票単位で計算し直します。\n\n" + detail
                + $"\n\n合計の調整額 : {result.Adjustment:N0} 円\n\n"
                + "差額は、その税区分で金額が最も大きい明細に寄せます。よろしいですか?";
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
        }
        return Page();
    }

    /// <summary>確認のあと、伝票単位の計算を適用する。</summary>
    public IActionResult OnPostVoucherTaxApply()
    {
        if (!Prepare(out var redirect)) return redirect!;

        var journal = BuildJournalForTax();
        if (journal is null) return Page();

        try
        {
            S.Journal.ResetLineTax(journal);   // C# 版の不具合を修正: 上と同じ (明細単位の税額を基準にする)
            var result = S.Journal.ApplyVoucherTax(journal);
            TaxCalcMode = TaxCodes.CalcVoucher;
            TaxAdjustment = result.Adjustment;
            ForgetTaxState();
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
        }
        return Page();
    }

    /// <summary>送られてきた計算単位を捨て、いまの値で hidden を出し直す。</summary>
    private void ForgetTaxState()
    {
        ModelState.Remove(nameof(TaxCalcMode));
        ModelState.Remove(nameof(TaxAdjustment));
    }

    /// <summary>税計算のために、入力中の内容から仮の仕訳を組み立てる (検証はしない)。</summary>
    private Journal? BuildJournalForTax()
    {
        var journal = new Journal { JournalDate = JournalDate.Date };
        var no = 1;

        foreach (var r in Rows)
        {
            var drAmount = ParseAmount(r.DrAmount);
            if (AccountingUi.Resolve(Accounts, r.DrAccount) is { } drAcc && drAmount > 0)
            {
                journal.Lines.Add(new JournalLine
                {
                    LineNo = no++, DrCr = Codes.Debit, AccountCode = drAcc,
                    DeptCode = AccountingUi.Resolve(Departments, r.DrDept) ?? Codes.DeptCommon,
                    TaxCode = AccountingUi.Resolve(Taxes, r.DrTax), Amount = drAmount,
                });
            }

            var crAmount = ParseAmount(r.CrAmount);
            if (AccountingUi.Resolve(Accounts, r.CrAccount) is { } crAcc && crAmount > 0)
            {
                journal.Lines.Add(new JournalLine
                {
                    LineNo = no++, DrCr = Codes.Credit, AccountCode = crAcc,
                    DeptCode = AccountingUi.Resolve(Departments, r.CrDept) ?? Codes.DeptCommon,
                    TaxCode = AccountingUi.Resolve(Taxes, r.CrTax), Amount = crAmount,
                });
            }
        }

        if (journal.Lines.Count == 0)
        {
            ViewData["Error"] = "明細が入力されていません。";
            return null;
        }

        return journal;
    }

    /*================================================================
     * 保存
     *==============================================================*/

    public IActionResult OnPostSave() => Save(post: false);

    public IActionResult OnPostSavePost() => Save(post: true);

    private IActionResult Save(bool post)
    {
        if (!Prepare(out var redirect)) return redirect!;

        var lines = new List<JournalLine>();

        for (var i = 0; i < Rows.Count; i++)
        {
            var r = Rows[i];
            var no = i + 1;

            var drAmount = ParseAmount(r.DrAmount);
            var crAmount = ParseAmount(r.CrAmount);
            var desc = string.IsNullOrWhiteSpace(r.Description) ? null : r.Description.Trim();

            if (AccountingUi.Resolve(Accounts, r.DrAccount) is { } drAcc)
            {
                if (drAmount <= 0)
                    return Fail($"{no} 行目 : 借方科目が入力されていますが、借方金額がありません。");
                lines.Add(new JournalLine
                {
                    DrCr = Codes.Debit,
                    AccountCode = drAcc,
                    DeptCode = AccountingUi.Resolve(Departments, r.DrDept) ?? Codes.DeptCommon,
                    PartnerCode = AccountingUi.Resolve(Partners, r.DrPartner),
                    TaxCode = AccountingUi.Resolve(Taxes, r.DrTax),
                    Amount = drAmount,
                    Description = desc,
                });
            }
            else if (drAmount > 0)
            {
                return Fail($"{no} 行目 : 借方金額が入力されていますが、借方科目が未選択です。");
            }

            if (AccountingUi.Resolve(Accounts, r.CrAccount) is { } crAcc)
            {
                if (crAmount <= 0)
                    return Fail($"{no} 行目 : 貸方科目が入力されていますが、貸方金額がありません。");
                lines.Add(new JournalLine
                {
                    DrCr = Codes.Credit,
                    AccountCode = crAcc,
                    DeptCode = AccountingUi.Resolve(Departments, r.CrDept) ?? Codes.DeptCommon,
                    PartnerCode = AccountingUi.Resolve(Partners, r.CrPartner),
                    TaxCode = AccountingUi.Resolve(Taxes, r.CrTax),
                    Amount = crAmount,
                    Description = desc,
                });
            }
            else if (crAmount > 0)
            {
                return Fail($"{no} 行目 : 貸方金額が入力されていますが、貸方科目が未選択です。");
            }
        }

        if (string.IsNullOrWhiteSpace(Description))
            return Fail("伝票摘要を入力してください。");

        // 開いたときの明細 (同じ明細なら元の税額を使う) と、消費税の計算方法
        var loadedLines = J.Lines;
        var loadedTaxCalcMode = J.TaxCalcMode;

        J.JournalDate = JournalDate.Date;
        J.Description = Description.Trim();
        if (J.SourceType is null) J.JournalType = AccountingUi.NormalizeType(JournalType);
        J.Lines = lines;
        J.Recalculate();
        J.TaxCalcMode = TaxCalcMode == TaxCodes.CalcVoucher ? TaxCodes.CalcVoucher : TaxCodes.CalcLine;
        J.TaxAdjustment = J.TaxCalcMode == TaxCodes.CalcVoucher ? TaxAdjustment : 0m;

        try
        {
            /* 伝票単位を選んでいる場合は、保存する明細に対してもう一度計算し直す
               C# 版の不具合を修正: 明細の消費税額を 0 で保存していた。明細の税額を入れ (開いたときと同じ明細は元の税額)、
               伝票単位なら明細単位の税額との差だけを調整額にする */
            S.Journal.PrepareVoucherTax(J, loadedLines, loadedTaxCalcMode);

            if (J.JournalId == 0) J.JournalId = S.Journal.Create(Me, J);
            else S.Journal.Update(Me, J);

            if (post) S.Journal.Post(Me, J.JournalId);
        }
        catch (Exception ex)
        {
            return Fail(Describe(ex));
        }

        var saved = TryGet(() => S.Journal.Get(J.JournalId));
        var no2 = saved?.JournalNo ?? J.JournalNo;
        FlashInfo = post
            ? $"伝票 {no2} を保存して転記しました。"
            : $"伝票 {no2} を保存しました。(未転記)";

        return Redirect(Back);
    }

    /// <summary>POST の共通準備 : マスタと、編集中の仕訳 (既存なら DB の最新) を読む。</summary>
    private bool Prepare(out IActionResult? redirect)
    {
        redirect = null;
        LoadMasters();

        if (Id > 0)
        {
            var current = S.Journal.Get(Id);
            if (current is null)
            {
                FlashError = "対象の仕訳が見つかりません。";
                redirect = Redirect(Back);
                return false;
            }
            if (!current.IsEditable)
            {
                FlashError = "転記済み・取消済みの伝票は変更できません。";
                redirect = Redirect(Back);
                return false;
            }
            J = current;
        }
        else
        {
            J = new Journal { Status = Codes.JnlDraft };
        }

        ReadOnly = false;
        return true;
    }

    private IActionResult Fail(string message)
    {
        ViewData["Error"] = message;
        return Page();
    }

    public static decimal ParseAmount(string? text)
        => decimal.TryParse((text ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;

    /// <summary>金額の表示 (WinForms 版 FormatAmount : 0 は空欄、整数で桁区切り)。</summary>
    public static string FormatAmount(string? text)
    {
        var v = ParseAmount(text);
        return v == 0 ? "" : ((long)v).ToString("N0");
    }

    /*================================================================
     * 読み込み
     *==============================================================*/

    /// <summary>明細を借方・貸方に振り分けて行に並べる。</summary>
    private void FromModel()
    {
        JournalDate = J.JournalDate == default ? DateTime.Today : J.JournalDate;
        JournalType = AccountingUi.NormalizeType(J.JournalType);
        Description = J.Description;
        TaxCalcMode = J.TaxCalcMode == TaxCodes.CalcVoucher ? TaxCodes.CalcVoucher : TaxCodes.CalcLine;
        TaxAdjustment = J.TaxAdjustment;

        var debits = J.Lines.Where(l => l.IsDebit).ToList();
        var credits = J.Lines.Where(l => !l.IsDebit).ToList();
        var rowCount = Math.Max(Math.Max(debits.Count, credits.Count), InitialRows);

        Rows = new List<RowInput>();
        for (var i = 0; i < rowCount; i++)
        {
            var row = new RowInput { DrDept = Codes.DeptCommon, CrDept = Codes.DeptCommon };

            if (i < debits.Count)
            {
                var l = debits[i];
                row.DrAccount = l.AccountCode;
                row.DrDept = l.DeptCode;
                row.DrPartner = l.PartnerCode;
                row.DrTax = l.TaxCode;
                row.DrAmount = ((long)l.Amount).ToString("N0");
                row.Description = l.Description ?? "";
            }

            if (i < credits.Count)
            {
                var l = credits[i];
                row.CrAccount = l.AccountCode;
                row.CrDept = l.DeptCode;
                row.CrPartner = l.PartnerCode;
                row.CrTax = l.TaxCode;
                row.CrAmount = ((long)l.Amount).ToString("N0");
                if (string.IsNullOrEmpty(row.Description)) row.Description = l.Description ?? "";
            }

            Rows.Add(row);
        }

        ModelState.Clear();
    }

    /*================================================================
     * 表示用
     *==============================================================*/

    public (string Text, bool Bad) Period => AccountingUi.PeriodInfo(S, JournalDate);

    /// <summary>伝票単位で計算しているときの表示 (調整額)。</summary>
    public string TaxInfo => TaxCalcMode == TaxCodes.CalcVoucher
        ? $"消費税 : 伝票単位で計算 (調整額 {TaxAdjustment:N0} 円)"
        : "";

    public (decimal Debit, decimal Credit) Sum()
        => (Rows.Sum(r => ParseAmount(r.DrAmount)), Rows.Sum(r => ParseAmount(r.CrAmount)));

    public string NameOf(IReadOnlyList<CodeItem> src, string? code)
        => string.IsNullOrEmpty(code) ? "" : src.FirstOrDefault(x => string.Equals(x.Code, code, StringComparison.OrdinalIgnoreCase))?.Name ?? "";
}
