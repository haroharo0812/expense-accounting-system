namespace ExpenseAccounting.Core.Models;

/*====================================================================
 * 表示レイアウト
 *
 * 画面の見た目を、プログラムを直さずに変えるための設定。
 *
 *   BiLayout      : BI 画面に、どのカードを、どの形で、何枚並べるか
 *   ReportLayout  : 帳票に、どの列を、どの順・幅・書式で出すか (＋用紙)
 *
 * 「選べるもの」の一覧 (指標・列) はプログラムが持ち (BiMetricCatalog /
 * ReportCatalog)、データベースには利用者が既定から変えた分だけを入れる。
 * こうしておくと、あとから指標や列が増えても設定表を作り直さずに済む。
 *==================================================================*/

/*--------------------------------------------------------------------
 * BI 画面
 *------------------------------------------------------------------*/

/// <summary>グラフの形。</summary>
public static class ChartKinds
{
    public const string Bar = "BAR";
    public const string Line = "LINE";
    public const string HorizontalBar = "HBAR";
    public const string Pie = "PIE";
    public const string Table = "TABLE";

    public static string Name(string kind) => kind switch
    {
        Bar => "棒グラフ",
        Line => "折れ線",
        HorizontalBar => "横棒",
        Pie => "円グラフ",
        Table => "表",
        _ => kind,
    };

    public static readonly string[] All = { Bar, Line, HorizontalBar, Pie, Table };
}

/// <summary>並べ替え。</summary>
public static class SortModes
{
    public const string None = "NONE";
    public const string Desc = "DESC";
    public const string Asc = "ASC";

    public static string Name(string mode) => mode switch
    {
        None => "そのまま",
        Desc => "大きい順",
        Asc => "小さい順",
        _ => mode,
    };

    public static readonly string[] All = { None, Desc, Asc };
}

/// <summary>BI 画面に出せる指標。増やすときは BiMetricCatalog に足す。</summary>
public sealed class BiMetric
{
    public string Key { get; init; } = "";
    public string Name { get; init; } = "";
    public string Description { get; init; } = "";

    /// <summary>この指標に向いた形。設定画面ではこの中から選ばせる。</summary>
    public string[] AllowedKinds { get; init; } = ChartKinds.All;

    public string DefaultKind { get; init; } = ChartKinds.Bar;

    /// <summary>上位 N 件の指定が効くか (区分別の指標だけ意味がある)。</summary>
    public bool SupportsTopN { get; init; }

    /// <summary>並べ替えが効くか。月次の推移は並べ替えると意味を失う。</summary>
    public bool SupportsSort { get; init; }
}

/// <summary>BI 画面のカード 1 枚。</summary>
public sealed class BiLayoutCard
{
    public int CardNo { get; set; }
    public string MetricKey { get; set; } = "";

    /// <summary>見出し。空なら指標の名前をそのまま使う。</summary>
    public string? Title { get; set; }

    public string ChartKind { get; set; } = ChartKinds.Bar;

    /// <summary>上位何件までにするか。0 = すべて。</summary>
    public int TopN { get; set; }

    /// <summary>横に何列ぶんを占めるか。</summary>
    public int ColumnSpan { get; set; } = 1;

    public bool ShowLegend { get; set; } = true;
    public bool ShowValue { get; set; }
    public string SortMode { get; set; } = SortModes.None;
    public int DisplayOrder { get; set; }
    public bool IsVisible { get; set; } = true;

    /// <summary>設定画面で見出しが空のときに出す名前。</summary>
    public string EffectiveTitle =>
        string.IsNullOrWhiteSpace(Title)
            ? (BiMetricCatalog.Find(MetricKey)?.Name ?? MetricKey)
            : Title!;

    public BiLayoutCard Clone() => (BiLayoutCard)MemberwiseClone();
}

/// <summary>BI 画面 1 枚ぶんの設定。</summary>
public sealed class BiLayout
{
    public int LayoutId { get; set; }
    public string LayoutName { get; set; } = "";

    /// <summary>null = 全社の既定。値が入っていればその利用者だけの設定。</summary>
    public int? OwnerUserId { get; set; }

