using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Sales;

/// <summary>
/// 入金の登録と消込 (WinForms 版 ReceiptEditForm)。得意先の未入金の請求書を並べ、入金額を充当する。
/// 起票される仕訳をその場で確認できる。
///
/// WinForms 版は値を変えるたびに画面の中で計算し直した。Web 版は値を変えるとサーバーへ送り、
/// 同じ手順 (得意先の変更 → 候補の読み直し、入金額・手数料の変更 → 自動充当、充当額の入力 → 丸め) で
/// 計算し直して出し直す。仕訳のプレビューも同じ ReceiptService.PreviewReceiptJournal で出す。
/// </summary>
[Feature(Codes.Features.ArReceipt)]
public sealed class ReceiptEditModel : KikanPageModel
{
    /// <summary>消込の入力 (請求書ごとの充当額)。</summary>
    public sealed class DetailInput
    {
        public int InvoiceId { get; set; }
        public string? Applied { get; set; }
    }

    /// <summary>消込の表の 1 行 (表示用)。</summary>
    public sealed class DetailRow
    {
        public int InvoiceId { get; init; }
        public string No { get; init; } = "";
        public string Title { get; init; } = "";
        public DateTime Date { get; init; }
        public DateTime Due { get; init; }
        public bool Overdue { get; init; }
        public decimal Amount { get; init; }
        public decimal Received { get; init; }
        public decimal Outstanding { get; init; }
        public decimal Applied { get; set; }
        public decimal After => Outstanding - Applied;
    }

    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    [BindProperty] public string? PartnerCode { get; set; }
    [BindProperty] public DateTime ReceiptDate { get; set; } = DateTime.Today;
    [BindProperty] public string? DepositAccountCode { get; set; }
    [BindProperty] public decimal Amount { get; set; }
    [BindProperty] public decimal FeeAmount { get; set; }
    [BindProperty] public string? Remarks { get; set; }
    [BindProperty] public bool PostJournal { get; set; } = true;
    [BindProperty] public List<DetailInput> Details { get; set; } = new();
    [BindProperty] public bool WarningsConfirmed { get; set; }

    /// <summary>保存済みの入金 (新規では既定値入りの新しい入金)。</summary>
    public Receipt Current { get; private set; } = new();

    public List<Partner> Partners { get; private set; } = new();
    public List<Account> Accounts { get; private set; } = new();
    public List<DetailRow> Rows { get; private set; } = new();

    public GridModel Preview { get; } = new("preview") { Selectable = false };
    public string TotalsText { get; private set; } = "";
    public string TotalsCss { get; private set; } = "text-primary";
    public string Balance { get; private set; } = "";
    public bool Balanced { get; private set; } = true;

    public List<ValidationIssue>? PendingWarnings { get; private set; }

    /// <summary>警告の確認待ちのとき、どちらのボタンで保存しようとしたか (true = 保存して確定)。</summary>
    public bool PendingConfirm { get; private set; }

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Sales/Receipts" : ReturnUrl;

    private void LoadMasters()
    {
        Partners = S.Master.ListPartners();

        // 入金口座の候補 : 現金・預金 (流動資産の資金科目)
        Accounts = S.Master.ListAccounts()
            .Where(a => a.AccountType == Codes.TypeAsset && a.AccountCode.StartsWith("11") && !a.IsControl)
            .ToList();
    }

    private static decimal Clamp(decimal v) => v < 0m ? 0m : (v > 999_999_999m ? 999_999_999m : v);

    /*================================================================
     * 表示
     *==============================================================*/

