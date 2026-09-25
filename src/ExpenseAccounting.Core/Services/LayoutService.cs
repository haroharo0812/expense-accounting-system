using Microsoft.Data.SqlClient;
using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 表示レイアウトの保存と読み出し。
///
/// BI 画面のカードの並びと、帳票の列・用紙の設定を扱う。
/// どちらも「全社の既定」と「利用者ごと」の 2 段になっていて、
/// 利用者の設定があればそちらを使う。
///
/// どこにも設定が無ければカタログ (BiMetricCatalog / ReportCatalog) の
/// 既定を返す。だから、この表が空のままでも画面は今までどおり動く。
/// </summary>
public sealed class LayoutService
{
    private readonly Database _db;
    private readonly AuditService? _audit;

    public LayoutService(Database db, AuditService? audit = null)
    {
        _db = db;
        _audit = audit;
    }

    /*================================================================
     * BI 画面
     *==============================================================*/

    private const string BiSelect = @"
SELECT LayoutId, LayoutName, OwnerUserId, Description,
       ColumnCount, CardHeight, ShowKpi, IsDefault, UpdatedAt
FROM dbo.m_bi_layout";

    private static BiLayout MapBi(SqlDataReader r) => new()
    {
        LayoutId = Database.GetInt(r, "LayoutId"),
        LayoutName = Database.GetString(r, "LayoutName"),
        OwnerUserId = Database.GetIntOrNull(r, "OwnerUserId"),
        Description = Database.GetStringOrNull(r, "Description"),
        ColumnCount = Database.GetInt(r, "ColumnCount"),
        CardHeight = Database.GetInt(r, "CardHeight"),
        ShowKpi = Database.GetBool(r, "ShowKpi"),
        IsDefault = Database.GetBool(r, "IsDefault"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
    };

    private static BiLayoutCard MapBiCard(SqlDataReader r) => new()
    {
        CardNo = Database.GetInt(r, "CardNo"),
        MetricKey = Database.GetString(r, "MetricKey"),
        Title = Database.GetStringOrNull(r, "Title"),
        ChartKind = Database.GetString(r, "ChartKind"),
        TopN = Database.GetInt(r, "TopN"),
        ColumnSpan = Database.GetInt(r, "ColumnSpan"),
        ShowLegend = Database.GetBool(r, "ShowLegend"),
        ShowValue = Database.GetBool(r, "ShowValue"),
        SortMode = Database.GetString(r, "SortMode"),
        DisplayOrder = Database.GetInt(r, "DisplayOrder"),
        IsVisible = Database.GetBool(r, "IsVisible"),
    };

    /// <summary>その利用者が選べる BI レイアウト (自分のもの + 全社の既定)。</summary>
    public List<BiLayout> ListBiLayouts(int? userId)
    {
        var list = _db.Query(
            BiSelect + @"
WHERE OwnerUserId IS NULL OR OwnerUserId = @User
ORDER BY CASE WHEN OwnerUserId IS NULL THEN 1 ELSE 0 END, LayoutName;",
            MapBi, ("@User", userId));

        foreach (var l in list) l.Cards = LoadBiCards(l.LayoutId);
        return list;
    }

    private List<BiLayoutCard> LoadBiCards(int layoutId) => _db.Query(@"
SELECT CardNo, MetricKey, Title, ChartKind, TopN, ColumnSpan,
       ShowLegend, ShowValue, SortMode, DisplayOrder, IsVisible
FROM dbo.m_bi_layout_card
WHERE LayoutId = @Id
ORDER BY DisplayOrder, CardNo;", MapBiCard, ("@Id", layoutId));

    public BiLayout? GetBiLayout(int layoutId)
    {
        var layout = _db.QueryFirst(BiSelect + " WHERE LayoutId = @Id;", MapBi, ("@Id", layoutId));
        if (layout is not null) layout.Cards = LoadBiCards(layoutId);
        return layout;
    }

    /// <summary>
    /// その利用者が実際に使う BI レイアウト。
    /// 自分の既定 → 自分の 1 つめ → 全社の既定 → 全社の 1 つめ → カタログの既定。
    /// </summary>
    public BiLayout ResolveBiLayout(int? userId)
    {
        var all = ListBiLayouts(userId);

        var mine = all.Where(l => l.OwnerUserId == userId && userId is not null).ToList();
        var common = all.Where(l => l.OwnerUserId is null).ToList();

        var chosen = mine.FirstOrDefault(l => l.IsDefault)
                  ?? mine.FirstOrDefault()
                  ?? common.FirstOrDefault(l => l.IsDefault)
                  ?? common.FirstOrDefault();

        if (chosen is not null && chosen.Cards.Count > 0) return chosen;

        return new BiLayout
        {
            LayoutName = "既定",
            Cards = BiMetricCatalog.DefaultCards(),
        };
    }

    /// <summary>BI レイアウトを保存する。LayoutId が 0 なら新規。</summary>
    public int SaveBiLayout(BiLayout layout, User? user = null)
    {
        Validate(layout);

        return _db.InTransaction((con, tx) =>
        {
            int id;
            if (layout.LayoutId == 0)
            {
                id = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.m_bi_layout
 (LayoutName, OwnerUserId, Description, ColumnCount, CardHeight, ShowKpi, IsDefault)
OUTPUT INSERTED.LayoutId
VALUES (@Name, @Owner, @Desc, @Cols, @Height, @Kpi, @Def);",
                    ("@Name", layout.LayoutName),
                    ("@Owner", layout.OwnerUserId),
                    ("@Desc", layout.Description),
                    ("@Cols", layout.ColumnCount),
                    ("@Height", layout.CardHeight),
                    ("@Kpi", layout.ShowKpi),
                    ("@Def", layout.IsDefault)));
            }
            else
            {
                id = layout.LayoutId;
                Database.Execute(con, tx, @"
UPDATE dbo.m_bi_layout
   SET LayoutName = @Name, Description = @Desc, ColumnCount = @Cols,
       CardHeight = @Height, ShowKpi = @Kpi, IsDefault = @Def, UpdatedAt = SYSDATETIME()
 WHERE LayoutId = @Id;",
                    ("@Id", id),
                    ("@Name", layout.LayoutName),
                    ("@Desc", layout.Description),
                    ("@Cols", layout.ColumnCount),
                    ("@Height", layout.CardHeight),
                    ("@Kpi", layout.ShowKpi),
                    ("@Def", layout.IsDefault));
            }

            /* 既定は持ち主ごとに 1 つ。ほかを降ろす */
            if (layout.IsDefault)
            {
                Database.Execute(con, tx, @"
UPDATE dbo.m_bi_layout SET IsDefault = 0
 WHERE LayoutId <> @Id
   AND ((@Owner IS NULL AND OwnerUserId IS NULL) OR OwnerUserId = @Owner);",
                    ("@Id", id), ("@Owner", layout.OwnerUserId));
            }

            /* カードは作り直す。数が減ることもあるため、消してから入れ直す */
            Database.Execute(con, tx, "DELETE FROM dbo.m_bi_layout_card WHERE LayoutId = @Id;", ("@Id", id));

            var no = 0;
            foreach (var c in layout.Cards)
            {
                no++;
                Database.Execute(con, tx, @"
INSERT INTO dbo.m_bi_layout_card
 (LayoutId, CardNo, MetricKey, Title, ChartKind, TopN, ColumnSpan,
  ShowLegend, ShowValue, SortMode, DisplayOrder, IsVisible)
VALUES (@Id, @No, @Metric, @Title, @Kind, @Top, @Span, @Legend, @Value, @Sort, @Order, @Vis);",
                    ("@Id", id), ("@No", no),
                    ("@Metric", c.MetricKey),
                    ("@Title", string.IsNullOrWhiteSpace(c.Title) ? null : c.Title),
                    ("@Kind", c.ChartKind),
                    ("@Top", c.TopN),
                    ("@Span", c.ColumnSpan),
                    ("@Legend", c.ShowLegend),
                    ("@Value", c.ShowValue),
                    ("@Sort", c.SortMode),
                    ("@Order", c.DisplayOrder == 0 ? no * 10 : c.DisplayOrder),
                    ("@Vis", c.IsVisible));
            }

            _audit?.Log(user, "BI_LAYOUT_SAVE", "m_bi_layout", id.ToString(),
                $"{layout.LayoutName} / カード {layout.Cards.Count(c => c.IsVisible)} 枚");
            return id;
        });
    }

