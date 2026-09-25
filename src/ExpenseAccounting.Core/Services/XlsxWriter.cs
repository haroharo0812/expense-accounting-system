using System.Globalization;
using System.IO.Compression;
using System.Text;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// 表を Excel のファイル (.xlsx) に書き出す。
///
/// .xlsx は「XML を何枚か入れた ZIP」なので、部品を入れずに自分で組む。
/// 入れないのは、配布物を増やしたくないのと、
/// 表を 1 枚書くのに必要な部分がごく限られているため。
///
/// 数字は文字列にせず数値のまま入れる。そうしないと
/// 受け取った側で並べ替えや合計ができない (CSV の一番の不満がこれだった)。
/// 日付も同じで、Excel の通し番号で入れて表示形式で日付に見せる。
///
/// 書式は m_report_layout の設定をそのまま使う。
/// 列の順・幅・寄せ・表示形式は、印刷したときと揃う。
/// </summary>
public static class XlsxWriter
{
    /*--- 書式の番号。styles.xml に書いた cellXfs の並びと合わせる ---*/
    private const int StyleDefault = 0;
    private const int StyleTitle = 1;
    private const int StyleSubtitle = 2;
    private const int StyleHeader = 3;
    private const int StyleText = 4;
    private const int StyleMoney = 5;
    private const int StyleNumber = 6;
    private const int StyleDate = 7;
    private const int StylePercent = 8;
    private const int StyleTotalText = 9;
    private const int StyleTotalMoney = 10;
    private const int StyleTotalNumber = 11;

    /// <summary>1 文字ぶんのおおよその幅 (mm)。列幅の mm を Excel の文字数に直すのに使う。</summary>
    private const double MmPerChar = 2.1;

    public static void Write(string path, ReportTable table, ReportLayout layout)
    {
        using var stream = new FileStream(path, FileMode.Create, FileAccess.Write);
        Write(stream, table, layout);
    }

    public static byte[] ToBytes(ReportTable table, ReportLayout layout)
    {
        using var ms = new MemoryStream();
        Write(ms, table, layout);
        return ms.ToArray();
    }

    public static void Write(Stream output, ReportTable table, ReportLayout layout)
    {
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, leaveOpen: true);

        Put(zip, "[Content_Types].xml", ContentTypes());
        Put(zip, "_rels/.rels", RootRels());
        Put(zip, "xl/workbook.xml", Workbook(table.Title));
        Put(zip, "xl/_rels/workbook.xml.rels", WorkbookRels());
        Put(zip, "xl/styles.xml", Styles());
        Put(zip, "xl/worksheets/sheet1.xml", Sheet(table, layout));
    }

    private static void Put(ZipArchive zip, string name, string content)
    {
        var entry = zip.CreateEntry(name, CompressionLevel.Optimal);
        using var w = new StreamWriter(entry.Open(), new UTF8Encoding(false));
        w.Write(content);
    }

    /*================================================================
     * 入れ物 (ZIP の中の決まりきった部分)
     *==============================================================*/

    private static string ContentTypes() =>
"""
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Types xmlns="http://schemas.openxmlformats.org/package/2006/content-types">
<Default Extension="rels" ContentType="application/vnd.openxmlformats-package.relationships+xml"/>
<Default Extension="xml" ContentType="application/xml"/>
<Override PartName="/xl/workbook.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml"/>
<Override PartName="/xl/worksheets/sheet1.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml"/>
<Override PartName="/xl/styles.xml" ContentType="application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml"/>
</Types>
""";

    private static string RootRels() =>
"""
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/officeDocument" Target="xl/workbook.xml"/>
</Relationships>
""";

    private static string WorkbookRels() =>
"""
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<Relationships xmlns="http://schemas.openxmlformats.org/package/2006/relationships">
<Relationship Id="rId1" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/worksheet" Target="worksheets/sheet1.xml"/>
<Relationship Id="rId2" Type="http://schemas.openxmlformats.org/officeDocument/2006/relationships/styles" Target="styles.xml"/>
</Relationships>
""";

    private static string Workbook(string title) =>
        """<?xml version="1.0" encoding="UTF-8" standalone="yes"?>"""
        + "\n<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\""
        + " xmlns:r=\"http://schemas.openxmlformats.org/officeDocument/2006/relationships\">"
        + "<sheets><sheet name=\"" + Escape(SheetName(title)) + "\" sheetId=\"1\" r:id=\"rId1\"/></sheets>"
        + "</workbook>";

    /// <summary>シート名に使えない文字を落とし、31 文字までに切る。</summary>
    public static string SheetName(string title)
    {
        var name = new string((title ?? "").Where(c => !"\\/?*[]:".Contains(c)).ToArray()).Trim();
        if (name.Length == 0) name = "帳票";
        return name.Length > 31 ? name[..31] : name;
    }

    /*================================================================
     * 書式
     *==============================================================*/

    private static string Styles() =>
