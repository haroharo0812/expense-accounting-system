using System.Drawing.Drawing2D;
using ExpenseAccounting.Core.Navigation;

namespace ExpenseAccounting.App.Controls;

/// <summary>
/// 業務メニューの盤面。区分ごとのカードに、流れ (レーン) を 1 行ずつ並べ、
/// 機能をアイコンのタイルで描く。業務の流れのレーンはタイルを矢印でつなぎ、番号を振る。
///
/// 幅に合わせて折り返し、必要な高さを <see cref="Control.Height"/> に入れる
/// (縦のスクロールは親のパネルに任せる)。
/// </summary>
public sealed class MenuBoard : Control
{
    /// <summary>上の帯に出す操作 (よく使う機能への近道)。</summary>
    public sealed record QuickAction(string Key, string Glyph, string Text, bool Emphasis = false);

    private sealed record Hit(Rectangle Bounds, string Key);

    private IReadOnlyList<MenuGroup> _groups = [];
    private IReadOnlyDictionary<string, string> _names = new Dictionary<string, string>();
    private IReadOnlyList<QuickAction> _actions = [];
    private readonly Dictionary<string, int> _badges = new();
    private readonly List<Hit> _hits = new();
    private readonly ToolTip _tip = new() { InitialDelay = 500, AutoPopDelay = 12000 };
    private IReadOnlyDictionary<string, string> _descriptions = new Dictionary<string, string>();

    private string _greeting = "";
    private string _subline = "";
    private string? _hoverKey;
    private bool _layoutOnly;

    public event Action<string>? ItemClicked;

