using System.Drawing.Printing;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

/* System.Drawing.Printing にも PaperSize があるので、別名で区別する */
using Paper = ExpenseAccounting.Core.Models.PaperSize;

namespace ExpenseAccounting.App.Printing;

/// <summary>
/// 帳票を紙に出す。
///
/// 用紙・余白・列の幅は m_report_layout の設定をそのまま使うので、
/// Excel に出したものと同じ形で刷れる。
///
/// 座標の単位は 1/100 インチ (GDI+ の既定)。
/// 設定はミリで持っているため、描く直前に <see cref="Mm"/> で換算する。
/// 文字の大きさはポイントのままでよい (フォント側が単位を持っている)。
/// </summary>
public sealed class ReportPrinter
{
    private readonly ReportTable _table;
    private readonly ReportLayout _layout;
    private readonly string? _companyName;

    /// <summary>次のページで最初に刷る明細の位置。</summary>
    private int _nextRow;

    /// <summary>刷っているページ。</summary>
    private int _page;

    /// <summary>列の幅が用紙に収まらないときに掛ける倍率。</summary>
    private double _scale = 1.0;

    public ReportPrinter(ReportTable table, ReportLayout layout, string? companyName = null)
    {
        _table = table;
        _layout = layout;
        _companyName = companyName;
    }

    /// <summary>列の幅が用紙に収まらず、縮めて刷った場合に true。</summary>
    public bool Shrunk => _scale < 0.999;

    /*================================================================
     * 入口
     *==============================================================*/

    public PrintDocument CreateDocument()
    {
        var doc = new PrintDocument { DocumentName = _table.Title };

        var paper = Paper.Find(_layout.PaperSize);
        doc.DefaultPageSettings.Landscape = _layout.IsLandscape;
        doc.DefaultPageSettings.Margins = new Margins(
            Mm(_layout.MarginLeftMm), Mm(_layout.MarginRightMm),
            Mm(_layout.MarginTopMm), Mm(_layout.MarginBottomMm));

        /* プリンターが同じ用紙を持っていれば、それを選ぶ。
           無ければ既定のまま刷る (用紙が見つからないだけで失敗させない)。 */
        foreach (System.Drawing.Printing.PaperSize p in doc.PrinterSettings.PaperSizes)
        {
            if (MatchesPaper(p, paper))
            {
                doc.DefaultPageSettings.PaperSize = p;
                break;
            }
        }

        doc.BeginPrint += (_, _) => { _nextRow = 0; _page = 0; };
        doc.PrintPage += OnPrintPage;
        return doc;
    }

    private static bool MatchesPaper(System.Drawing.Printing.PaperSize candidate, Paper wanted)
    {
        /* PaperSize の Width / Height は 1/100 インチ。ミリに直して 3mm まで許す */
        var w = candidate.Width / 100.0 * 25.4;
        var h = candidate.Height / 100.0 * 25.4;
        return Math.Abs(w - wanted.WidthMm) < 3 && Math.Abs(h - wanted.HeightMm) < 3;
    }

    public void ShowPreview(IWin32Window owner)
    {
        using var doc = CreateDocument();
        using var dlg = new PrintPreviewDialog
        {
            Document = doc,
            Width = 1100,
            Height = 800,
            StartPosition = FormStartPosition.CenterParent,
            Text = $"印刷プレビュー - {_table.Title}",
        };

        /* 既定では実物大で出るため読みにくい。幅に合わせておく */
        dlg.PrintPreviewControl.Zoom = 1.0;
        dlg.ShowDialog(owner);
    }

    /// <summary>プリンターを選んで刷る。選ばずに閉じたら false。</summary>
    public bool Print(IWin32Window owner)
    {
        using var doc = CreateDocument();
        using var dlg = new PrintDialog { Document = doc, UseEXDialog = true, AllowSomePages = true };

        if (dlg.ShowDialog(owner) != DialogResult.OK) return false;

        doc.Print();
        return true;
    }