"""
<?xml version="1.0" encoding="UTF-8" standalone="yes"?>
<styleSheet xmlns="http://schemas.openxmlformats.org/spreadsheetml/2006/main">
<numFmts count="4">
<numFmt numFmtId="164" formatCode="#,##0;&quot;△&quot;#,##0"/>
<numFmt numFmtId="165" formatCode="yyyy/mm/dd"/>
<numFmt numFmtId="166" formatCode="#,##0.0&quot;%&quot;"/>
<numFmt numFmtId="167" formatCode="#,##0"/>
</numFmts>
<fonts count="4">
<font><sz val="11"/><name val="Meiryo UI"/></font>
<font><b/><sz val="11"/><name val="Meiryo UI"/></font>
<font><b/><sz val="14"/><name val="Meiryo UI"/></font>
<font><sz val="9"/><color rgb="FF666666"/><name val="Meiryo UI"/></font>
</fonts>
<fills count="3">
<fill><patternFill patternType="none"/></fill>
<fill><patternFill patternType="gray125"/></fill>
<fill><patternFill patternType="solid"><fgColor rgb="FFEDF2F7"/><bgColor indexed="64"/></patternFill></fill>
</fills>
<borders count="3">
<border><left/><right/><top/><bottom/><diagonal/></border>
<border><left style="thin"><color rgb="FFB0B8C0"/></left><right style="thin"><color rgb="FFB0B8C0"/></right><top style="thin"><color rgb="FFB0B8C0"/></top><bottom style="thin"><color rgb="FFB0B8C0"/></bottom><diagonal/></border>
<border><left style="thin"><color rgb="FFB0B8C0"/></left><right style="thin"><color rgb="FFB0B8C0"/></right><top style="double"><color rgb="FF666666"/></top><bottom style="thin"><color rgb="FFB0B8C0"/></bottom><diagonal/></border>
</borders>
<cellStyleXfs count="1"><xf numFmtId="0" fontId="0" fillId="0" borderId="0"/></cellStyleXfs>
<cellXfs count="12">
<xf numFmtId="0" fontId="0" fillId="0" borderId="0" xfId="0"/>
<xf numFmtId="0" fontId="2" fillId="0" borderId="0" xfId="0" applyFont="1"/>
<xf numFmtId="0" fontId="3" fillId="0" borderId="0" xfId="0" applyFont="1"/>
<xf numFmtId="0" fontId="1" fillId="2" borderId="1" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center" wrapText="1"/></xf>
<xf numFmtId="0" fontId="0" fillId="0" borderId="1" xfId="0" applyBorder="1" applyAlignment="1"><alignment vertical="center"/></xf>
<xf numFmtId="164" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1" applyAlignment="1"><alignment horizontal="right" vertical="center"/></xf>
<xf numFmtId="167" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1" applyAlignment="1"><alignment horizontal="right" vertical="center"/></xf>
<xf numFmtId="165" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1" applyAlignment="1"><alignment horizontal="center" vertical="center"/></xf>
<xf numFmtId="166" fontId="0" fillId="0" borderId="1" xfId="0" applyNumberFormat="1" applyBorder="1" applyAlignment="1"><alignment horizontal="right" vertical="center"/></xf>
<xf numFmtId="0" fontId="1" fillId="2" borderId="2" xfId="0" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment vertical="center"/></xf>
<xf numFmtId="164" fontId="1" fillId="2" borderId="2" xfId="0" applyNumberFormat="1" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="right" vertical="center"/></xf>
<xf numFmtId="167" fontId="1" fillId="2" borderId="2" xfId="0" applyNumberFormat="1" applyFont="1" applyFill="1" applyBorder="1" applyAlignment="1"><alignment horizontal="right" vertical="center"/></xf>
</cellXfs>
</styleSheet>
""";

    /*================================================================
     * シート本体
     *==============================================================*/

    private static string Sheet(ReportTable table, ReportLayout layout)
    {
        var cols = table.Columns;
        var lastCol = Math.Max(1, cols.Count);

        /* 1 行目 : 表題 / 2 行目 : 副題 / 3 行目 : 空 / 4 行目 : 見出し */
        var headerRow = 4;
        var firstData = headerRow + 1;
        var lastRow = firstData + table.Rows.Count - 1;

        var sb = new StringBuilder();
        sb.Append("""<?xml version="1.0" encoding="UTF-8" standalone="yes"?>""").Append('\n');
        sb.Append("<worksheet xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\">");

        sb.Append("<dimension ref=\"A1:").Append(ColName(lastCol)).Append(Math.Max(lastRow, firstData)).Append("\"/>");

        /* 見出しの行までを固定して、下へ送っても列名が見えるようにする */
        sb.Append("<sheetViews><sheetView workbookViewId=\"0\">")
          .Append("<pane ySplit=\"").Append(headerRow)
          .Append("\" topLeftCell=\"A").Append(firstData)
          .Append("\" activePane=\"bottomLeft\" state=\"frozen\"/>")
          .Append("</sheetView></sheetViews>");

        sb.Append("<sheetFormatPr defaultRowHeight=\"18\"/>");

        /*--- 列幅 ---*/
        sb.Append("<cols>");
        for (var i = 0; i < cols.Count; i++)
        {
            var chars = Math.Round((double)cols[i].WidthMm / MmPerChar, 1);
            chars = Math.Clamp(chars, 4, 90);
            sb.Append("<col min=\"").Append(i + 1).Append("\" max=\"").Append(i + 1)
              .Append("\" width=\"").Append(chars.ToString("0.0", CultureInfo.InvariantCulture))
              .Append("\" customWidth=\"1\"/>");
        }
        sb.Append("</cols>");

        /*--- 中身 ---*/
        sb.Append("<sheetData>");

        sb.Append("<row r=\"1\" ht=\"22\" customHeight=\"1\">")
          .Append(TextCell("A1", table.Title, StyleTitle)).Append("</row>");

        sb.Append("<row r=\"2\">")
          .Append(TextCell("A2", table.Subtitle ?? "", StyleSubtitle)).Append("</row>");

        sb.Append("<row r=\"3\">")
          .Append(TextCell("A3", Stamp(layout), StyleSubtitle)).Append("</row>");

        /*--- 見出し ---*/
        sb.Append("<row r=\"").Append(headerRow).Append("\" ht=\"22\" customHeight=\"1\">");
        for (var i = 0; i < cols.Count; i++)
            sb.Append(TextCell(ColName(i + 1) + headerRow, cols[i].EffectiveCaption, StyleHeader));
        sb.Append("</row>");

        /*--- 明細 ---*/
        var r = firstData;
        foreach (var row in table.Rows)
        {
            sb.Append("<row r=\"").Append(r).Append("\">");
            for (var i = 0; i < cols.Count; i++)
            {
                var value = i < row.Length ? row[i] : null;
                sb.Append(Cell(ColName(i + 1) + r, value, cols[i], total: false));
            }
            sb.Append("</row>");
            r++;
        }

        /*--- 合計 ---*/
        var totalRow = layout.ShowTotalRow ? table.BuildTotalRow() : null;
        if (totalRow is not null)
        {
            sb.Append("<row r=\"").Append(r).Append("\">");
            for (var i = 0; i < cols.Count; i++)
            {
                var cellRef = ColName(i + 1) + r;
                if (i == 0 && totalRow[i] is null)
                {
                    sb.Append(TextCell(cellRef, "合計", StyleTotalText));
                    continue;
                }
                sb.Append(Cell(cellRef, totalRow[i], cols[i], total: true));
            }
            sb.Append("</row>");
            lastRow = r;
        }

        sb.Append("</sheetData>");

        /*--- 絞り込み ---*/
        if (table.Rows.Count > 0)
        {
            sb.Append("<autoFilter ref=\"A").Append(headerRow).Append(':')
              .Append(ColName(lastCol)).Append(lastRow).Append("\"/>");
        }

        /*--- 印刷の設定。Excel から刷っても、この画面から刷ったときと揃う ---*/
        sb.Append("<printOptions horizontalCentered=\"0\"/>");
        sb.Append("<pageMargins")
          .Append(" left=\"").Append(Inch(layout.MarginLeftMm)).Append('"')
          .Append(" right=\"").Append(Inch(layout.MarginRightMm)).Append('"')
          .Append(" top=\"").Append(Inch(layout.MarginTopMm)).Append('"')
          .Append(" bottom=\"").Append(Inch(layout.MarginBottomMm)).Append('"')
          .Append(" header=\"0.3\" footer=\"0.3\"/>");
        sb.Append("<pageSetup paperSize=\"").Append(ExcelPaperCode(layout.PaperSize))
          .Append("\" orientation=\"").Append(layout.IsLandscape ? "landscape" : "portrait")
          .Append("\" fitToWidth=\"1\" fitToHeight=\"0\"/>");

        sb.Append("</worksheet>");
        return sb.ToString();
    }

    private static string Stamp(ReportLayout layout)
    {
        var parts = new List<string>();
        if (!string.IsNullOrWhiteSpace(layout.HeaderText)) parts.Add(layout.HeaderText!);
        if (layout.ShowPrintedAt) parts.Add($"出力 {DateTime.Now:yyyy/MM/dd HH:mm}");
        return string.Join("　", parts);
    }

    /// <summary>Excel の用紙番号。知らない用紙なら A4 にする。</summary>
    public static int ExcelPaperCode(string paper) => paper switch
    {
        "A3" => 8,
        "A4" => 9,
        "A5" => 11,
        "B4" => 12,
        "B5" => 13,
        "LETTER" => 1,
        _ => 9,
    };

    private static string Inch(int mm) =>
        (mm / 25.4).ToString("0.###", CultureInfo.InvariantCulture);

    /*================================================================
     * セル
     *==============================================================*/

    private static string TextCell(string reference, string text, int style) =>
        string.IsNullOrEmpty(text)
            ? $"<c r=\"{reference}\" s=\"{style}\"/>"
            : $"<c r=\"{reference}\" s=\"{style}\" t=\"inlineStr\"><is><t xml:space=\"preserve\">{Escape(text)}</t></is></c>";

    private static string Cell(string reference, object? value, ReportLayoutColumn col, bool total)
    {
        if (value is null) return $"<c r=\"{reference}\" s=\"{StyleFor(col, total)}\"/>";

        switch (col.ValueFormat)
        {
            case ValueFormats.Money:
            case ValueFormats.Number:
            case ValueFormats.Percent:
                if (ReportTable.TryDecimal(value, out var number))
                {
                    return $"<c r=\"{reference}\" s=\"{StyleFor(col, total)}\"><v>"
                         + number.ToString(CultureInfo.InvariantCulture) + "</v></c>";
                }
                /* 数字として読めないものは、そのまま文字で置く (「−」などが入ることがある) */
                return TextCell(reference, value.ToString() ?? "", total ? StyleTotalText : StyleText);

            case ValueFormats.Date:
                if (TryDate(value, out var date))
                {
                    return $"<c r=\"{reference}\" s=\"{StyleFor(col, total)}\"><v>"
                         + date.ToOADate().ToString("0.####", CultureInfo.InvariantCulture) + "</v></c>";
                }
                return TextCell(reference, value.ToString() ?? "", total ? StyleTotalText : StyleText);

            default:
                return TextCell(reference, value.ToString() ?? "", total ? StyleTotalText : StyleText);
        }
    }

    private static int StyleFor(ReportLayoutColumn col, bool total) => col.ValueFormat switch
    {
        ValueFormats.Money => total ? StyleTotalMoney : StyleMoney,
        ValueFormats.Number => total ? StyleTotalNumber : StyleNumber,
        ValueFormats.Percent => total ? StyleTotalNumber : StylePercent,
        ValueFormats.Date => total ? StyleTotalText : StyleDate,
        _ => total ? StyleTotalText : StyleText,
    };

    public static bool TryDate(object? value, out DateTime result)
    {
        switch (value)
        {
            case DateTime d:
                result = d;
                return true;
            case null:
                result = default;
                return false;
            default:
                return DateTime.TryParse(value.ToString(), CultureInfo.GetCultureInfo("ja-JP"),
                    DateTimeStyles.None, out result);
        }
    }

    /// <summary>1 → A、27 → AA。</summary>
    public static string ColName(int index)
    {
        var name = "";
        while (index > 0)
        {
            var rem = (index - 1) % 26;
            name = (char)('A' + rem) + name;
            index = (index - 1) / 26;
        }
        return name;
    }

    public static string Escape(string s)
    {
        var sb = new StringBuilder(s.Length);
        foreach (var c in s)
        {
            switch (c)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                case '"': sb.Append("&quot;"); break;
                case '\'': sb.Append("&apos;"); break;
                default:
                    /* XML に入れられない制御文字は落とす。
                       貼り付けで紛れ込むことがあり、そのままだと開けないファイルになる */
                    if (c < 0x20 && c != '\t' && c != '\n' && c != '\r') break;
                    sb.Append(c);
                    break;
            }
        }
        return sb.ToString();
    }
}
