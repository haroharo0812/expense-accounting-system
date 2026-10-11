namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 画面の幅・高さに合わせて配置を組み替える (システム管理の画面で共通)。
///
/// 以前は幅が足りないと、右に寄せた集計の欄が最後のボタンの上に重なっていた。
/// 広いときはこれまでと同じ 1 段 (ボタンの並びの右に集計)、狭いときはボタンを折り返し、
/// 集計をその下の段に移す。高さが足りないときは上の段を縮めて、下の一覧が見えるようにする。
/// </summary>
internal static class G9bLayout
{
    /// <summary>部品を左から並べたときの 1 段の幅 (余白込み)。</summary>
    public static int SingleRowWidth(FlowLayoutPanel flow)
    {
        var w = flow.Padding.Horizontal;
        foreach (Control c in flow.Controls) w += c.Margin.Horizontal + Measure(c).Width;
        return w;
    }

    /// <summary>並べるときの大きさ (AutoSize の部品は、まだ並べていなくても中身から決まる大きさ)。</summary>
    private static Size Measure(Control c) => c.AutoSize ? c.PreferredSize : c.Size;

    /// <summary>指定の幅で折り返したときの高さ。</summary>
    public static int WrappedHeight(FlowLayoutPanel flow, int width)
    {
        int x = flow.Padding.Left, y = flow.Padding.Top, rowH = 0;
        foreach (Control c in flow.Controls)
        {
            var w = c.Margin.Horizontal + Measure(c).Width;
            var h = c.Margin.Vertical + Measure(c).Height;
            if (x + w > width - flow.Padding.Right && x > flow.Padding.Left)
            {
                x = flow.Padding.Left;
                y += rowH;
                rowH = 0;
            }
            x += w;
            rowH = Math.Max(rowH, h);
        }
        return y + rowH + flow.Padding.Bottom;
    }

    /// <summary>
    /// 操作の帯を幅に合わせて組み替える処理を返す。画面の Resize から帯の幅を渡して呼ぶ。
    /// </summary>
    /// <param name="bar">帯 (Dock = Top)。広いときの高さは wideHeight</param>
    /// <param name="flow">ボタンの並び (広いときは Dock = Left で 1 段、狭いときは Dock = Fill で折り返す)</param>
    /// <param name="info">右の集計 (広いときは Dock = Right で幅 infoWidth、狭いときは Dock = Bottom で高さ infoHeight)</param>
    public static Action<int> ResponsiveBar(Panel bar, FlowLayoutPanel flow, Panel info,
        int wideHeight, int infoWidth, int infoHeight)
    {
        return width =>
        {
            if (width <= 0) return;
            var wide = SingleRowWidth(flow) + infoWidth <= width;
            bar.SuspendLayout();
            try
            {
                if (wide)
                {
                    flow.WrapContents = false;
                    flow.AutoSize = true;
                    flow.Dock = DockStyle.Left;
                    info.Dock = DockStyle.Right;
                    info.Width = infoWidth;
                    bar.Height = wideHeight;
                }
                else
                {
                    flow.AutoSize = false;
                    flow.WrapContents = true;
                    flow.Dock = DockStyle.Fill;
                    info.Dock = DockStyle.Bottom;
                    info.Height = infoHeight;
                    bar.Height = bar.Padding.Vertical + WrappedHeight(flow, width - bar.Padding.Horizontal) + infoHeight;
                }
            }
            finally
            {
                bar.ResumeLayout(true);
            }
        };
    }

    /// <summary>高さ h に応じて、(h1 → v1) から (h2 → v2) の間で比例させた値 (範囲の外は端の値)。</summary>
    public static int Scale(int h, int h1, int v1, int h2, int v2)
    {
        if (h <= h1) return v1;
        if (h >= h2) return v2;
        return v1 + (h - h1) * (v2 - v1) / (h2 - h1);
    }
}
