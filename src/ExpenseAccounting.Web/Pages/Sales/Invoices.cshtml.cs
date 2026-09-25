using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Sales;

/// <summary>
/// 請求業務 (WinForms 版 InvoiceListView)。請求書を作成し、発行することで売上と売掛金を計上する。
/// 発行した請求書は入金業務で消し込む。
/// </summary>
[Feature(Codes.Features.ArInvoice)]
public sealed class InvoicesModel : KikanPageModel
{
    /// <summary>0=すべて / 1=未発行 / 2=発行済 / 3=一部入金 / 4=入金済 / 5=取消</summary>
    [BindProperty(SupportsGet = true)] public int Status { get; set; }
    [BindProperty(SupportsGet = true)] public string? PartnerCode { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }
    [BindProperty(SupportsGet = true)] public string? Keyword { get; set; }
    [BindProperty(SupportsGet = true)] public bool Overdue { get; set; }

    public static readonly string[] Statuses = { "すべて", "未発行", "発行済", "一部入金", "入金済", "取消" };

    public GridModel Grid { get; } = new();
    public List<Partner> Partners { get; private set; } = new();
    public List<Invoice> Rows { get; private set; } = new();
    public string Summary { get; private set; } = "";

    private string? SelectedStatus => Status switch
    {
        1 => Codes.InvDraft,
        2 => Codes.InvIssued,
        3 => Codes.InvPartial,
        4 => Codes.InvPaid,
        5 => Codes.InvCanceled,
        _ => null,
    };

    public void OnGet() => Load();

    private void Load()
    {
        From ??= new DateTime(DateTime.Today.Year, 1, 1);
        To ??= DateTime.Today.AddMonths(3);
        Partners = S.Master.ListPartners();

        Rows = S.Invoice.Search(new BillingFilter
        {
            From = From.Value.Date,
            To = To.Value.Date,
            Status = SelectedStatus,
            PartnerCode = string.IsNullOrEmpty(PartnerCode) ? null : PartnerCode,
            Keyword = (Keyword ?? "").Trim(),
            OverdueOnly = Overdue,
        });

        Grid.Col("InvoiceNo", "請求番号", 134).Col("Partner", "得意先", 158).Col("Title", "件名", 196)
            .Date("InvoiceDate", "請求日", 88).Date("DueDate", "入金期日", 88)
            .Money("Amount", "請求額 (税込)", 118).Money("Received", "入金済", 108).Money("Outstanding", "残額", 108)
            .Col("Dept", "計上部門", 92).Col("Journal", "仕訳", 128).Col("Status", "状態", 76);

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var inv in Rows)
        {
            var row = Grid.Add(inv.InvoiceId,
                inv.InvoiceNo, inv.PartnerName ?? "", inv.Title,
                inv.InvoiceDate, inv.DueDate,
                inv.Amount, inv.ReceivedAmount, inv.OutstandingAmount,
                inv.DeptName ?? "", inv.JournalNo ?? "", inv.StatusName);
            row.Label = $"{inv.InvoiceNo} {inv.PartnerName}";
            row.Href = $"/Sales/InvoiceEdit?id={inv.InvoiceId}&returnUrl={back}";

            row.Css("Status", inv.Status switch
            {
                Codes.InvIssued => "text-warning",
                Codes.InvPartial => "text-warning",
                Codes.InvPaid => "text-accent",
                Codes.InvCanceled => "text-sub",
                _ => "",
            });
            if (inv.IsOverdue) row.Css("DueDate", "text-danger");
        }

        var open = Rows.Where(r => r.IsOpen).ToList();
        var overdue = open.Where(r => r.IsOverdue).ToList();
        Summary = $"{Rows.Count} 件   未入金 {open.Count} 件 / {open.Sum(r => r.OutstandingAmount):N0} 円"
            + (overdue.Count > 0 ? $"   (うち期日超過 {overdue.Count} 件 / {overdue.Sum(r => r.OutstandingAmount):N0} 円)" : "");
    }

    /// <summary>帳票の副題 (WinForms 版と同じ : 期間・状態・得意先)。</summary>
    public string Subtitle
    {
        get
        {
            var partner = Partners.FirstOrDefault(p => p.PartnerCode == PartnerCode)?.ToString() ?? "すべて";
            return $"{From:yyyy/MM/dd} 〜 {To:yyyy/MM/dd}　{Statuses[Math.Clamp(Status, 0, Statuses.Length - 1)]}　{partner}";
        }
    }

    protected override ReportSource? GetReport(string? which)
    {
        Load();
        return new ReportSource(Grid, ReportCatalog.InvoiceList, "請求一覧", Subtitle);
    }

    public IActionResult OnGetCsv()
    {
        Load();
        if (Grid.Rows.Count == 0)
        {
            FlashWarn = "出力する明細がありません。";
            return ReturnToSelf();
        }
        return Csv(Grid, "請求一覧");
    }

    /// <summary>発行取消 (理由必須)。</summary>
    public IActionResult OnPostCancelIssue(int id, string? comment)
    {
        if (TryRun(() => S.Invoice.CancelIssue(Me, id, comment ?? "")))
            FlashInfo = "発行を取り消しました。";
        return ReturnToSelf();
    }

    /// <summary>請求取消 (理由必須)。</summary>
    public IActionResult OnPostCancel(int id, string? comment)
    {
        TryRun(() => S.Invoice.Cancel(Me, id, comment ?? ""));
        return ReturnToSelf();
    }

    public IActionResult OnPostDelete(int id)
    {
        TryRun(() => S.Invoice.Delete(Me, id));
        return ReturnToSelf();
    }
}
