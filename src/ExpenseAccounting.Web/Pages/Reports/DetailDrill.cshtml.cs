using System.Globalization;
using System.Text;
using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Reports;

/// <summary>
/// 集計から明細へ降りるための画面 (WinForms 版 DetailDrillForm)。
///
/// 集計画面はどれも「会計年度・期間・科目・部門」で数字を出しているので、
/// その座標を渡せば、その数字を作っている仕訳明細が出る。
///
/// 合計が集計の数字と合うかを下に出し、その場で確かめられるようにしている。
/// 合わなければ、集計か明細のどちらかに漏れがあるということになる。
///
/// WinForms 版のダイアログを別ページにした。座標は問い合わせ文字列で受け取る
/// (FiscalYear / FromPeriod / ToPeriod / AccountCode / DeptCode、表題 Title、集計側の数字 Expected)。
/// 行をダブルクリックすると元の伝票を開く。
/// </summary>
[Feature(Codes.Features.RepTrial, Codes.Features.RepDetail, Codes.Features.RepLedger, Codes.Features.RepStatement)]
public sealed class DetailDrillModel : KikanPageModel
{
    [BindProperty(SupportsGet = true)] public int? FiscalYear { get; set; }
    [BindProperty(SupportsGet = true)] public int? FromPeriod { get; set; }
    [BindProperty(SupportsGet = true)] public int? ToPeriod { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? From { get; set; }
    [BindProperty(SupportsGet = true)] public DateTime? To { get; set; }
    [BindProperty(SupportsGet = true)] public string? AccountCode { get; set; }
    [BindProperty(SupportsGet = true)] public string? DeptCode { get; set; }

    /// <summary>伝票の状態で絞る (試算表からは転記済み POSTED。集計と同じ仕訳だけを出すため)。</summary>
    [BindProperty(SupportsGet = true)] public string? Status { get; set; }
    [BindProperty(SupportsGet = true)] public string? Title { get; set; }

    /// <summary>集計側の数字。渡すと突き合わせを表示する。</summary>
    [BindProperty(SupportsGet = true)] public decimal? Expected { get; set; }

    /// <summary>
    /// 損益振替 (TRANSFER) の仕訳を含めるか。集計 (試算表の「決算振替を含む」) と揃える。
    /// 指定が無ければ含める (次期繰越 (CARRY) は集計と同じく常に除く)。
    /// </summary>
    [BindProperty(SupportsGet = true)] public bool IncludeTransfer { get; set; } = true;

    /// <summary>すべての伝票を見る (経費・請求・発注も含む)。</summary>
    [BindProperty(SupportsGet = true)] public bool ShowAll { get; set; }

    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    public GridModel Grid { get; } = new() { Selectable = false };

    public string RangeText { get; private set; } = "";
    public string FootText { get; private set; } = "";

    /// <summary>フッターの色 (一致=accent / 差あり=danger / 突き合わせなし=sub)。</summary>
    public string FootCss { get; private set; } = "text-sub";

    private List<DetailRow> _rows = new();

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Reports/TrialBalance" : ReturnUrl;

    public void OnGet() => LoadRows();

    private DetailFilter Filter() => new()
    {
        FiscalYear = FiscalYear,
        FromPeriod = FromPeriod,
        ToPeriod = ToPeriod,
        From = From,
        To = To,
        AccountCode = string.IsNullOrEmpty(AccountCode) ? null : AccountCode,
        DeptCode = string.IsNullOrEmpty(DeptCode) ? null : DeptCode,
        Status = string.IsNullOrEmpty(Status) ? null : Status,
        /* 「すべての伝票」を選ぶと、経費や請求の明細まで広げる */
        Sources = ShowAll ? new List<string>() : new List<string> { Codes.SrcJournal },
    };

    private void LoadRows()
    {
        Grid.Col("SlipDate", "日付", 95).Col("SourceType", "種類", 85).Col("SlipNo", "伝票番号", 150)
            .Col("Account", "科目", 140).Col("Dept", "部門", 110).Col("Partner", "取引先", 160)
            .Money("Amount", "金額", 120).Col("Description", "摘要", 300);

        try
        {
            var filter = Filter();
            var result = S.DetailSearch.DrillDown(filter, IncludeTransfer);

            _rows = result.Rows;
            var back = CurrentUrl;
            foreach (var r in _rows)
            {
                var row = Grid.Add(SlipLinks.KeyOf(r),
                    r.SlipDate.ToString("yyyy-MM-dd"), r.SourceTypeName, r.SlipNo,
                    r.AccountName, r.DeptName, r.PartnerName, r.Amount, r.Description);
                row.Href = SlipLinks.For(r, back);
            }

            RangeText = $"{result.RangeFrom:yyyy-MM-dd} 〜 {result.RangeTo:yyyy-MM-dd}"
                + (filter.AccountCode is null ? "" : $"　科目 {filter.AccountCode}")
                + (filter.DeptCode is null ? "" : $"　部門 {filter.DeptCode}");

            var text = $"{result.Count:N0} 件 / 合計 {result.TotalAmount:N0} 円";
            if (result.HasMore) text += $"   (上限 {result.Limit:N0} 件まで表示)";

            if (Expected is decimal exp && !ShowAll)
            {
                var diff = result.TotalAmount - exp;
                text += diff == 0m ? "　　集計と一致" : $"　　集計との差 {diff:N0} 円";
                FootCss = diff == 0m ? "text-accent" : "text-danger";
            }
            else
            {
                FootCss = "text-sub";
            }

            FootText = text;
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
        }
    }

    /// <summary>
    /// CSV 出力。WinForms 版と同じく、画面に無い科目コード・消費税も含めて Shift_JIS で書き出す。
    /// </summary>
    public IActionResult OnGetCsv()
    {
        LoadRows();
        if (_rows.Count == 0) return ReturnToSelf();

        var lines = new List<string>
        {
            "日付,種類,伝票番号,科目コード,科目,部門,取引先,金額,消費税,摘要",
        };

        foreach (var r in _rows)
        {
            lines.Add(string.Join(",", new[]
            {
                r.SlipDate.ToString("yyyy-MM-dd"), CsvItem(r.SourceTypeName), CsvItem(r.SlipNo),
                CsvItem(r.AccountCode), CsvItem(r.AccountName), CsvItem(r.DeptName), CsvItem(r.PartnerName),
                r.Amount.ToString("0", CultureInfo.InvariantCulture), r.TaxAmount.ToString("0", CultureInfo.InvariantCulture),
                CsvItem(r.Description),
            }));
        }

        Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
        var sjis = Encoding.GetEncoding("shift_jis");
        var bytes = sjis.GetBytes(string.Join("\r\n", lines) + "\r\n");
        return File(bytes, "text/csv; charset=shift_jis", $"明細_{DateTime.Today:yyyyMMdd}.csv");
    }

    /// <summary>CSV の 1 項目。区切りや引用符が入っていたら囲む。</summary>
    private static string CsvItem(string? v)
    {
        var s = v ?? "";
        return s.Contains(',') || s.Contains('"') || s.Contains('\n')
            ? $"\"{s.Replace("\"", "\"\"")}\""
            : s;
    }

    /// <summary>「すべての伝票を見る」を切り替えた URL。</summary>
    public string ToggleUrl()
    {
        var q = Request.Query
            .Where(x => !string.Equals(x.Key, "handler", StringComparison.OrdinalIgnoreCase)
                     && !string.Equals(x.Key, "ShowAll", StringComparison.OrdinalIgnoreCase))
            .Select(x => new KeyValuePair<string, string?>(x.Key, x.Value.ToString()))
            .ToList();
        if (!ShowAll) q.Add(new("ShowAll", "true"));
        return Request.Path + QueryString.Create(q).ToUriComponent();
    }
}
