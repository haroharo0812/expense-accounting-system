namespace ExpenseAccounting.App.Forms;

/// <summary>
/// G2 (レポート・決算・税務) の画面で、幅・高さに合わせて部品の並びを変える小道具。
///
/// これらの画面は部品を座標で置いているため、メイン画面を最小 (中の画面およそ 890×610) にすると
/// 条件の欄やボタンが右にはみ出したり、ボタンと集計の文字が重なったりしていた。
/// 広いときは今までと同じ座標のまま、入りきらないときだけ次の行へ送る。
/// </summary>
internal static class G2Layout
{
    /// <summary>条件の欄で、次の行へ送るときの行の高さ。</summary>
    private const int RowStep = 36;

    /// <summary>
    /// 条件の欄 (座標で部品を置いた Panel) を、幅に合わせて折り返す。
    /// groupSizes は、追加した順の部品を「まとまり」(見出し + 入力欄など) に分ける個数。
    /// 右端に入りきらないまとまりは、次の行の左端 (x = 14) へ送り、行が増えた分だけ欄の高さを伸ばす。
    /// </summary>
    public static void WrapFilter(Panel filter, params int[] groupSizes)
    {
        var baseHeight = filter.Height;
        var controls = filter.Controls.Cast<Control>().ToList();
        var groups = new List<List<Control>>();
        var index = 0;
        foreach (var size in groupSizes)
        {
            groups.Add(controls.Skip(index).Take(size).ToList());
            index += size;
        }
        if (index < controls.Count) groups.Add(controls.Skip(index).ToList());

        var origin = controls.ToDictionary(c => c, c => c.Location);
        var arranging = false;

        void Arrange()
        {
            if (arranging || filter.ClientSize.Width <= 0) return;
            arranging = true;
            try
            {
                var limit = filter.ClientSize.Width - 12;
                int shift = 0, row = 0;
                filter.SuspendLayout();
                foreach (var g in groups)
                {
                    if (g.Count == 0) continue;
                    var minX = g.Min(c => origin[c].X);
                    var maxRight = g.Max(c => origin[c].X + c.Width);
                    if (maxRight + shift > limit && minX + shift > 14)
                    {
                        row++;
                        shift = 14 - minX;
                    }
                    foreach (var c in g)
                    {
                        var p = new Point(origin[c].X + shift, origin[c].Y + row * RowStep);
                        if (c.Location != p) c.Location = p;
                    }
                }
                var h = baseHeight + row * RowStep;
                if (filter.Height != h) filter.Height = h;
                filter.ResumeLayout();
                filter.Invalidate();
            }
            finally
            {
                arranging = false;
            }
        }

        filter.Resize += (_, _) => Arrange();
        /* 集計の文字のように、表示した後で幅が変わる部品もある */
        foreach (var c in controls) c.SizeChanged += (_, _) => Arrange();
        Arrange();
    }

    /// <summary>
    /// 下の帯 (左にボタンの並び、右に集計の文字) で、並びきらないときは集計の文字をボタンの下の行へ回す。
    /// right は Dock = Right の Panel。回したときは Dock = Bottom (高さ narrowExtra) にし、帯をその分だけ高くする。
    /// </summary>
    public static void WrapBottom(Panel bottom, Control flow, Panel right, int narrowExtra)
    {
        var baseHeight = bottom.Height;
        var rightWidth = right.Width;
        var arranging = false;

        void Arrange()
        {
            if (arranging || bottom.ClientSize.Width <= 0) return;
            arranging = true;
            try
            {
                var narrow = flow.PreferredSize.Width + rightWidth > bottom.ClientSize.Width;
                if (narrow && right.Dock != DockStyle.Bottom)
                {
                    right.Dock = DockStyle.Bottom;
                    right.Height = narrowExtra;
                    bottom.Height = baseHeight + narrowExtra;
                }
                else if (!narrow && right.Dock != DockStyle.Right)
                {
                    right.Dock = DockStyle.Right;
                    right.Width = rightWidth;
                    bottom.Height = baseHeight;
                }
            }
            finally
            {
                arranging = false;
            }
        }

        bottom.Resize += (_, _) => Arrange();
        Arrange();
    }
}
