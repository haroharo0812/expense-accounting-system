namespace ExpenseAccounting.App.Forms;

/// <summary>
/// G5b の画面で、窓が狭い・低いときに部品が重なったり切れたりしないための小道具。
///
/// これまでは固定の幅・座標・高さで並べていたため、メイン画面を最小 (中の画面およそ 890×610) にすると
/// ボタン列が右の集計の下に入り込む、左の表が右の表を押しつぶす、上下のカードが真ん中の表を隠す、
/// といったことが起きていた。広い窓では今までと同じ幅・高さのまま、狭いときだけ縮める・折り返す。
/// </summary>
internal static class G5bLayout
{
    /// <summary>
    /// 左右にドッキングした固定幅のカードを、max を上限に、残り (Fill のカード) へ reserve だけ残るよう縮める。
    /// </summary>
    public static void FitWidth(Control parent, Control side, int max, int reserve)
    {
        var inner = parent.ClientSize.Width - parent.Padding.Horizontal;
        if (inner <= 0) return;
        var w = Math.Max(160, Math.Min(max, inner - reserve));
        if (side.Width != w) side.Width = w;
    }

    /// <summary>
    /// 上下にドッキングした高さ固定のカード (cards、本来の高さ heights) を、窓が低いときだけ縮めて、
    /// 残り (Fill のカード) に minFill の高さが残るようにする。
    /// </summary>
    public static void FitHeights(Control parent, int minFill, Control[] cards, int[] heights)
    {
        var avail = parent.ClientSize.Height - parent.Padding.Vertical;
        if (avail <= 0) return;
        foreach (Control c in parent.Controls)
        {
            if (!c.Visible || cards.Contains(c)) continue;
            if (c.Dock is DockStyle.Top or DockStyle.Bottom) avail -= c.Height;
        }

        var sum = heights.Sum();
        var scale = sum + minFill <= avail ? 1.0 : Math.Max(0, avail - minFill) / (double)sum;
        for (var i = 0; i < cards.Length; i++)
        {
            var h = scale >= 1.0 ? heights[i] : Math.Max(110, (int)(heights[i] * scale));
            if (cards[i].Height != h) cards[i].Height = h;
        }
    }

    /// <summary>幅が足りないときに次の行へ折り返すボタン列 (高さは中身に合わせる)。</summary>
    public static FlowLayoutPanel WrapBar(DockStyle dock, Color back, Padding padding) => new()
    {
        Dock = dock,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        WrapContents = true,
        BackColor = back,
        Padding = padding,
    };
}
