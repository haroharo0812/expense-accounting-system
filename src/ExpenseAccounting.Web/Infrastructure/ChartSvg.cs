using System.Globalization;
using System.Net;
using System.Text;
using Microsoft.AspNetCore.Html;

namespace ExpenseAccounting.Web.Infrastructure;

/// <summary>グラフの種類。WinForms 版の ChartKind と同じ。</summary>
public enum ChartKind
{
    Bar,
    Line,
    Pie,
    HorizontalBar,
}

/// <summary>グラフの 1 系列。</summary>
public sealed class ChartSeries
{
    public ChartSeries(string name, string color, IEnumerable<decimal> values)
    {
        Name = name;
        Color = color;
        Values = values.ToList();
    }

    public string Name { get; }

    /// <summary>CSS の色 (#174e80 など)。</summary>
    public string Color { get; }
    public List<decimal> Values { get; }

    /// <summary>折れ線として描くか。</summary>
    public bool AsLine { get; set; }
}

/// <summary>
/// グラフを SVG で描く。WinForms 版の ChartPanel (GDI+ 自前描画) を、
/// 同じ寸法・同じ規則のまま SVG に置き換えたもの。外部ライブラリは使わない。
///
///  ・縦軸の単位は 千・百万・億 を自動で選ぶ
///  ・横棒の値ラベルは棒ごとに桁に合った単位
///  ・マイナスの横棒は赤
///  ・円の内訳は右側に並べる
/// </summary>
public sealed class ChartSvg
{
    public ChartKind Kind { get; set; } = ChartKind.Bar;
    public string Title { get; set; } = "";
    public string ValueSuffix { get; set; } = "円";
    public string EmptyText { get; set; } = "表示するデータがありません。";
    public bool ShowLegend { get; set; } = true;
    public bool ShowValues { get; set; }
    public int Width { get; set; } = 720;
    public int Height { get; set; } = 300;

    private List<string> _labels = new();
    private readonly List<ChartSeries> _series = new();

    public IReadOnlyList<ChartSeries> Series => _series;

    public ChartSvg SetData(IEnumerable<string> labels, params ChartSeries[] series)
    {
        _labels = labels.ToList();
        _series.Clear();
        _series.AddRange(series);
        return this;
    }

    /// <summary>円グラフや系列の色。WinForms 版の Palette と同じ順。</summary>
    public static readonly string[] Palette =
    {
        "#174e80", "#008272", "#b87600", "#7a4e9e", "#b22828",
        "#4682b4", "#8c8c5a", "#5a6e82", "#965a78",
    };

    public static string PaletteAt(int index) => Palette[index % Palette.Length];

    private const string TextMain = "#20262e";
    private const string TextSub = "#68707a";
    private const string Border = "#d6dbe2";
    private const string Danger = "#b22828";
    private const double FontPx = 12.5;
    private const double SubPx = 11.5;

    public IHtmlContent Render()
    {
        var sb = new StringBuilder();
        sb.Append(CultureInfo.InvariantCulture,
            $"<svg class=\"chart\" viewBox=\"0 0 {Width} {Height}\" width=\"100%\" preserveAspectRatio=\"xMidYMid meet\" role=\"img\" xmlns=\"http://www.w3.org/2000/svg\" font-family=\"'Yu Gothic UI','Meiryo',sans-serif\">");
        sb.Append($"<rect width=\"{Width}\" height=\"{Height}\" fill=\"#fff\"/>");

        double left = 10, top = 10, w = Width - 20, h = Height - 20;

        if (!string.IsNullOrEmpty(Title))
        {
            Text(sb, left, top + 14, Title, TextMain, FontPx, bold: true);
            top += 24;
            h -= 24;
        }

        if (_series.Count == 0 || _series.All(s => s.Values.Count == 0))
        {
            Text(sb, left + w / 2, top + h / 2, EmptyText, TextSub, FontPx, anchor: "middle");
            sb.Append("</svg>");
            return new HtmlString(sb.ToString());
        }

        if (ShowLegend && (_series.Count > 1 || Kind == ChartKind.Pie) && Kind != ChartKind.Pie)
        {
            DrawLegend(sb, left, top + h - 18);
            h -= 22;
        }

        switch (Kind)
        {
            case ChartKind.Pie: DrawPie(sb, left, top, w, h); break;
            case ChartKind.HorizontalBar: DrawHorizontalBar(sb, left, top, w, h); break;
            default: DrawBarAndLine(sb, left, top, w, h); break;
        }

        sb.Append("</svg>");
        return new HtmlString(sb.ToString());
    }

    /*================================================================
     * 縦棒・折れ線
     *==============================================================*/