    public MenuBoard()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Ui.Surface;
        Font = Ui.FontBase;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
    }

    private int S(int px) => (int)Math.Round(px * DeviceDpi / 96f);

    public void SetContent(
        string greeting,
        string subline,
        IReadOnlyList<QuickAction> actions,
        IReadOnlyList<MenuGroup> groups,
        IReadOnlyDictionary<string, string> names,
        IReadOnlyDictionary<string, string> descriptions)
    {
        _greeting = greeting;
        _subline = subline;
        _actions = actions;
        _groups = groups;
        _names = names;
        _descriptions = descriptions;
        UpdateHeight();
        Invalidate();
    }

    public void SetBadge(string key, int count)
    {
        if (count <= 0) _badges.Remove(key);
        else _badges[key] = count;
        Invalidate();
    }

    /// <summary>描画せずに配置だけ計算し、必要な高さを返す。</summary>
    public int MeasureHeight()
    {
        using var bmp = new Bitmap(1, 1);
        using var g = Graphics.FromImage(bmp);
        _layoutOnly = true;
        try { return Render(g); }
        finally { _layoutOnly = false; }
    }

    private void UpdateHeight()
    {
        if (Width <= 0) return;
        var h = MeasureHeight();
        if (Height != h) Height = h;
    }

    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        UpdateHeight();
    }

    private string NameOf(string key) => _names.TryGetValue(key, out var n) ? n : key;

    /*================================================================
     * 描画 (配置の計算も兼ねる)
     *==============================================================*/

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(BackColor);
        Render(e.Graphics);
    }

    /// <summary>盤面を描き、使った高さを返す。<see cref="_layoutOnly"/> のときは位置だけ求める。</summary>
    private int Render(Graphics g)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        _hits.Clear();

        var width = Width;
        var y = 0;

        y = RenderHero(g, width, y);
        y += S(18);

        foreach (var group in _groups)
        {
            y = RenderGroup(g, group, width, y);
            y += S(16);
        }

        return y + S(8);
    }

    /*--- 上の帯 : あいさつと近道 ---*/
    private int RenderHero(Graphics g, int width, int top)
    {
        var height = S(_actions.Count > 0 ? 132 : 84);
        var rect = new Rectangle(0, top, width - 1, height);

        if (!_layoutOnly)
        {
            using var path = Ui.RoundedRect(rect, S(16));
            using var brush = new LinearGradientBrush(rect, Color.FromArgb(19, 64, 112), Color.FromArgb(28, 110, 140), LinearGradientMode.Horizontal);
            g.FillPath(brush, path);

            // 右側に大きな飾りのアイコン
            var deco = new RectangleF(width - S(180), top, S(150), height);
            var clip = g.Clip;
            g.SetClip(path);
            Ui.DrawGlyph(g, MenuLayout.Glyphs.Apps, 60f, Color.FromArgb(26, 255, 255, 255), deco);
            g.Clip = clip;

            using var titleFont = new Font("Yu Gothic UI", 15f, FontStyle.Bold);
            g.DrawString(_greeting, titleFont, Brushes.White, S(24), top + S(16));
            using var sub = new SolidBrush(Color.FromArgb(200, 222, 240));
            g.DrawString(_subline, Ui.FontBase, sub, S(26), top + S(50));
        }

        // 近道のボタン
        var x = S(24);
        var by = top + S(84);
        foreach (var a in _actions)
        {
            var textSize = g.MeasureString(a.Text, Ui.FontBold);
            var w = (int)textSize.Width + S(48);
            var b = new Rectangle(x, by, w, S(34));
            if (b.Right > width - S(16)) break;

            _hits.Add(new Hit(b, a.Key));
            if (!_layoutOnly)
            {
                var hover = _hoverKey == a.Key;
                using var path = Ui.RoundedRect(b, S(34));
                var fill = a.Emphasis
                    ? (hover ? Color.FromArgb(255, 255, 255) : Color.FromArgb(240, 248, 255))
                    : (hover ? Color.FromArgb(70, 255, 255, 255) : Color.FromArgb(40, 255, 255, 255));
                using var bg = new SolidBrush(fill);
                g.FillPath(bg, path);
                var fore = a.Emphasis ? Ui.PrimaryDark : Color.White;
                Ui.DrawGlyph(g, a.Glyph, 10f, fore, new RectangleF(b.X + S(10), b.Y, S(20), b.Height));
                using var fb = new SolidBrush(fore);
                using var fmt = new StringFormat { LineAlignment = StringAlignment.Center };
                g.DrawString(a.Text, Ui.FontBold, fb, new RectangleF(b.X + S(34), b.Y, b.Width - S(36), b.Height), fmt);

                if (_badges.TryGetValue(a.Key, out var count))
                    DrawBadge(g, count, new Point(b.Right - S(4), b.Top + S(3)));
            }
            x = b.Right + S(10);
        }

        return top + height;
    }

    /*--- 区分のカード ---*/
    private int RenderGroup(Graphics g, MenuGroup group, int width, int top)
    {
        var accent = Color.FromArgb(group.AccentArgb);
        var pad = S(20);
        var labelWidth = S(128);
        var tileW = S(132);
        var tileH = S(104);
        var stepGap = S(30);
        var setGap = S(12);
        var rowGap = S(14);

        // 中身の高さを先に求めるため、配置を 2 回に分けず y を進めながら矩形を集める
        var tiles = new List<(Rectangle Rect, MenuItemDef Item, int Step, bool Steps, bool WrappedStart)>();
        var lanes = new List<(MenuLane Lane, int Top, int Bottom)>();

        var y = top + S(70);
        var areaLeft = pad + labelWidth;
        var areaRight = width - pad;

        foreach (var lane in group.Lanes)
        {
            var steps = lane.Flow == LaneFlow.Steps && lane.Items.Count > 1;
            var gap = steps ? stepGap : setGap;
            var laneTop = y;
            var x = areaLeft;
            var step = 0;

            foreach (var item in lane.Items)
            {
                step++;
                var wrapped = false;
                if (x + tileW > areaRight && x > areaLeft)
                {
                    // 折り返し : 次の行の先頭にも矢印を出して、流れが続くことを示す
                    y += tileH + rowGap;
                    x = areaLeft + (steps ? stepGap : 0);
                    wrapped = true;
                }
                tiles.Add((new Rectangle(x, y, tileW, tileH), item, step, steps, wrapped));
                x += tileW + gap;
            }

            y += tileH;
            lanes.Add((lane, laneTop, y));
            y += S(18);
        }

        var bottom = y - S(18) + pad;
        var card = new Rectangle(0, top, width - 1, bottom - top);

        if (!_layoutOnly)
        {
            /*--- カード ---*/
            using (var shadowPath = Ui.RoundedRect(new Rectangle(card.X + 1, card.Y + S(2), card.Width - 2, card.Height), S(14)))
            using (var shadow = new SolidBrush(Color.FromArgb(14, 20, 40, 70)))
                g.FillPath(shadow, shadowPath);

            using var cardPath = Ui.RoundedRect(card, S(14));
            g.FillPath(Brushes.White, cardPath);
            using (var border = new Pen(Color.FromArgb(226, 231, 238)))
                g.DrawPath(border, cardPath);

            // 左端の色の帯
            var clip = g.Clip;
            g.SetClip(cardPath);
            using (var band = new SolidBrush(accent))
                g.FillRectangle(band, card.X, card.Y, S(5), card.Height);
            g.Clip = clip;

            /*--- 見出し ---*/
            var circle = new Rectangle(pad, top + S(16), S(38), S(38));
            using (var cb = new SolidBrush(Ui.Blend(accent, Color.White, 0.86f)))
                g.FillEllipse(cb, circle);
            Ui.DrawGlyph(g, group.Glyph, 13f, accent, circle);

            using var titleFont = new Font("Yu Gothic UI", 12.5f, FontStyle.Bold);
            using var titleBrush = new SolidBrush(Ui.TextMain);
            g.DrawString(group.Title, titleFont, titleBrush, circle.Right + S(12), top + S(14));
            using var subBrush = new SolidBrush(Ui.TextSub);
            g.DrawString(group.Description, Ui.FontSub, subBrush, circle.Right + S(13), top + S(38));

            /*--- レーン ---*/
            for (var i = 0; i < lanes.Count; i++)
            {
                var (lane, laneTop, _) = lanes[i];
                if (i > 0)
                {
                    using var sep = new Pen(Color.FromArgb(236, 239, 244));
                    g.DrawLine(sep, pad, laneTop - S(9), width - pad, laneTop - S(9));
                }

                using var laneBrush = new SolidBrush(Ui.TextMain);
                g.DrawString(lane.Title, Ui.FontBold, laneBrush,
                    new RectangleF(pad, laneTop + S(30), labelWidth - S(10), S(40)));

                var steps = lane.Flow == LaneFlow.Steps && lane.Items.Count > 1;
                var tag = steps ? "業務の流れ" : "機能";
                var tagSize = g.MeasureString(tag, Ui.FontSub);
                var tagRect = new Rectangle(pad, laneTop + S(56), (int)tagSize.Width + S(12), S(20));
                using (var tagPath = Ui.RoundedRect(tagRect, S(20)))
                using (var tagBg = new SolidBrush(steps ? Ui.Blend(accent, Color.White, 0.88f) : Color.FromArgb(240, 242, 245)))
                    g.FillPath(tagBg, tagPath);
                using (var tagFg = new SolidBrush(steps ? accent : Ui.TextSub))
                using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(tag, Ui.FontSub, tagFg, tagRect, fmt);
            }
        }

        /*--- タイルと矢印 ---*/
        for (var i = 0; i < tiles.Count; i++)
        {
            var t = tiles[i];
            _hits.Add(new Hit(t.Rect, t.Item.Key));
            if (_layoutOnly) continue;

            if (t.Steps && t.Step > 1)
            {
                var prev = tiles[i - 1].Rect;
                var arrowColor = Ui.Blend(accent, Color.White, 0.35f);
                if (t.WrappedStart)
                    DrawArrow(g, new Point(t.Rect.Left - stepGap + S(6), t.Rect.Top + t.Rect.Height / 2), new Point(t.Rect.Left - S(6), t.Rect.Top + t.Rect.Height / 2), arrowColor);
                else
                    DrawArrow(g, new Point(prev.Right + S(6), prev.Top + prev.Height / 2), new Point(t.Rect.Left - S(6), t.Rect.Top + t.Rect.Height / 2), arrowColor);
            }

            DrawTile(g, t.Rect, t.Item, accent, t.Steps ? t.Step : 0);
        }

        return bottom;
    }

    private void DrawTile(Graphics g, Rectangle r, MenuItemDef item, Color accent, int step)
    {
        var hover = _hoverKey == item.Key;

        using var path = Ui.RoundedRect(r, S(12));
        if (hover)
        {
            using var glow = Ui.RoundedRect(new Rectangle(r.X - 1, r.Y + S(2), r.Width + 2, r.Height + 1), S(12));
            using var gb = new SolidBrush(Color.FromArgb(30, accent));
            g.FillPath(gb, glow);
        }
        using (var bg = new SolidBrush(hover ? Ui.Blend(accent, Color.White, 0.94f) : Color.FromArgb(250, 251, 253)))
            g.FillPath(bg, path);
        using (var border = new Pen(hover ? accent : Color.FromArgb(222, 227, 234), hover ? 1.5f : 1f))
            g.DrawPath(border, path);

        // アイコン
        var circle = new Rectangle(r.X + (r.Width - S(46)) / 2, r.Y + S(12), S(46), S(46));
        using (var cb = new SolidBrush(hover ? accent : Ui.Blend(accent, Color.White, 0.86f)))
            g.FillEllipse(cb, circle);
        Ui.DrawGlyph(g, item.Glyph, 15f, hover ? Color.White : accent, circle);

        // 手順の番号
        if (step > 0)
        {
            using var nf = new Font("Segoe UI", 7.5f, FontStyle.Bold);
            using var nb = new SolidBrush(Ui.Blend(accent, Color.White, 0.25f));
            g.DrawString(step.ToString(), nf, nb, r.X + S(7), r.Y + S(5));
        }

        // 名前 (2 行まで)
        var name = item.Key == MenuLayout.HomeKey ? "業務メニュー" : NameOf(item.Key);
        using var tb = new SolidBrush(Ui.TextMain);
        using var fmt = new StringFormat
        {
            Alignment = StringAlignment.Center,
            LineAlignment = StringAlignment.Near,
            Trimming = StringTrimming.EllipsisCharacter,
        };
        g.DrawString(name, Ui.FontSub, tb, new RectangleF(r.X + S(6), r.Y + S(64), r.Width - S(12), S(36)), fmt);

        if (_badges.TryGetValue(item.Key, out var count))
            DrawBadge(g, count, new Point(r.Right - S(10), r.Top + S(10)));
    }

    private void DrawArrow(Graphics g, Point from, Point to, Color color)
    {
        using var pen = new Pen(color, S(2)) { StartCap = LineCap.Round };
        pen.CustomEndCap = new AdjustableArrowCap(3.2f, 3.2f, true);
        g.DrawLine(pen, from, to);
    }

    private void DrawBadge(Graphics g, int count, Point center)
    {
        var text = count > 99 ? "99+" : count.ToString();
        using var font = new Font("Yu Gothic UI", 7.5f, FontStyle.Bold);
        var size = g.MeasureString(text, font);
        var w = Math.Max(S(20), (int)size.Width + S(6));
        var h = S(20);
        var rect = new Rectangle(center.X - w / 2, center.Y - h / 2, w, h);
        using var path = Ui.RoundedRect(rect, h);
        using var bg = new SolidBrush(Color.FromArgb(220, 53, 69));
        g.FillPath(bg, path);
        using var pen = new Pen(Color.White, S(2));
        g.DrawPath(pen, path);
        using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, font, Brushes.White, rect, fmt);
    }

    /*================================================================
     * 操作
     *==============================================================*/

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var key = _hits.FirstOrDefault(h => h.Bounds.Contains(e.Location))?.Key;
        if (key == _hoverKey) return;

        _hoverKey = key;
        Cursor = key is null ? Cursors.Default : Cursors.Hand;
        _tip.SetToolTip(this, key is not null && _descriptions.TryGetValue(key, out var d) ? d : "");
        Invalidate();
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        if (_hoverKey is null) return;
        _hoverKey = null;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;
        var key = _hits.FirstOrDefault(h => h.Bounds.Contains(e.Location))?.Key;
        if (key is not null) ItemClicked?.Invoke(key);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tip.Dispose();
        base.Dispose(disposing);
    }
}
