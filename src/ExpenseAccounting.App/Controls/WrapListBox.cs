namespace ExpenseAccounting.App.Controls;

/// <summary>
/// 項目を幅で折り返して表示する ListBox (入力チェックの結果の一覧に使う)。
///
/// C# 版の不具合を修正: 標準の ListBox は折り返さないため、長い警告 (インボイスなし・仮払の過不足など) が右で切れて読めなかった。
/// </summary>
public sealed class WrapListBox : ListBox
{
    private const TextFormatFlags Flags = TextFormatFlags.WordBreak | TextFormatFlags.Left | TextFormatFlags.NoPrefix;

    public WrapListBox()
    {
        DrawMode = DrawMode.OwnerDrawVariable;
        IntegralHeight = false;
        HorizontalScrollbar = false;
    }

    protected override void OnMeasureItem(MeasureItemEventArgs e)
    {
        base.OnMeasureItem(e);
        if (e.Index < 0 || e.Index >= Items.Count) return;
        var text = Items[e.Index]?.ToString() ?? "";
        var width = Math.Max(40, ClientSize.Width - 8);
        var size = TextRenderer.MeasureText(e.Graphics, text, Font, new Size(width, 0), Flags);
        e.ItemHeight = Math.Min(255, Math.Max(Font.Height + 2, size.Height + 4));
    }

    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        e.DrawBackground();
        if (e.Index >= 0 && e.Index < Items.Count)
        {
            var text = Items[e.Index]?.ToString() ?? "";
            var rect = new Rectangle(e.Bounds.X + 3, e.Bounds.Y + 2, e.Bounds.Width - 6, e.Bounds.Height - 2);
            var color = (e.State & DrawItemState.Selected) != 0 ? SystemColors.HighlightText : ForeColor;
            TextRenderer.DrawText(e.Graphics, text, Font, rect, color, Flags);
        }
        e.DrawFocusRectangle();
    }

    /// <summary>幅が変わったら行の高さを測り直す (項目を入れ直す)。</summary>
    protected override void OnResize(EventArgs e)
    {
        base.OnResize(e);
        if (Items.Count == 0) return;
        var items = Items.Cast<object>().ToArray();
        var selected = SelectedIndex;
        BeginUpdate();
        Items.Clear();
        Items.AddRange(items);
        if (selected >= 0 && selected < Items.Count) SelectedIndex = selected;
        EndUpdate();
    }
}
