namespace ExpenseAccounting.App.Forms;

/// <summary>
/// 工事 (G6) の画面で、狭い窓 (メイン画面の最小 1180×720。中の画面はおよそ 890×610) でも
/// 部品が重ならないようにする補助。広い窓では今までと同じ並びのまま、収まらないときだけ 2 段に折り返す。
///
/// 判定は親の Layout イベント (子を並べる直前) で行う。子の高さを変えても、
/// 親がそのまま新しい高さで並べるので、1 回の表示で正しくなる。
/// </summary>
internal static class G6Layout
{
    /// <summary>部品が親に入ったら、親が子を並べる直前に check を走らせる。</summary>
    public static void OnParentLayout(Control child, Action check)
    {
        Control? hooked = null;
        void Attach()
        {
            if (child.Parent is null || ReferenceEquals(child.Parent, hooked)) return;
            hooked = child.Parent;
            hooked.Layout += (_, _) => check();
        }
        child.ParentChanged += (_, _) => Attach();
        Attach();
    }

    /// <summary>上下に寄せた (Dock = Top / Bottom) 部品の幅 = 親の内側の幅。</summary>
    public static int WidthInParent(Control c)
    {
        var parent = c.Parent;
        if (parent is null) return c.Width;
        return parent.DisplayRectangle.Width;
    }

    /// <summary>
    /// 下段の「ボタンの並び (左) + 集計ラベルの入れ物 (右)」で、右がボタンに重なるときは、
    /// 右の入れ物をボタンの下へ回して下段を高くする。
    /// </summary>
    /// <param name="bottom">下段の入れ物 (Dock = Bottom)</param>
    /// <param name="left">左のボタンの並び (Dock = Left)</param>
    /// <param name="right">右の入れ物 (Dock = Right)</param>
    /// <param name="rightWidth">広いときの右の幅 (今までと同じ値)</param>
    /// <param name="rightHeight">折り返したときに右の入れ物に取る高さ</param>
    public static void WrapRight(Panel bottom, Control left, Panel right, int rightWidth, int rightHeight)
    {
        var baseHeight = bottom.Height;
        var narrowNow = false;
        OnParentLayout(bottom, () =>
        {
            var width = WidthInParent(bottom) - bottom.Padding.Horizontal;
            if (width <= 0) return;
            var leftSize = left.GetPreferredSize(Size.Empty);
            // 集計の文字は読み込みのたびに変わるので、今までと同じ右の幅が取れるかで決める
            var narrow = width - leftSize.Width < rightWidth;
            if (narrow == narrowNow) return;
            narrowNow = narrow;
            if (narrow)
            {
                right.Dock = DockStyle.Bottom;
                right.Height = rightHeight;
                // ボタンの段 (上の余白 + ボタンの高さ) の下に、集計の段を足した高さにする
                bottom.Height = bottom.Padding.Top + leftSize.Height + rightHeight + bottom.Padding.Bottom;
            }
            else
            {
                right.Dock = DockStyle.Right;
                right.Width = rightWidth;
                bottom.Height = baseHeight;
            }
        });
    }

    /// <summary>
    /// 位置指定で 1 行に並べた部品のうち、後ろの部品 (items) が入れ物の幅をはみ出すときは、
    /// それらを 2 段目へ回して入れ物を高くする。
    /// </summary>
    public static void WrapRow(Control panel, Control[] items, int startX, int rowHeight)
    {
        var baseHeight = panel.Height;
        var original = items.Select(c => c.Location).ToArray();
        var shift = original[0].X - startX;
        var narrowNow = false;
        OnParentLayout(panel, () =>
        {
            var width = WidthInParent(panel);
            if (width <= 0) return;
            var right = 0;
            for (var i = 0; i < items.Length; i++) right = Math.Max(right, original[i].X + items[i].Width);
            var narrow = right > width - 4;
            if (narrow == narrowNow) return;
            narrowNow = narrow;
            for (var i = 0; i < items.Length; i++)
            {
                var p = original[i];
                items[i].Location = narrow ? new Point(p.X - shift, p.Y + rowHeight) : p;
            }
            panel.Height = narrow ? baseHeight + rowHeight : baseHeight;
        });
    }
}
