using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.RazorPages;

namespace ExpenseAccounting.Web.Infrastructure;

/// <summary>
/// 画面を開くのに要る機能キー。WinForms 版のメニュー (m_feature) と同じ判定をする。
/// 複数書いた場合は、どれか 1 つが見えていれば開ける
/// (例: 経費の詳細は「経費申請一覧」からも「承認待ち」からも開く)。
///
/// これは「導線の制御」であって権限ではない。権限はサービス側で改めて判定する
/// (WinForms 版と同じ設計)。
/// </summary>
[AttributeUsage(AttributeTargets.Class, AllowMultiple = false, Inherited = true)]
public sealed class FeatureAttribute : Attribute
{
    public FeatureAttribute(params string[] keys) { Keys = keys; }
    public string[] Keys { get; }
}

/// <summary>ログインしていなくても開ける画面 (ログイン画面など)。</summary>
[AttributeUsage(AttributeTargets.Class)]
public sealed class AnonymousPageAttribute : Attribute { }

/// <summary>帳票出力 (Excel・印刷) の元になる表。</summary>
public sealed record ReportSource(GridModel Grid, string ReportKey, string Title, string? Subtitle = null);

/// <summary>
/// 画面 (PageModel) の基底。WinForms 版の ViewBase に当たる。
///
/// ・<see cref="S"/> で業務サービスに届く (WinForms 版の Session)
/// ・<see cref="TryRun"/> で業務例外を画面のメッセージに変える (WinForms 版の Run / TryRun)
/// ・<see cref="GetReport"/> を実装すると、Excel 出力と印刷の入口が自動で付く
/// </summary>
public abstract class KikanPageModel : PageModel
{
    private KikanSession? _s;

    /// <summary>業務サービス一式。</summary>
    protected KikanSession S => _s ??= HttpContext.RequestServices.GetRequiredService<KikanSession>();

    /// <summary>画面 (cshtml) から使う。</summary>
    public KikanSession Session => S;

    /// <summary>ログイン中の利用者。</summary>
    public User Me => S.CurrentUser;

    /// <summary>処理結果のお知らせ (リダイレクト後の画面に 1 回だけ出す)。</summary>
    [TempData] public string? FlashInfo { get; set; }

    /// <summary>処理できなかった理由。</summary>
    [TempData] public string? FlashError { get; set; }

    /// <summary>注意 (保存はしたが確認してほしいこと)。</summary>
    [TempData] public string? FlashWarn { get; set; }

    /*================================================================
     * 実行
     *==============================================================*/

    /// <summary>
    /// 実行して成功したら true。失敗したら理由を <see cref="FlashError"/> に入れる。
    /// 業務例外 (BusinessException) は文言をそのまま、想定外の例外は前置きを付けて出す
    /// (WinForms 版の Ui.ShowException と同じ)。
    /// </summary>
    protected bool TryRun(Action action)
    {
        try
        {
            action();
            return true;
        }
        catch (Exception ex)
        {
            FlashError = Describe(ex);
            return false;
        }
    }

    /// <summary>実行して値を受け取る。失敗したら default。</summary>
    protected T? TryGet<T>(Func<T> func)
    {
        try
        {
            return func();
        }
        catch (Exception ex)
        {
            FlashError = Describe(ex);
            return default;
        }
    }

    public static string Describe(Exception ex)
    {
        if (ex is BusinessException) return ex.Message;

        var detail = ex.Message;
        if (ex.InnerException is not null) detail += "\n\n" + ex.InnerException.Message;
        return "処理中にエラーが発生しました。\n\n" + detail;
    }

    /// <summary>
    /// 同じ画面に戻る (検索条件はそのまま)。POST の後はこれで GET に戻し、
    /// 再読み込みで同じ処理が二重に走らないようにする。
    /// </summary>
    protected IActionResult ReturnToSelf(object? extra = null) =>
        Redirect(Request.Path + BuildQuery(Request.Query, extra, handler: null, dropEmpty: true));