    public IActionResult OnGet()
    {
        LoadMasters();

        if (Id > 0)
        {
            if (LoadCurrent(editCheckMessage: true) is { } r) return r;
        }
        else
        {
            Current = new Receipt
            {
                ReceiptDate = DateTime.Today,
                DepositAccountCode = S.Master.GetConfig(Codes.CfgAccBank, "1120"),
                Status = Codes.RcpDraft,
            };
        }

        /* モデル → 画面 (WinForms 版 LoadData) */
        var c = Current;
        PartnerCode = Partners.Any(p => p.PartnerCode == c.PartnerCode) ? c.PartnerCode : null;
        var accCode = string.IsNullOrEmpty(c.DepositAccountCode) ? S.Master.GetConfig(Codes.CfgAccBank, "1120") : c.DepositAccountCode;
        DepositAccountCode = Accounts.Any(a => a.AccountCode == accCode) ? accCode : Accounts.FirstOrDefault()?.AccountCode;
        ReceiptDate = c.ReceiptDate == default ? DateTime.Today : c.ReceiptDate;
        Amount = Clamp(c.Amount);
        FeeAmount = Clamp(c.FeeAmount);
        Remarks = c.Remarks;
        PostJournal = true;

        ReloadCandidates();
        Refresh();
        return Page();
    }

    /// <summary>保存済みの入金を読み込む。編集できない状態なら一覧へ戻す。</summary>
    private IActionResult? LoadCurrent(bool editCheckMessage)
    {
        var r = TryGet(() => S.Receipt.Get(Id));
        if (r is null)
        {
            FlashWarn ??= "対象の入金を選択してください。";
            return Redirect(Back);
        }
        if (!r.IsEditable)
        {
            FlashWarn = $"ステータスが「{r.StatusName}」の入金は編集できません。"
                + (editCheckMessage && r.Status == Codes.RcpConfirmed ? "\n内容を直すには、先に「確定取消」を実行してください。" : "");
            return Redirect(Back);
        }
        Current = r;
        return null;
    }

    /// <summary>
    /// 得意先の未入金の請求書を読み込み、既存の充当額を復元する (WinForms 版 ReloadCandidates)。
    /// 新規の入金なら、期日の古い順に自動で充当する。
    /// </summary>
    private void ReloadCandidates()
    {
        var existing = Current.Details.ToDictionary(d => d.InvoiceId, d => d.AppliedAmount);
        LoadRows(inv => existing.TryGetValue(inv.InvoiceId, out var m) ? Math.Min(m, inv.OutstandingAmount) : 0m);

        if (Current.ReceiptId == 0) AutoAllocate(force: true);
    }

    /// <summary>請求書の候補を読み、充当額を入れる。</summary>
    private void LoadRows(Func<Invoice, decimal> appliedOf)
    {
        Rows = new();
        if (Partners.FirstOrDefault(p => p.PartnerCode == PartnerCode) is not { } p) return;

        List<Invoice> open;
        try
        {
            open = S.Invoice.ListOpenByPartner(p.PartnerCode);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return;
        }

        // 未確定の入金はまだ消し込まれていないため、請求書の残額はそのまま使える
        foreach (var inv in open)
        {
            Rows.Add(new DetailRow
            {
                InvoiceId = inv.InvoiceId,
                No = inv.InvoiceNo,
                Title = inv.Title,
                Date = inv.InvoiceDate,
                Due = inv.DueDate,
                Overdue = inv.IsOverdue,
                Amount = inv.Amount,
                Received = inv.ReceivedAmount,
                Outstanding = inv.OutstandingAmount,
                Applied = appliedOf(inv),
            });
        }
    }

    /*================================================================
     * 充当
     *==============================================================*/

    /// <summary>入金額を、期日の古い請求書から順に自動で充当する (WinForms 版 AutoAllocate)。</summary>
    private void AutoAllocate(bool force)
    {
        // 手で調整済みの場合は上書きしない
        if (!force && Rows.Any(r => r.Applied > 0m)) return;

        var remaining = Amount + FeeAmount;
        foreach (var row in Rows)
        {
            var applied = Math.Min(remaining, row.Outstanding);
            if (applied < 0m) applied = 0m;
            remaining -= applied;
            row.Applied = applied;
        }
    }

