using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Manufacturing;

/// <summary>
/// 設備負荷 (WinForms 版 WorkcenterLoadView)。
/// 作業区ごとの能力と負荷の山積み。能力を超えた日が分かれば、
/// 計画を前後にずらす判断ができる。委託の作業区も同じ表に出す。
///
/// 作業区の行を選ぶと (Wc=)、日ごとの内訳とグラフを出す (WinForms 版の SelectionChanged)。
/// </summary>
[Feature(Codes.Features.MfgLoad)]
public sealed class LoadModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int? Plan { get; set; }

    /// <summary>選んでいる作業区。</summary>
    [BindProperty(SupportsGet = true)] public string? Wc { get; set; }

    public List<ProductionPlan> Plans { get; private set; } = new();
    public GridModel SummaryGrid { get; } = new("summary");
    public GridModel Days { get; } = new("days") { Selectable = false };
    public ChartSvg? Chart { get; private set; }

    public string Summary { get; private set; } = "";

    public void OnGet() => ReloadData();

    private void ReloadData()
    {
        SummaryGrid.Col("Code", "作業区", 120).Col("Name", "名称", 200).Col("Kind", "区分", 70)
            .Col("Capacity", "能力 (h)", 100, rightAlign: true).Col("Load", "負荷 (h)", 100, rightAlign: true)
            .Col("Rate", "平均負荷率", 100, rightAlign: true).Col("Over", "超過日数", 90, rightAlign: true);
        Days.Col("Date", "日付", 110).Col("Capacity", "能力 (h)", 100, rightAlign: true)
            .Col("Load", "負荷 (h)", 100, rightAlign: true).Col("Rate", "負荷率", 90, rightAlign: true)
            .Col("Free", "空き (h)", 100, rightAlign: true).Col("Short", "不足 (h)", 100, rightAlign: true);

        List<WorkcenterLoadSummary> rows;
        try
        {
            Plans = S.Production.ListPlans();
            if (Plan is null || Plans.All(p => p.PlanId != Plan)) Plan = Plans.FirstOrDefault()?.PlanId;

            if (Plan is not { } planId)
            {
                Summary = "生産計画がありません。";
                return;
            }

            rows = S.Production.GetLoadSummary(planId);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return;
        }

        foreach (var s in rows)
        {
            var row = SummaryGrid.Add(s.WorkcenterCode, s.WorkcenterCode, s.WorkcenterName, s.KindName,
                s.TotalCapacity.ToString("N1"), s.TotalLoad.ToString("N1"),
                $"{s.AverageRate:0.0}%", s.OverloadDays);
            row.Label = s.WorkcenterName;

            if (s.OverloadDays > 0) row.Css("Over", "text-danger bold");
            if (s.AverageRate > 100) row.Css("Rate", "text-danger");
            else if (s.AverageRate < 40) row.Css("Rate", "text-sub");
        }

        var current = rows.FirstOrDefault(x => x.WorkcenterCode == Wc) ?? rows.FirstOrDefault();
        SummaryGrid.SelectedKey = current?.WorkcenterCode;
        if (current is not null) ShowDays(current);

        var over = rows.Sum(s => s.OverloadDays);
        Summary = rows.Count == 0
            ? "まだ山積みを計算していません。「山積みを計算」を押してください。"
            : $"作業区 {rows.Count} か所 ／ 能力を超えた日 のべ {over} 日";
    }

    private void ShowDays(WorkcenterLoadSummary s)
    {
        foreach (var d in s.Days)
        {
            var row = Days.Add(null, d.LoadDate.ToString("yyyy/MM/dd (ddd)"),
                d.CapacityHours.ToString("N1"), d.LoadHours.ToString("N1"),
                $"{d.LoadRate:0.0}%", d.FreeHours.ToString("N1"), d.ShortHours.ToString("N1"));

            if (d.IsOverload) row.RowClass = "text-danger";
            else if (d.CapacityHours == 0) row.RowClass = "muted";
        }

        Chart = new ChartSvg
        {
            Kind = ChartKind.Bar,
            Title = s.WorkcenterName,
            ValueSuffix = "h",   // 金額ではなく時間
            Height = 260,
        }.SetData(
            s.Days.Select(d => d.LoadDate.ToString("M/d")),
            new ChartSeries("能力", ChartSvg.PaletteAt(1), s.Days.Select(d => d.CapacityHours)),
            new ChartSeries("負荷", ChartSvg.PaletteAt(2), s.Days.Select(d => d.LoadHours)));
    }

    public IActionResult OnPostCalculate()
    {
        var plan = Plan is { } id ? S.Production.GetPlan(id) : null;
        if (plan is null)
        {
            FlashWarn = "生産計画を選んでください。";
            return ReturnToSelf();
        }

        var n = 0;
        if (TryRun(() => n = S.Production.CalculateLoad(Me, plan.PlanId)))
            FlashInfo = $"山積みを {n} 行に展開しました。";
        return ReturnToSelf();
    }

    /// <summary>作業区を選び直す URL。</summary>
    public string SelectUrlTemplate()
    {
        var q = Request.Query
            .Where(x => !string.Equals(x.Key, "handler", StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(x.Key, "Wc", StringComparison.OrdinalIgnoreCase))
            .Select(x => new KeyValuePair<string, string?>(x.Key, x.Value.ToString()))
            .Append(new("Wc", "__K__"));
        return Request.Path + QueryString.Create(q).ToUriComponent();
    }
}
