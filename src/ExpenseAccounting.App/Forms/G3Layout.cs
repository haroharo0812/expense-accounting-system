namespace ExpenseAccounting.App.Forms;

/// <summary>
/// G3 (見積・発注・請求・入金) の一覧画面で使う、折り返して並べる行。
///
/// 以前は検索条件を座標で、下のボタン列と集計を左右のドッキングで並べていたため、
/// メイン画面を狭くすると右側の部品が隠れたり、ボタン列と集計が重なったりした。
/// 幅に応じて次の行へ折り返し、高さも中身に合わせて伸ばす。広い窓では 1 行に収まり、以前と同じ並びになる。
/// </summary>
internal static class G3Layout
{
    /// <summary>上または下にドッキングし、幅に合わせて折り返す行。</summary>
    public static FlowLayoutPanel WrapRow(DockStyle dock, Color back, Padding padding) => new()
    {
        Dock = dock,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        WrapContents = true,
        BackColor = back,
        Padding = padding,
    };

    /// <summary>
    /// 見出しと入力欄の組 (折り返しても離れないようにまとめる)。
    /// 見出し・チェックは入力欄より 4px 下げる (以前の座標 14 / 10 と同じ関係)。
    /// </summary>
    public static FlowLayoutPanel Group(params Control[] items)
    {
        var g = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0, 3, 16, 3),
            Padding = Padding.Empty,
        };
        foreach (var c in items)
        {
            var label = c is Label or CheckBox;
            c.Margin = new Padding(0, label ? 4 : 0, label ? 8 : 6, 0);
            g.Controls.Add(c);
        }
        return g;
    }
}