    private void DrawBarAndLine(StringBuilder sb, double left, double top, double w, double h)
    {
        var count = _series.Max(s => s.Values.Count);
        if (count == 0) return;

        var (max, min) = Range();
        var unit = UnitOf(Math.Max(Math.Abs(max), Math.Abs(min)));

        // C# 版の不具合を修正: 単位の欄が 16px で、いちばん上の目盛りの数字と単位が重なっていたので 24px にした
        const double axisWidth = 74, labelHeight = 26, unitHeight = 24;
        double px = left + axisWidth, py = top + unitHeight;
        double pw = w - axisWidth - 10, ph = h - labelHeight - unitHeight;
        if (pw <= 0 || ph <= 0) return;

        // 縦軸
        // 目盛りは 5 本。C# 版の不具合を修正: グラフが低いと数字が重なっていたので、1 本あたり 24px 取れる数まで減らす
        var steps = Math.Max(1, Math.Min(5, (int)(ph / 24)));
        for (var i = 0; i <= steps; i++)
        {
            var value = min + (max - min) * i / steps;
            var y = ValueToY(value, py, ph, max, min);
            Line(sb, px, y, px + pw, y, Border, 1, dash: true);
            Text(sb, px - 6, y + 4, (value / unit.Divisor).ToString("#,0.#", CultureInfo.InvariantCulture), TextSub, SubPx, anchor: "end");
        }
        Line(sb, px, py, px, py + ph, Border, 1);
        Text(sb, px - 70, py - 12, $"({unit.Name}{ValueSuffix})", TextSub, SubPx);

        if (min < 0m && max > 0m)
        {
            var zy = ValueToY(0, py, ph, max, min);
            Line(sb, px, zy, px + pw, zy, TextSub, 1.2);
        }

        var slot = pw / count;
        var bars = _series.Count(s => !IsLine(s));
        var barWidth = bars == 0 ? 0 : Math.Min(slot * 0.7 / bars, 46);

        var barIndex = 0;
        foreach (var s in _series.Where(s => !IsLine(s)))
        {
            for (var i = 0; i < s.Values.Count; i++)
            {
                var y0 = ValueToY(0, py, ph, max, min);
                var y1 = ValueToY(s.Values[i], py, ph, max, min);
                var x = px + slot * i + (slot - barWidth * bars) / 2 + barWidth * barIndex;
                var rt = Math.Min(y0, y1);
                var rh = Math.Max(1, Math.Abs(y1 - y0));

                sb.Append(CultureInfo.InvariantCulture,
                    $"<rect x=\"{F(x)}\" y=\"{F(rt)}\" width=\"{F(barWidth)}\" height=\"{F(rh)}\" fill=\"{s.Color}\"><title>{Esc(Label(i))} {Esc(s.Name)}: {s.Values[i]:#,0}{Esc(ValueSuffix)}</title></rect>");

                if (ShowValues && barWidth >= 22)
                {
                    var own = UnitOf(Math.Abs(s.Values[i]));
                    var text = (s.Values[i] / own.Divisor).ToString("#,0.#", CultureInfo.InvariantCulture) + own.Name;
                    Text(sb, x + barWidth / 2, s.Values[i] >= 0 ? rt - 3 : rt + rh + 12, text, TextSub, SubPx - 1, anchor: "middle");
                }
            }
            barIndex++;
        }

        foreach (var s in _series.Where(s => IsLine(s)))
        {
            var pts = s.Values.Select((v, i) => (X: px + slot * i + slot / 2, Y: ValueToY(v, py, ph, max, min))).ToList();
            if (pts.Count >= 2)
                sb.Append($"<polyline fill=\"none\" stroke=\"{s.Color}\" stroke-width=\"2.5\" points=\"{string.Join(" ", pts.Select(p => F(p.X) + "," + F(p.Y)))}\"/>");
            for (var i = 0; i < pts.Count; i++)
                sb.Append(CultureInfo.InvariantCulture,
                    $"<circle cx=\"{F(pts[i].X)}\" cy=\"{F(pts[i].Y)}\" r=\"3.5\" fill=\"{s.Color}\"><title>{Esc(Label(i))} {Esc(s.Name)}: {s.Values[i]:#,0}{Esc(ValueSuffix)}</title></circle>");
        }

        // C# 版の不具合を修正: 60px を目安に間引いていたため、会社名のような長いラベルが重なっていた。
        // いちばん長いラベルの幅 (と 8px の間) を目安にする
        double longestLabel = 60;
        for (var i = 0; i < count && i < _labels.Count; i++)
            longestLabel = Math.Max(longestLabel, MeasureText(_labels[i], SubPx) + 8);
        var step = Math.Max(1, (int)Math.Ceiling(longestLabel / slot));
        for (var i = 0; i < count && i < _labels.Count; i += step)
            Text(sb, px + slot * i + slot / 2, py + ph + 16, _labels[i], TextSub, SubPx, anchor: "middle");
    }