    /// <summary>戻り先 (returnUrl) があればそこへ、無ければ既定の画面へ。</summary>
    protected IActionResult ReturnTo(string? returnUrl, string fallback)
    {
        if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl)) return Redirect(returnUrl);
        return Redirect(fallback);
    }

    /// <summary>いまの URL (戻り先として次の画面に渡す)。</summary>
    public string CurrentUrl => Request.Path + BuildQuery(Request.Query, null, handler: null, dropEmpty: false);

    /// <summary>いまの検索条件のまま、別のハンドラ (CSV 出力など) を呼ぶ URL。</summary>
    public string HandlerUrl(string handler, object? extra = null) =>
        Request.Path + BuildQuery(Request.Query, extra, handler, dropEmpty: false);

    /// <summary>
    /// 問い合わせ文字列を組み直す。handler は外し (指定があれば付け直し)、extra の値で上書きする。
    /// 同じ名前の値が複数ある場合 (Src=A&amp;Src=B) は、1 つにまとめずそのまま残す。
    /// </summary>
    public static string BuildQuery(IQueryCollection source, object? extra, string? handler, bool dropEmpty)
    {
        var overrides = new Dictionary<string, string?>(StringComparer.OrdinalIgnoreCase);
        if (extra is not null)
            foreach (var p in extra.GetType().GetProperties())
                overrides[p.Name] = p.GetValue(extra)?.ToString();

        var pairs = new List<KeyValuePair<string, string?>>();
        foreach (var q in source)
        {
            if (string.Equals(q.Key, "handler", StringComparison.OrdinalIgnoreCase)) continue;
            if (overrides.ContainsKey(q.Key)) continue;
            foreach (var v in q.Value)
                if (!dropEmpty || !string.IsNullOrEmpty(v)) pairs.Add(new(q.Key, v));
        }
        foreach (var o in overrides)
            if (!dropEmpty || !string.IsNullOrEmpty(o.Value)) pairs.Add(new(o.Key, o.Value ?? ""));
        if (handler is not null) pairs.Add(new("handler", handler));

        return QueryString.Create(pairs).ToUriComponent();
    }
    /*================================================================
     * 帳票 (Excel 出力・印刷)
     *==============================================================*/

    /// <summary>
    /// Excel・印刷に出す表を返す。画面の表とまったく同じものを返すこと
    /// (集計をやり直さない。画面と帳票の数字を必ず一致させるため)。
    /// </summary>
    /// <param name="which">1 つの画面に表が複数あるとき、どれか。</param>
    protected virtual ReportSource? GetReport(string? which) => null;

    public IActionResult OnGetExcel(string? which)
    {
        var src = GetReport(which);
        if (src is null) return NotFound();

        if (src.Grid.Rows.Count == 0)
        {
            FlashError = "出力する明細がありません。";
            return ReturnToSelf();
        }

        var layout = ReportExport.Resolve(S, src.ReportKey);
        var table = ReportExport.BuildTable(src.Grid, layout, src.Title, src.Subtitle);
        if (table.Columns.Count == 0)
        {
            FlashError = "出力する列がありません。[レイアウト] で出す列を選んでください。";
            return ReturnToSelf();
        }

        var bytes = XlsxWriter.ToBytes(table, layout);
        return File(bytes,
            "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet",
            ReportExport.SafeFileName(table.Title) + $"_{DateTime.Now:yyyyMMdd}.xlsx");
    }

    public IActionResult OnGetPrint(string? which)
    {
        var src = GetReport(which);
        if (src is null) return NotFound();

        var layout = ReportExport.Resolve(S, src.ReportKey);
        var table = ReportExport.BuildTable(src.Grid, layout, src.Title, src.Subtitle);

        return Partial("_PrintReport", new PrintModel(table, layout, S.CompanyName));
    }

    /// <summary>CSV (UTF-8 BOM 付き) で返す。WinForms 版の Ui.ExportGridToCsv と同じ形。</summary>
    protected IActionResult Csv(GridModel grid, string fileBaseName)
    {
        var sb = new System.Text.StringBuilder();
        sb.AppendLine(string.Join(",", grid.Columns.Select(c => CsvCell(c.Header))));
        foreach (var r in grid.Rows)
            sb.AppendLine(string.Join(",", grid.Columns.Select((c, i) => CsvCell(GridModel.Format(c, i < r.Values.Length ? r.Values[i] : null)))));

        var bytes = new System.Text.UTF8Encoding(true).GetPreamble()
            .Concat(System.Text.Encoding.UTF8.GetBytes(sb.ToString())).ToArray();
        return File(bytes, "text/csv", $"{fileBaseName}_{DateTime.Now:yyyyMMdd}.csv");
    }

    private static string CsvCell(string? s)
    {
        s ??= "";
        return s.Contains(',') || s.Contains('"') || s.Contains('\n')
            ? "\"" + s.Replace("\"", "\"\"") + "\""
            : s;
    }
}
