using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Manufacturing;

/// <summary>
/// 生産計画 (WinForms 版 ProductionPlanView)。
/// 基準生産計画 (MPS)。何をいつまでに何個作るかを決める。
/// 確定すると、所要量計算と設備負荷の計算にかけられる。
///
/// 一覧で行を選ぶと (Id=)、右に明細を出す (WinForms 版の SelectionChanged)。
/// </summary>
[Feature(Codes.Features.MfgPlan)]
public sealed class PlanModel : KikanPageModel
{
    /// <summary>0=すべて / 1=作成中 / 2=確定 / 3=完了</summary>
    [BindProperty(SupportsGet = true)] public int StatusIndex { get; set; }

    /// <summary>選んでいる生産計画。</summary>
    [BindProperty(SupportsGet = true)] public int? Id { get; set; }

    public static readonly string[] StatusNames = { "すべて", "作成中", "確定", "完了" };

    public GridModel List { get; } = new("plans");
    public GridModel Lines { get; } = new("lines") { Selectable = false };

    public List<ProductionPlan> Rows { get; private set; } = new();
    public ProductionPlan? Current { get; private set; }

    public string Summary => $"生産計画 {Rows.Count} 件";

    public void OnGet() => ReloadData();

    private void ReloadData()
    {
        var status = StatusIndex switch
        {
            1 => Codes.PlanDraft,
            2 => Codes.PlanFixed,
            3 => Codes.PlanClosed,
            _ => null,
        };

        List.Col("No", "計画番号", 130).Col("Title", "件名", 220).Col("Dept", "部門", 110)
            .Col("Period", "期間", 190).Col("Bucket", "粒度", 70).Col("Status", "状態", 80)
            .Col("Qty", "計画数量", 100, rightAlign: true);
        Lines.Col("Product", "品目", 130).Col("Name", "品名", 220).Col("Due", "完成希望日", 110)
            .Col("Qty", "計画数量", 100, rightAlign: true).Col("Unit", "単位", 60).Col("Type", "需要", 80)
            .Col("Released", "手配済", 100, rightAlign: true).Col("Remain", "残り", 90, rightAlign: true);

        try
        {
            Rows = S.Production.ListPlans(status);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return;
        }

        /* 選んでいた計画があればそれ、無ければ先頭を選ぶ */
        var selectedId = Id is { } id && Rows.Any(p => p.PlanId == id) ? id : Rows.FirstOrDefault()?.PlanId;
        Current = selectedId is { } sid ? S.Production.GetPlan(sid) : null;

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var p in Rows)
        {
            /* 計画数量は、明細を読んだ (選んでいる) 計画だけに出す (WinForms 版と同じ) */
            var qty = Current is { } c && c.PlanId == p.PlanId ? c.TotalQty.ToString("N0") : "";
            var row = List.Add(p.PlanId, p.PlanNo, p.Title, p.DeptName ?? p.DeptCode,
                p.PeriodText, p.BucketName, p.StatusName, qty);
            row.Label = p.PlanNo;
            row.Href = $"/Manufacturing/PlanEdit?id={p.PlanId}&returnUrl={back}";
            row.Css("Status", p.Status switch
            {
                Codes.PlanFixed => "text-accent",
                Codes.PlanClosed => "text-sub",
                _ => "",
            });
        }
        List.SelectedKey = Current?.PlanId.ToString();

        if (Current is not { } plan) return;

        foreach (var l in plan.Lines)
        {
            var row = Lines.Add(null, l.ProductCode, l.ProductName ?? "",
                l.DueDate.ToString("yyyy/MM/dd"), l.PlanQty.ToString("N0"), l.UnitName ?? "",
                l.DemandTypeName, l.ReleasedQty.ToString("N0"), l.RemainingQty.ToString("N0"));

            if (l.IsFullyReleased) row.RowClass = "muted";
            if (l.DueDate < DateTime.Today && !l.IsFullyReleased) row.Css("Due", "text-danger");
        }
    }

    public IActionResult OnPostFix(int? id)
    {
        var p = id is { } pid ? S.Production.GetPlan(pid) : null;
        if (p is null)
        {
            FlashWarn = "生産計画を選んでください。";
            return ReturnToSelf();
        }

        TryRun(() => S.Production.FixPlan(Me, p.PlanId));
        return ReturnToSelf(new { Id = p.PlanId });
    }

    public IActionResult OnPostCalcLoad(int? id)
    {
        var p = id is { } pid ? S.Production.GetPlan(pid) : null;
        if (p is null)
        {
            FlashWarn = "生産計画を選んでください。";
            return ReturnToSelf();
        }

        var n = 0;
        if (TryRun(() => n = S.Production.CalculateLoad(Me, p.PlanId)))
            FlashInfo = $"作業区ごとの負荷を {n} 行に展開しました。\n「設備負荷」の画面で確認してください。";
        return ReturnToSelf(new { Id = p.PlanId });
    }

    public IActionResult OnPostDelete(int? id)
    {
        var p = id is { } pid ? S.Production.GetPlan(pid) : null;
        if (p is null) return ReturnToSelf();

        if (TryRun(() => S.Production.DeletePlan(Me, p.PlanId)))
            return ReturnToSelf(new { Id = "" });
        return ReturnToSelf(new { Id = p.PlanId });
    }

    /// <summary>計画を選び直す URL。</summary>
    public string SelectUrlTemplate()
    {
        var q = Request.Query
            .Where(x => !string.Equals(x.Key, "handler", StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(x.Key, "Id", StringComparison.OrdinalIgnoreCase))
            .Select(x => new KeyValuePair<string, string?>(x.Key, x.Value.ToString()))
            .Append(new("Id", "__K__"));
        return Request.Path + QueryString.Create(q).ToUriComponent();
    }
}