    /// <summary>手入力された充当額を、0 以上・残額以下に丸める (WinForms 版 NormalizeApplied)。</summary>
    private void NormalizeApplied()
    {
        foreach (var row in Rows)
        {
            if (row.Applied < 0m) row.Applied = 0m;
            if (row.Applied > row.Outstanding) row.Applied = row.Outstanding;
        }
    }

    /// <summary>合計の表示と仕訳のプレビュー (WinForms 版 UpdateTotals / RefreshPreview)。</summary>
    private void Refresh()
    {
        var receipt = Collect();

        var text = $"入金額 {receipt.Amount:N0} 円";
        if (receipt.FeeAmount > 0m) text += $" + 手数料 {receipt.FeeAmount:N0} 円";
        text += $" = 消込可能 {receipt.AvailableAmount:N0} 円   充当合計 {receipt.AppliedTotal:N0} 円";

        if (receipt.AppliedTotal > receipt.AvailableAmount)
        {
            text += $"   ※ 超過 {receipt.AppliedTotal - receipt.AvailableAmount:N0} 円";
            TotalsCss = "text-danger";
        }
        else if (receipt.SuspenseAmount > 0m)
        {
            text += $"   ※ 過入金 {receipt.SuspenseAmount:N0} 円は仮受金へ";
            TotalsCss = "text-warning";
        }
        else
        {
            TotalsCss = "text-primary";
        }
        TotalsText = text;

        Preview.Col("DrCr", "貸借", 60).Col("Account", "勘定科目", 180).Col("Dept", "部門", 90)
            .Col("Partner", "取引先", 110).Money("Amount", "金額", 120).Col("Description", "摘要", 300);

        if (receipt.Amount <= 0m || string.IsNullOrEmpty(receipt.DepositAccountCode))
        {
            Balance = "";
            return;
        }

        try
        {
            var journal = S.Receipt.PreviewReceiptJournal(receipt);
            var accounts = S.Master.ListAccounts(activeOnly: false, includeSummary: true)
                .ToDictionary(a => a.AccountCode, StringComparer.OrdinalIgnoreCase);

            foreach (var l in journal.Lines)
            {
                var name = accounts.TryGetValue(l.AccountCode, out var a) ? a.AccountName : l.AccountCode;
                Preview.Add(null,
                    l.DrCr == Codes.Debit ? "借方" : "貸方",
                    $"{l.AccountCode} {name}",
                    l.DeptCode, l.PartnerCode ?? "", l.Amount, l.Description ?? "");
            }

            var dr = journal.Lines.Where(l => l.DrCr == Codes.Debit).Sum(l => l.Amount);
            var cr = journal.Lines.Where(l => l.DrCr == Codes.Credit).Sum(l => l.Amount);
            Balance = $"借方合計 {dr:N0} 円   貸方合計 {cr:N0} 円" + (dr == cr ? "   貸借一致" : "   ※ 貸借不一致");
            Balanced = dr == cr;
        }
        catch (Exception ex)
        {
            Balance = ex.Message;
            Balanced = false;
        }
    }

    /// <summary>画面の入力から入金を組み立てる (WinForms 版 Collect)。</summary>
    private Receipt Collect()
    {
        var partner = Partners.FirstOrDefault(p => p.PartnerCode == PartnerCode);
        var receipt = new Receipt
        {
            ReceiptId = Current.ReceiptId,
            ReceiptNo = Current.ReceiptNo,
            Status = Current.Status,
            CreatedByUserId = Current.CreatedByUserId,
            RowVer = Current.RowVer,
            PartnerCode = partner?.PartnerCode ?? "",
            PartnerName = partner?.PartnerName,
            ReceiptDate = ReceiptDate.Date,
            DepositAccountCode = Accounts.FirstOrDefault(a => a.AccountCode == DepositAccountCode)?.AccountCode ?? "",
            Amount = Amount,
            FeeAmount = FeeAmount,
            Remarks = string.IsNullOrWhiteSpace(Remarks) ? null : Remarks.Trim(),
        };

        foreach (var row in Rows)
        {
            if (row.Applied <= 0m) continue;

            receipt.Details.Add(new ReceiptDetail
            {
                InvoiceId = row.InvoiceId,
                InvoiceNo = row.No,
                InvoiceAmount = row.Amount,
                AlreadyReceived = row.Received,
                AppliedAmount = row.Applied,
            });
        }

        return receipt;
    }

