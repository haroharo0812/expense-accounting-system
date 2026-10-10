using System.Drawing.Drawing2D;
using ExpenseAccounting.Core.Navigation;

namespace ExpenseAccounting.App.Controls;

/// <summary>
/// 左のナビゲーション。区分 (見出し) → 流れ (小見出し) → 機能 の 3 段を 1 枚に描く。
///
/// ボタンを並べると数十個のコントロールになり、折りたたみや細い表示への切り替えで
/// 再配置がちらつくため、行の位置だけを持って自前で描く。
///   - 見出しを押すと区分を折りたたむ
///   - <see cref="Compact"/> にするとアイコンだけの細い表示になる (名前はツールチップ)
/// </summary>
public sealed class SideNav : Panel
{
    /*--- 色 (濃紺の地に明るい文字) ---*/
    private static readonly Color Back       = Color.FromArgb(16, 37, 61);
    private static readonly Color BackHover  = Color.FromArgb(27, 54, 86);
    private static readonly Color BackSelect = Color.FromArgb(36, 72, 114);
    private static readonly Color TextItem   = Color.FromArgb(222, 231, 241);
    private static readonly Color TextHead   = Color.FromArgb(150, 172, 197);
    private static readonly Color TextLane   = Color.FromArgb(118, 140, 166);
    private static readonly Color Divider    = Color.FromArgb(38, 62, 92);

    public const int WideWidth = 252;
    public const int CompactWidth = 60;

    private enum RowKind { Header, Lane, Item, Gap }

    private sealed class Row
    {
        public RowKind Kind;
        public MenuGroup Group = null!;
        public string Text = "";
        public string Key = "";
        public string Glyph = "";
        public Rectangle Bounds;
    }

    private IReadOnlyList<MenuGroup> _groups = [];
    private IReadOnlyDictionary<string, string> _names = new Dictionary<string, string>();
    private IReadOnlyDictionary<string, string> _descriptions = new Dictionary<string, string>();
    private readonly Dictionary<string, int> _badges = new();
    private readonly HashSet<string> _collapsed = new();
    private readonly List<Row> _rows = new();
    private readonly ToolTip _tip = new() { InitialDelay = 400, ReshowDelay = 100, AutoPopDelay = 12000 };

    private Row? _hover;
    private int _offset;
    private int _contentHeight;
    private string _selectedKey = "";
    private bool _compact;

    public event Action<string>? ItemClicked;

