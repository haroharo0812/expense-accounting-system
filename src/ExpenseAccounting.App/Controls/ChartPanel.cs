using System.ComponentModel;
using System.Drawing.Drawing2D;

namespace ExpenseAccounting.App.Controls;

/// <summary>グラフの種類。</summary>
public enum ChartKind
{
    /// <summary>縦棒。系列が複数あれば横に並べる。</summary>
    Bar,

    /// <summary>折れ線。</summary>
    Line,

    /// <summary>円。系列は 1 つだけ使う。</summary>
    Pie,

    /// <summary>横棒。項目名が長いときに読みやすい。</summary>
    HorizontalBar,
}

/// <summary>グラフの 1 系列。</summary>
public sealed class ChartSeries
{
    public ChartSeries(string name, Color color, IEnumerable<decimal> values)
    {
        Name = name;
        Color = color;
        Values = values.ToList();
    }

    public string Name { get; }
    public Color Color { get; }
    public List<decimal> Values { get; }

    /// <summary>折れ線として描くか (棒グラフに 1 本だけ線を重ねたいときに使う)。</summary>
    public bool AsLine { get; set; }
}

/// <summary>
/// グラフ表示。外部ライブラリを足さずに済むよう GDI+ で自前描画する。
///
/// 業務データのグラフに要るのは
///   ・月次の推移 (棒 + 折れ線)
///   ・部門別の比較 (横棒)
///   ・構成比 (円)
/// の 3 つなので、その範囲に絞っている。
///
/// 金額は桁が大きいので、縦軸は千円・百万円へ自動で丸めて表示する。
/// </summary>
public sealed class ChartPanel : Panel
{
    private readonly List<ChartSeries> _series = new();
    private List<string> _labels = new();

    public ChartPanel()
    {
        DoubleBuffered = true;
        BackColor = Color.White;
        Font = Ui.FontBase;
    }

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public ChartKind Kind { get; set; } = ChartKind.Bar;

    /// <summary>グラフの見出し。空なら描かない。</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string Title { get; set; } = "";

    /// <summary>値の単位 (凡例の下に出す説明)。</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string ValueSuffix { get; set; } = "円";

    /// <summary>横軸の目盛りに出す文字列。</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IReadOnlyList<string> Labels => _labels;

    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public IReadOnlyList<ChartSeries> Series => _series;

    /// <summary>データが 1 件も無いときに中央へ出す文言。</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public string EmptyText { get; set; } = "表示するデータがありません。";

    /// <summary>凡例を出すか。BI 画面の表示設定から切り替える。</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowLegend { get; set; } = true;

    /// <summary>棒のそばに数字を書くか。BI 画面の表示設定から切り替える。</summary>
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    public bool ShowValues { get; set; }

    public void SetData(IEnumerable<string> labels, params ChartSeries[] series)
    {
        _labels = labels.ToList();
        _series.Clear();
        _series.AddRange(series);
        Invalidate();
    }

    public void Clear()
    {
        _labels.Clear();
        _series.Clear();
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);

        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;

        var area = new Rectangle(10, 10, Width - 20, Height - 20);

        if (!string.IsNullOrEmpty(Title))
        {
            g.DrawString(Title, Ui.FontBold, new SolidBrush(Ui.TextMain), area.Left, area.Top);
            area = new Rectangle(area.Left, area.Top + 24, area.Width, area.Height - 24);
        }

        if (_series.Count == 0 || _series.All(s => s.Values.Count == 0))
        {
            var size = g.MeasureString(EmptyText, Font);
            g.DrawString(EmptyText, Font, new SolidBrush(Ui.TextSub),
                area.Left + (area.Width - size.Width) / 2,
                area.Top + (area.Height - size.Height) / 2);
            return;
        }

        // 凡例は系列が 2 つ以上あるときだけ出す (設定で消すこともできる)
        if (ShowLegend && (_series.Count > 1 || Kind == ChartKind.Pie))
        {
            var legendHeight = DrawLegend(g, area);
            area = new Rectangle(area.Left, area.Top, area.Width, area.Height - legendHeight);
        }

