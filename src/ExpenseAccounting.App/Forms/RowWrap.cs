namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 横 1 列に並べた部品を、幅が足りないときだけ次の段へ折り返す (G8 の画面用)。
///
/// これらの画面は 1440 幅を前提に部品を固定の位置へ置いていて、メイン画面を小さくすると
/// 右端の部品が切れたり重なったりしていた。画面の OnLayout で、いまの幅に合わせて
/// 位置を決め直し、必要な高さを返す。幅が足りていれば今までと同じ位置になる。
///
/// 部品は「まとまり」(見出しと入力欄など) ごとに折り返し、まとまりの途中では切らない。
/// </summary>
public static class RowWrap
{
    /// <summary>1 つの部品。Advance は次の部品までの幅 (0 以下なら部品の幅 + gap)、Dy は段の上端からのずれ。</summary>
    public readonly record struct Item(Control Control, int Advance, int Dy);

    /// <summary>部品のまとまりを並べる。戻り値は使った段の数。</summary>
    public static int Place(int x0, int y0, int width, int lineHeight, int gap, IEnumerable<IReadOnlyList<Item>> groups)
    {
        int x = x0, line = 0;
        foreach (var group in groups)
        {
            var groupWidth = group.Sum(it => AdvanceOf(it, gap));
            if (x > x0 && x + groupWidth - gap > width)
            {
                x = x0;
                line++;
            }
            foreach (var it in group)
            {
                Move(it.Control, x, y0 + line * lineHeight + it.Dy);
                x += AdvanceOf(it, gap);
            }
        }
        return line + 1;
    }

    private static int AdvanceOf(Item it, int gap) => it.Advance > 0 ? it.Advance : it.Control.Width + gap;

    /// <summary>位置が変わるときだけ動かす (並べ直しを繰り返さないように)。</summary>
    public static void Move(Control c, int x, int y)
    {
        if (c.Left != x || c.Top != y) c.Location = new Point(x, y);
    }

    public static void Height(Control c, int h)
    {
        if (c.Height != h) c.Height = h;
    }

    public static void Width(Control c, int w)
    {
        if (c.Width != w) c.Width = w;
    }

    /// <summary>
    /// 下端の行 (左にボタン、右に説明) を、幅が足りないときだけ 2 段にする。
    /// 足りていれば今までどおり右に置き、足りなければ説明をボタンの下の段へ回す。
    /// </summary>
    /// <returns>2 段にしたか</returns>
    public static bool Stack(Control bottom, Control right, int rightWidth, int contentWidth, Control buttons,
                             int baseHeight, int lowerHeight, int width)
    {
        var narrow = buttons.Width + contentWidth > width;
        var dock = narrow ? DockStyle.Bottom : DockStyle.Right;
        if (right.Dock != dock) right.Dock = dock;
        if (narrow) Height(right, lowerHeight);
        else Width(right, Math.Max(contentWidth, Math.Min(rightWidth, width - buttons.Width)));
        Height(bottom, narrow ? baseHeight + lowerHeight : baseHeight);
        return narrow;
    }

    /// <summary>下の表と上下に分け合う高さ (グラフなど)。残りの半分を超えず、最小 min、最大 max。</summary>
    public static int Share(int available, int min, int max) => Math.Max(min, Math.Min(max, available / 2));
}
