using Microsoft.AspNetCore.Mvc;

namespace ExpenseAccounting.Web.Pages.Bi;

/// <summary>
/// BI 画面の表示設定 (WinForms 版 BiLayoutForm)。
///
/// 「何を」「どの形で」「どの順で」「何枚」出すかを、この 1 画面で決める。
/// カードは指標ごとに 1 行あり、出す / 出さないをチェックで切り替える。
///
/// 保存するまでデータベースには触らない。
/// 「自分だけ」で保存すればその人の画面だけが変わり、
/// 「全社」で保存すると、自分用の設定を持たない人の画面が変わる。
/// 全社の設定を保存・削除できるかどうかは、WinForms 版と同じくサービス (LayoutService) が判定する。
///
/// WinForms 版は表のセルを直接編集した。Web 版は 1 行ごとに入力欄を並べ、
/// 並び順は行の ↑ ↓ で入れ替える (送った行の順がそのまま表示順になる)。
/// </summary>
[Feature(Codes.Features.BiDashboard)]
public sealed class DashboardLayoutModel : KikanPageModel
{
    public sealed class CardInput
    {
        public string MetricKey { get; set; } = "";
        public bool Visible { get; set; }
        public string? Title { get; set; }
        public string? Kind { get; set; }
        public string? Sort { get; set; }
        public string? TopN { get; set; }
        public string? Span { get; set; }
        public bool Legend { get; set; }
        public bool Value { get; set; }
    }

    [BindProperty(SupportsGet = true)] public string? ReturnUrl { get; set; }

    /// <summary>「設定」の選択。null = 既定 (保存済みがあれば先頭)、0 = 新規に作る。</summary>
    [BindProperty(SupportsGet = true)] public int? Selected { get; set; }

    /*--- 編集中の設定 (POST で受ける) ---*/
    [BindProperty] public int LayoutId { get; set; }
    [BindProperty] public string? OrigOwner { get; set; }
    [BindProperty] public string? LayoutName { get; set; }
    [BindProperty] public string Scope { get; set; } = "mine";
    [BindProperty] public int ColumnCount { get; set; } = 2;
    [BindProperty] public int CardHeight { get; set; } = 260;
    [BindProperty] public bool ShowKpi { get; set; }
    [BindProperty] public bool IsDefault { get; set; }
    [BindProperty] public List<CardInput> Cards { get; set; } = new();

    public List<BiLayout> SavedLayouts { get; private set; } = new();

    public string Back => string.IsNullOrEmpty(ReturnUrl) || !Url.IsLocalUrl(ReturnUrl) ? "/Bi/Dashboard" : ReturnUrl;

    public static string SavedText(BiLayout l) =>
        (l.IsCommon ? "全社" : "自分") + " : " + l.LayoutName + (l.IsDefault ? " (既定)" : "");

    /*================================================================
     * 読み込み
     *==============================================================*/

    private void LoadSavedList()
    {
        try
        {
            SavedLayouts = S.Layouts.ListBiLayouts(Me.UserId);
        }
        catch (Exception)
        {
            /* 設定の表がまだ無い場合。既定だけで編集できるようにする */
            SavedLayouts = new List<BiLayout>();
        }
    }

    public void OnGet()
    {
        LoadSavedList();

        if (Selected is null) Selected = SavedLayouts.Count > 0 ? SavedLayouts[0].LayoutId : 0;

        var layout = SavedLayouts.FirstOrDefault(l => l.LayoutId == Selected)?.Clone()
                     ?? new BiLayout { LayoutName = "既定", Cards = BiMetricCatalog.DefaultCards() };
        if (layout.LayoutId == 0) Selected = 0;

        MergeWithCatalog(layout);
        Bind(layout, setScope: true);
    }

    /// <summary>
    /// 保存したあとに指標が増えていたら、隠した状態で行を足す。
    /// 無くなった指標の行は落とす (出しても描けない)。
    /// </summary>
    private static void MergeWithCatalog(BiLayout layout)
    {
        layout.Cards.RemoveAll(c => BiMetricCatalog.Find(c.MetricKey) is null);

        var no = layout.Cards.Count == 0 ? 0 : layout.Cards.Max(c => c.CardNo);
        var order = layout.Cards.Count == 0 ? 0 : layout.Cards.Max(c => c.DisplayOrder);

        foreach (var metric in BiMetricCatalog.All)
        {
            if (layout.Cards.Any(c => c.MetricKey == metric.Key)) continue;

            no++;
            order += 10;
            layout.Cards.Add(new BiLayoutCard
            {
                CardNo = no,
                MetricKey = metric.Key,
                ChartKind = metric.DefaultKind,
                DisplayOrder = order,
                IsVisible = false,
                ShowValue = metric.DefaultKind is ChartKinds.HorizontalBar or ChartKinds.Pie,
            });
        }
    }

