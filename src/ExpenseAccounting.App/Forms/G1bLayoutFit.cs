namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 画面を狭く・低くしたときに部品が重なったり切れたりしないための調整 (仕訳・支払の画面で使う)。
///
/// 座標・幅が固定のため、メイン画面を最小 (1180×720) にするとボタンが右の集計欄に重なる・
/// 検索条件が右で切れる・下の明細が見えなくなっていた。広い窓では今までの並びのまま、
/// 足りないときだけ折り返す・2 段にする・分割位置を詰める。
/// </summary>
internal static class G1bLayoutFit
{
    /// <summary>
    /// ボタンの並びを折り返し、下の帯 (holder) の高さを並びの行数に合わせる。
    /// flow は holder の中で Dock = Fill にして使う。
    /// </summary>
    /// <param name="minHeight">1 行のときの帯の高さ (今までの値)</param>
    /// <param name="extra">帯の上下の余白 (Padding の上 + 下)</param>
    public static void WrapButtons(Panel holder, FlowLayoutPanel flow, int minHeight, int extra)
    {
        flow.Dock = DockStyle.Fill;
        flow.AutoSize = false;
        flow.WrapContents = true;

        void Update()
        {
            if (flow.Width <= 0) return;
            var h = Math.Max(minHeight, flow.GetPreferredSize(new Size(flow.Width, 0)).Height + extra);
            if (holder.Height != h) holder.Height = h;
        }

        flow.Resize += (_, _) => Update();
        flow.ControlAdded += (_, _) => Update();
    }

    /// <summary>
    /// 上下に分けた画面の分割位置。今までの SplitterDistance を基本にし、下側が minBottom より狭くなるときは
    /// 上下を 55 : 45 に分ける (最小の窓でも下の明細が数行見えるように)。
    /// </summary>
    public static void FitSplitter(SplitContainer split, int distance, int minBottom)
    {
        void Update()
        {
            var h = split.Height - split.SplitterWidth;
            if (h <= 0) return;
            var d = h - distance < minBottom ? (int)(h * 0.55) : distance;
            d = Math.Max(split.Panel1MinSize, Math.Min(d, h - split.Panel2MinSize));
            if (d > 0 && split.SplitterDistance != d)
            {
                try { split.SplitterDistance = d; }
                catch (InvalidOperationException) { /* 大きさが決まる前 */ }
            }
        }

        split.Resize += (_, _) => Update();
    }
}
