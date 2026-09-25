using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Construction;

/// <summary>
/// 発注書の発行と、注文請書の受領管理 (WinForms 版 AcceptanceView + AcceptanceIssueForm + AcceptanceReceiveForm)。
///
/// EDI に対応できない外注先が相手でも、発注書を紙やメールで渡し、
/// 返ってきた請書を受け取った記録を残せるようにする。
/// 期限を過ぎているものは赤く出て、督促の対象になる。
///
/// ・「発注書の発行」「請書の受領」の小さなダイアログは、選んだ行を URL (Issue / Receive) で受け取り、
///   画面の上に入力欄を出す形にした。
/// ・「発注書を印刷」は WinForms 版がブラウザーで開いていた注文書 HTML を、新しいタブで返す。
/// </summary>
[Feature(Codes.Features.ConstAcceptance)]
public sealed class AcceptanceModel : KikanPageModel
{
    /// <summary>0=すべて 1=未受領 2=受領済 3=差戻し 4=省略。</summary>
    [BindProperty(SupportsGet = true)] public int Status { get; set; }
    [BindProperty(SupportsGet = true)] public bool OverdueOnly { get; set; }

    /// <summary>発注書を発行する発注 (発注 ID)。</summary>
    [BindProperty(SupportsGet = true)] public int? Issue { get; set; }

    /// <summary>請書を受領する記録 (請書 ID)。</summary>
    [BindProperty(SupportsGet = true)] public int? Receive { get; set; }

    /* 発行 (AcceptanceIssueForm) */
    [BindProperty] public string? SendMethod { get; set; }
    [BindProperty] public DateTime SentDate { get; set; } = DateTime.Today;
    [BindProperty] public DateTime DueDate { get; set; } = DateTime.Today.AddDays(14);

    /* 受領 (AcceptanceReceiveForm) */
    [BindProperty] public DateTime ReceivedDate { get; set; } = DateTime.Today;
    [BindProperty] public string? ReceiveMethod { get; set; }
    [BindProperty] public string? AcceptedAmount { get; set; }
    [BindProperty] public string? Remarks { get; set; }

    public static readonly string[] StatusItems = { "すべて", "未受領", "受領済", "差戻し", "省略" };

    public static readonly string[] SendMethods =
        { Codes.SendPrint, Codes.SendMail, Codes.SendEmail, Codes.SendFax, Codes.SendEdi };

    public static readonly string[] ReceiveMethods =
        { Codes.RecvPaper, Codes.RecvEmail, Codes.RecvFax, Codes.RecvSeal };

    public GridModel Grid { get; } = new();
    public GridModel PendingGrid { get; } = new("pending") { SelectName = "orderId" };
    public List<OrderAcceptance> Rows { get; private set; } = new();
    public List<(int OrderId, string OrderNo, string PartnerName, string Title, DateTime OrderDate, decimal Amount)> Orders { get; private set; } = new();

    public string SummaryText { get; private set; } = "";

    /* 入力欄を出している対象 */
    public (int OrderId, string OrderNo, string PartnerName, string Title, DateTime OrderDate, decimal Amount)? IssueOrder { get; private set; }
    public OrderAcceptance? ReceiveRow { get; private set; }

    public IActionResult OnGet()
    {
        Load();

        if (Issue is { } orderId)
        {
            var order = Orders.FirstOrDefault(o => o.OrderId == orderId);
            if (order.OrderId == 0)
            {
                FlashWarn = "下の「発注書をまだ出していない発注」から 1 件選んでください。";
                return Redirect(FilterUrl);
            }
            IssueOrder = order;
            SendMethod = SendMethods[0];
            SentDate = DateTime.Today;
            DueDate = DateTime.Today.AddDays(14);
            PendingGrid.SelectedKey = orderId.ToString();
        }
        else if (Receive is { } accId)
        {
            var a = Rows.FirstOrDefault(r => r.AcceptanceId == accId) ?? S.Acceptance.Get(accId);
            if (a is null)
            {
                FlashWarn = "請書を選んでください。";
                return Redirect(FilterUrl);
            }
            if (a.Status == Codes.AccReceived)
            {
                FlashInfo = "既に受領済みです。";
                return Redirect(FilterUrl);
            }
            ReceiveRow = a;
            ReceivedDate = DateTime.Today;
            ReceiveMethod = ReceiveMethods[0];
            AcceptedAmount = Math.Clamp(a.OrderAmount, 0, 999999999999m).ToString("0");
            Grid.SelectedKey = accId.ToString();
        }

        return Page();
    }