    public SideNav()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        BackColor = Back;
        Dock = DockStyle.Left;
        Width = S(WideWidth);
        Font = Ui.FontBase;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
    }

    private int S(int px) => (int)Math.Round(px * DeviceDpi / 96f);

    /// <summary>表示する機能の数 (機能が 1 つも無い利用者の判定に使う)。</summary>
    public int ItemCount => _groups.Sum(g => g.Items.Count());

    /// <summary>メニューを差し替える。</summary>
    /// <param name="names">機能キー → 表示名。</param>
    /// <param name="descriptions">機能キー → 説明 (ツールチップ)。</param>
    public void SetMenu(IReadOnlyList<MenuGroup> groups,
        IReadOnlyDictionary<string, string> names,
        IReadOnlyDictionary<string, string> descriptions)
    {
        _groups = groups;
        _names = names;
        _descriptions = descriptions;
        _hover = null;
        Relayout();
    }

    /// <summary>選択中の機能。折りたたまれた区分にあれば開く。</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public string SelectedKey
    {
        get => _selectedKey;
        set
        {
            _selectedKey = value;
            var g = _groups.FirstOrDefault(x => x.Items.Any(i => i.Key == value));
            if (g is not null && _collapsed.Remove(g.Id)) Relayout();

            // 選んだ行が見えていなければ見える位置まで送る
            if (_rows.FirstOrDefault(r => r.Kind == RowKind.Item && r.Key == value) is { } row)
            {
                if (row.Bounds.Top < _offset) _offset = row.Bounds.Top - S(40);
                else if (row.Bounds.Bottom > _offset + ClientSize.Height) _offset = row.Bounds.Bottom - ClientSize.Height + S(40);
                ClampOffset();
            }
            Invalidate();
        }
    }

    /// <summary>アイコンだけの細い表示。</summary>
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    public bool Compact
    {
        get => _compact;
        set
        {
            if (_compact == value) return;
            _compact = value;
            Width = S(value ? CompactWidth : WideWidth);
            Relayout();
        }
    }

    /// <summary>件数のバッジ (承認待ちなど)。0 で消す。</summary>
    public void SetBadge(string key, int count)
    {
        if (count <= 0) _badges.Remove(key);
        else _badges[key] = count;
        Invalidate();
    }

    public string DisplayName(string key) =>
        key == MenuLayout.HomeKey ? "業務メニュー" : _names.TryGetValue(key, out var n) ? n : key;

    /*================================================================
     * 配置
     *==============================================================*/

    private void Relayout()
    {
        _rows.Clear();
        var y = S(10);
        var w = Width;

        foreach (var g in _groups)
        {
            if (_compact)
            {
                if (_rows.Count > 0)
                {
                    _rows.Add(new Row { Kind = RowKind.Gap, Group = g, Bounds = new Rectangle(0, y, w, S(13)) });
                    y += S(13);
                }
            }
            else
            {
                _rows.Add(new Row { Kind = RowKind.Header, Group = g, Text = g.Title, Glyph = g.Glyph, Bounds = new Rectangle(0, y, w, S(34)) });
                y += S(34);
                if (_collapsed.Contains(g.Id))
                {
                    y += S(2);
                    continue;
                }
            }

            foreach (var lane in g.Lanes)
            {
                if (!_compact && g.Lanes.Count > 1)
                {
                    _rows.Add(new Row { Kind = RowKind.Lane, Group = g, Text = lane.Title, Bounds = new Rectangle(0, y, w, S(22)) });
                    y += S(22);
                }

                foreach (var item in lane.Items)
                {
                    var h = S(_compact ? 40 : 32);
                    _rows.Add(new Row
                    {
                        Kind = RowKind.Item,
                        Group = g,
                        Key = item.Key,
                        Glyph = item.Glyph,
                        Text = DisplayName(item.Key),
                        Bounds = new Rectangle(0, y, w, h),
                    });
                    y += h;
                }
            }

            if (!_compact) y += S(6);
        }

        _contentHeight = y + S(12);
        ClampOffset();
        Invalidate();
    }

    protected override void OnDpiChangedAfterParent(EventArgs e)
    {
        base.OnDpiChangedAfterParent(e);
        Width = S(_compact ? CompactWidth : WideWidth);
        Relayout();
    }

    /*================================================================
     * 描画
     *==============================================================*/

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Back);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.ClearTypeGridFit;
        g.TranslateTransform(0, -_offset);

        using var fmt = new StringFormat
        {
            LineAlignment = StringAlignment.Center,
            Trimming = StringTrimming.EllipsisCharacter,
            FormatFlags = StringFormatFlags.NoWrap,
        };

        foreach (var r in _rows)
        {
            var b = r.Bounds;
            var accent = Color.FromArgb(r.Group.AccentArgb);
            var accentLight = Ui.Blend(accent, Color.White, 0.55f);

            switch (r.Kind)
            {
                case RowKind.Gap:
                    using (var pen = new Pen(Divider))
                        g.DrawLine(pen, S(14), b.Top + b.Height / 2, b.Right - S(14), b.Top + b.Height / 2);
                    break;

                case RowKind.Header:
                {
                    if (ReferenceEquals(r, _hover))
                    {
                        using var hb = new SolidBrush(BackHover);
                        g.FillRectangle(hb, b);
                    }
                    Ui.DrawGlyph(g, r.Glyph, 10.5f, accentLight, new RectangleF(S(12), b.Top, S(22), b.Height));
                    using var tb = new SolidBrush(TextHead);
                    g.DrawString(r.Text, Ui.FontBold, tb, new RectangleF(S(40), b.Top, b.Width - S(70), b.Height), fmt);
                    var collapsed = _collapsed.Contains(r.Group.Id);
                    Ui.DrawGlyph(g, collapsed ? MenuLayout.Glyphs.Chevron : MenuLayout.Glyphs.ChevronDn, 7f, TextLane,
                        new RectangleF(b.Right - S(30), b.Top, S(18), b.Height));
                    break;
                }

                case RowKind.Lane:
                {
                    using var lb = new SolidBrush(TextLane);
                    g.DrawString(r.Text, Ui.FontSub, lb, new RectangleF(S(40), b.Top, b.Width - S(50), b.Height), fmt);
                    break;
                }

                case RowKind.Item:
                {
                    var selected = r.Key == _selectedKey;
                    var hover = ReferenceEquals(r, _hover);
                    if (selected || hover)
                    {
                        var pill = new Rectangle(b.X + S(8), b.Y + S(2), b.Width - S(16), b.Height - S(4));
                        using var path = Ui.RoundedRect(pill, S(10));
                        using var bb = new SolidBrush(selected ? BackSelect : BackHover);
                        g.FillPath(bb, path);
                        if (selected)
                        {
                            using var bar = new SolidBrush(accentLight);
                            g.FillRectangle(bar, b.X + S(8), b.Y + S(8), S(3), b.Height - S(16));
                        }
                    }

                    var iconRect = _compact
                        ? new RectangleF(0, b.Top, b.Width, b.Height)
                        : new RectangleF(S(30), b.Top, S(26), b.Height);
                    Ui.DrawGlyph(g, r.Glyph, _compact ? 13f : 11f, selected ? Color.White : accentLight, iconRect);

                    if (!_compact)
                    {
                        using var tb = new SolidBrush(selected ? Color.White : TextItem);
                        var font = selected ? Ui.FontBold : Ui.FontBase;
                        g.DrawString(r.Text, font, tb, new RectangleF(S(62), b.Top, b.Width - S(100), b.Height), fmt);
                    }

                    if (_badges.TryGetValue(r.Key, out var count))
                        DrawBadge(g, count, _compact
                            ? new Point(b.Right - S(14), b.Top + S(9))
                            : new Point(b.Right - S(30), b.Top + b.Height / 2));
                    break;
                }
            }
        }

        g.ResetTransform();
        DrawScrollIndicator(g);
    }

    private void DrawBadge(Graphics g, int count, Point center)
    {
        var text = count > 99 ? "99+" : count.ToString();
        using var font = new Font("Yu Gothic UI", 7.5f, FontStyle.Bold);
        var size = g.MeasureString(text, font);
        var w = Math.Max(S(18), (int)size.Width + S(6));
        var h = S(18);
        var rect = new Rectangle(center.X - w / 2, center.Y - h / 2, w, h);
        using var path = Ui.RoundedRect(rect, h);
        using var bg = new SolidBrush(Color.FromArgb(220, 53, 69));
        g.FillPath(bg, path);
        using var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        g.DrawString(text, font, Brushes.White, rect, fmt);
    }

    /*================================================================
     * 操作
     *==============================================================*/

    private Row? HitTest(Point p)
    {
        var pt = new Point(p.X, p.Y + _offset);
        return _rows.FirstOrDefault(r => (r.Kind is RowKind.Item or RowKind.Header) && r.Bounds.Contains(pt));
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        var row = HitTest(e.Location);
        if (ReferenceEquals(row, _hover)) return;

        _hover = row;
        Cursor = row is null ? Cursors.Default : Cursors.Hand;
        Invalidate();

        string? tip = null;
        if (row?.Kind == RowKind.Item)
        {
            _descriptions.TryGetValue(row.Key, out var desc);
            tip = _compact
                ? (string.IsNullOrWhiteSpace(desc) ? row.Text : row.Text + "\n" + desc)
                : desc;
        }
        _tip.SetToolTip(this, tip ?? "");
    }

    protected override void OnMouseLeave(EventArgs e)
    {
        base.OnMouseLeave(e);
        _hover = null;
        Invalidate();
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (e.Button != MouseButtons.Left) return;

        var row = HitTest(e.Location);
        if (row is null) return;

        if (row.Kind == RowKind.Header)
        {
            if (!_collapsed.Add(row.Group.Id)) _collapsed.Remove(row.Group.Id);
            _hover = null;
            Relayout();
            return;
        }

        ItemClicked?.Invoke(row.Key);
    }

    /*--- スクロール : 濃い地にスクロールバーが出ると目立つため、ホイールで動かして細い目印だけ描く ---*/

    private void ClampOffset()
    {
        var max = Math.Max(0, _contentHeight - ClientSize.Height);
        _offset = Math.Clamp(_offset, 0, max);
    }

    protected override void OnMouseWheel(MouseEventArgs e)
    {
        base.OnMouseWheel(e);
        _offset -= e.Delta / 120 * S(48);
        ClampOffset();
        _hover = HitTest(e.Location);
        Invalidate();
    }

    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        ClampOffset();
    }

    private void DrawScrollIndicator(Graphics g)
    {
        var h = ClientSize.Height;
        if (_contentHeight <= h) return;
        var thumb = Math.Max(S(30), h * h / _contentHeight);
        var top = (int)((h - thumb) * (_offset / (float)(_contentHeight - h)));
        using var path = Ui.RoundedRect(new Rectangle(ClientSize.Width - S(5), top + S(2), S(3), thumb - S(4)), S(3));
        using var brush = new SolidBrush(Color.FromArgb(70, 255, 255, 255));
        g.FillPath(brush, path);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) _tip.Dispose();
        base.Dispose(disposing);
    }
}