    /*================================================================
     * 1 ページぶん
     *==============================================================*/

    private void OnPrintPage(object? sender, PrintPageEventArgs e)
    {
        var g = e.Graphics!;
        var bounds = e.MarginBounds;
        _page++;

        var size = (float)_layout.FontSize;
        using var bodyFont = new Font("Meiryo UI", size);
        using var headFont = new Font("Meiryo UI", size, FontStyle.Bold);
        using var titleFont = new Font("Meiryo UI", size + 5f, FontStyle.Bold);
        using var smallFont = new Font("Meiryo UI", Math.Max(6f, size - 1.5f));
        using var black = new SolidBrush(Color.Black);
        using var gray = new SolidBrush(Color.FromArgb(90, 90, 90));
        using var line = new Pen(Color.FromArgb(150, 150, 150), 0.6f);
        using var zebra = new SolidBrush(Color.FromArgb(244, 247, 250));
        using var headFill = new SolidBrush(Color.FromArgb(232, 238, 245));

        var columns = _table.Columns;
        var widths = ColumnWidths(bounds.Width, columns);

        var y = (float)bounds.Top;

        /*--- 表題まわり。1 ページ目だけ ---*/
        if (_page == 1)
        {
            g.DrawString(_table.Title, titleFont, black, bounds.Left, y);

            if (_layout.ShowCompanyName && !string.IsNullOrWhiteSpace(_companyName))
            {
                var w = g.MeasureString(_companyName, bodyFont).Width;
                g.DrawString(_companyName, bodyFont, gray, bounds.Right - w, y + 4);
            }
            y += titleFont.GetHeight(g) + 4;

            var notes = new List<string>();
            if (!string.IsNullOrWhiteSpace(_table.Subtitle)) notes.Add(_table.Subtitle!);
            if (!string.IsNullOrWhiteSpace(_layout.HeaderText)) notes.Add(_layout.HeaderText!);
            if (_layout.ShowPrintedAt) notes.Add($"出力 {DateTime.Now:yyyy/MM/dd HH:mm}");

            if (notes.Count > 0)
            {
                g.DrawString(string.Join("　", notes), smallFont, gray, bounds.Left, y);
                y += smallFont.GetHeight(g) + 4;
            }
            y += 4;
        }

        /*--- 列の見出し ---*/
        var rowHeight = bodyFont.GetHeight(g) + 6;
        var headerHeight = headFont.GetHeight(g) + 8;

        void DrawHeader()
        {
            var x = (float)bounds.Left;
            g.FillRectangle(headFill, x, y, widths.Sum(), headerHeight);

            for (var i = 0; i < columns.Count; i++)
            {
                var rect = new RectangleF(x, y, widths[i], headerHeight);
                if (_layout.GridLines) g.DrawRectangle(line, rect.X, rect.Y, rect.Width, rect.Height);
                DrawCell(g, columns[i].EffectiveCaption, headFont, black, rect, ColumnAligns.Center);
                x += widths[i];
            }
            y += headerHeight;
        }

        if (_page == 1 || _layout.RepeatHeader) DrawHeader();

        /*--- 明細 ---*/
        var bottomLimit = bounds.Bottom - rowHeight;
        var even = _nextRow % 2 == 1;

        while (_nextRow < _table.Rows.Count)
        {
            if (y > bottomLimit)
            {
                e.HasMorePages = true;
                DrawFooter(g, e, smallFont, gray, bounds);
                return;
            }

            var row = _table.Rows[_nextRow];
            var x = (float)bounds.Left;

            if (_layout.ZebraStripe && even) g.FillRectangle(zebra, x, y, widths.Sum(), rowHeight);

            for (var i = 0; i < columns.Count; i++)
            {
                var rect = new RectangleF(x, y, widths[i], rowHeight);
                if (_layout.GridLines) g.DrawRectangle(line, rect.X, rect.Y, rect.Width, rect.Height);

                var value = i < row.Length ? row[i] : null;
                DrawCell(g, ReportFormatter.Text(value, columns[i].ValueFormat),
                         bodyFont, black, rect, columns[i].Align);
                x += widths[i];
            }

            y += rowHeight;
            _nextRow++;
            even = !even;
        }

        /*--- 合計 ---*/
        var total = _layout.ShowTotalRow ? _table.BuildTotalRow() : null;
        if (total is not null)
        {
            if (y > bottomLimit)
            {
                /* 合計だけが次のページに残るのは読みにくいが、
                   切り詰めて重ねるよりは分かりやすい */
                e.HasMorePages = true;
                DrawFooter(g, e, smallFont, gray, bounds);
                return;
            }

            var x = (float)bounds.Left;
            g.FillRectangle(headFill, x, y, widths.Sum(), rowHeight);

            for (var i = 0; i < columns.Count; i++)
            {
                var rect = new RectangleF(x, y, widths[i], rowHeight);
                if (_layout.GridLines) g.DrawRectangle(line, rect.X, rect.Y, rect.Width, rect.Height);

                var text = i == 0 && total[i] is null
                    ? "合計"
                    : ReportFormatter.Text(total[i], columns[i].ValueFormat);

                DrawCell(g, text, headFont, black, rect,
                         i == 0 && total[i] is null ? ColumnAligns.Left : columns[i].Align);
                x += widths[i];
            }
        }

        e.HasMorePages = false;
        DrawFooter(g, e, smallFont, gray, bounds);
    }