    /*================================================================
     * POST
     *==============================================================*/

    /// <summary>POST の入力を読み、請求書の候補に画面の充当額を入れる。</summary>
    private bool Prepare(out IActionResult? result)
    {
        result = null;
        LoadMasters();

        if (Id > 0)
        {
            if (LoadCurrent(editCheckMessage: false) is { } r)
            {
                result = r;
                return false;
            }
        }
        else
        {
            Current = new Receipt { Status = Codes.RcpDraft };
        }

        Amount = Clamp(Amount);
        FeeAmount = Clamp(FeeAmount);

        var posted = Details
            .GroupBy(d => d.InvoiceId)
            .ToDictionary(g => g.Key, g => ParseDecimal(g.Last().Applied));
        LoadRows(inv => posted.TryGetValue(inv.InvoiceId, out var v) ? v : 0m);

        ModelState.Clear();
        return true;
    }

    /// <summary>得意先を変えたとき : 候補を読み直す。</summary>
    public IActionResult OnPostPartner()
    {
        if (!Prepare(out var r)) return r!;
        ReloadCandidates();
        Refresh();
        return Page();
    }

    /// <summary>入金額・手数料を変えたとき : 手で調整していなければ自動で充当し直す。</summary>
    public IActionResult OnPostAmount()
    {
        if (!Prepare(out var r)) return r!;
        NormalizeApplied();
        AutoAllocate(force: false);
        Refresh();
        return Page();
    }

    /// <summary>[期日の古い順に自動充当]</summary>
    public IActionResult OnPostAuto()
    {
        if (!Prepare(out var r)) return r!;
        AutoAllocate(force: true);
        Refresh();
        return Page();
    }

    /// <summary>[充当をクリア]</summary>
    public IActionResult OnPostClear()
    {
        if (!Prepare(out var r)) return r!;
        foreach (var row in Rows) row.Applied = 0m;
        Refresh();
        return Page();
    }

    /// <summary>入金日・口座・充当額を変えたとき : 丸めて出し直す。</summary>
    public IActionResult OnPostRecalc()
    {
        if (!Prepare(out var r)) return r!;
        NormalizeApplied();
        Refresh();
        return Page();
    }

    /// <summary>[下書き保存]</summary>
    public IActionResult OnPostSave() => Save(confirm: false);

    /// <summary>[保存して確定]</summary>
    public IActionResult OnPostSaveConfirm() => Save(confirm: true);

    private IActionResult Save(bool confirm)
    {
        if (!Prepare(out var r)) return r!;
        NormalizeApplied();
        Refresh();
        var receipt = Collect();

        var issues = S.Receipt.Validate(receipt);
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
            PendingConfirm = confirm;
            return Page();
        }

        var savedId = 0;
        try
        {
            savedId = S.Receipt.Save(Me, receipt);
            if (confirm) S.Receipt.Confirm(Me, savedId, PostJournal);
        }
        catch (Exception ex)
        {
            if (savedId == 0)
            {
                ViewData["Error"] = Describe(ex);
                return Page();
            }

            /* 保存はできたが確定できなかった : 保存済みの入金を開き直す */
            FlashError = Describe(ex);
            return Redirect($"/Sales/ReceiptEdit?id={savedId}&returnUrl={Uri.EscapeDataString(Back)}");
        }

        return Redirect(Back);
    }

    private static decimal ParseDecimal(string? value)
    {
        var s = value?.Replace(",", "").Trim();
        return decimal.TryParse(s, out var parsed) ? parsed : 0m;
    }
}