    /// <summary>設定 → 入力欄 (WinForms 版 BindLayout)。</summary>
    private void Bind(BiLayout layout, bool setScope)
    {
        ModelState.Clear();

        LayoutId = layout.LayoutId;
        OrigOwner = layout.OwnerUserId?.ToString();
        ColumnCount = Math.Clamp(layout.ColumnCount, 1, 3);
        CardHeight = Math.Clamp(layout.CardHeight, 140, 800);
        ShowKpi = layout.ShowKpi;
        IsDefault = layout.IsDefault;
        LayoutName = layout.LayoutName;

        if (layout.LayoutId != 0) Scope = layout.IsCommon ? "all" : "mine";
        else if (setScope) Scope = "mine";

        Cards = layout.Cards.OrderBy(c => c.DisplayOrder).ThenBy(c => c.CardNo).Select(c => new CardInput
        {
            MetricKey = c.MetricKey,
            Visible = c.IsVisible,
            Title = c.Title ?? "",
            Kind = c.ChartKind,
            Sort = c.SortMode,
            TopN = c.TopN == 0 ? "" : c.TopN.ToString(),
            Span = c.ColumnSpan.ToString(),
            Legend = c.ShowLegend,
            Value = c.ShowValue,
        }).ToList();
    }

    /// <summary>画面の内容を既定の並びに戻す (保存はしない)。</summary>
    public IActionResult OnPostReset()
    {
        LoadSavedList();

        var layout = new BiLayout
        {
            LayoutId = LayoutId,
            LayoutName = LayoutName ?? "",
            OwnerUserId = ParseOwner(OrigOwner),
            Cards = BiMetricCatalog.DefaultCards(),
        };
        MergeWithCatalog(layout);

        var scope = Scope;
        Bind(layout, setScope: false);
        if (layout.LayoutId == 0) Scope = scope;
        return Page();
    }

    private static int? ParseOwner(string? s) => int.TryParse(s, out var v) ? v : null;

    /*================================================================
     * 画面 → 設定
     *==============================================================*/

    private BiLayout Collect()
    {
        LoadSavedList();

        var layout = SavedLayouts.FirstOrDefault(l => l.LayoutId == LayoutId)?.Clone() ?? new BiLayout();
        layout.LayoutId = LayoutId;
        layout.LayoutName = string.IsNullOrWhiteSpace(LayoutName) ? "既定" : LayoutName.Trim();
        layout.OwnerUserId = Scope == "all" ? null : Me.UserId;
        layout.ColumnCount = Math.Clamp(ColumnCount, 1, 3);
        layout.CardHeight = Math.Clamp(CardHeight, 140, 800);
        layout.ShowKpi = ShowKpi;
        layout.IsDefault = IsDefault;

        layout.Cards.Clear();
        var no = 0;
        foreach (var row in Cards)
        {
            no++;
            var metric = BiMetricCatalog.Find(row.MetricKey);

            layout.Cards.Add(new BiLayoutCard
            {
                CardNo = no,
                MetricKey = row.MetricKey,
                Title = row.Title,
                ChartKind = (metric?.AllowedKinds ?? ChartKinds.All).Contains(row.Kind) ? row.Kind! : metric?.DefaultKind ?? ChartKinds.Bar,
                SortMode = SortModes.All.Contains(row.Sort) ? row.Sort! : SortModes.None,
                TopN = ToInt(row.TopN, 0),
                ColumnSpan = Math.Clamp(ToInt(row.Span, 1), 1, layout.ColumnCount),
                ShowLegend = row.Legend,
                ShowValue = row.Value,
                DisplayOrder = no * 10,
                IsVisible = row.Visible,
            });
        }
        return layout;
    }

    private static int ToInt(string? value, int fallback) =>
        int.TryParse(value, out var v) && v >= 0 ? v : fallback;

    /*================================================================
     * 保存・削除
     *==============================================================*/

    public IActionResult OnPostSave()
    {
        try
        {
            var layout = Collect();
            if (layout.LayoutId != 0 && layout.OwnerUserId != ParseOwner(OrigOwner)) layout.LayoutId = 0;

            S.Layouts.SaveBiLayout(layout, Me);
        }
        catch (Exception ex)
        {
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        FlashInfo = "表示設定を保存しました。";
        return Redirect(Back);
    }

    public IActionResult OnPostDelete()
    {
        if (LayoutId == 0)
        {
            LoadSavedList();
            ViewData["Error"] = "まだ保存されていない設定です。";
            return Page();
        }

        try
        {
            S.Layouts.DeleteBiLayout(LayoutId, Me);
        }
        catch (Exception ex)
        {
            LoadSavedList();
            ViewData["Error"] = Describe(ex);
            return Page();
        }

        FlashInfo = "表示設定を削除しました。";
        return Redirect(Back);
    }
}
