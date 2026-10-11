namespace ExpenseAccounting.App.Controls;

/// <summary>
/// 幅が足りないときに折り返す並び (検索条件・下のボタン列) を作る。
///
/// C# 版の不具合を修正: 一覧画面の検索条件とボタン列は座標で 1 行に並べていたため、
/// メイン画面を最小 (中の画面がおよそ 890 幅) にすると右端がはみ出し、ボタンと件数表示が重なっていた。
/// FlowLayoutPanel { WrapContents = true, AutoSize = true } を上下にドッキングすると、行数に合わせて高さが伸びる。
/// </summary>
public static class WrapRow
{
    /// <summary>上または下にドッキングする、折り返す並び。</summary>
    public static FlowLayoutPanel Create(DockStyle dock, Color back, Padding padding) => new()
    {
        Dock = dock,
        AutoSize = true,
        AutoSizeMode = AutoSizeMode.GrowAndShrink,
        WrapContents = true,
        BackColor = back,
        Padding = padding,
    };

    /// <summary>
    /// 「見出し + 入力欄」をひとまとめにする (折り返すときに見出しと入力欄が離れないように)。
    /// 見出しは入力欄より 4 下げる (元の y=14 と y=10 の差)。右に 12 空ける。
    /// </summary>
    public static FlowLayoutPanel Group(params Control[] items)
    {
        var g = new FlowLayoutPanel
        {
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = false,
            BackColor = Color.Transparent,
            Margin = new Padding(0),
            Padding = new Padding(0),
        };
        for (var i = 0; i < items.Length; i++)
        {
            var c = items[i];
            var last = i == items.Length - 1;
            c.Margin = new Padding(0, c is Label ? 8 : 3, last ? 12 : 6, 3);
            g.Controls.Add(c);
        }
        return g;
    }
}