        switch (Kind)
        {
            case ChartKind.Pie: DrawPie(g, area); break;
            case ChartKind.HorizontalBar: DrawHorizontalBar(g, area); break;
            default: DrawBarAndLine(g, area); break;
        }
    }

    /*================================================================
     * 縦棒・折れ線
     *==============================================================*/

    private void DrawBarAndLine(Graphics g, Rectangle area)
    {
        var count = _series.Max(s => s.Values.Count);
        if (count == 0) return;

        var (max, min) = Range();
        var unit = UnitOf(Math.Max(Math.Abs(max), Math.Abs(min)));

        const int axisWidth = 74;
        const int labelHeight = 26;
        // 縦軸の単位を書く分だけ上に空ける。
        // C# 版の不具合を修正: 16px ではいちばん上の目盛りの数字と単位が重なっていたので 24px にした
        const int unitHeight = 24;

        var plot = new Rectangle(area.Left + axisWidth, area.Top + unitHeight,
            area.Width - axisWidth - 10, area.Height - labelHeight - unitHeight);

        if (plot.Width <= 0 || plot.Height <= 0) return;

        DrawYAxis(g, plot, max, min, unit);

        var slot = (float)plot.Width / count;
        var bars = _series.Count(s => !IsLine(s));
        var barWidth = bars == 0 ? 0 : Math.Min(slot * 0.7f / bars, 46f);

        // 棒
        var barIndex = 0;
        foreach (var s in _series.Where(s => !IsLine(s)))
        {
            using var brush = new SolidBrush(s.Color);

            for (var i = 0; i < s.Values.Count; i++)
            {
                var value = (float)s.Values[i];
                var y0 = ValueToY(0, plot, max, min);
                var y1 = ValueToY(value, plot, max, min);

                var x = plot.Left + slot * i + (slot - barWidth * bars) / 2 + barWidth * barIndex;
                var top = Math.Min(y0, y1);
                var height = Math.Max(1f, Math.Abs(y1 - y0));

                g.FillRectangle(brush, x, top, barWidth, height);

                // 数字を書く。棒が細いと重なって読めないので、幅があるときだけ
                if (ShowValues && barWidth >= 22f)
                {
                    var own = UnitOf(Math.Abs(s.Values[i]));
                    var text = $"{s.Values[i] / own.Divisor:#,0.#}{own.Name}";
                    var size = g.MeasureString(text, Ui.FontSub);
                    using var valueBrush = new SolidBrush(Ui.TextSub);
                    g.DrawString(text, Ui.FontSub, valueBrush,
                        x + (barWidth - size.Width) / 2,
                        (value >= 0 ? top - size.Height : top + height) + 1);
                }
            }
            barIndex++;
        }

        // 折れ線
        foreach (var s in _series.Where(s => IsLine(s)))
        {
            using var pen = new Pen(s.Color, 2.5f);
            using var brush = new SolidBrush(s.Color);

            var points = new List<PointF>();
            for (var i = 0; i < s.Values.Count; i++)
            {
                points.Add(new PointF(
                    plot.Left + slot * i + slot / 2,
                    ValueToY((float)s.Values[i], plot, max, min)));
            }

            if (points.Count >= 2) g.DrawLines(pen, points.ToArray());
            foreach (var p in points) g.FillEllipse(brush, p.X - 3.5f, p.Y - 3.5f, 7, 7);
        }

        // 横軸のラベル。狭いときは間引く。
        // C# 版の不具合を修正: 60px を目安に間引いていたため、会社名のような長いラベルが重なっていた。
        // いちばん長いラベルの幅 (と 8px の間) を目安にする
        using var labelBrush = new SolidBrush(Ui.TextSub);
        var longest = 60f;
        for (var i = 0; i < count && i < _labels.Count; i++)
            longest = Math.Max(longest, g.MeasureString(_labels[i], Ui.FontSub).Width + 8);
        var step = Math.Max(1, (int)Math.Ceiling(longest / slot));

        for (var i = 0; i < count && i < _labels.Count; i += step)
        {
            var text = _labels[i];
            var size = g.MeasureString(text, Ui.FontSub);
            g.DrawString(text, Ui.FontSub, labelBrush,
                plot.Left + slot * i + (slot - size.Width) / 2, plot.Bottom + 4);
        }
    }

    private void DrawYAxis(Graphics g, Rectangle plot, decimal max, decimal min, (decimal Divisor, string Name) unit)
    {
        using var gridPen = new Pen(Ui.Border) { DashStyle = DashStyle.Dot };
        using var axisPen = new Pen(Ui.Border);
        using var brush = new SolidBrush(Ui.TextSub);

        // 目盛りは 5 本。C# 版の不具合を修正: グラフが低いと数字が重なっていたので、
        // 1 本あたり 24px 取れる数まで減らす
        var steps = Math.Max(1, Math.Min(5, plot.Height / 24));
        for (var i = 0; i <= steps; i++)
        {
            var value = min + (max - min) * i / steps;
            var y = ValueToY((float)value, plot, max, min);

            g.DrawLine(gridPen, plot.Left, y, plot.Right, y);

            var text = $"{value / unit.Divisor:#,0.#}";
            var size = g.MeasureString(text, Ui.FontSub);
            g.DrawString(text, Ui.FontSub, brush, plot.Left - size.Width - 6, y - size.Height / 2);
        }

        g.DrawLine(axisPen, plot.Left, plot.Top, plot.Left, plot.Bottom);

        // 単位はいちばん上に出す
        g.DrawString($"({unit.Name}{ValueSuffix})", Ui.FontSub, brush, plot.Left - 70, plot.Top - 26);

        // 0 の線は濃くする (赤字が下へ抜けるのを見せるため)
        if (min < 0m && max > 0m)
        {
            using var zeroPen = new Pen(Ui.TextSub, 1.2f);
            var zeroY = ValueToY(0, plot, max, min);
            g.DrawLine(zeroPen, plot.Left, zeroY, plot.Right, zeroY);
        }
    }

    /*================================================================
     * 横棒
     *==============================================================*/

    private void DrawHorizontalBar(Graphics g, Rectangle area)
    {
        var s = _series[0];
        var count = s.Values.Count;
        if (count == 0) return;

        var (max, min) = Range();

        // C# 版の不具合を修正: 項目名の欄を 110px に固定していたため、長い名前は左端で切れていた。
        // 欄の幅を中身に合わせ (最小 110px、最大はグラフの幅の 35%)、それでも入らない名前は末尾を「…」にする
        var longest = 0f;
        for (var i = 0; i < count && i < _labels.Count; i++)
            longest = Math.Max(longest, g.MeasureString(_labels[i], Font).Width);
        var labelWidth = Math.Max(110, Math.Min((int)Math.Ceiling(longest) + 16, (int)(area.Width * 0.35)));
        var plot = new Rectangle(area.Left + labelWidth, area.Top,
            area.Width - labelWidth - 80, area.Height - 20);

        if (plot.Width <= 0 || plot.Height <= 0) return;

        var slot = (float)plot.Height / count;
        var barHeight = Math.Min(slot * 0.62f, 30f);

        using var labelBrush = new SolidBrush(Ui.TextMain);
        using var valueBrush = new SolidBrush(Ui.TextSub);
        using var zeroPen = new Pen(Ui.Border);

        var zeroX = ValueToX(0, plot, max, min);
        g.DrawLine(zeroPen, zeroX, plot.Top, zeroX, plot.Bottom);

        for (var i = 0; i < count; i++)
        {
            var value = (float)s.Values[i];
            var x1 = ValueToX(value, plot, max, min);
            var y = plot.Top + slot * i + (slot - barHeight) / 2;

            // マイナスの棒は色を変えて、赤字だと分かるようにする
            var color = s.Values[i] < 0m ? Ui.Danger : s.Color;
            using var brush = new SolidBrush(color);

            g.FillRectangle(brush, Math.Min(zeroX, x1), y, Math.Max(1f, Math.Abs(x1 - zeroX)), barHeight);

            if (i < _labels.Count)
            {
                var text = Ellipsize(g, _labels[i], Font, labelWidth - 12);
                var size = g.MeasureString(text, Font);
                g.DrawString(text, Font, labelBrush,
                    area.Left + labelWidth - size.Width - 8, y + (barHeight - size.Height) / 2);
            }

            // 棒ごとに桁が大きく違うことがあるので、値は 1 本ずつ桁に合った単位で書く
            if (ShowValues)
            {
                var own = UnitOf(Math.Abs(s.Values[i]));
                var valueText = $"{s.Values[i] / own.Divisor:#,0.#} {own.Name}{ValueSuffix}";
                g.DrawString(valueText, Ui.FontSub, valueBrush,
                    Math.Max(zeroX, x1) + 6, y + (barHeight - 14) / 2);
            }
        }
    }

    /*================================================================
     * 円
     *==============================================================*/

    private void DrawPie(Graphics g, Rectangle area)
    {
        var s = _series[0];
        var total = s.Values.Sum(v => Math.Abs(v));
        if (total == 0m) return;

        var size = Math.Min(area.Width - 200, area.Height) - 20;
        if (size <= 20) size = Math.Min(area.Width, area.Height) - 20;
        if (size <= 0) return;

        var rect = new Rectangle(area.Left + 10, area.Top + (area.Height - size) / 2, size, size);

        var start = -90f;
        for (var i = 0; i < s.Values.Count; i++)
        {
            var sweep = (float)(Math.Abs(s.Values[i]) / total) * 360f;
            using var brush = new SolidBrush(PaletteAt(i));

            g.FillPie(brush, rect, start, sweep);
            g.DrawPie(Pens.White, rect, start, sweep);
            start += sweep;
        }

        // 内訳は右側に並べる (円の中に文字を入れると細い区画で潰れるため)
        var x = rect.Right + 24;
        var y = (float)area.Top + 4;

        using var nameBrush = new SolidBrush(Ui.TextMain);
        using var rateBrush = new SolidBrush(Ui.TextSub);

        for (var i = 0; i < s.Values.Count && y < area.Bottom - 16; i++)
        {
            using var brush = new SolidBrush(PaletteAt(i));
            g.FillRectangle(brush, x, y + 3, 12, 12);

            var name = i < _labels.Count ? _labels[i] : $"項目{i + 1}";
            var rate = Math.Abs(s.Values[i]) / total * 100m;

            g.DrawString(name, Font, nameBrush, x + 18, y);
            g.DrawString($"{rate:0.0}%  {s.Values[i]:#,0} {ValueSuffix}", Ui.FontSub, rateBrush, x + 18, y + 16);
            y += 36;
        }
    }

    /*================================================================
     * 共通
     *==============================================================*/

    private int DrawLegend(Graphics g, Rectangle area)
    {
        if (Kind == ChartKind.Pie) return 0;   // 円は内訳を右側に出すので凡例は要らない

        var x = (float)area.Left + 74;
        var y = (float)area.Bottom - 18;

        using var brush = new SolidBrush(Ui.TextSub);

        foreach (var s in _series)
        {
            using var box = new SolidBrush(s.Color);

            if (IsLine(s))
            {
                using var pen = new Pen(s.Color, 2.5f);
                g.DrawLine(pen, x, y + 7, x + 16, y + 7);
                g.FillEllipse(box, x + 5, y + 3.5f, 7, 7);
            }
            else
            {
                g.FillRectangle(box, x, y + 2, 14, 12);
            }

            var text = s.Name;
            g.DrawString(text, Ui.FontSub, brush, x + 20, y);
            x += 24 + g.MeasureString(text, Ui.FontSub).Width;
        }

        return 22;
    }

    /// <summary>
    /// 線で描く系列か。C# 版の不具合を修正: 種類を Line にしても、系列ごとに AsLine を付けないと
    /// 棒で描かれていた。種類が Line なら、すべての系列を線で描く。
    /// </summary>
    private bool IsLine(ChartSeries s) => s.AsLine || Kind == ChartKind.Line;

    /// <summary>幅に入らない文字は末尾を「…」にする。</summary>
    private static string Ellipsize(Graphics g, string text, Font font, int width)
    {
        if (g.MeasureString(text, font).Width <= width) return text;
        var s = text;
        while (s.Length > 1 && g.MeasureString(s + "…", font).Width > width) s = s[..^1];
        return s + "…";
    }

    /// <summary>目盛りの上下限。0 を必ず含め、少し余白を取る。</summary>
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
    private static (decimal Divisor, string Name) UnitOf(decimal maxAbs) => maxAbs switch
    {
        >= 100_000_000m => (100_000_000m, "億"),
        >= 1_000_000m => (1_000_000m, "百万"),
        >= 10_000m => (1_000m, "千"),
        _ => (1m, ""),
    };

    private static float ValueToY(float value, Rectangle plot, decimal max, decimal min)
    {
        var span = (float)(max - min);
        if (span == 0f) return plot.Bottom;
        return plot.Bottom - (value - (float)min) / span * plot.Height;
    }

    private static float ValueToX(float value, Rectangle plot, decimal max, decimal min)
    {
        var span = (float)(max - min);
        if (span == 0f) return plot.Left;
        return plot.Left + (value - (float)min) / span * plot.Width;
    }

    /// <summary>円グラフや系列の色。区別しやすい順に並べている。</summary>
    public static readonly Color[] Palette =
    {
        Color.FromArgb(23, 78, 128),    // 濃紺 (基準色)
        Color.FromArgb(0, 130, 114),    // 緑
        Color.FromArgb(184, 118, 0),    // 橙
        Color.FromArgb(122, 78, 158),   // 紫
        Color.FromArgb(178, 40, 40),    // 赤
        Color.FromArgb(70, 130, 180),   // 水色
        Color.FromArgb(140, 140, 90),   // 黄土
        Color.FromArgb(90, 110, 130),   // 灰青
        Color.FromArgb(150, 90, 120),   // 桃
    };

    public static Color PaletteAt(int index) => Palette[index % Palette.Length];
}
