using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Procurement;

/// <summary>
/// 発注の一覧 (WinForms 版 PurchaseOrderListView)。発注確定 → 検収 と進め、検収の時点で費用計上の仕訳と債務を作る。
/// 作成した債務はそのまま「債務・支払管理」に現れる。
/// </summary>
[Feature(Codes.Features.ProcOrder)]
public sealed class OrdersModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public string? Status { get; set; }
    [BindProperty(SupportsGet = true)] public string? PartnerCode { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }
    [BindProperty(SupportsGet = true)] public string? Keyword { get; set; }

    public GridModel Grid { get; } = new();
    public RowAttrs Attrs { get; } = new("grid");
    public List<PurchaseOrder> Rows { get; private set; } = new();
    public List<Partner> Partners { get; private set; } = new();

    public static readonly (string? Code, string Name)[] Statuses =
    {
        (null, "すべて"), (Codes.PoDraft, "未発注"), (Codes.PoOrdered, "発注済"),
        (Codes.PoReceived, "検収済"), (Codes.PoCanceled, "取消"),
    };

    public void OnGet() => Load();

    private void Load()
    {
        From ??= new DateTime(DateTime.Today.Year, 1, 1);
        To ??= DateTime.Today.AddMonths(3);
        Partners = S.Master.ListPartners();

        Rows = S.Order.Search(new ProcurementFilter
        {
            From = From.Value.Date,
            To = To.Value.Date,
            Status = string.IsNullOrEmpty(Status) ? null : Status,
            PartnerCode = string.IsNullOrEmpty(PartnerCode) ? null : PartnerCode,
            Keyword = Keyword?.Trim() ?? "",
        });

        Grid.Col("OrderNo", "発注番号", 118).Col("Partner", "発注先", 145).Col("Title", "件名", 190)
            .Date("OrderDate", "発注日", 88).Date("Delivery", "納期", 88).Money("Amount", "税込金額", 110)
            .Col("Dept", "負担部門", 92).Col("Request", "根拠の申請", 118).Col("Quotation", "見積", 118)
            .Date("Received", "検収日", 88).Col("Journal", "仕訳", 128).Col("Status", "状態", 70);

        var back = Uri.EscapeDataString(CurrentUrl);
        var required = S.Order.RequestRequiredAmount;
        foreach (var o in Rows)
        {
            var row = Grid.Add(o.PurchaseOrderId, o.OrderNo, o.PartnerName ?? "", o.Title, o.OrderDate,
                o.DeliveryDate, o.Amount, o.DeptName ?? "", o.RequestNo ?? "", o.QuotationNo ?? "",
                o.ReceivedDate, o.JournalNo ?? "", o.StatusName);
            row.Label = $"{o.OrderNo} {o.PartnerName}";
            row.Href = $"/Procurement/OrderEdit?id={o.PurchaseOrderId}&returnUrl={back}";
            row.Css("Status", o.Status switch
            {
                Codes.PoOrdered => "text-warning",
                Codes.PoReceived => "text-accent",
                Codes.PoCanceled => "text-sub",
                _ => "",
            });

            /* 発注確定の確認文 (根拠の申請が無いときは注意を足す。WinForms 版 Place と同じ) */
            var message = $"{o.OrderNo} {o.PartnerName} {o.Amount:N0} 円\n\nこの内容で発注を確定しますか?";
            if (o.RequestNo is null)
                message += $"\n\n※ 根拠の申請に紐づいていません ({required:N0} 円以上は紐づけが必要です)。";
            Attrs.Set(o.PurchaseOrderId, "place", message);
        }
    }

    public string Summary
    {
        get
        {
            var open = Rows.Where(o => o.Status == Codes.PoOrdered).ToList();
            return $"{Rows.Count} 件   未検収 {open.Count} 件 / {open.Sum(o => o.Amount):N0} 円";
        }
    }

    public IActionResult OnGetCsv()
    {
        Load();
        if (Grid.Rows.Count == 0)
        {
            FlashWarn = "出力する明細がありません。";
            return ReturnToSelf();
        }
        return Csv(Grid, "発注一覧");
    }

    /*================================================================
     * 操作
     *==============================================================*/

    public IActionResult OnPostPlace(int id)
    {
        if (TryRun(() => S.Order.PlaceOrder(Me, id)))
            FlashInfo = "発注を確定しました。納品後に「検収」を実行すると費用が計上されます。";
        return ReturnToSelf();
    }

    public IActionResult OnPostWithdraw(int id, string? comment)
    {
        TryRun(() => S.Order.WithdrawOrder(Me, id, comment?.Trim() ?? ""));
        return ReturnToSelf();
    }

    public IActionResult OnPostCancelReceipt(int id, string? comment)
    {
        if (TryRun(() => S.Order.CancelReceipt(Me, id, comment?.Trim() ?? "")))
            FlashInfo = "検収を取り消しました。";
        return ReturnToSelf();
    }

    public IActionResult OnPostCancel(int id, string? comment)
    {
        TryRun(() => S.Order.Cancel(Me, id, comment?.Trim() ?? ""));
        return ReturnToSelf();
    }

    public IActionResult OnPostDelete(int id)
    {
        TryRun(() => S.Order.Delete(Me, id));
        return ReturnToSelf();
    }
}
