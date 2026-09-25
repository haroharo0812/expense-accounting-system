using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Construction;

/// <summary>
/// 積算の一覧 (WinForms 版 EstimateListView)。確定した積算は、販売見積 (提出用) と
/// 工事実行予算 (原価の目標) のどちらにも渡せる。
/// </summary>
[Feature(Codes.Features.ConstEstimate)]
public sealed class EstimatesModel : KikanPageModel
{
    /// <summary>0=すべて 1=作成中 2=確定 3=取消。</summary>
    [BindProperty(SupportsGet = true)] public int Status { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }
    [BindProperty(SupportsGet = true)] public string? Keyword { get; set; }

    public static readonly string[] StatusItems = { "すべて", "作成中", "確定", "取消" };

    public GridModel Grid { get; } = new();
    public List<Estimate> Rows { get; private set; } = new();

    /// <summary>行ごとの確認文 (見積へ・実行予算へ)。空なら確認を出さずにサーバーで理由を返す。</summary>
    public Dictionary<string, Dictionary<string, string>> ConfirmMap { get; } = new();

    public void OnGet() => Load();

    private void Load()
    {
        From ??= new DateTime(DateTime.Today.Year, 1, 1);
        To ??= DateTime.Today;

        Rows = S.Estimates.Search(new EstimateFilter
        {
            From = From.Value.Date,
            To = To.Value.Date,
            Status = Status switch
            {
                1 => Codes.EstDraft,
                2 => Codes.EstFixed,
                3 => Codes.EstCanceled,
                _ => null,
            },
            Keyword = Keyword?.Trim() ?? "",
        });

        Grid.Col("No", "積算番号", 130).Col("Date", "積算日", 100).Col("Title", "件名", 260)
            .Col("Partner", "発注者", 160).Col("Type", "工事種別", 120).Money("Direct", "直接工事費", 130)
            .Money("Net", "工事価格(税抜)", 140).Money("Total", "工事費(税込)", 140)
            .Col("Margin", "予定粗利率", 110, rightAlign: true).Col("Status", "状態", 80).Col("Link", "連携", 120);

        var back = Uri.EscapeDataString(CurrentUrl);
        foreach (var e in Rows)
        {
            var link = e.SalesQuotationId is not null && e.ProjectBudgetId is not null ? "見積・予算"
                     : e.SalesQuotationId is not null ? "見積"
                     : e.ProjectBudgetId is not null ? "予算" : "";

            var row = Grid.Add(e.EstimateId, e.EstimateNo, e.EstimateDate.ToString("yyyy/MM/dd"), e.Title,
                e.PartnerName ?? "", e.ConstTypeName ?? "", e.DirectCost, e.NetAmount, e.TotalAmount,
                $"{e.GrossMarginRate:0.0}%", e.StatusName, link);
            row.Label = e.EstimateNo;
            row.Href = $"/Construction/EstimateEdit?id={e.EstimateId}&returnUrl={back}";

            row.Css("Status", e.Status switch
            {
                Codes.EstFixed => "text-accent",
                Codes.EstCanceled => "text-sub",
                _ => "",
            });
            if (e.GrossMarginRate < 5m && e.NetAmount > 0) row.Css("Margin", "text-danger");

            var ok = e.Status == Codes.EstFixed;
            ConfirmMap[e.EstimateId.ToString()] = new()
            {
                ["quote"] = ok && !string.IsNullOrWhiteSpace(e.PartnerCode)
                    ? $"{e.EstimateNo} から販売見積を作ります。\n明細は大科目ごとに 1 行へまとめます (原価の内訳は出しません)。"
                    : "",
                ["budget"] = ok && e.ProjectId is not null ? $"{e.EstimateNo} から工事実行予算を作ります。" : "",
            };
        }
    }

    public string Summary => $"{Rows.Count} 件 ／ 工事価格の合計 {Rows.Sum(e => e.NetAmount):N0} 円";

    /*================================================================
     * 操作
     *==============================================================*/

    public IActionResult OnPostFix(int id)
    {
        TryRun(() => S.Estimates.Fix(Me, id));
        return ReturnToSelf();
    }

    /// <summary>積算から販売見積を作る。大科目ごとに 1 行にまとめて、原価の内訳は出さない。</summary>
    public IActionResult OnPostToSalesQuote(int id)
    {
        var s = S.Estimates.Get(id);
        if (s is null) { FlashWarn = "積算を選んでください。"; return ReturnToSelf(); }
        if (s.Status != Codes.EstFixed) { FlashWarn = "確定した積算だけ見積へ出せます。"; return ReturnToSelf(); }
        if (string.IsNullOrWhiteSpace(s.PartnerCode))
        {
            FlashWarn = "発注者が設定されていません。積算を編集して発注者を選んでください。";
            return ReturnToSelf();
        }

        if (TryRun(() =>
            {
                var quote = S.Estimates.BuildSalesQuote(s.EstimateId);
                var quoteId = S.SalesQuote.Save(Me, quote);
                S.Estimates.LinkSalesQuote(Me, s.EstimateId, quoteId);
            }))
        {
            FlashInfo = "販売見積を作成しました。\n「販売見積」の画面で内容を確認し、提出してください。";
        }
        return ReturnToSelf();
    }

    /// <summary>積算から工事実行予算を作る。原価区分ごとにまとめる。</summary>
    public IActionResult OnPostToBudget(int id)
    {
        var s = S.Estimates.Get(id);
        if (s is null) { FlashWarn = "積算を選んでください。"; return ReturnToSelf(); }
        if (s.Status != Codes.EstFixed) { FlashWarn = "確定した積算だけ実行予算へ出せます。"; return ReturnToSelf(); }
        if (s.ProjectId is null)
        {
            FlashWarn = "工事が紐づいていません。積算を編集して工事を選んでください。";
            return ReturnToSelf();
        }

        if (TryRun(() =>
            {
                var lines = S.Estimates.BuildBudgetLines(s.EstimateId);
                var budget = new ProjectBudget
                {
                    ProjectId = s.ProjectId!.Value,
                    Title = $"{s.EstimateNo} から作成",
                    BudgetDate = DateTime.Today,
                    Status = Codes.BudgetDraft,
                    Lines = lines,
                };
                var budgetId = S.ProjectBudget.SaveBudget(Me, budget);
                S.Estimates.LinkProjectBudget(Me, s.EstimateId, budgetId);
            }))
        {
            FlashInfo = "工事実行予算を作成しました。\n「工事管理」の画面で確認し、確定してください。";
        }
        return ReturnToSelf();
    }

    public IActionResult OnPostDelete(int id)
    {
        TryRun(() => S.Estimates.Delete(Me, id));
        return ReturnToSelf();
    }
}