    public void DeleteBiLayout(int layoutId, User? user = null)
    {
        _db.Execute("DELETE FROM dbo.m_bi_layout WHERE LayoutId = @Id;", ("@Id", layoutId));
        _audit?.Log(user, "BI_LAYOUT_DELETE", "m_bi_layout", layoutId.ToString());
    }

    private static void Validate(BiLayout layout)
    {
        if (string.IsNullOrWhiteSpace(layout.LayoutName))
            throw new BusinessException("レイアウトの名前を入れてください。");

        if (layout.ColumnCount is < 1 or > 3)
            throw new BusinessException("横に並べる枚数は 1 〜 3 で指定してください。");

        if (layout.CardHeight is < 140 or > 800)
            throw new BusinessException("カードの高さは 140 〜 800 で指定してください。");

        if (!layout.Cards.Any(c => c.IsVisible))
            throw new BusinessException("表示するカードが 1 枚もありません。");

        foreach (var c in layout.Cards)
        {
            var metric = BiMetricCatalog.Find(c.MetricKey)
                ?? throw new BusinessException($"知らない指標です : {c.MetricKey}");

            if (!metric.AllowedKinds.Contains(c.ChartKind))
                throw new BusinessException(
                    $"{metric.Name} は {ChartKinds.Name(c.ChartKind)} では出せません。");

            if (c.ColumnSpan > layout.ColumnCount)
                throw new BusinessException(
                    $"{metric.Name} の占める列数 ({c.ColumnSpan}) が、並べる枚数 ({layout.ColumnCount}) を超えています。");
        }
    }

