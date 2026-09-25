using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Sales;

/// <summary>
/// 入金業務 (WinForms 版 ReceiptListView)。得意先からの入金を登録し、発行済みの請求書に充当して売掛金を消し込む。
/// 確定した時点で入金の仕訳を起票する。
/// </summary>
[Feature(Codes.Features.ArReceipt)]
public sealed class ReceiptsModel : KikanPageModel
{
    /// <summary>0=すべて / 1=未確定 / 2=確定 / 3=取消</summary>
    [BindProperty(SupportsGet = true)] public int Status { get; set; }
    [BindProperty(SupportsGet = true)] public string? PartnerCode { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }
    [BindProperty(SupportsGet = true)] public string? Keyword { get; set; }

    public static readonly string[] Statuses = { "すべて", "未確定", "確定", "取消" };

    public GridModel Grid { get; } = new();
    public List<Partner> Partners { get; private set; } = new();
    public List<Receipt> Rows { get; private set; } = new();
    public string Summary { get; private set; } = "";
    public string Outstanding { get; private set; } = "";
    public bool OutstandingOverdue { get; private set; }

    private string? SelectedStatus => Status switch
    {
        1 => Codes.RcpDraft,
        2 => Codes.RcpConfirmed,
        3 => Codes.RcpCanceled,
        _ => null,
    };

    public void OnGet() => Load();

    private void Load()
    {
        From ??= new DateTime(DateTime.Today.Year, 1, 1);
        To ??= DateTime.Today.AddMonths(3);
        Partners = S.Master.ListPartners();

        Rows = S.Receipt.Search(new BillingFilter
        {
            From = From.Value.Date,
            To = To.Value.Date,
            Status = SelectedStatus,
            PartnerCode = string.IsNullOrEmpty(PartnerCode) ? null : PartnerCode,
            Keyword = (Keyword ?? "").Trim(),
        });

        Grid.Col("ReceiptNo", "入金番号", 120).Col("Partner", "得意先", 170).Date("ReceiptDate", "入金日", 90)
            .Money("Amount", "入金額", 120).Money("Fee", "振込手数料", 110).Money("Applied", "消込額", 120)
            .Col("Account", "入金口座", 130).Col("Invoices", "消込した請求", 220).Col("Journal", "仕訳", 128)
            .Col("Status", "状態", 76);

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var r in Rows)
        {
            var details = S.Receipt.ListDetails(r.ReceiptId);
            r.Details = details;

            var invoices = details.Count == 0
                ? ""
                : string.Join(" / ", details.Select(d => d.InvoiceNo));

            var row = Grid.Add(r.ReceiptId,
                r.ReceiptNo, r.PartnerName ?? "", r.ReceiptDate,
                r.Amount, r.FeeAmount, r.AppliedTotal, r.DepositAccountName ?? "",
                invoices, r.JournalNo ?? "", r.StatusName);
            row.Label = $"{r.ReceiptNo} {r.PartnerName}";
            row.Href = $"/Sales/ReceiptEdit?id={r.ReceiptId}&returnUrl={back}";

            row.Css("Status", r.Status switch
            {
                Codes.RcpConfirmed => "text-accent",
                Codes.RcpCanceled => "text-sub",
                _ => "text-warning",
            });
        }

        var confirmed = Rows.Where(r => r.Status == Codes.RcpConfirmed).ToList();
        Summary = $"{Rows.Count} 件   確定 {confirmed.Count} 件 / {confirmed.Sum(r => r.Amount):N0} 円";

        try
        {
            var open = S.Invoice.Search(new BillingFilter
            {
                From = new DateTime(DateTime.Today.Year - 1, 1, 1),
                To = DateTime.Today.AddYears(1),
                OpenOnly = true,
            });
            var overdue = open.Where(i => i.IsOverdue).ToList();
            Outstanding = $"未回収の売掛金 {open.Count} 件 / {open.Sum(i => i.OutstandingAmount):N0} 円"
                + (overdue.Count > 0 ? $"   (期日超過 {overdue.Count} 件 / {overdue.Sum(i => i.OutstandingAmount):N0} 円)" : "");
            OutstandingOverdue = overdue.Count > 0;
        }
        catch (Exception)
        {
            Outstanding = "";
        }
    }

    /// <summary>
    /// [確定] の確認文と、確定できない状態のときの文言 (行ごと)。
    /// WinForms 版は行の状態を見てから確認を出すので、画面の中で同じ順に出す。
    /// </summary>
    public Dictionary<string, (bool CanConfirm, string Message)> ConfirmTexts =>
        Rows.ToDictionary(r => r.ReceiptId.ToString(), r => r.Status != Codes.RcpDraft
            ? (false, $"ステータスが「{r.StatusName}」の入金は確定できません。")
            : (true, $"{r.ReceiptNo} {r.PartnerName} {r.Amount:N0} 円\n\n"
                     + $"消込額 {r.AppliedTotal:N0} 円で確定します。仕訳を起票し、売掛金を消し込みます。よろしいですか?"));

    public IActionResult OnGetCsv()
    {
        Load();
        if (Grid.Rows.Count == 0)
        {
            FlashWarn = "出力する明細がありません。";
            return ReturnToSelf();
        }
        return Csv(Grid, "入金一覧");
    }

    /// <summary>確定 (仕訳は転記まで行う。WinForms 版と同じく postJournal: true)。</summary>
    public IActionResult OnPostConfirm(int id)
    {
        var r = TryGet(() => S.Receipt.Get(id, withDetails: false));
        if (r is not null && r.Status != Codes.RcpDraft)
        {
            FlashWarn = $"ステータスが「{r.StatusName}」の入金は確定できません。";
            return ReturnToSelf();
        }

        if (TryRun(() => S.Receipt.Confirm(Me, id, postJournal: true)))
            FlashInfo = "確定しました。仕訳を起票し、請求書の入金状況を更新しました。";
        return ReturnToSelf();
    }

    /// <summary>確定取消 (理由必須)。</summary>
    public IActionResult OnPostCancelConfirm(int id, string? comment)
    {
        if (TryRun(() => S.Receipt.CancelConfirm(Me, id, comment ?? "")))
            FlashInfo = "確定を取り消しました。";
        return ReturnToSelf();
    }

    public IActionResult OnPostDelete(int id)
    {
        TryRun(() => S.Receipt.Delete(Me, id));
        return ReturnToSelf();
    }
}
