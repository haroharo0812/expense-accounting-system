using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.StaticFiles;

namespace ExpenseAccounting.Web.Pages.Expense;

/// <summary>経費申請の詳細。承認者はここから承認・差戻し・却下を行う (WinForms 版 ExpenseDetailForm)。</summary>
[Feature(Codes.Features.ExpenseList, Codes.Features.Approval, Codes.Features.AccJournalize, Codes.Features.Dashboard)]
public sealed class DetailModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    public ExpenseRequest R { get; private set; } = new();
    public GridModel Lines { get; } = new("lines") { Selectable = false };
    public GridModel Tasks { get; } = new("tasks") { Selectable = false };
    public GridModel History { get; } = new("history") { Selectable = false };

    public bool CanApprove { get; private set; }
    public bool CanJournalize { get; private set; }

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Expense" : ReturnUrl;

    public IActionResult OnGet()
    {
        var r = S.Expense.Get(Id);
        if (r is null)
        {
            FlashError = "対象の申請が見つかりません。";
            return Redirect(Back);
        }
        R = r;

        Lines.Col("LineNo", "No", 40, rightAlign: true).Date("ExpenseDate", "発生日").Col("Category", "費目", 120)
             .Col("Account", "勘定科目", 130).Col("Dept", "部門", 80).Col("Partner", "取引先", 120)
             .Col("Description", "摘要", 200).Col("Attendees", "参加者", 140).Money("Amount", "税込金額")
             .Money("TaxAmount", "消費税", 80).Money("Charge", "費用計上額").Col("Receipt", "領収書", 60).Col("Invoice", "適格", 50);
        foreach (var l in r.Lines)
        {
            var row = Lines.Add(l.LineNo, l.LineNo, l.ExpenseDate, l.CategoryName ?? "", $"{l.AccountCode} {l.AccountName}",
                l.DeptName ?? "", l.PartnerName ?? "", l.Description, l.Attendees ?? "", l.Amount, l.TaxAmount,
                l.ExpenseChargeAmount, l.HasReceipt ? "あり" : "なし", l.HasInvoiceReg ? "○" : "−");
            if (!l.HasReceipt) row.Css("Receipt", "text-warning");
            if (l.NonDeductibleTax > 0) row.Css("Invoice", "text-warning");
            if (!string.IsNullOrEmpty(l.ReceiptFileName))
                row.Href = $"/Expense/Detail?handler=Receipt&id={r.RequestId}&lineNo={l.LineNo}";
        }

        Tasks.Col("StepNo", "段階", 44, rightAlign: true).Col("StepName", "承認ステップ", 110)
             .Col("Approver", "承認者", 110).Col("Status", "状態", 80);
        foreach (var t in r.Tasks)
        {
            var row = Tasks.Add(null, t.StepNo, t.StepName, t.ActedByName ?? t.ApproverDisplay, t.StatusName);
            row.RowClass = t.Status switch
            {
                Codes.TaskApproved => "text-accent",
                Codes.TaskRejected => "text-danger",
                Codes.TaskReturned => "text-warning",
                Codes.TaskWaiting when t.StepNo == r.CurrentStepNo => "text-primary bold",
                _ => "text-sub",
            };
        }

        History.Col("ActedAt", "日時", 130).Col("Action", "操作", 80).Col("Actor", "実施者", 90).Col("Comment", "コメント", 240);
        foreach (var h in S.Expense.GetHistory(r.RequestId))
            History.Add(null, h.ActedAt.ToString("yyyy/MM/dd HH:mm"), h.ActionName, h.ActorName ?? "", h.Comment ?? "");

        var user = Me;
        CanApprove = r.Status == Codes.ReqPending
            && r.ApplicantUserId != user.UserId
            && r.Tasks.Any(t => t.StepNo == r.CurrentStepNo
                                && t.Status == Codes.TaskWaiting
                                && (user.IsAdmin
                                    || t.ApproverUserId == user.UserId
                                    || (t.ApproverType == Codes.ApproverRole && t.ApproverRole == user.RoleCode)));
        CanJournalize = user.IsAccountingStaff && r.Status == Codes.ReqApproved;
        return Page();
    }

    public string InfoText
    {
        get
        {
            var r = R;
            var advance = r.PaymentMethod == Codes.PayAdvance
                ? $"    仮払金額 {r.AdvanceAmount:N0} 円 ({(r.AdvanceDifference >= 0 ? $"追加支給 {r.AdvanceDifference:N0} 円" : $"返金 {-r.AdvanceDifference:N0} 円")})"
                : "";
            return $"申請者 : {r.ApplicantName} ({r.DeptName})     申請日 : {r.RequestDate:yyyy/MM/dd}     " +
                   $"支払方法 : {r.PaymentMethodName}{(r.PartnerName is null ? "" : $" / {r.PartnerName}")}{advance}\n" +
                   $"申請日時 : {r.SubmittedAt:yyyy/MM/dd HH:mm}     完了日時 : {(r.CompletedAt is null ? "-" : r.CompletedAt.Value.ToString("yyyy/MM/dd HH:mm"))}     " +
                   $"仕訳 : {(r.JournalNo ?? "未起票")}\n" +
                   $"備考 : {r.Remarks}";
        }
    }

    public string TotalsText
    {
        get
        {
            var nonDeductible = R.Lines.Sum(l => l.NonDeductibleTax);
            return $"税込合計 {R.TotalAmount:N0} 円      費用計上額 {R.TotalNet:N0} 円      控除対象消費税 {R.TotalTax:N0} 円" +
                   (nonDeductible > 0 ? $"      控除対象外消費税 {nonDeductible:N0} 円 (費用算入)" : "");
        }
    }

    public string BadgeClass => R.Status switch
    {
        Codes.ReqReturned => "warn",
        Codes.ReqRejected or Codes.ReqCanceled => "danger",
        Codes.ReqPaid or Codes.ReqJournalized => "ok",
        _ => "",
    };

    public IActionResult OnPostApprove(string? comment)
    {
        if (TryRun(() => S.Expense.Approve(Me, Id, comment))) FlashInfo = "承認しました。";
        return ReturnToSelf();
    }

    public IActionResult OnPostReturn(string? comment)
    {
        if (TryRun(() => S.Expense.Return(Me, Id, comment ?? ""))) FlashInfo = "差戻しました。";
        return ReturnToSelf();
    }

    public IActionResult OnPostReject(string? comment)
    {
        if (TryRun(() => S.Expense.Reject(Me, Id, comment ?? ""))) FlashInfo = "却下しました。";
        return ReturnToSelf();
    }

    /// <summary>領収書ファイルを開く (WinForms 版の「領収書を開く」)。</summary>
    public IActionResult OnGetReceipt(int lineNo)
    {
        var line = S.Expense.Get(Id)?.Lines.FirstOrDefault(l => l.LineNo == lineNo);
        if (line is null || string.IsNullOrEmpty(line.ReceiptFileName))
        {
            FlashError = "この明細には領収書ファイルが登録されていません。";
            return ReturnToSelf();
        }

        var path = Path.Combine(S.Settings.ReceiptFolder, line.ReceiptFileName);
        if (!System.IO.File.Exists(path))
        {
            FlashError = $"領収書ファイルが見つかりません。\n{path}";
            return Redirect($"/Expense/Detail?id={Id}&returnUrl={Uri.EscapeDataString(Back)}");
        }

        if (!new FileExtensionContentTypeProvider().TryGetContentType(path, out var type)) type = "application/octet-stream";
        return PhysicalFile(path, type);
    }
}