    public string? Description { get; set; }
    public int ColumnCount { get; set; } = 2;
    public int CardHeight { get; set; } = 260;
    public bool ShowKpi { get; set; } = true;
    public bool IsDefault { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<BiLayoutCard> Cards { get; set; } = new();

    public bool IsCommon => OwnerUserId is null;

    /// <summary>実際に描くカード。表示するものだけを、並び順で返す。</summary>
    public List<BiLayoutCard> VisibleCards =>
        Cards.Where(c => c.IsVisible)
             .OrderBy(c => c.DisplayOrder).ThenBy(c => c.CardNo)
             .ToList();

    public BiLayout Clone() => new()
    {
        LayoutId = LayoutId,
        LayoutName = LayoutName,
        OwnerUserId = OwnerUserId,
        Description = Description,
        ColumnCount = ColumnCount,
        CardHeight = CardHeight,
        ShowKpi = ShowKpi,
        IsDefault = IsDefault,
        UpdatedAt = UpdatedAt,
        Cards = Cards.Select(c => c.Clone()).ToList(),
    };
}

/*--------------------------------------------------------------------
 * 帳票
 *------------------------------------------------------------------*/

/// <summary>列の寄せ。</summary>
public static class ColumnAligns
{
    public const string Left = "LEFT";
    public const string Center = "CENTER";
    public const string Right = "RIGHT";

    public static string Name(string a) => a switch
    {
        Left => "左",
        Center => "中央",
        Right => "右",
        _ => a,
    };

    public static readonly string[] All = { Left, Center, Right };
}

/// <summary>値の書式。Excel の表示形式と、印刷の文字列化に使う。</summary>
public static class ValueFormats
{
    public const string Text = "TEXT";
    public const string Money = "MONEY";
    public const string Number = "NUMBER";
    public const string Date = "DATE";
    public const string Percent = "PERCENT";

    public static string Name(string f) => f switch
    {
        Text => "文字",
        Money => "金額",
        Number => "数値",
        Date => "日付",
        Percent => "率",
        _ => f,
    };

    public static readonly string[] All = { Text, Money, Number, Date, Percent };

    /// <summary>足し算の対象にできる書式か。</summary>
    public static bool IsNumeric(string f) => f is Money or Number or Percent;
}

/// <summary>用紙。幅・高さはミリ。</summary>
public sealed class PaperSize
{
    public string Code { get; init; } = "";
    public string Name { get; init; } = "";
    public double WidthMm { get; init; }
    public double HeightMm { get; init; }

    public static readonly PaperSize[] All =
    {
        new() { Code = "A3", Name = "A3", WidthMm = 297, HeightMm = 420 },
        new() { Code = "A4", Name = "A4", WidthMm = 210, HeightMm = 297 },
        new() { Code = "A5", Name = "A5", WidthMm = 148, HeightMm = 210 },
        new() { Code = "B4", Name = "B4 (JIS)", WidthMm = 257, HeightMm = 364 },
        new() { Code = "B5", Name = "B5 (JIS)", WidthMm = 182, HeightMm = 257 },
        new() { Code = "LETTER", Name = "レター", WidthMm = 215.9, HeightMm = 279.4 },
    };

    public static PaperSize Find(string code) =>
        All.FirstOrDefault(p => p.Code == code) ?? All[1];
}

/// <summary>帳票の列 1 つぶんの設定。</summary>
public sealed class ReportLayoutColumn
{
    public string ColumnKey { get; set; } = "";

    /// <summary>見出し。空なら帳票の定義にある既定の見出しを使う。</summary>
    public string? Caption { get; set; }

    public int DisplayOrder { get; set; }
    public decimal WidthMm { get; set; } = 25m;
    public string Align { get; set; } = ColumnAligns.Left;
    public string ValueFormat { get; set; } = ValueFormats.Text;
    public bool IsVisible { get; set; } = true;

    /// <summary>合計行で足し上げる列か。</summary>
    public bool IsTotal { get; set; }

    public string EffectiveCaption => string.IsNullOrWhiteSpace(Caption) ? ColumnKey : Caption!;

    public ReportLayoutColumn Clone() => (ReportLayoutColumn)MemberwiseClone();
}

/// <summary>帳票 1 種類ぶんのレイアウト。</summary>
public sealed class ReportLayout
{
    public int LayoutId { get; set; }
    public string ReportKey { get; set; } = "";
    public string LayoutName { get; set; } = "既定";
    public int? OwnerUserId { get; set; }

    /// <summary>表題。空なら帳票の既定の名前を使う。</summary>
    public string? Title { get; set; }

    /*--- 用紙 ---*/
    public string PaperSize { get; set; } = "A4";
    public string Orientation { get; set; } = "PORTRAIT";
    public int MarginTopMm { get; set; } = 15;
    public int MarginBottomMm { get; set; } = 15;
    public int MarginLeftMm { get; set; } = 12;
    public int MarginRightMm { get; set; } = 12;
    public decimal FontSize { get; set; } = 9m;

    /*--- 見出しと脚注 ---*/
    public string? HeaderText { get; set; }
    public string? FooterText { get; set; }
    public bool ShowCompanyName { get; set; } = true;
    public bool ShowPrintedAt { get; set; } = true;
    public bool ShowPageNo { get; set; } = true;
    public bool RepeatHeader { get; set; } = true;
    public bool ZebraStripe { get; set; }
    public bool GridLines { get; set; } = true;
    public bool ShowTotalRow { get; set; } = true;

