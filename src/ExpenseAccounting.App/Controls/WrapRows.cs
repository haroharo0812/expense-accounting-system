namespace ExpenseAccounting.App.Controls;

/// <summary>
/// 検索条件などの部品を「組」ごとに左から並べ、入らなければ次の段へ折り返す。
///
/// 広い窓では今までと同じ 1 段の並び (同じ座標) になり、
/// メイン画面を小さくしたときだけ折り返して、部品どうしが重ならないようにする。
/// 段が増えたぶんだけ、入れ物 (Panel) の高さも伸ばす。
/// </summary>
public sealed class WrapRows
{
    private sealed record Item(Control Control, int Dx, int Dy);
    private sealed record Group(Func<int> Width, List<Item> Items);

    private readonly Panel _panel;
    private readonly int _baseHeight;
    private readonly List<Group> _groups = new();

    /// <summary>1 段目の左端。</summary>
    public int Left { get; init; } = 14;

    /// <summary>1 段目の上端 (各部品の Dy はここからの差)。</summary>
    public int Top { get; init; } = 10;

    /// <summary>段と段の間隔。</summary>
    public int RowStep { get; init; } = 36;

    /// <summary>右端の余白。</summary>
    public int RightMargin { get; init; } = 12;

    /// <summary>いま何段になっているか (1 から)。</summary>
    public int Rows { get; private set; } = 1;

    /// <param name="panel">並べる先。部品はここへ足す。</param>
    /// <param name="baseHeight">1 段のときの高さ (今までの Height)。</param>
    public WrapRows(Panel panel, int baseHeight)
    {
        _panel = panel;
        _baseHeight = baseHeight;
        _panel.Resize += (_, _) => Arrange();
    }

    /// <summary>幅が決まっている組を足す。items は (部品, 組の左端からの x, 1 段目の上端からの y)。</summary>
    public WrapRows Add(int width, params (Control Control, int Dx, int Dy)[] items)
        => Add(() => width, items);

    /// <summary>幅が中身で変わる組 (文字の長さが変わるラベルなど) を足す。</summary>
    public WrapRows Add(Func<int> width, params (Control Control, int Dx, int Dy)[] items)
    {
        var g = new Group(width, items.Select(i => new Item(i.Control, i.Dx, i.Dy)).ToList());
        _groups.Add(g);
        foreach (var i in g.Items) _panel.Controls.Add(i.Control);
        return this;
    }

    /// <summary>今の幅で並べ直す。文字が変わって組の幅が変わったときにも呼ぶ。</summary>
    public void Arrange()
    {
        var limit = _panel.ClientSize.Width - RightMargin;
        int x = Left, row = 0;

        foreach (var g in _groups)
        {
            var w = g.Width();
            if (x > Left && x + w > limit)
            {
                row++;
                x = Left;
            }

            foreach (var i in g.Items)
                i.Control.Location = new Point(x + i.Dx, Top + row * RowStep + i.Dy);

            x += w;
        }

        Rows = row + 1;
        var height = _baseHeight + row * RowStep;
        if (_panel.Height != height) _panel.Height = height;
    }
}
