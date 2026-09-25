using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Reports;

/// <summary>
/// 帳票レイアウトの設定 (WinForms 版 Controls/ReportLayoutEditor)。
///
/// 左に列の一覧 (出す / 出さない・順・見出し・幅・寄せ・書式・合計)、
/// 右に用紙の設定を置く。どちらも画面の中だけで完結し、
/// 保存するまでデータベースには触らない。
///
/// この部品を、帳票の画面から開くページ (/Reports/LayoutEdit : WinForms 版 ReportLayoutForm) と、
/// メニューの「帳票レイアウト設定」(/Reports/Layout : WinForms 版 ReportLayoutView) の両方で使う。
///
/// Web 版では、編集中の内容はフォームに持ち、[保存] [この設定を削除] [既定に戻す] [見本を印刷プレビュー]
/// のときだけサーバーへ送る。列の上下移動・全部出す/隠す・幅を用紙に合わせる・幅の合計の表示は
/// 画面の中 (JavaScript) で WinForms 版と同じ計算をする。
/// </summary>
public abstract class LayoutEditorBase : KikanPageModel
{
    /// <summary>列 1 つぶんの入力。</summary>
    public sealed class ColInput
    {
        public string? Key { get; set; }
        public string? Caption { get; set; }
        public string? Width { get; set; }
        public string? Align { get; set; }
        public string? Format { get; set; }
        public bool Visible { get; set; }
        public bool Total { get; set; }
    }

    /// <summary>帳票の選択を動かせないか (帳票の画面から開いたとき)。</summary>
    public abstract bool ReportFixed { get; }

    /// <summary>帳票 (ReportCatalog のキー)。</summary>
    [BindProperty(SupportsGet = true)] public string? Key { get; set; }

    /// <summary>選んでいる保存済みの設定。0 = (新規に作る)、null = 既定の選び方 (保存済みがあれば 1 つ目)。</summary>
    [BindProperty(SupportsGet = true)] public int? Sel { get; set; }

    /*--- 用紙と見出し ---*/
    [BindProperty] public string PaperSizeCode { get; set; } = "A4";
    [BindProperty] public string Orientation { get; set; } = "PORTRAIT";
    [BindProperty] public int MarginTop { get; set; } = 15;
    [BindProperty] public int MarginBottom { get; set; } = 15;
    [BindProperty] public int MarginLeft { get; set; } = 12;
    [BindProperty] public int MarginRight { get; set; } = 12;
    [BindProperty] public int FontSize { get; set; } = 9;
    [BindProperty] public string? LayoutTitle { get; set; }
    [BindProperty] public string? HeaderText { get; set; }
    [BindProperty] public string? FooterText { get; set; }
    [BindProperty] public string? LayoutName { get; set; }
    [BindProperty] public bool ShowCompany { get; set; }
    [BindProperty] public bool ShowPrintedAt { get; set; }
    [BindProperty] public bool ShowPageNo { get; set; }
    [BindProperty] public bool RepeatHeader { get; set; }
    [BindProperty] public bool GridLines { get; set; }
    [BindProperty] public bool Zebra { get; set; }
    [BindProperty] public bool TotalRow { get; set; }
    [BindProperty] public bool IsDefault { get; set; }

    /// <summary>保存先。mine = 自分だけ / all = 全社。</summary>
    [BindProperty] public string Scope { get; set; } = "mine";

    [BindProperty] public List<ColInput> Cols { get; set; } = new();

    public List<ReportLayout> Saved { get; private set; } = new();

    /// <summary>いま画面に出している設定 (LayoutId・持ち主を覚えておく)。</summary>
    protected ReportLayout Current { get; private set; } = new();

    public ReportDef Report { get; private set; } = ReportCatalog.All[0];

    public string ReportKey => Report.Key;

    /*================================================================
     * 読み込み
     *==============================================================*/

    /// <summary>帳票・保存済みの一覧・いまの設定を読む (画面の値にはまだ入れない)。</summary>
    protected void Prepare()
    {
        LoadReport();
        LoadSavedList();
        LoadLayout();
    }

    private void LoadReport()
    {
        Report = ReportCatalog.All.FirstOrDefault(d => d.Key == Key) ?? ReportCatalog.All[0];
        Key = Report.Key;
    }

    private void LoadSavedList()
    {
        try
        {
            Saved = S.Layouts.ListReportLayouts(ReportKey, Me.UserId);
        }
        catch (Exception)
        {
            /* 設定の表がまだ無い場合。既定だけで編集できるようにする */
            Saved = new();
        }

        /* 保存済みがあれば、実際に使われるものを選んでおく */
        if (Sel is null || (Sel != 0 && Saved.All(l => l.LayoutId != Sel)))
            Sel = Saved.Count > 0 ? Saved[0].LayoutId : 0;
    }