    /*================================================================
     * 横棒
     *==============================================================*/

    private void DrawHorizontalBar(StringBuilder sb, double left, double top, double w, double h)
    {
        var s = _series[0];
        var count = s.Values.Count;
        if (count == 0) return;

        var (max, min) = Range();
        // C# 版の不具合を修正: 項目名の欄を 110px に固定していたため、長い名前は左端で切れていた。
        // 欄の幅を中身に合わせ (最小 110px、最大は幅の 35%)、それでも入らない名前は末尾を「…」にする
        double longest = 0;
        for (var i = 0; i < count && i < _labels.Count; i++)
            longest = Math.Max(longest, MeasureText(_labels[i], FontPx));
        var labelWidth = Math.Max(110, Math.Min(longest + 16, w * 0.35));
        double px = left + labelWidth, py = top, pw = w - labelWidth - 80, ph = h - 20;
        if (pw <= 0 || ph <= 0) return;

        var slot = ph / count;
        var barHeight = Math.Min(slot * 0.62, 30);
        var zeroX = ValueToX(0, px, pw, max, min);
        Line(sb, zeroX, py, zeroX, py + ph, Border, 1);

        for (var i = 0; i < count; i++)
        {
            var x1 = ValueToX(s.Values[i], px, pw, max, min);
            var y = py + slot * i + (slot - barHeight) / 2;
            var color = s.Values[i] < 0m ? Danger : s.Color;

            sb.Append(CultureInfo.InvariantCulture,
                $"<rect x=\"{F(Math.Min(zeroX, x1))}\" y=\"{F(y)}\" width=\"{F(Math.Max(1, Math.Abs(x1 - zeroX)))}\" height=\"{F(barHeight)}\" fill=\"{color}\"><title>{Esc(Label(i))}: {s.Values[i]:#,0}{Esc(ValueSuffix)}</title></rect>");

            if (i < _labels.Count)
                Text(sb, left + labelWidth - 8, y + barHeight / 2 + 4, Ellipsize(_labels[i], FontPx, labelWidth - 12), TextMain, FontPx, anchor: "end");

            if (ShowValues)
            {
                var own = UnitOf(Math.Abs(s.Values[i]));
                var text = (s.Values[i] / own.Divisor).ToString("#,0.#", CultureInfo.InvariantCulture) + $" {own.Name}{ValueSuffix}";
                Text(sb, Math.Max(zeroX, x1) + 6, y + barHeight / 2 + 4, text, TextSub, SubPx);
            }
        }
    }

    /*================================================================
     * 円
     *==============================================================*/