    private void Load()
    {
        Rows = S.Acceptance.Search(new AcceptanceFilter
        {
            Status = Status switch
            {
                1 => Codes.AccWaiting,
                2 => Codes.AccReceived,
                3 => Codes.AccRejected,
                4 => Codes.AccWaived,
                _ => null,
            },
            OverdueOnly = OverdueOnly,
        });

        Grid.Col("OrderNo", "発注番号", 130).Col("Partner", "外注先", 200).Col("Title", "件名", 240)
            .Col("OrderDate", "発注日", 100).Money("Amount", "発注額", 130).Col("Send", "送付方法", 110)
            .Col("Sent", "送付日", 100).Col("Due", "返送期限", 170).Col("Status", "請書", 80)
            .Col("Received", "受領日", 100).Col("Method", "受領方法", 90).Money("Accepted", "請書金額", 130)
            .Money("Diff", "差額", 110).Col("Reminder", "督促", 60, rightAlign: true);

        foreach (var a in Rows)
        {
            var row = Grid.Add(a.AcceptanceId, a.OrderNo, a.PartnerName ?? "", a.OrderTitle ?? "",
                a.OrderDate?.ToString("yyyy/MM/dd") ?? "", a.OrderAmount,
                a.SendMethodName, a.SentDate?.ToString("yyyy/MM/dd") ?? "",
                a.DueText, a.StatusName,
                a.ReceivedDate?.ToString("yyyy/MM/dd") ?? "", a.ReceiveMethodName,
                a.Status == Codes.AccReceived ? a.AcceptedAmount : (decimal?)null,
                a.Status == Codes.AccReceived && a.AmountDiff != 0 ? a.AmountDiff : (decimal?)null,
                a.ReminderCount == 0 ? "" : a.ReminderCount.ToString());
            row.Label = $"{a.PartnerName} へ {a.OrderNo}";
            row.Href = $"{FilterUrl}&Receive={a.AcceptanceId}";

            if (a.IsOverdue) row.Css("Due", "text-danger bold");
            if (a.HasAmountGap) row.Css("Diff", "text-danger");

            row.Css("Status", a.Status switch
            {
                Codes.AccReceived => "text-accent",
                Codes.AccRejected => "text-warning",
                Codes.AccWaived => "text-sub",
                _ => "",
            });
        }

        /*--- まだ発注書を出していないもの ---*/
        Orders = S.Acceptance.ListOrdersWithoutAcceptance();
        PendingGrid.Col("OrderNo", "発注番号", 130).Col("Partner", "外注先", 200).Col("Title", "件名", 300)
            .Col("Date", "発注日", 100).Money("Amount", "発注額", 130);
        foreach (var o in Orders)
        {
            var row = PendingGrid.Add(o.OrderId, o.OrderNo, o.PartnerName, o.Title,
                o.OrderDate.ToString("yyyy/MM/dd"), o.Amount);
            row.Label = o.OrderNo;
            row.Href = $"{FilterUrl}&Issue={o.OrderId}";
        }

        var overdue = Rows.Count(a => a.IsOverdue);
        var gap = Rows.Count(a => a.HasAmountGap);
        SummaryText = $"{Rows.Count} 件 ／ 期限切れ {overdue} 件" +
                      (gap > 0 ? $" ／ 金額が違うもの {gap} 件" : "") +
                      $" ／ 発注書未発行 {Orders.Count} 件";
    }

    public string FilterUrl => $"/Construction/Acceptance?Status={Status}&OverdueOnly={(OverdueOnly ? "true" : "false")}";

    /*================================================================
     * 操作
     *==============================================================*/

    /// <summary>まだ発注書を出していない発注から、請書の管理を始める。</summary>
    public IActionResult OnPostIssue(int orderId)
    {
        var method = SendMethods.Contains(SendMethod) ? SendMethod! : SendMethods[0];
        TryRun(() => S.Acceptance.Issue(Me, orderId, method, SentDate.Date, DueDate.Date));
        return Redirect(FilterUrl);
    }

    /// <summary>発注書を印刷用の HTML にして返す (ブラウザーの印刷から紙または PDF で出力する)。</summary>
    public IActionResult OnGetPrintOrder(int? acceptanceId, int? orderId)
    {
        var id = acceptanceId is { } a ? S.Acceptance.Get(a)?.PurchaseOrderId : orderId;
        if (id is not { } purchaseOrderId)
        {
            FlashWarn = "発注を 1 件選んでください。";
            return Redirect(FilterUrl);
        }

        try
        {
            var html = S.Acceptance.BuildOrderSheetHtml(purchaseOrderId);
            return Content(html, "text/html; charset=utf-8");
        }
        catch (Exception ex)
        {
            FlashError = Describe(ex);
            return Redirect(FilterUrl);
        }
    }

    public IActionResult OnPostReceive(int id)
    {
        var a = S.Acceptance.Get(id);
        if (a is null) { FlashWarn = "請書を選んでください。"; return Redirect(FilterUrl); }
        if (a.Status == Codes.AccReceived) { FlashInfo = "既に受領済みです。"; return Redirect(FilterUrl); }

        var method = ReceiveMethods.Contains(ReceiveMethod) ? ReceiveMethod! : ReceiveMethods[0];
        var amount = Math.Clamp(ParseDecimal(AcceptedAmount), 0, 999999999999m);
        var remarks = string.IsNullOrWhiteSpace(Remarks) ? null : Remarks.Trim();

        if (TryRun(() => S.Acceptance.Receive(Me, a.AcceptanceId, ReceivedDate.Date, method, amount, null, remarks)))
        {
            if (Math.Abs(amount - a.OrderAmount) >= 1m)
            {
                FlashWarn = $"請書の金額 ({amount:N0} 円) が発注額 ({a.OrderAmount:N0} 円) と違います。\n" +
                            "外注先に確認し、必要なら発注を直してください。";
            }
        }
        return Redirect(FilterUrl);
    }

    public IActionResult OnPostReject(int id, string? comment)
    {
        TryRun(() => S.Acceptance.Reject(Me, id, comment ?? ""));
        return Redirect(FilterUrl);
    }

    public IActionResult OnPostWaive(int id, string? comment)
    {
        TryRun(() => S.Acceptance.Waive(Me, id, comment ?? ""));
        return Redirect(FilterUrl);
    }

    public IActionResult OnPostRemind(int id)
    {
        TryRun(() => S.Acceptance.Remind(Me, id));
        return Redirect(FilterUrl);
    }

    private static decimal ParseDecimal(string? s) =>
        decimal.TryParse((s ?? "").Replace(",", "").Trim(), out var v) ? v : 0m;
}