    private void LoadLayout()
    {
        Current = Saved.FirstOrDefault(l => l.LayoutId == Sel) is { } item
            ? LayoutService.MergeWithCatalog(item)
            : ReportCatalog.DefaultLayout(ReportKey);
    }

    /// <summary>いまの設定を画面の入力欄に入れる。</summary>
    protected void BindLayout()
    {
        var l = Current;
        PaperSizeCode = PaperSize.All.Any(p => p.Code == l.PaperSize) ? l.PaperSize : PaperSize.All[0].Code;
        Orientation = l.IsLandscape ? "LANDSCAPE" : "PORTRAIT";
        MarginTop = Math.Clamp(l.MarginTopMm, 0, 60);
        MarginBottom = Math.Clamp(l.MarginBottomMm, 0, 60);
        MarginLeft = Math.Clamp(l.MarginLeftMm, 0, 60);
        MarginRight = Math.Clamp(l.MarginRightMm, 0, 60);
        FontSize = Math.Clamp((int)l.FontSize, 6, 20);

        LayoutTitle = l.Title ?? "";
        HeaderText = l.HeaderText ?? "";
        FooterText = l.FooterText ?? "";
        LayoutName = l.LayoutName;

        ShowCompany = l.ShowCompanyName;
        ShowPrintedAt = l.ShowPrintedAt;
        ShowPageNo = l.ShowPageNo;
        RepeatHeader = l.RepeatHeader;
        Zebra = l.ZebraStripe;
        GridLines = l.GridLines;
        TotalRow = l.ShowTotalRow;
        IsDefault = l.IsDefault;

        if (l.LayoutId != 0) Scope = l.IsCommon ? "all" : "mine";

        Cols = l.Columns
            .OrderBy(c => c.DisplayOrder).ThenBy(c => c.ColumnKey, StringComparer.Ordinal)
            .Select(c => new ColInput
            {
                Key = c.ColumnKey,
                Caption = c.EffectiveCaption,
                Width = c.WidthMm.ToString("0.#"),
                Align = c.Align,
                Format = c.ValueFormat,
                Visible = c.IsVisible,
                Total = c.IsTotal,
            })
            .ToList();

        /* 読み込んだ値を画面に出すため、POST の値より優先させる */
        ModelState.Clear();
    }

    protected IActionResult ShowEditor()
    {
        Prepare();
        BindLayout();
        return Page();
    }

    /*================================================================
     * 画面 → レイアウト
     *==============================================================*/

    private static decimal ToDecimal(object? value, decimal fallback) =>
        ReportTable.TryDecimal(value, out var v) ? v : fallback;

    protected ReportLayout Collect()
    {
        var layout = Current.Clone();
        layout.ReportKey = ReportKey;
        layout.LayoutName = string.IsNullOrWhiteSpace(LayoutName) ? "既定" : LayoutName.Trim();
        layout.OwnerUserId = Scope == "all" ? null : Me.UserId;
        layout.Title = (LayoutTitle ?? "").Trim();
        layout.PaperSize = (PaperSize.All.FirstOrDefault(p => p.Code == PaperSizeCode) ?? PaperSize.All[0]).Code;
        layout.Orientation = Orientation == "LANDSCAPE" ? "LANDSCAPE" : "PORTRAIT";
        layout.MarginTopMm = Math.Clamp(MarginTop, 0, 60);
        layout.MarginBottomMm = Math.Clamp(MarginBottom, 0, 60);
        layout.MarginLeftMm = Math.Clamp(MarginLeft, 0, 60);
        layout.MarginRightMm = Math.Clamp(MarginRight, 0, 60);
        layout.FontSize = Math.Clamp(FontSize, 6, 20);
        layout.HeaderText = (HeaderText ?? "").Trim();
        layout.FooterText = (FooterText ?? "").Trim();
        layout.ShowCompanyName = ShowCompany;
        layout.ShowPrintedAt = ShowPrintedAt;
        layout.ShowPageNo = ShowPageNo;
        layout.RepeatHeader = RepeatHeader;
        layout.ZebraStripe = Zebra;
        layout.GridLines = GridLines;
        layout.ShowTotalRow = TotalRow;
        layout.IsDefault = IsDefault;

        layout.Columns.Clear();
        var order = 0;
        foreach (var c in Cols)
        {
            order += 10;
            layout.Columns.Add(new ReportLayoutColumn
            {
                ColumnKey = c.Key ?? "",
                Caption = c.Caption,
                DisplayOrder = order,
                WidthMm = Math.Clamp(ToDecimal(c.Width, 25m), 5m, 200m),
                Align = ColumnAligns.All.Contains(c.Align) ? c.Align! : ColumnAligns.Left,
                ValueFormat = ValueFormats.All.Contains(c.Format) ? c.Format! : ValueFormats.Text,
                IsVisible = c.Visible,
                IsTotal = c.Total,
            });
        }
        return layout;
    }