    private void DrawFooter(Graphics g, PrintPageEventArgs e, Font font, Brush brush, Rectangle bounds)
    {
        var y = bounds.Bottom + 6;

        var left = _layout.FooterText ?? "";
        if (left.Length > 0) g.DrawString(left, font, brush, bounds.Left, y);

        if (_layout.ShowPageNo)
        {
            var text = $"- {_page} -";
            var w = g.MeasureString(text, font).Width;
            g.DrawString(text, font, brush, bounds.Left + (bounds.Width - w) / 2, y);
        }

        if (Shrunk)
        {
            var note = "列の幅を縮めて収めています";
            var w = g.MeasureString(note, font).Width;
            g.DrawString(note, font, brush, bounds.Right - w, y);
        }
    }

    /*================================================================
     * 補助
     *==============================================================*/

    /// <summary>ミリ → 1/100 インチ。</summary>
    private static int Mm(int mm) => (int)Math.Round(mm / 25.4 * 100);

    /// <summary>
    /// 列の幅を 1/100 インチで返す。
    /// 合計が用紙の内側より広ければ、全体を同じ割合で縮めて収める
    /// (1 列だけ削ると、その列だけ読めなくなるため)。
    /// </summary>
    private float[] ColumnWidths(int available, List<ReportLayoutColumn> columns)
    {
        var raw = columns.Select(c => (double)c.WidthMm / 25.4 * 100).ToArray();
        var sum = raw.Sum();

        _scale = sum > available && sum > 0 ? available / sum : 1.0;
        return raw.Select(w => (float)(w * _scale)).ToArray();
    }

    private static void DrawCell(Graphics g, string text, Font font, Brush brush, RectangleF rect, string align)
    {
        var inner = new RectangleF(rect.X + 3, rect.Y + 2, Math.Max(1, rect.Width - 6), rect.Height - 3);

        using var format = new StringFormat(StringFormatFlags.NoWrap)
        {
            Trimming = StringTrimming.EllipsisCharacter,
            LineAlignment = StringAlignment.Center,
            Alignment = align switch
            {
                ColumnAligns.Right => StringAlignment.Far,
                ColumnAligns.Center => StringAlignment.Center,
                _ => StringAlignment.Near,
            },
        };

        g.DrawString(text, font, brush, inner, format);
    }
}