    /*================================================================
     * 帳票
     *==============================================================*/

    private const string ReportSelect = @"
SELECT LayoutId, ReportKey, LayoutName, OwnerUserId, Title,
       PaperSize, Orientation, MarginTopMm, MarginBottomMm, MarginLeftMm, MarginRightMm,
       FontSize, HeaderText, FooterText, ShowCompanyName, ShowPrintedAt, ShowPageNo,
       RepeatHeader, ZebraStripe, GridLines, ShowTotalRow, IsDefault, UpdatedAt
FROM dbo.m_report_layout";

    private static ReportLayout MapReport(SqlDataReader r) => new()
    {
        LayoutId = Database.GetInt(r, "LayoutId"),
        ReportKey = Database.GetString(r, "ReportKey"),
        LayoutName = Database.GetString(r, "LayoutName"),
        OwnerUserId = Database.GetIntOrNull(r, "OwnerUserId"),
        Title = Database.GetStringOrNull(r, "Title"),
        PaperSize = Database.GetString(r, "PaperSize"),
        Orientation = Database.GetString(r, "Orientation"),
        MarginTopMm = Database.GetInt(r, "MarginTopMm"),
        MarginBottomMm = Database.GetInt(r, "MarginBottomMm"),
        MarginLeftMm = Database.GetInt(r, "MarginLeftMm"),
        MarginRightMm = Database.GetInt(r, "MarginRightMm"),
        FontSize = Database.GetDecimal(r, "FontSize"),
        HeaderText = Database.GetStringOrNull(r, "HeaderText"),
        FooterText = Database.GetStringOrNull(r, "FooterText"),
        ShowCompanyName = Database.GetBool(r, "ShowCompanyName"),
        ShowPrintedAt = Database.GetBool(r, "ShowPrintedAt"),
        ShowPageNo = Database.GetBool(r, "ShowPageNo"),
        RepeatHeader = Database.GetBool(r, "RepeatHeader"),
        ZebraStripe = Database.GetBool(r, "ZebraStripe"),
        GridLines = Database.GetBool(r, "GridLines"),
        ShowTotalRow = Database.GetBool(r, "ShowTotalRow"),
        IsDefault = Database.GetBool(r, "IsDefault"),
        UpdatedAt = Database.GetDate(r, "UpdatedAt"),
    };