    /*================================================================
     * 保存・削除・既定に戻す・見本
     *==============================================================*/

    public IActionResult OnPostSave()
    {
        Prepare();
        try
        {
            var layout = Collect();

            /* 保存先を変えたときは新しい行にする (自分用として写しを作る動きになる) */
            if (layout.LayoutId != 0 && layout.OwnerUserId != Current.OwnerUserId) layout.LayoutId = 0;

            var id = S.Layouts.SaveReportLayout(layout, Me);

            FlashInfo = layout.OwnerUserId is null
                ? "全社の設定として保存しました。"
                : "自分の設定として保存しました。";

            return ReturnToSelf(new { Sel = id });
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }
    }

    public IActionResult OnPostDelete()
    {
        Prepare();
        if (Current.LayoutId == 0)
        {
            FlashWarn = "まだ保存されていない設定です。";
            return ReturnToSelf();
        }

        if (TryRun(() => S.Layouts.DeleteReportLayout(Current.LayoutId, Me)))
            return ReturnToSelf(new { Sel = "" });
        return ReturnToSelf();
    }

    /// <summary>画面の内容を、この帳票の既定に戻す (保存はしない)。</summary>
    public IActionResult OnPostReset()
    {
        Prepare();

        var keepId = Current.LayoutId;
        var keepName = Current.LayoutName;
        var keepOwner = Current.OwnerUserId;

        var layout = ReportCatalog.DefaultLayout(ReportKey);
        layout.LayoutId = keepId;
        layout.LayoutName = keepName;
        layout.OwnerUserId = keepOwner;
        SetCurrent(layout);

        BindLayout();
        return Page();
    }

    private void SetCurrent(ReportLayout layout) => Current = layout;

    /// <summary>
    /// 見本で印刷プレビューを出す。
    /// 実データは画面によって違うので、ここでは形だけを見てもらう。
    /// </summary>
    public IActionResult OnPostPreview()
    {
        Prepare();

        ReportLayout layout;
        try
        {
            layout = Collect();
        }
        catch (Exception ex)
        {
            return Content(Describe(ex), "text/plain; charset=utf-8");
        }
        if (!layout.Columns.Any(c => c.IsVisible)) return Content("出す列がありません。", "text/plain; charset=utf-8");

        var table = new ReportTable
        {
            Title = string.IsNullOrWhiteSpace(layout.Title) ? ReportCatalog.NameOf(ReportKey) : layout.Title!,
            Subtitle = "見本 (実際のデータではありません)",
            Columns = layout.VisibleColumns,
        };

        for (var i = 1; i <= 24; i++)
        {
            var row = new object?[table.Columns.Count];
            for (var c = 0; c < table.Columns.Count; c++)
            {
                row[c] = table.Columns[c].ValueFormat switch
                {
                    ValueFormats.Money => 1_000_000m / i,
                    ValueFormats.Number => i * 3,
                    ValueFormats.Percent => 100m / i,
                    ValueFormats.Date => DateTime.Today.AddDays(-i),
                    _ => $"{table.Columns[c].EffectiveCaption} {i}",
                };
            }
            table.Rows.Add(row);
        }

        return Partial("_PrintReport", new PrintModel(table, layout, S.CompanyName));
    }

    /*================================================================
     * 表示用
     *==============================================================*/

    /// <summary>帳票のコンボに出す文言。</summary>
    public static string ReportLabel(ReportDef def) => $"{def.Category} : {def.Name}";

    /// <summary>保存済みの設定のコンボに出す文言。</summary>
    public static string SavedLabel(ReportLayout l) =>
        (l.IsCommon ? "全社" : "自分") + " : " + l.LayoutName + (l.IsDefault ? " (既定)" : "");

    /// <summary>用紙の寸法 (幅の合計の計算を画面で行うため)。</summary>
    public static string PaperJson => System.Text.Json.JsonSerializer.Serialize(
        PaperSize.All.ToDictionary(p => p.Code, p => new[] { p.WidthMm, p.HeightMm }));
}
