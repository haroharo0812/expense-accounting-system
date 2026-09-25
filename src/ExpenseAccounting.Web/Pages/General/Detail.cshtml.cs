using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.General;

/// <summary>
/// 汎用申請の詳細表示。承認者はここから承認・差戻し・却下を行う (WinForms 版 GeneralRequestDetailForm)。
/// 申請一覧のほか、ダッシュボード・承認待ちからも開かれる。
/// </summary>
[Feature(Codes.Features.GeneralList, Codes.Features.Approval, Codes.Features.Dashboard)]
public sealed class DetailModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int Id { get; set; }
    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    public GeneralRequest R { get; private set; } = new();
    public RequestType Kind { get; private set; } = new();

    /// <summary>入力項目 (項目・内容)。</summary>
    public GridModel Values { get; } = new("values") { Selectable = false, EmptyText = "入力項目はありません。" };

    /// <summary>この申請に紐づく見積・発注。</summary>
    public GridModel Procurement { get; } = new("procurement") { Selectable = false, EmptyText = "紐づく見積・発注はありません。" };

    public GridModel Tasks { get; } = new("tasks") { Selectable = false };
    public GridModel History { get; } = new("history") { Selectable = false };

    public bool CanApprove { get; private set; }

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/General" : ReturnUrl;

    public IActionResult OnGet()
    {
        var r = S.General.Get(Id);
        var type = r is null ? null : S.General.GetType(r.RequestTypeCode);
        if (r is null || type is null)
        {
            FlashWarn = "対象の申請が見つかりません。";
            return Redirect(Back);
        }
        R = r;
        Kind = type;

        Values.Col("Field", "項目", 180).Col("Value", "内容", 460);
        foreach (var f in type.Fields.OrderBy(x => x.DisplayOrder))
        {
            r.Values.TryGetValue(f.FieldNo, out var v);
            var row = Values.Add(null, f.FieldName, v ?? "");
            if (f.IsRequired) row.Css("Field", "bold");
        }

        Tasks.Col("StepNo", "段階", 44, rightAlign: true).Col("StepName", "承認ステップ", 120)
             .Col("Approver", "承認者", 120).Col("Status", "状態", 80);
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

        History.Col("ActedAt", "日時", 130).Col("Action", "操作", 70).Col("Actor", "実施者", 90).Col("Comment", "コメント", 260);
        foreach (var h in S.General.GetHistory(r.RequestId))
            History.Add(null, h.ActedAt.ToString("yyyy/MM/dd HH:mm"), h.ActionName, h.ActorName ?? "", h.Comment ?? "");

        LoadProcurement(r.RequestId);

        var user = Me;
        CanApprove = r.Status == Codes.ReqPending
            && r.ApplicantUserId != user.UserId
            && r.Tasks.Any(t => t.StepNo == r.CurrentStepNo
                                && t.Status == Codes.TaskWaiting
                                && ApprovalRouteBuilder.CanAct(user, t.ApproverType, t.ApproverRole, t.ApproverUserId));
        return Page();
    }

    /// <summary>この申請に紐づく見積と発注をまとめて表示する。</summary>
    private void LoadProcurement(int requestId)
    {
        Procurement.Col("Kind", "区分", 58).Col("No", "番号", 132).Col("Partner", "取引先", 150)
            .Money("Amount", "税込金額", 100).Date("Date", "日付", 86).Col("Status", "状態", 72).Col("Note", "備考", 204);

        foreach (var q in S.Quotation.ListByRequest(requestId))
        {
            var row = Procurement.Add(null, "見積", q.QuotationNo, q.PartnerName ?? "", q.Amount,
                q.QuotationDate, q.StatusName, q.DecisionReason ?? q.ValidUntilText);
            if (q.IsAdopted)
            {
                row.RowClass = "bold";
                row.Css("Status", "text-accent");
            }
        }

        foreach (var o in S.Order.ListByRequest(requestId))
        {
            var row = Procurement.Add(null, "発注", o.OrderNo, o.PartnerName ?? "", o.Amount,
                o.OrderDate, o.StatusName,
                o.ReceivedDate is { } d ? $"検収 {d:yyyy/MM/dd}  仕訳 {o.JournalNo}" : o.Remarks ?? "");
            row.Css("Kind", "text-primary");
            row.Css("Status", o.Status switch
            {
                Codes.PoReceived => "text-accent",
                Codes.PoOrdered => "text-warning",
                Codes.PoCanceled => "text-sub",
                _ => "",
            });
        }
    }

    public string InfoText
    {
        get
        {
            var r = R;
            return $"申請者 : {r.ApplicantName} ({r.DeptName})     申請日 : {r.RequestDate:yyyy/MM/dd}" +
                   (Kind.HasAmount ? $"     {Kind.AmountCaption} : {r.Amount:N0} 円" : "") + "\n" +
                   $"申請日時 : {r.SubmittedAt:yyyy/MM/dd HH:mm}     完了日時 : {(r.CompletedAt is null ? "-" : r.CompletedAt.Value.ToString("yyyy/MM/dd HH:mm"))}     " +
                   $"備考 : {r.Remarks}";
        }
    }

    /// <summary>状態の色 (WinForms 版のバッジの背景色に合わせる)。</summary>
    public string BadgeClass => R.Status switch
    {
        Codes.ReqReturned => "warn",
        Codes.ReqRejected or Codes.ReqCanceled => "danger",
        Codes.ReqApproved => "ok",
        Codes.ReqPending => "",
        _ => "muted",
    };

    public IActionResult OnPostApprove(string? comment)
    {
        if (TryRun(() => S.General.Approve(Me, Id, comment))) FlashInfo = "承認しました。";
        return ReturnToSelf();
    }

    public IActionResult OnPostReturn(string? comment)
    {
        if (TryRun(() => S.General.Return(Me, Id, comment ?? ""))) FlashInfo = "差戻しました。";
        return ReturnToSelf();
    }

    public IActionResult OnPostReject(string? comment)
    {
        if (TryRun(() => S.General.Reject(Me, Id, comment ?? ""))) FlashInfo = "却下しました。";
        return ReturnToSelf();
    }
}
