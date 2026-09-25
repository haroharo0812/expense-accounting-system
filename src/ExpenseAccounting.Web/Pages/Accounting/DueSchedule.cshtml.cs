using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Accounting;

/// <summary>内訳の表と、その見出し (_DueDetail に渡す)。</summary>
public sealed record DueDetailView(GridModel Grid, string Head);

/// <summary>
/// 期日管理・資金繰り (WinForms 版 DueScheduleView)。
///
/// これから期日が来る入金と支払を 1 つに並べ、
/// 「いつ、いくら出入りするか」と「残高がどう動くか」を見る。
///
/// 上の集計で行を選ぶと、下にその内訳が出る (ドリルダウン)。
/// 集計と明細で条件を同じにしてあるので、合計は必ず一致する。
/// Web 版は、行を選ぶとハンドラ Detail から内訳を読み込んで下に出す。
/// </summary>
[Feature(Codes.Features.FinDueSchedule)]
public sealed class DueScheduleModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }

    /// <summary>0=月別 / 1=週別</summary>
    [BindProperty(SupportsGet = true)] public int Unit { get; set; }

    /// <summary>0=入金と支払 / 1=入金のみ / 2=支払のみ</summary>
    [BindProperty(SupportsGet = true)] public int Direction { get; set; }

    [BindProperty(SupportsGet = true)] public string? Partner { get; set; }

    /// <summary>期首の残高。</summary>
    [BindProperty(SupportsGet = true)] public decimal Opening { get; set; }

    public static readonly string[] Units = { "月別", "週別" };
    public static readonly string[] Directions = { "入金と支払", "入金のみ", "支払のみ" };

    public GridModel SummaryGrid { get; } = new("summary");
    public GridModel PartnerGrid { get; } = new("by-partner");
    public GridModel InstrumentGrid { get; } = new("by-instrument");

    public List<DueSummaryRow> SummaryRows { get; private set; } = new();
    public List<DuePartnerRow> PartnerRows { get; private set; } = new();
    public List<DueInstrumentRow> InstrumentRows { get; private set; } = new();
    public List<Partner> Partners { get; private set; } = new();

    public string Totals { get; private set; } = "";
    public string Alert { get; private set; } = "";
    public bool AlertOverdue { get; private set; }

    /// <summary>最初に出す内訳 (期間全体)。</summary>
    public DueDetailView? Detail { get; private set; }

    public void OnGet()
    {
        Load();
        Detail = BuildDetail(null, null);
    }

    private void Defaults()
    {
        From ??= new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
        To ??= From.Value.AddMonths(6);
    }

    /// <summary>画面の条件から、集計に渡す絞り込みを作る。</summary>
    private DueFilter CurrentFilter() => new()
    {
        From = From!.Value.Date,
        To = To!.Value.Date,
        Direction = Direction switch
        {
            1 => Codes.DueIn,
            2 => Codes.DueOut,
            _ => null,
        },
        PartnerCode = string.IsNullOrEmpty(Partner) ? null : Partner,
        Unit = Unit == 1 ? "WEEK" : "MONTH",
        OpeningBalance = Opening,
    };

    private void Load()
    {
        Defaults();

        try
        {
            Partners = S.Master.ListPartners();

            var f = CurrentFilter();
            SummaryRows = S.DueSchedule.Summary(f);
            PartnerRows = S.DueSchedule.ByPartner(f);
            InstrumentRows = S.DueSchedule.ByInstrument(f);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
        }

        /*--- 月別・週別 ---*/
        SummaryGrid.Col("Bucket", "期", 120).Col("InCount", "入金件数", 80, rightAlign: true).Money("InAmount", "入金", 130)
            .Col("OutCount", "支払件数", 80, rightAlign: true).Money("OutAmount", "支払", 130)
            .Money("NetAmount", "差引", 130).Money("Balance", "残高の見込み", 140);
        foreach (var s in SummaryRows)
        {
            var row = SummaryGrid.Add(s.Bucket.ToString("yyyy-MM-dd"), s.BucketName, s.InCount, s.InAmount, s.OutCount, s.OutAmount,
                s.NetAmount, s.Balance);
            row.Label = s.BucketName;
        }

        /*--- 取引先別 ---*/
        PartnerGrid.Col("Partner", "取引先", 220).Date("NextDue", "直近の期日", 110).Col("Count", "件数", 70, rightAlign: true)
            .Money("InAmount", "入金", 130).Money("OutAmount", "支払", 130).Money("NetAmount", "差引", 130);
        foreach (var p in PartnerRows)
        {
            var row = PartnerGrid.Add(p.PartnerCode ?? "-", p.PartnerName, p.NextDueDate, p.Count, p.InAmount, p.OutAmount, p.NetAmount);
            row.Label = p.PartnerName;
        }

        /*--- 決済手段別 ---*/
        InstrumentGrid.Col("Direction", "区分", 80).Col("Instrument", "決済手段", 150).Col("Count", "件数", 70, rightAlign: true)
            .Money("Amount", "金額", 140);
        foreach (var i in InstrumentRows)
        {
            var row = InstrumentGrid.Add($"{i.Direction}|{i.InstrumentType}", i.DirectionName, i.InstrumentName, i.Count, i.Amount);
            row.Label = $"{i.DirectionName} / {i.InstrumentName}";
        }

        var inTotal = SummaryRows.Sum(s => s.InAmount);
        var outTotal = SummaryRows.Sum(s => s.OutAmount);
        Totals = $"入金の予定 {inTotal:N0} 円 / 支払の予定 {outTotal:N0} 円 / " +
                 $"差引 {inTotal - outTotal:N0} 円 / " +
                 $"期末の見込み残高 {Opening + inTotal - outTotal:N0} 円";

        ShowAlerts();
    }

    /// <summary>期日が近いもの・過ぎたものを、上に一言で出す。</summary>
    private void ShowAlerts()
    {
        List<DueScheduleRow> alerts = new();
        try
        {
            alerts = S.DueSchedule.Alerts(DateTime.Today, S.Notes.AlertDays());
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
        }

        var overdue = alerts.Where(a => a.IsOverdue).ToList();
        var soon = alerts.Where(a => !a.IsOverdue).ToList();

        if (overdue.Count == 0 && soon.Count == 0)
        {
            Alert = "";
            return;
        }

        var parts = new List<string>();
        if (overdue.Count > 0)
            parts.Add($"期日を過ぎています : {overdue.Count} 件 ({overdue.Sum(a => a.Amount):N0} 円)");
        if (soon.Count > 0)
            parts.Add($"まもなく期日 : {soon.Count} 件 ({soon.Sum(a => a.Amount):N0} 円)");

        Alert = string.Join("　　", parts);
        AlertOverdue = overdue.Count > 0;
    }

    public string Subtitle =>
        $"{From:yyyy/MM/dd} 〜 {To:yyyy/MM/dd}　{Units[Math.Clamp(Unit, 0, 1)]}　{Directions[Math.Clamp(Direction, 0, 2)]}";

    protected override ReportSource? GetReport(string? which)
    {
        Load();
        return new ReportSource(SummaryGrid, ReportCatalog.DueSchedule, "期日管理・資金繰り", Subtitle);
    }

    /*================================================================
     * ドリルダウン
     *==============================================================*/

    /// <summary>
    /// 内訳。drill = summary (key = 期の初日) / partner (key = 取引先コード) / instrument (key = 区分|決済手段)。
    /// drill が無ければ期間全体。
    /// </summary>
    public IActionResult OnGetDetail(string? drill, string? key)
    {
        Defaults();
        return Partial("_DueDetail", BuildDetail(drill, key));
    }

    private DueDetailView BuildDetail(string? drill, string? key)
    {
        DueFilter? f = null;
        string? head = null;

        try
        {
            switch (drill)
            {
                case "summary" when DateTime.TryParse(key, out var bucket):
                {
                    f = CurrentFilter();
                    var s = S.DueSchedule.Summary(f).FirstOrDefault(x => x.Bucket.Date == bucket.Date);
                    f.From = bucket;
                    f.To = f.Unit == "WEEK" ? bucket.AddDays(6) : bucket.AddMonths(1).AddDays(-1);
                    head = $"{s?.BucketName ?? bucket.ToString("yyyy/MM/dd")} の内訳";
                    break;
                }
                case "partner":
                {
                    var code = string.IsNullOrEmpty(key) || key == "-" ? null : key;
                    f = CurrentFilter();
                    f.PartnerCode = code;
                    var p = S.DueSchedule.ByPartner(CurrentFilter()).FirstOrDefault(x => x.PartnerCode == code);
                    head = $"{p?.PartnerName ?? key} の内訳";
                    break;
                }
                case "instrument" when key?.Split('|') is [var dir, var inst]:
                {
                    f = CurrentFilter();
                    f.Direction = dir;
                    f.InstrumentType = inst;
                    head = $"{Codes.DueDirectionName(dir)} / {Codes.DueInstrumentName(inst)} の内訳";
                    break;
                }
            }
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
        }

        var rows = new List<DueScheduleRow>();
        var grid = new GridModel("detail") { Selectable = false };
        try
        {
            rows = S.DueSchedule.List(f ?? CurrentFilter());
        }
        catch (Exception ex)
        {
            grid.EmptyText = Describe(ex);
        }

        grid.Date("DueDate", "期日", 100).Col("Direction", "区分", 60).Col("SourceType", "種類", 70)
            .Col("SourceNo", "伝票番号", 150).Col("Partner", "取引先", 190).Col("Instrument", "決済手段", 110)
            .Money("Amount", "金額", 130).Col("Description", "内容", 260);

        foreach (var r in rows)
        {
            var row = grid.Add(null, r.DueDate, r.DirectionName, r.SourceTypeName, r.SourceNo, r.PartnerName,
                r.InstrumentName, r.Amount, r.Description);
            if (r.IsOverdue)
                foreach (var c in grid.Columns) row.Css(c.Name, "text-danger");
        }

        var text = f is null
            ? $"この期間の明細 {rows.Count} 件"
            : $"{head ?? "選んだ行"} — {rows.Count} 件 / 合計 {rows.Sum(r => r.Amount):N0} 円";

        return new DueDetailView(grid, text);
    }
}
