using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Reports;

/// <summary>
/// 明細検索 (WinForms 版 DetailSearchView)。
///
/// 伝票の「明細行」を、種類をまたいで探す。
///   仕訳・経費・請求・発注・入金充当・支払充当・手形
///
/// 条件が多いので、先に件数だけを数えて「何件あるか」を出し、
/// 多すぎるときは絞ってもらってから一覧を出す。
/// いきなり数万件を描くと画面が固まるため。
///
/// Web 版では、件数が多いときの確認 (WinForms 版の Ui.Confirm) を
/// 画面の中の「続ける / やめる」に置き換えた (Go=1 で続行、Go=0 で表示しない)。
/// 内訳の行を選ぶとその種類だけに絞る動き (NarrowBySource) は Narrow=種類 で表す。
/// </summary>
[Feature(Codes.Features.RepDetail)]
public sealed class DetailSearchModel : KikanPageModel
{
    /// <summary>これを超えたら、いったん止めて絞ってもらう。</summary>
    public const int ConfirmOver = 2000;

    public static readonly int[] Limits = { 500, 1000, 2000, 5000 };

    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }
    [BindProperty(SupportsGet = true)] public string? Account { get; set; }
    [BindProperty(SupportsGet = true)] public string? Dept { get; set; }
    [BindProperty(SupportsGet = true)] public string? Partner { get; set; }
    [BindProperty(SupportsGet = true)] public decimal? MinAmount { get; set; }
    [BindProperty(SupportsGet = true)] public decimal? MaxAmount { get; set; }
    [BindProperty(SupportsGet = true)] public string? Keyword { get; set; }
    [BindProperty(SupportsGet = true)] public int? Limit { get; set; }

    /// <summary>探す明細の種類。何も来なければ全部 (WinForms 版の既定は全部に印)。</summary>
    [BindProperty(SupportsGet = true)] public List<string> Src { get; set; } = new();

    /// <summary>件数が多いときの確認の答え。null=まだ聞いていない / 1=続ける / 0=やめる。</summary>
    [BindProperty(SupportsGet = true)] public string? Go { get; set; }

    /// <summary>内訳の行を選んで絞り込んだ種類。</summary>
    [BindProperty(SupportsGet = true)] public string? Narrow { get; set; }

    public GridModel Grid { get; } = new() { Selectable = false };
    public GridModel Breakdown { get; } = new("breakdown");

    public List<Account> Accounts { get; private set; } = new();
    public List<Department> Departments { get; private set; } = new();
    public List<Partner> Partners { get; private set; } = new();

    public string Counts { get; private set; } = "";

    /// <summary>件数が多すぎて、続けるか聞いている。</summary>
    public string? AskMessage { get; private set; }

    public void OnGet() => Load();

    /// <summary>画面に印を付けて出す種類 (絞り込み中はその種類だけ)。</summary>
    public bool IsChecked(string source) =>
        Narrow is { Length: > 0 } n ? n == source : Src.Count == 0 || Src.Contains(source);

    private void LoadLookups()
    {
        try
        {
            Accounts = S.Master.ListAccounts();
            Departments = S.Master.ListDepartments();
            Partners = S.Master.ListPartners();
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
        }
    }

    /// <summary>画面の条件 → 検索の条件。</summary>
    private DetailFilter CurrentFilter(IEnumerable<string> sources) => new()
    {
        From = From!.Value.Date,
        To = To!.Value.Date,
        Sources = Codes.DetailSources.Select(s => s.Value).Where(v => sources.Contains(v)).ToList(),
        AccountCode = string.IsNullOrEmpty(Account) ? null : Account,
        DeptCode = string.IsNullOrEmpty(Dept) ? null : Dept,
        PartnerCode = string.IsNullOrEmpty(Partner) ? null : Partner,
        MinAmount = MinAmount > 0 ? MinAmount : null,
        MaxAmount = MaxAmount > 0 ? MaxAmount : null,
        Keyword = string.IsNullOrWhiteSpace(Keyword) ? null : Keyword.Trim(),
        Limit = Limit is { } l && Limits.Contains(l) ? l : 500,
    };

    private void Load()
    {
        From ??= DateTime.Today.AddMonths(-3);
        To ??= DateTime.Today;
        Limit = Limit is { } l && Limits.Contains(l) ? l : 500;

        /* 戻り先の URL では Src=A,B とつながって届くことがあるので、ばらしておく */
        Src = Src.SelectMany(s => (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                 .Distinct().ToList();

        LoadLookups();

        Breakdown.Col("Type", "種類", 140).Col("Count", "件数", 90, rightAlign: true).Money("Total", "金額", 150);
        Grid.Col("SlipDate", "日付", 95).Col("SourceType", "種類", 85).Col("SlipNo", "伝票番号", 150)
            .Col("Account", "科目", 140).Col("Dept", "部門", 110).Col("Partner", "取引先", 160)
            .Money("Amount", "金額", 120).Money("TaxAmount", "消費税", 100).Col("Description", "摘要", 300);

        var all = Codes.DetailSources.Select(s => s.Value).ToList();
        var picked = Src.Count == 0 ? all : Src;
        var filter = CurrentFilter(picked);

        var total = (Count: 0, TotalAmount: 0m);
        var breakdownRows = new List<DetailBreakdownRow>();
        try
        {
            total = S.DetailSearch.Count(filter);
            breakdownRows = S.DetailSearch.Breakdown(filter);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
        }

        foreach (var b in breakdownRows)
        {
            var row = Breakdown.Add(b.SourceType, b.SourceTypeName, b.Count, b.TotalAmount);
            row.Label = b.SourceTypeName;
        }
        Breakdown.SelectedKey = string.IsNullOrEmpty(Narrow) ? null : Narrow;

        /*--- 内訳の行を選ぶと、その種類だけに絞り込む ---*/
        if (!string.IsNullOrEmpty(Narrow))
        {
            var b = breakdownRows.FirstOrDefault(x => x.SourceType == Narrow);
            ShowRows(Search(CurrentFilter(new[] { Narrow })));
            Counts = b is null
                ? $"{Codes.DetailSourceName(Narrow)} : 0 件 / 0 円"
                : $"{b.SourceTypeName} : {b.Count:N0} 件 / {b.TotalAmount:N0} 円";
            return;
        }

        Counts = $"見つかった件数 {total.Count:N0} 件 / 金額の合計 {total.TotalAmount:N0} 円";

        /*--- 多すぎるときは、出す前に確かめる ---*/
        if (total.Count > ConfirmOver && Go != "1")
        {
            if (Go == "0")
            {
                Counts += "   (一覧は表示していません)";
                return;
            }

            AskMessage = $"この条件では {total.Count:N0} 件あります。\n\n" +
                         $"上限 {filter.Limit:N0} 件まで表示します。続けますか。\n" +
                         "期間・科目・取引先などで絞ると探しやすくなります。";
            return;
        }

        var result = Search(filter);
        ShowRows(result);
        if (result.HasMore)
            Counts += $"   (上限 {result.Limit:N0} 件まで表示しています)";
    }

    private DetailResult Search(DetailFilter filter)
    {
        try
        {
            return S.DetailSearch.Search(filter);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return new DetailResult();
        }
    }

    private void ShowRows(DetailResult result)
    {
        var back = CurrentUrl;
        foreach (var r in result.Rows)
        {
            var row = Grid.Add(SlipLinks.KeyOf(r),
                r.SlipDate.ToString("yyyy-MM-dd"), r.SourceTypeName, r.SlipNo,
                r.AccountName, r.DeptName, r.PartnerName,
                r.Amount, r.TaxAmount, r.Description);
            row.Href = SlipLinks.For(r, back);
        }
    }

    /// <summary>出力した紙に残す条件 (WinForms 版と同じく、コンボに出ている文字をそのまま使う)。</summary>
    public string Subtitle()
    {
        var acc = Accounts.FirstOrDefault(a => a.AccountCode == Account) is { } a ? $"{a.AccountCode} {a.AccountName}" : "すべて";
        var dept = Departments.FirstOrDefault(d => d.DeptCode == Dept) is { } d ? $"{d.DeptCode} {d.DeptName}" : "すべて";
        var partner = Partners.FirstOrDefault(p => p.PartnerCode == Partner) is { } p ? $"{p.PartnerCode} {p.PartnerName}" : "すべて";
        return $"{From:yyyy/MM/dd} 〜 {To:yyyy/MM/dd}　{acc}　{dept}　{partner}";
    }

    protected override ReportSource? GetReport(string? which)
    {
        Go ??= "1";   // 帳票は、出すと決めた一覧をそのまま出す
        Load();
        return new ReportSource(Grid, ReportCatalog.DetailSearch, "明細検索", Subtitle());
    }

    /// <summary>いまの条件に値を足した (または外した) URL。</summary>
    public string UrlWith(string key, string? value, params string[] remove)
    {
        var q = Request.Query
            .Where(x => !string.Equals(x.Key, "handler", StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase)
                     && !remove.Contains(x.Key, StringComparer.OrdinalIgnoreCase))
            .SelectMany(x => x.Value.Select(v => new KeyValuePair<string, string?>(x.Key, v)))
            .ToList();
        if (value is not null) q.Add(new(key, value));
        return Request.Path + QueryString.Create(q).ToUriComponent();
    }
}