    public bool IsDefault { get; set; }
    public DateTime UpdatedAt { get; set; }

    public List<ReportLayoutColumn> Columns { get; set; } = new();

    public bool IsCommon => OwnerUserId is null;
    public bool IsLandscape => Orientation == "LANDSCAPE";

    /// <summary>実際に出す列。表示するものだけを、並び順で返す。</summary>
    public List<ReportLayoutColumn> VisibleColumns =>
        Columns.Where(c => c.IsVisible)
               .OrderBy(c => c.DisplayOrder).ThenBy(c => c.ColumnKey, StringComparer.Ordinal)
               .ToList();

    /// <summary>用紙の内側 (余白を除いた) 幅。ミリ。</summary>
    public double BodyWidthMm
    {
        get
        {
            var paper = Models.PaperSize.Find(PaperSize);
            var width = IsLandscape ? paper.HeightMm : paper.WidthMm;
            return Math.Max(10, width - MarginLeftMm - MarginRightMm);
        }
    }

    /// <summary>用紙の内側の高さ。ミリ。</summary>
    public double BodyHeightMm
    {
        get
        {
            var paper = Models.PaperSize.Find(PaperSize);
            var height = IsLandscape ? paper.WidthMm : paper.HeightMm;
            return Math.Max(10, height - MarginTopMm - MarginBottomMm);
        }
    }

    /// <summary>出す列の幅の合計。用紙に収まるかの判定に使う。</summary>
    public double TotalWidthMm => VisibleColumns.Sum(c => (double)c.WidthMm);

    /// <summary>列の幅が用紙に収まらないときに true。</summary>
    public bool Overflows => TotalWidthMm > BodyWidthMm + 0.5;

    public ReportLayout Clone() => new()
    {
        LayoutId = LayoutId,
        ReportKey = ReportKey,
        LayoutName = LayoutName,
        OwnerUserId = OwnerUserId,
        Title = Title,
        PaperSize = PaperSize,
        Orientation = Orientation,
        MarginTopMm = MarginTopMm,
        MarginBottomMm = MarginBottomMm,
        MarginLeftMm = MarginLeftMm,
        MarginRightMm = MarginRightMm,
        FontSize = FontSize,
        HeaderText = HeaderText,
        FooterText = FooterText,
        ShowCompanyName = ShowCompanyName,
        ShowPrintedAt = ShowPrintedAt,
        ShowPageNo = ShowPageNo,
        RepeatHeader = RepeatHeader,
        ZebraStripe = ZebraStripe,
        GridLines = GridLines,
        ShowTotalRow = ShowTotalRow,
        IsDefault = IsDefault,
        UpdatedAt = UpdatedAt,
        Columns = Columns.Select(c => c.Clone()).ToList(),
    };
}

/*--------------------------------------------------------------------
 * 出力する中身
 *------------------------------------------------------------------*/

/// <summary>
/// Excel と印刷に渡す、出来上がった表。
///
/// 値は文字列にせず、そのままの型 (decimal / DateTime / string) で持つ。
/// Excel では数値を数値のまま書き込みたいため。
/// </summary>
public sealed class ReportTable
{
    public string Title { get; set; } = "";
    public string? Subtitle { get; set; }

    /// <summary>実際に出す列。ReportLayout.VisibleColumns と同じ並び。</summary>
    public List<ReportLayoutColumn> Columns { get; set; } = new();

    /// <summary>1 行ぶんの値。Columns と同じ長さ・同じ並び。</summary>
    public List<object?[]> Rows { get; set; } = new();

    public int RowCount => Rows.Count;

    /// <summary>合計行。足し上げる列だけ値が入り、ほかは null。</summary>
    public object?[]? BuildTotalRow()
    {
        if (!Columns.Any(c => c.IsTotal)) return null;

        var total = new object?[Columns.Count];
        for (var i = 0; i < Columns.Count; i++)
        {
            if (!Columns[i].IsTotal) continue;

            var sum = 0m;
            foreach (var row in Rows)
            {
                if (i < row.Length && row[i] is not null && TryDecimal(row[i], out var v)) sum += v;
            }
            total[i] = sum;
        }
        return total;
    }

    /// <summary>数値として足せるか。文字列で入っていても、数字なら拾う。</summary>
    public static bool TryDecimal(object? value, out decimal result)
    {
        switch (value)
        {
            case null:
                result = 0m;
                return false;
            case decimal d:
                result = d;
                return true;
            case int i:
                result = i;
                return true;
            case long l:
                result = l;
                return true;
            case double dbl:
                result = (decimal)dbl;
                return true;
            default:
                return decimal.TryParse(
                    value.ToString()?.Replace(",", "").Replace("△", "-").Trim(),
                    out result);
        }
    }
}
