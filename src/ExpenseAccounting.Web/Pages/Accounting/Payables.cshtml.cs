using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Accounting;

/// <summary>
/// 債務 (未払金) の一覧と支払データの作成・確定・全銀データ出力 (WinForms 版 PayableView + PaymentCreateForm)。
///
/// WinForms 版の 2 つのタブ (未払一覧 / 支払データ) は ?tab= で切り替える。
/// 「支払データの作成」ダイアログは、選んだ債務を確かめたうえで同じ画面の中に入力欄を出す。
/// 全銀データ (総合振込) は WinForms 版と同じくサーバーの出力フォルダに書き出し、そのファイルをダウンロードさせる。
/// </summary>
[Feature(Codes.Features.AccPayable)]
public sealed class PayablesModel : KikanPageModel
{
    /// <summary>payables = 未払一覧 / payments = 支払データ</summary>
    [BindProperty(SupportsGet = true)] public string? Tab { get; set; }

    /*--- 未払一覧の条件 ---*/

    /// <summary>0=未払 (OPEN・一部) / 1=すべて / 2=支払済 / 3=取消</summary>
    [BindProperty(SupportsGet = true)] public int PayableStatus { get; set; }
    [BindProperty(SupportsGet = true)] public bool UseDueFilter { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? DueTo { get; set; }

    /*--- 支払データの条件 ---*/
    [BindProperty(SupportsGet = true)] public DateTime? PayFrom { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? PayTo { get; set; }

    /// <summary>支払データで最初から選んでおく行。</summary>
    [BindProperty(SupportsGet = true)] public int? Sel { get; set; }

    /*--- 支払データの作成 (PaymentCreateForm) ---*/
    [BindProperty] public DateTime PaymentDate { get; set; } = DateTime.Today;
    [BindProperty] public string? PayFromAccount { get; set; }
    [BindProperty] public string? Remarks { get; set; }

    public static readonly string[] PayableStatuses = { "未払 (OPEN・一部)", "すべて", "支払済", "取消" };

    public bool IsPaymentTab => string.Equals(Tab, "payments", StringComparison.OrdinalIgnoreCase);

    public GridModel PayableGrid { get; } = new("payables");
    public GridModel PaymentGrid { get; } = new("payments");
    public List<Payable> PayableRows { get; private set; } = new();
    public List<Payment> PaymentRows { get; private set; } = new();

    /// <summary>支払データの作成で対象にする債務 (入力欄を出している間だけ)。</summary>
    public List<Payable>? CreateTargets { get; private set; }

    /// <summary>出金元科目の候補 (流動資産の資産科目)。</summary>
    public List<Account> BankAccounts { get; private set; } = new();

    public void OnGet() => Load();

    private void Load()
    {
        DueTo ??= new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1).AddMonths(2).AddDays(-1);
        PayFrom ??= DateTime.Today.AddMonths(-6);
        PayTo ??= DateTime.Today.AddMonths(1);

        LoadPayables();
        LoadPayments();
    }

    private void LoadPayables()
    {
        var dueTo = UseDueFilter ? DueTo!.Value.Date : (DateTime?)null;

        PayableRows = PayableStatus switch
        {
            1 => S.Payment.ListPayables(null, dueTo),
            2 => S.Payment.ListPayables(Codes.PayablePaid, dueTo),
            3 => S.Payment.ListPayables(Codes.PayableCanceled, dueTo),
            _ => S.Payment.ListOpenPayables(dueTo),
        };

        PayableGrid.Col("PayableNo", "債務番号", 130).Col("Payee", "支払先", 150).Col("PayeeType", "区分", 70)
            .Col("Source", "発生元", 130).Col("Description", "内容", 240).Date("DueDate", "支払期日")
            .Money("Amount", "債務額").Money("PaidAmount", "支払済").Money("Remaining", "残額")
            .Col("Status", "状態", 80).Col("Bank", "振込先", 180);

        foreach (var p in PayableRows)
        {
            var bank = p.HasBankAccount
                ? $"{p.BankCode}-{p.BranchCode} {p.BankAccountType switch { "1" => "普通", "2" => "当座", _ => "" }} {p.BankAccountNo}"
                : "(未登録)";

            var row = PayableGrid.Add(p.PayableId,
                p.PayableNo, p.PayeeName ?? "", p.PayeeType == Codes.PayeeEmployee ? "従業員" : "取引先",
                p.SourceNo ?? p.SourceType, p.Description ?? "",
                p.DueDate, p.Amount, p.PaidAmount, p.RemainingAmount, p.StatusName, bank);
            row.Label = $"{p.PayableNo} {p.PayeeName}";

            if (p.IsOverdue) row.Css("DueDate", "text-danger");
            if (!p.HasBankAccount && p.Status == Codes.PayableOpen) row.Css("Bank", "text-warning");
        }
    }

    public string PayableSummary
    {
        get
        {
            var open = PayableRows.Where(p => p.Status is Codes.PayableOpen or Codes.PayablePartial).ToList();
            return $"{PayableRows.Count} 件   未払残高 {open.Sum(p => p.RemainingAmount):N0} 円   " +
                   $"期日超過 {open.Count(p => p.IsOverdue)} 件";
        }
    }

    private void LoadPayments()
    {
        PaymentRows = S.Payment.ListPayments(PayFrom!.Value.Date, PayTo!.Value.Date);

        PaymentGrid.Col("PaymentNo", "支払番号", 130).Date("PaymentDate", "支払日").Col("Account", "出金元", 150)
            .Money("TotalAmount", "支払金額", 130).Col("Status", "状態", 80).Col("JournalNo", "仕訳番号", 140)
            .Col("FbFile", "全銀データ", 220).Col("Remarks", "備考", 200).Col("CreatedBy", "作成者", 100);
        PaymentGrid.MaxHeight = 320;

        foreach (var p in PaymentRows)
        {
            var row = PaymentGrid.Add(p.PaymentId,
                p.PaymentNo, p.PaymentDate, $"{p.PayFromAccount} {p.PayFromAccountName}", p.TotalAmount, p.StatusName,
                p.JournalNo ?? "", p.FbFileName ?? "", p.Remarks ?? "", p.CreatedByName ?? "");
            row.Label = $"{p.PaymentNo}  {p.PaymentDate:yyyy/MM/dd}  {p.TotalAmount:N0} 円";
            row.Css("Status", p.Status switch
            {
                Codes.PaymentConfirmed => "text-accent",
                Codes.PaymentCanceled => "text-danger",
                _ => "text-warning",
            });
        }

        if (Sel is int s && PaymentRows.Any(p => p.PaymentId == s)) PaymentGrid.SelectedKey = s.ToString();
    }

    /// <summary>支払明細 (下の表)。</summary>
    public IActionResult OnGetDetail(int id)
    {
        var grid = new GridModel("payment-detail") { Selectable = false, EmptyText = "支払データを選ぶと明細が出ます。" };
        grid.Col("LineNo", "No", 40, rightAlign: true).Col("PayableNo", "債務番号", 130).Col("Payee", "支払先", 160)
            .Col("Description", "内容", 280).Money("Amount", "支払額", 130).Col("Bank", "振込先", 220);

        try
        {
            var full = S.Payment.GetPayment(id);
            if (full is not null)
            {
                foreach (var d in full.Details)
                {
                    var p = d.Payable;
                    var bank = p is { HasBankAccount: true }
                        ? $"{p.BankCode}-{p.BranchCode} {p.BankAccountNo} {p.BankAccountKana}"
                        : "(未登録)";
                    grid.Add(null, d.LineNo, p?.PayableNo ?? "", p?.PayeeName ?? "", p?.Description ?? "", d.Amount, bank);
                }
            }
        }
        catch (Exception ex)
        {
            grid.EmptyText = Describe(ex);
        }
        return Partial("_Grid", grid);
    }

    /// <summary>未払一覧の CSV。</summary>
    public IActionResult OnGetCsv()
    {
        Load();
        if (PayableGrid.Rows.Count == 0)
        {
            FlashWarn = "出力する内容がありません。";
            return ReturnToSelf();
        }
        return Csv(PayableGrid, "未払一覧");
    }

    /*================================================================
     * 支払データの作成
     *==============================================================*/

    /// <summary>[選択分の支払データを作成] : 選んだ債務を確かめて、作成の入力欄を出す。</summary>
    public IActionResult OnPostPrepare(List<int>? ids)
    {
        ids ??= new();
        if (ids.Count == 0)
        {
            FlashWarn = "支払対象の債務を選択してください。(Ctrl キーで複数選択できます)";
            return ReturnToSelf();
        }

        Load();
        var targets = PayableRows.Where(p => ids.Contains(p.PayableId)).ToList();
        var invalid = targets.Where(p => p.Status is Codes.PayablePaid or Codes.PayableCanceled).ToList();
        if (invalid.Count > 0)
        {
            FlashWarn = "支払済み・取消済みの債務が含まれています。\n" +
                string.Join("\n", invalid.Select(p => $"・{p.PayableNo} {p.PayeeName}"));
            return ReturnToSelf();
        }

        PrepareCreate(targets);
        return Page();
    }

    private void PrepareCreate(List<Payable> targets)
    {
        CreateTargets = targets;
        foreach (var r in PayableGrid.Rows) r.RowClass = targets.Any(t => t.PayableId.ToString() == r.Key) ? "checked" : r.RowClass;

        BankAccounts = S.Master.ListAccounts()
            .Where(a => a.BsCategory == "CA" && a.AccountType == Codes.TypeAsset)
            .ToList();

        var defaultAcc = S.Config.TryGetValue(Codes.CfgAccBank, out var v) ? v : "1120";
        ModelState.Clear();
        PaymentDate = DateTime.Today;
        PayFromAccount = BankAccounts.Any(a => a.AccountCode == defaultAcc) ? defaultAcc : BankAccounts.FirstOrDefault()?.AccountCode;
        Remarks = $"{DateTime.Today:yyyy年M月} 支払分";
    }

    /// <summary>[作成する]</summary>
    public IActionResult OnPostCreate(List<int>? ids)
    {
        ids ??= new();
        if (ids.Count == 0)
        {
            FlashWarn = "支払対象の債務を選択してください。(Ctrl キーで複数選択できます)";
            return ReturnToSelf();
        }

        var account = string.IsNullOrEmpty(PayFromAccount) ? "1120" : PayFromAccount;
        var paymentId = 0;
        if (!TryRun(() => paymentId = S.Payment.CreatePayment(Me, PaymentDate.Date, account, ids, Remarks?.Trim() ?? "")))
            return ReturnToSelf();

        FlashInfo = "支払データを作成しました。\n「支払データ」タブで内容を確認し、全銀データ出力と確定を行ってください。";
        return ReturnToSelf(new { tab = "payments", sel = paymentId });
    }

    /*================================================================
     * 支払データの操作
     *==============================================================*/

    /// <summary>支払を確定 (仕訳作成)。</summary>
    public IActionResult OnPostConfirm(int id)
    {
        var sel = S.Payment.GetPayment(id);
        if (sel is null)
        {
            FlashWarn = "対象の支払データを選択してください。";
            return ReturnToSelf(new { tab = "payments" });
        }
        if (sel.Status != Codes.PaymentDraft)
        {
            FlashWarn = "作成中の支払データのみ確定できます。";
            return ReturnToSelf(new { tab = "payments", sel = id });
        }

        if (TryRun(() => S.Payment.ConfirmPayment(Me, id)))
            FlashInfo = "支払を確定しました。支払仕訳を作成・転記しました。";
        return ReturnToSelf(new { tab = "payments", sel = id });
    }

    /// <summary>全銀データ出力 (全銀協 総合振込フォーマット)。サーバーの出力フォルダに書き出し、ダウンロードさせる。</summary>
    public IActionResult OnPostZengin(int id)
    {
        (string Path, int Count, decimal Total, List<string> Warnings) result = ("", 0, 0m, new());

        if (!TryRun(() =>
        {
            Directory.CreateDirectory(S.Settings.ExportFolder);
            result = S.Payment.ExportZengin(Me, id, S.Settings.ExportFolder, S.Config);
        }))
        {
            return ReturnToSelf(new { tab = "payments", sel = id });
        }

        var message = $"全銀フォーマット (総合振込) を出力しました。\n\n" +
                      $"{result.Path}\n\n件数 {result.Count} 件   合計 {result.Total:N0} 円";
        if (result.Warnings.Count > 0)
            message += "\n\n次の明細は除外されました。\n" + string.Join("\n", result.Warnings);
        FlashInfo = message;

        byte[] bytes;
        try
        {
            bytes = System.IO.File.ReadAllBytes(result.Path);
        }
        catch (Exception ex)
        {
            FlashError = Describe(ex);
            return ReturnToSelf(new { tab = "payments", sel = id });
        }
        return File(bytes, "application/octet-stream", Path.GetFileName(result.Path));
    }

    /// <summary>削除。</summary>
    public IActionResult OnPostDelete(int id)
    {
        TryRun(() => S.Payment.DeletePayment(Me, id));
        return ReturnToSelf(new { tab = "payments" });
    }
}