    private void DrawPie(StringBuilder sb, double left, double top, double w, double h)
    {
        var s = _series[0];
        var total = s.Values.Sum(v => Math.Abs(v));
        if (total == 0m) return;

        var size = Math.Min(w - 200, h) - 20;
        if (size <= 20) size = Math.Min(w, h) - 20;
        if (size <= 0) return;

        var cx = left + 10 + size / 2;
        var cy = top + (h - size) / 2 + size / 2;
        var r = size / 2;

        var start = -90.0;
        for (var i = 0; i < s.Values.Count; i++)
        {
            var sweep = (double)(Math.Abs(s.Values[i]) / total) * 360.0;
            var color = PaletteAt(i);
            if (sweep >= 359.99)
            {
                sb.Append($"<circle cx=\"{F(cx)}\" cy=\"{F(cy)}\" r=\"{F(r)}\" fill=\"{color}\" stroke=\"#fff\"/>");
            }
            else if (sweep > 0)
            {
                var a0 = start * Math.PI / 180;
                var a1 = (start + sweep) * Math.PI / 180;
                var large = sweep > 180 ? 1 : 0;
                sb.Append(CultureInfo.InvariantCulture,
                    $"<path d=\"M{F(cx)},{F(cy)} L{F(cx + r * Math.Cos(a0))},{F(cy + r * Math.Sin(a0))} A{F(r)},{F(r)} 0 {large} 1 {F(cx + r * Math.Cos(a1))},{F(cy + r * Math.Sin(a1))} Z\" fill=\"{color}\" stroke=\"#fff\"><title>{Esc(Label(i))}: {s.Values[i]:#,0}{Esc(ValueSuffix)}</title></path>");
            }
            start += sweep;
        }

        var x = cx + r + 24;
        var y = top + 4;
        for (var i = 0; i < s.Values.Count && y < top + h - 16; i++)
        {
            sb.Append($"<rect x=\"{F(x)}\" y=\"{F(y + 3)}\" width=\"12\" height=\"12\" fill=\"{PaletteAt(i)}\"/>");
            var rate = Math.Abs(s.Values[i]) / total * 100m;
            Text(sb, x + 18, y + 13, i < _labels.Count ? _labels[i] : $"項目{i + 1}", TextMain, FontPx);
            Text(sb, x + 18, y + 29, $"{rate.ToString("0.0", CultureInfo.InvariantCulture)}%  {s.Values[i].ToString("#,0", CultureInfo.InvariantCulture)} {ValueSuffix}", TextSub, SubPx);
            y += 36;
        }
    }

    /*================================================================
     * 共通
     *==============================================================*/

    private void DrawLegend(StringBuilder sb, double left, double y)
    {
        var x = left + 74;
        foreach (var s in _series)
        {
            if (IsLine(s))
            {
                Line(sb, x, y + 7, x + 16, y + 7, s.Color, 2.5);
                sb.Append($"<circle cx=\"{F(x + 8)}\" cy=\"{F(y + 7)}\" r=\"3.5\" fill=\"{s.Color}\"/>");
            }
            else
            {
                sb.Append($"<rect x=\"{F(x)}\" y=\"{F(y + 2)}\" width=\"14\" height=\"12\" fill=\"{s.Color}\"/>");
            }
            Text(sb, x + 20, y + 12, s.Name, TextSub, SubPx);
            x += 24 + MeasureText(s.Name, SubPx);
        }
    }

    /// <summary>
    /// 線で描く系列か。C# 版の不具合を修正: 種類を Line にしても、系列ごとに AsLine を付けないと
    /// 棒で描かれていた。種類が Line なら、すべての系列を線で描く。
    /// </summary>
    private bool IsLine(ChartSeries s) => s.AsLine || Kind == ChartKind.Line;

    /// <summary>幅に入らない文字は末尾を「…」にする。</summary>
    private static string Ellipsize(string text, double px, double width)
    {
        if (MeasureText(text, px) <= width) return text;
        var s = text;
        while (s.Length > 1 && MeasureText(s + "…", px) > width) s = s[..^1];
        return s + "…";
    }

    private string Label(int i) => i < _labels.Count ? _labels[i] : "";

    private (decimal Max, decimal Min) Range()
    {
        var all = _series.SelectMany(s => s.Values).ToList();
        if (all.Count == 0) return (1m, 0m);

        var max = Math.Max(0m, all.Max());
        var min = Math.Min(0m, all.Min());
        if (max == min) max = min + 1m;

        var margin = (max - min) * 0.1m;
        max += margin;
        if (min < 0m) min -= margin;
        return (max, min);
    }

    /// <summary>金額の桁に合わせた単位。</summary>
    public static (decimal Divisor, string Name) UnitOf(decimal maxAbs) => maxAbs switch
    {
        >= 100_000_000m => (100_000_000m, "億"),
        >= 1_000_000m => (1_000_000m, "百万"),
        >= 10_000m => (1_000m, "千"),
        _ => (1m, ""),
    };

    private static double ValueToY(decimal value, double top, double height, decimal max, decimal min)
    {
        var span = (double)(max - min);
        if (span == 0) return top + height;
        return top + height - (double)(value - min) / span * height;
    }

    private static double ValueToX(decimal value, double left, double width, decimal max, decimal min)
    {
        var span = (double)(max - min);
        if (span == 0) return left;
        return left + (double)(value - min) / span * width;
    }

    /// <summary>おおよその文字幅 (全角 1 字 = 文字の大きさ、半角はその 0.55 倍)。</summary>
    private static double MeasureText(string s, double px) =>
        s.Sum(c => c < 0x2000 ? px * 0.55 : px);

    private static string F(double v) => v.ToString("0.#", CultureInfo.InvariantCulture);
    private static string Esc(string s) => WebUtility.HtmlEncode(s);

    private static void Text(StringBuilder sb, double x, double y, string text, string color, double size,
        bool bold = false, string anchor = "start")
    {
        sb.Append($"<text x=\"{F(x)}\" y=\"{F(y)}\" fill=\"{color}\" font-size=\"{F(size)}\"{(bold ? " font-weight=\"bold\"" : "")} text-anchor=\"{anchor}\">{Esc(text)}</text>");
    }

    private static void Line(StringBuilder sb, double x1, double y1, double x2, double y2, string color, double width, bool dash = false)
    {
        sb.Append($"<line x1=\"{F(x1)}\" y1=\"{F(y1)}\" x2=\"{F(x2)}\" y2=\"{F(y2)}\" stroke=\"{color}\" stroke-width=\"{F(width)}\"{(dash ? " stroke-dasharray=\"1,2\"" : "")}/>");
    }
}
