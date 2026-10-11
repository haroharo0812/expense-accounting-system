namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 掲示板・作業依頼・社員・給与・源泉徴収票・人員手配の一覧画面の下のボタン行で、
/// ボタン (左) と件数などの表示欄 (右) が並びきらないときに、表示欄をボタンの下の行へ回す。
///
/// メイン画面を狭くするとボタンと表示欄が重なり、文字が切れていた (C# 版の不具合を修正)。
/// 幅が足りるときは今までと同じ並び (表示欄は右端・決まった幅) のまま。
/// </summary>
internal static class G7Responsive
{
    /// <param name="bottom">ボタン行 (Dock = Bottom)</param>
    /// <param name="flow">ボタンの並び (Dock = Left, AutoSize)</param>
    /// <param name="info">表示欄 (Dock = Right。flow より後に bottom へ加えてあること)</param>
    /// <param name="infoWidth">表示欄の幅</param>
    /// <param name="normalHeight">ボタン行の高さ</param>
    /// <param name="infoRowHeight">表示欄を下の行へ回したときの、その行の高さ</param>
    public static void WrapInfo(Panel bottom, FlowLayoutPanel flow, Panel info,
        int infoWidth, int normalHeight, int infoRowHeight)
    {
        var state = -1;   // 0 = 横並び、1 = 下の行

        void Apply()
        {
            var avail = bottom.ClientSize.Width - bottom.Padding.Horizontal;
            if (avail <= 0) return;

            var wanted = flow.PreferredSize.Width + infoWidth <= avail ? 0 : 1;
            if (wanted == state) return;
            state = wanted;

            bottom.SuspendLayout();
            if (wanted == 0)
            {
                info.Dock = DockStyle.Right;
                info.Width = infoWidth;
                bottom.Height = normalHeight;
            }
            else
            {
                info.Dock = DockStyle.Bottom;
                info.Height = infoRowHeight;
                bottom.Height = normalHeight + infoRowHeight;
            }
            bottom.ResumeLayout(true);
        }

        bottom.Resize += (_, _) => Apply();
        Apply();
    }
}