    private static ReportLayoutColumn MapReportColumn(SqlDataReader r) => new()
    {
        ColumnKey = Database.GetString(r, "ColumnKey"),
        Caption = Database.GetStringOrNull(r, "Caption"),
        DisplayOrder = Database.GetInt(r, "DisplayOrder"),
        WidthMm = Database.GetDecimal(r, "WidthMm"),
        Align = Database.GetString(r, "Align"),
        ValueFormat = Database.GetString(r, "ValueFormat"),
        IsVisible = Database.GetBool(r, "IsVisible"),
        IsTotal = Database.GetBool(r, "IsTotal"),
    };

    public List<ReportLayout> ListReportLayouts(string reportKey, int? userId)
    {
        var list = _db.Query(
            ReportSelect + @"
WHERE ReportKey = @Key
  AND (OwnerUserId IS NULL OR OwnerUserId = @User)
ORDER BY CASE WHEN OwnerUserId IS NULL THEN 1 ELSE 0 END, LayoutName;",
            MapReport, ("@Key", reportKey), ("@User", userId));

        foreach (var l in list) l.Columns = LoadReportColumns(l.LayoutId);
        return list;
    }

    private List<ReportLayoutColumn> LoadReportColumns(int layoutId) => _db.Query(@"
SELECT ColumnKey, Caption, DisplayOrder, WidthMm, Align, ValueFormat, IsVisible, IsTotal
FROM dbo.m_report_layout_column
WHERE LayoutId = @Id
ORDER BY DisplayOrder, ColumnKey;", MapReportColumn, ("@Id", layoutId));

    public ReportLayout? GetReportLayout(int layoutId)
    {
        var layout = _db.QueryFirst(ReportSelect + " WHERE LayoutId = @Id;", MapReport, ("@Id", layoutId));
        if (layout is not null) layout.Columns = LoadReportColumns(layoutId);
        return layout;
    }

    /// <summary>
    /// その帳票で実際に使うレイアウト。
    /// 自分の既定 → 自分の 1 つめ → 全社の既定 → 全社の 1 つめ → カタログの既定。
    ///
    /// カタログに列が増えていた場合は、保存済みのレイアウトに足して返す
    /// (増えた列は隠しておく。設定画面で出せる)。
    /// </summary>
    public ReportLayout ResolveReportLayout(string reportKey, int? userId)
    {
        var all = ListReportLayouts(reportKey, userId);

        var mine = all.Where(l => l.OwnerUserId == userId && userId is not null).ToList();
        var common = all.Where(l => l.OwnerUserId is null).ToList();

        var chosen = mine.FirstOrDefault(l => l.IsDefault)
                  ?? mine.FirstOrDefault()
                  ?? common.FirstOrDefault(l => l.IsDefault)
                  ?? common.FirstOrDefault();

        if (chosen is null || chosen.Columns.Count == 0)
            return ReportCatalog.DefaultLayout(reportKey);

        return MergeWithCatalog(chosen);
    }

    /// <summary>
    /// 保存済みのレイアウトと、いまのカタログを突き合わせる。
    ///
    ///   ・カタログに増えた列 → 隠した状態で足す (設定画面で出せる)
    ///   ・カタログから消えた列 → 落とす (出しても値が無い)
    /// </summary>
    public static ReportLayout MergeWithCatalog(ReportLayout saved)
    {
        var def = ReportCatalog.Find(saved.ReportKey);
        if (def is null) return saved;

        var merged = saved.Clone();
        var known = def.Columns.Select(c => c.Key).ToHashSet(StringComparer.Ordinal);

        merged.Columns.RemoveAll(c => !known.Contains(c.ColumnKey));

        var maxOrder = merged.Columns.Count == 0 ? 0 : merged.Columns.Max(c => c.DisplayOrder);
        foreach (var c in def.Columns)
        {
            if (merged.Columns.Any(x => x.ColumnKey == c.Key)) continue;

            maxOrder += 10;
            merged.Columns.Add(new ReportLayoutColumn
            {
                ColumnKey = c.Key,
                Caption = c.Caption,
                DisplayOrder = maxOrder,
                WidthMm = c.WidthMm,
                Align = c.Align,
                ValueFormat = c.ValueFormat,
                IsVisible = false,
                IsTotal = c.IsTotal,
            });
        }
        return merged;
    }

    public int SaveReportLayout(ReportLayout layout, User? user = null)
    {
        ValidateReport(layout);

        return _db.InTransaction((con, tx) =>
        {
            int id;
            if (layout.LayoutId == 0)
            {
                id = Convert.ToInt32(Database.Scalar(con, tx, @"
INSERT INTO dbo.m_report_layout
 (ReportKey, LayoutName, OwnerUserId, Title, PaperSize, Orientation,
  MarginTopMm, MarginBottomMm, MarginLeftMm, MarginRightMm, FontSize,
  HeaderText, FooterText, ShowCompanyName, ShowPrintedAt, ShowPageNo,
  RepeatHeader, ZebraStripe, GridLines, ShowTotalRow, IsDefault)
OUTPUT INSERTED.LayoutId
VALUES (@Key, @Name, @Owner, @Title, @Paper, @Orient,
        @MT, @MB, @ML, @MR, @Font,
        @Header, @Footer, @Comp, @Printed, @PageNo,
        @Repeat, @Zebra, @Grid, @Total, @Def);",
                    ReportParams(layout)));
            }
            else
            {
                id = layout.LayoutId;
                Database.Execute(con, tx, @"
UPDATE dbo.m_report_layout
   SET LayoutName = @Name, Title = @Title, PaperSize = @Paper, Orientation = @Orient,
       MarginTopMm = @MT, MarginBottomMm = @MB, MarginLeftMm = @ML, MarginRightMm = @MR,
       FontSize = @Font, HeaderText = @Header, FooterText = @Footer,
       ShowCompanyName = @Comp, ShowPrintedAt = @Printed, ShowPageNo = @PageNo,
       RepeatHeader = @Repeat, ZebraStripe = @Zebra, GridLines = @Grid,
       ShowTotalRow = @Total, IsDefault = @Def, UpdatedAt = SYSDATETIME()
 WHERE LayoutId = @Id;",
                    ReportParams(layout).Append(("@Id", (object?)id)).ToArray());
            }

            if (layout.IsDefault)
            {
                Database.Execute(con, tx, @"
UPDATE dbo.m_report_layout SET IsDefault = 0
 WHERE LayoutId <> @Id AND ReportKey = @Key
   AND ((@Owner IS NULL AND OwnerUserId IS NULL) OR OwnerUserId = @Owner);",
                    ("@Id", id), ("@Key", layout.ReportKey), ("@Owner", layout.OwnerUserId));
            }

            Database.Execute(con, tx,
                "DELETE FROM dbo.m_report_layout_column WHERE LayoutId = @Id;", ("@Id", id));

            foreach (var c in layout.Columns)
            {
                Database.Execute(con, tx, @"
INSERT INTO dbo.m_report_layout_column
 (LayoutId, ColumnKey, Caption, DisplayOrder, WidthMm, Align, ValueFormat, IsVisible, IsTotal)
VALUES (@Id, @Key, @Caption, @Order, @Width, @Align, @Fmt, @Vis, @Total);",
                    ("@Id", id),
                    ("@Key", c.ColumnKey),
                    ("@Caption", string.IsNullOrWhiteSpace(c.Caption) ? null : c.Caption),
                    ("@Order", c.DisplayOrder),
                    ("@Width", c.WidthMm),
                    ("@Align", c.Align),
                    ("@Fmt", c.ValueFormat),
                    ("@Vis", c.IsVisible),
                    ("@Total", c.IsTotal));
            }

            _audit?.Log(user, "REPORT_LAYOUT_SAVE", "m_report_layout", id.ToString(),
                $"{ReportCatalog.NameOf(layout.ReportKey)} / {layout.LayoutName}");
            return id;
        });
    }

    private static (string, object?)[] ReportParams(ReportLayout l) => new (string, object?)[]
    {
        ("@Key", l.ReportKey),
        ("@Name", l.LayoutName),
        ("@Owner", l.OwnerUserId),
        ("@Title", string.IsNullOrWhiteSpace(l.Title) ? null : l.Title),
        ("@Paper", l.PaperSize),
        ("@Orient", l.Orientation),
        ("@MT", l.MarginTopMm),
        ("@MB", l.MarginBottomMm),
        ("@ML", l.MarginLeftMm),
        ("@MR", l.MarginRightMm),
        ("@Font", l.FontSize),
        ("@Header", string.IsNullOrWhiteSpace(l.HeaderText) ? null : l.HeaderText),
        ("@Footer", string.IsNullOrWhiteSpace(l.FooterText) ? null : l.FooterText),
        ("@Comp", l.ShowCompanyName),
        ("@Printed", l.ShowPrintedAt),
        ("@PageNo", l.ShowPageNo),
        ("@Repeat", l.RepeatHeader),
        ("@Zebra", l.ZebraStripe),
        ("@Grid", l.GridLines),
        ("@Total", l.ShowTotalRow),
        ("@Def", l.IsDefault),
    };

    public void DeleteReportLayout(int layoutId, User? user = null)
    {
        _db.Execute("DELETE FROM dbo.m_report_layout WHERE LayoutId = @Id;", ("@Id", layoutId));
        _audit?.Log(user, "REPORT_LAYOUT_DELETE", "m_report_layout", layoutId.ToString());
    }

    private static void ValidateReport(ReportLayout layout)
    {
        if (string.IsNullOrWhiteSpace(layout.LayoutName))
            throw new BusinessException("レイアウトの名前を入れてください。");

        if (ReportCatalog.Find(layout.ReportKey) is null)
            throw new BusinessException($"知らない帳票です : {layout.ReportKey}");

        if (!layout.Columns.Any(c => c.IsVisible))
            throw new BusinessException("出力する列が 1 つもありません。");

        if (Models.PaperSize.All.All(p => p.Code != layout.PaperSize))
            throw new BusinessException($"知らない用紙です : {layout.PaperSize}");

        if (layout.FontSize is < 6m or > 20m)
            throw new BusinessException("文字の大きさは 6 〜 20 pt で指定してください。");

        foreach (var c in layout.Columns)
        {
            if (!ColumnAligns.All.Contains(c.Align))
                throw new BusinessException($"知らない寄せ方です : {c.Align}");

            if (!ValueFormats.All.Contains(c.ValueFormat))
                throw new BusinessException($"知らない書式です : {c.ValueFormat}");

            if (c.WidthMm is < 5m or > 200m)
                throw new BusinessException(
                    $"{c.EffectiveCaption} の幅は 5 〜 200 mm で指定してください。");

            if (c.IsTotal && !ValueFormats.IsNumeric(c.ValueFormat))
                throw new BusinessException(
                    $"{c.EffectiveCaption} は文字の列なので、合計できません。");
        }
    }
}
