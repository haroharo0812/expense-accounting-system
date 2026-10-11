namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 商品・販売見積・製造・在庫の画面で、狭い窓 (メイン画面が最小のとき、中の画面の幅およそ 890) でも
/// 部品が重ならないようにする配置の手伝い。広いときは今までと同じ位置に並ぶ。
/// </summary>
internal static class G5aLayout
{
    private const int FilterHeight = 58;

    /// <summary>
    /// 親の配置の途中 (Resize の中) で高さを変えると、その回の配置には反映されないことがあるため、
    /// 高さが変わったときは親の配置をもう一度やり直す。
    /// </summary>
    private static void SetHeight(Control c, int height)
    {
        if (c.Height == height) return;
        c.Height = height;
        if (c.IsHandleCreated && c.Parent is { } parent)
            c.BeginInvoke(() => { if (!parent.IsDisposed) parent.PerformLayout(); });
    }
    private const int FilterRow = 38;

    /// <summary>
    /// 検索条件の帯 (高さ 58 の白いパネル)。部品は今までと同じ位置に置き、
    /// 右端に収まらないときだけ、収まらない見出しから後ろを 2 行目へ回して高さを増やす。
    /// 部品をすべて追加した後に呼ぶ。
    /// </summary>
    public static void WrapFilter(Panel filter)
    {
        var origin = filter.Controls.Cast<Control>().ToDictionary(c => c, c => c.Location);
        var ordered = origin.Keys.OrderBy(c => origin[c].X).ToList();
        var busy = false;

        void Arrange()
        {
            if (busy) return;
            busy = true;
            try
            {
                var k = WrapIndex(ordered, origin, filter.ClientSize.Width - 12);
                var shift = k < 0 ? 0 : origin[ordered[k]].X - 14;
                for (var i = 0; i < ordered.Count; i++)
                {
                    var p = origin[ordered[i]];
                    ordered[i].Location = k >= 0 && i >= k ? new Point(p.X - shift, p.Y + FilterRow) : p;
                }
                SetHeight(filter, k < 0 ? FilterHeight : FilterHeight + FilterRow);
                filter.Invalidate();
            }
            finally
            {
                busy = false;
            }
        }

        filter.Resize += (_, _) => Arrange();
        Arrange();
    }

    private static int WrapIndex(List<Control> ordered, Dictionary<Control, Point> origin, int limit)
    {
        for (var i = 0; i < ordered.Count; i++)
        {
            if (origin[ordered[i]].X + ordered[i].Width <= limit) continue;
            // 見出し (Ui.Caption) の位置まで戻って、見出しと入力欄をまとめて回す
            var k = i;
            while (k > 0 && !IsCaption(ordered[k])) k--;
            return k <= 0 ? -1 : k;
        }
        return -1;
    }

    private static bool IsCaption(Control c) => c is Label l && l.ForeColor == Ui.TextSub;

    /// <summary>
    /// 画面下のボタンの帯 (左にボタンの FlowLayoutPanel、右に件数などのパネル)。
    /// 横に並びきらないときは、右のパネルをボタンの下の行へ回して帯の高さを増やす。
    /// </summary>
    /// <param name="baseHeight">今までの高さ</param>
    /// <param name="extra">2 行にしたとき、ボタンの下に足す高さ</param>
    /// <param name="labelTop">右のパネルの中で、いちばん上の文字の y</param>
    public static void StackBottom(Panel bottom, Control flow, Panel right, int baseHeight, int extra, int labelTop)
    {
        var rightWidth = right.Width;
        var busy = false;

        void Arrange()
        {
            if (busy) return;
            busy = true;
            try
            {
                var inner = bottom.ClientSize.Width - bottom.Padding.Horizontal;
                var flowSize = flow.PreferredSize;
                var stacked = inner > 0 && flowSize.Width + rightWidth > inner;
                if (!stacked)
                {
                    right.Dock = DockStyle.Right;
                    right.Width = rightWidth;
                    SetHeight(bottom, baseHeight);
                    return;
                }

                var buttonsBottom = bottom.Padding.Top + flowSize.Height;
                // 右のパネルはボタンの列と重ねない (重ねると描く順によってボタンが隠れる)。
                // パネルの中の文字は labelTop だけ下がるので、その分も高さに入れる。
                SetHeight(bottom, Math.Max(baseHeight, buttonsBottom + labelTop + extra - 4));
                right.Dock = DockStyle.None;
                right.Bounds = new Rectangle(bottom.Padding.Left, buttonsBottom, inner, Math.Max(0, bottom.Height - buttonsBottom));
                flow.BringToFront();
            }
            finally
            {
                busy = false;
            }
        }

        bottom.Resize += (_, _) => Arrange();
        Arrange();
    }
}
