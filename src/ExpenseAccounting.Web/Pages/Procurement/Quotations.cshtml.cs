using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Procurement;

/// <summary>
/// 見積の一覧 (WinForms 版 QuotationListView)。申請ごとに相見積を並べて比較し、1件を採用する。
/// 採用した見積からは、そのまま発注を作成できる。
/// </summary>
[Feature(Codes.Features.ProcQuotation)]
public sealed class QuotationsModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public string? Status { get; set; }
    [BindProperty(SupportsGet = true)] public string? PartnerCode { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }
    [BindProperty(SupportsGet = true)] public string? Keyword { get; set; }
    [BindProperty(SupportsGet = true)] public bool Mine { get; set; }

    /// <summary>「申請内で比較」で選んだ見積 (同じ申請の見積だけを並べる)。</summary>
    [BindProperty(SupportsGet = true, Name = "compare")] public int? Compare { get; set; }

    public GridModel Grid { get; } = new();
    public RowAttrs Attrs { get; } = new("grid");
    public List<Quotation> Rows { get; private set; } = new();
    public List<Partner> Partners { get; private set; } = new();
    public string Summary { get; private set; } = "";

    /// <summary>比較できなかった理由 (WinForms 版の Ui.Warn)。</summary>
    public string? CompareWarn { get; private set; }

    public static readonly (string? Code, string Name)[] Statuses =
    {
        (null, "すべて"), (Codes.QuoDraft, "下書き"), (Codes.QuoReceived, "入手済"),
        (Codes.QuoAdopted, "採用"), (Codes.QuoRejected, "不採用"),
    };

    public void OnGet() => Load();

    private void Load()
    {
        From ??= new DateTime(DateTime.Today.Year, 1, 1);
        To ??= DateTime.Today.AddMonths(3);
        Partners = S.Master.ListPartners();

        /* 申請内で比較 : 同じ申請に紐づく見積だけを抜き出して並べる */
        if (Compare is { } cid)
        {
            var q = S.Quotation.Get(cid, withLines: false);
            if (q is null)
            {
                CompareWarn = "対象の見積を選択してください。";
            }
            else if (q.RequestId is not { } reqId)
            {
                CompareWarn = "この見積は申請に紐づいていません。比較するには申請に紐づけてください。";
            }
            else
            {
                Rows = S.Quotation.ListByRequest(reqId);
                Render();
                var cheapest = Rows.Where(x => x.Status != Codes.QuoRejected).OrderBy(x => x.Amount).FirstOrDefault();
                Summary = $"申請 {q.RequestNo} の見積 {Rows.Count} 件"
                    + (cheapest is null ? "" : $"   最安 {cheapest.PartnerName} {cheapest.Amount:N0} 円");
                Grid.SelectedKey = cid.ToString();
                return;
            }
        }

        Rows = S.Quotation.Search(new ProcurementFilter
        {
            From = From.Value.Date,
            To = To.Value.Date,
            Status = string.IsNullOrEmpty(Status) ? null : Status,
            PartnerCode = string.IsNullOrEmpty(PartnerCode) ? null : PartnerCode,
            Keyword = Keyword?.Trim() ?? "",
            CreatedByUserId = Mine ? Me.UserId : null,
        });
        Render();
        Summary = $"{Rows.Count} 件   採用 {Rows.Count(r => r.IsAdopted)} 件";
    }

    private void Render()
    {
        Grid.Col("QuotationNo", "見積番号", 130).Col("Partner", "取引先", 170).Col("Title", "件名", 240)
            .Date("Date", "見積日").Col("Valid", "有効期限", 130).Money("Amount", "税込金額", 120)
            .Money("Net", "税抜", 110).Col("Delivery", "納期", 70).Col("Request", "紐づく申請", 130)
            .Col("Status", "状態", 80);

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var q in Rows)
        {
            var row = Grid.Add(q.QuotationId, q.QuotationNo, q.PartnerName ?? "", q.Title, q.QuotationDate,
                q.ValidUntilText, q.Amount, q.NetAmount, q.DeliveryText, q.RequestNo ?? "", q.StatusName);
            row.Label = $"{q.QuotationNo} {q.PartnerName} {q.Amount:N0} 円";
            row.Href = $"/Procurement/QuotationEdit?id={q.QuotationId}&returnUrl={back}";
            row.Css("Status", q.Status switch
            {
                Codes.QuoAdopted => "text-accent",
                Codes.QuoRejected => "text-sub",
                _ => "",
            });
            if (q.IsAdopted) row.RowClass = "bold";
            if (q.IsExpired && !q.IsAdopted) row.Css("Valid", "text-danger");

            /* 採用の確認文 (WinForms 版 Adopt と同じ組み立て) */
            var message = $"{q.QuotationNo} {q.PartnerName} {q.Amount:N0} 円\n\n";
            if (q.RequestId is not null)
                message += "この見積を採用します。同じ申請の他の見積は不採用になります。\n\n";
            if (q.IsExpired)
                message += "※ 有効期限を過ぎています。採用する理由を入力してください。\n\n";
            message += "採用の理由 (任意)";

            Attrs.Set(q.QuotationId, "adopt", message)
                 .Set(q.QuotationId, "adoptReq", q.IsExpired)
                 .Set(q.QuotationId, "reset", $"{q.QuotationNo}\n\n採用・不採用の判断を取り消して「入手済」に戻しますか?")
                 .Set(q.QuotationId, "del", $"{q.QuotationNo} {q.PartnerName}\n\nこの見積を削除しますか? 元に戻せません。");
        }
    }

    /// <summary>「申請内で比較」の URL (いまの検索条件に compare= を足す)。</summary>
    public string CompareUrlBase
    {
        get
        {
            var query = Request.Query
                .Where(q => !string.Equals(q.Key, "handler", StringComparison.OrdinalIgnoreCase)
                         && !string.Equals(q.Key, "compare", StringComparison.OrdinalIgnoreCase))
                .Select(q => new KeyValuePair<string, string?>(q.Key, q.Value.ToString()));
            var qs = QueryString.Create(query).ToUriComponent();
            return Request.Path + (qs.Length == 0 ? "?" : qs + "&") + "compare=";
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
        return Csv(Grid, "見積一覧");
    }

    /*================================================================
     * 操作 (処理のあとは検索条件どおりの一覧に戻す。WinForms 版の ReloadData)
     *==============================================================*/

    public IActionResult OnPostAdopt(int id, string? comment)
    {
        var q = S.Quotation.Get(id, withLines: false);
        if (q is null)
        {
            FlashWarn = "対象の見積を選択してください。";
            return ReturnToSelf(new { compare = "" });
        }
        if (q.IsExpired && string.IsNullOrWhiteSpace(comment))
        {
            FlashWarn = "※ 有効期限を過ぎています。採用する理由を入力してください。";
            return ReturnToSelf(new { compare = "" });
        }

        if (TryRun(() => S.Quotation.Adopt(Me, id, comment?.Trim() ?? "")))
            FlashInfo = "採用しました。「発注を作成」から発注に進めます。";
        return ReturnToSelf(new { compare = "" });
    }

    public IActionResult OnPostReject(int id, string? comment)
    {
        TryRun(() => S.Quotation.Reject(Me, id, comment?.Trim() ?? ""));
        return ReturnToSelf(new { compare = "" });
    }

    public IActionResult OnPostReset(int id)
    {
        TryRun(() => S.Quotation.ResetDecision(Me, id));
        return ReturnToSelf(new { compare = "" });
    }

    public IActionResult OnPostDelete(int id)
    {
        TryRun(() => S.Quotation.Delete(Me, id));
        return ReturnToSelf(new { compare = "" });
    }
}
