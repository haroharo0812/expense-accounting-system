namespace ExpenseAccounting.App.Forms;

/// <summary>
/// G4 (EDI・EB) の画面を、メイン画面が最小 (中の画面がおよそ 890 幅) のときでも
/// 重ならず、文字が切れないように並べるための小道具。
///
/// C# 版の不具合を修正: 以前は下の帯の説明を右端の固定幅パネルに置いていたため、
/// 狭い画面ではボタンと重なって切れ、ボタンも右端で切れていた。
/// </summary>
internal static class G4Layout
{
    /// <summary>
    /// 下の帯 (ボタンと、その右の説明)。ボタンに続けて説明を並べ、入りきらなければ次の段に回す。
    /// 帯の高さは並べた段数に合わせて伸びる (広い画面では 1 段で、高さは以前と同じ 48)。
    /// </summary>
    public static FlowLayoutPanel BottomBar(Color back, Label? summary, params Control[] buttons)
    {
        var bar = new FlowLayoutPanel
        {
            Dock = DockStyle.Bottom,
            AutoSize = true,
            AutoSizeMode = AutoSizeMode.GrowAndShrink,
            WrapContents = true,
            BackColor = back,
            Padding = new Padding(0, 10, 0, 0),
            MinimumSize = new Size(0, 48),
        };

        bar.Controls.AddRange(buttons);

        if (summary is not null)
        {
            summary.AutoSize = true;
            summary.Margin = new Padding(18, 11, 3, 3);
            bar.Controls.Add(summary);
        }

        return bar;
    }
}
