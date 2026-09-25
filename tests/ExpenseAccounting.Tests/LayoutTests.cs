using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;

namespace ExpenseAccounting.Tests;

/// <summary>
/// 表示レイアウト (BI 画面・帳票) の検証。
///
/// データベースに触らず確かめられるところ ——
/// カタログの整合、設定の突き合わせ、値の書式 —— を対象にする。
/// </summary>
public sealed class LayoutCatalogTests
{
    /*================================================================
     * BI 画面
     *==============================================================*/

    [Fact]
    public void 指標のキーは_重複していない()
    {
        var keys = BiMetricCatalog.All.Select(m => m.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void 指標の既定の形は_その指標で出せる形に入っている()
    {
        // 既定が出せない形だと、設定を開いた瞬間に保存できなくなる
        foreach (var m in BiMetricCatalog.All)
            Assert.Contains(m.DefaultKind, m.AllowedKinds);
    }

    [Fact]
    public void 指標が選べる形は_すべて知っている形である()
    {
        foreach (var m in BiMetricCatalog.All)
            foreach (var kind in m.AllowedKinds)
                Assert.Contains(kind, ChartKinds.All);
    }

    [Fact]
    public void 何も設定しないときの並びは_今までの画面と同じ4枚()
    {
        var cards = BiMetricCatalog.DefaultCards();

        var visible = cards.Where(c => c.IsVisible).OrderBy(c => c.DisplayOrder).ToList();
        Assert.Equal(4, visible.Count);
        Assert.Equal(
            new[]
            {
                BiMetricCatalog.MonthlyRevenueExpense,
                BiMetricCatalog.ExpenseBreakdown,
                BiMetricCatalog.MonthlyProfit,
                BiMetricCatalog.DeptRevenue,
            },
            visible.Select(c => c.MetricKey));
    }

    [Fact]
    public void 既定の並びには_すべての指標の行がある()
    {
        // 隠れていても行があれば、設定画面で出せることに気づける
        var cards = BiMetricCatalog.DefaultCards();

        foreach (var m in BiMetricCatalog.All)
            Assert.Contains(cards, c => c.MetricKey == m.Key);
    }

    [Fact]
    public void 既定の並びの形は_どれもその指標で出せる()
    {
        foreach (var c in BiMetricCatalog.DefaultCards())
        {
            var metric = BiMetricCatalog.Find(c.MetricKey);
            Assert.NotNull(metric);
            Assert.Contains(c.ChartKind, metric!.AllowedKinds);
        }
    }

    /*================================================================
     * 帳票
     *==============================================================*/

    [Fact]
    public void 帳票のキーは_重複していない()
    {
        var keys = ReportCatalog.All.Select(r => r.Key).ToList();
        Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void 帳票の列のキーは_同じ帳票の中で重複していない()
    {
        // 重なっていると、設定を保存するときに主キーで落ちる
        foreach (var r in ReportCatalog.All)
        {
            var keys = r.Columns.Select(c => c.Key).ToList();
            Assert.Equal(keys.Count, keys.Distinct(StringComparer.Ordinal).Count());
        }
    }

    [Fact]
    public void 帳票の列は_どれも知っている寄せ方と書式である()
    {
        foreach (var r in ReportCatalog.All)
            foreach (var c in r.Columns)
            {
                Assert.Contains(c.Align, ColumnAligns.All);
                Assert.Contains(c.ValueFormat, ValueFormats.All);
            }
    }

    [Fact]
    public void 合計する列は_数で持っている列だけ()
    {
        // 文字の列を合計しようとすると、保存のときに弾かれる
        foreach (var r in ReportCatalog.All)
            foreach (var c in r.Columns.Where(c => c.IsTotal))
                Assert.True(ValueFormats.IsNumeric(c.ValueFormat),
                    $"{r.Name} の {c.Caption} は文字の列なのに合計しようとしている");
    }

    [Fact]
    public void 既定のレイアウトは_出す列が必ず1つ以上ある()
    {
        foreach (var r in ReportCatalog.All)
        {
            var layout = ReportCatalog.DefaultLayout(r.Key);
            Assert.NotEmpty(layout.VisibleColumns);
        }
    }

    [Fact]
    public void 既定のレイアウトの列幅は_用紙に収まっている()
    {
        // 収まらなくても縮めて刷るが、既定でそうなっているのは設計の手落ち。
        // 1 本目で止めず、直すべき帳票をまとめて挙げる
        var over = new List<string>();
        foreach (var r in ReportCatalog.All)
        {
            var layout = ReportCatalog.DefaultLayout(r.Key);
            if (layout.Overflows)
                over.Add($"{r.Name} : 列 {layout.TotalWidthMm:0.#} mm > 用紙の内側 {layout.BodyWidthMm:0.#} mm");
        }

        Assert.True(over.Count == 0, string.Join(" / ", over));
    }

    [Fact]
    public void 用紙は_縦と横で幅と高さが入れ替わる()
    {
        var layout = ReportCatalog.DefaultLayout(ReportCatalog.TrialBalance);
        layout.PaperSize = "A4";
        layout.MarginLeftMm = layout.MarginRightMm = 0;
        layout.MarginTopMm = layout.MarginBottomMm = 0;

        layout.Orientation = "PORTRAIT";
        Assert.Equal(210, layout.BodyWidthMm, 1);
        Assert.Equal(297, layout.BodyHeightMm, 1);

        layout.Orientation = "LANDSCAPE";
        Assert.Equal(297, layout.BodyWidthMm, 1);
        Assert.Equal(210, layout.BodyHeightMm, 1);
    }

    [Fact]
    public void 知らない用紙を指定したら_A4として扱う()
    {
        Assert.Equal("A4", PaperSize.Find("SOMETHING").Code);
    }

    /*================================================================
     * カタログとの突き合わせ
     *==============================================================*/

    [Fact]
    public void 保存後に列が増えたら_隠した状態で足される()
    {
        /* 古い版で保存した設定を開いたときの動き。
           足さないと、増えた列は設定画面にも出てこない */
        var saved = ReportCatalog.DefaultLayout(ReportCatalog.TrialBalance);
        saved.Columns.RemoveAll(c => c.ColumnKey is "BalanceDebit" or "BalanceCredit");

        var merged = LayoutService.MergeWithCatalog(saved);

        var added = merged.Columns.Single(c => c.ColumnKey == "BalanceDebit");
        Assert.False(added.IsVisible);
        Assert.Equal(
            ReportCatalog.Find(ReportCatalog.TrialBalance)!.Columns.Length,
            merged.Columns.Count);
    }

    [Fact]
    public void 無くなった列は_落とされる()
    {
        // 残しても値が無い。出す設定のままだと空の列が刷られてしまう
        var saved = ReportCatalog.DefaultLayout(ReportCatalog.TrialBalance);
        saved.Columns.Add(new ReportLayoutColumn { ColumnKey = "MukashiNoRetsu", IsVisible = true });

        var merged = LayoutService.MergeWithCatalog(saved);

        Assert.DoesNotContain(merged.Columns, c => c.ColumnKey == "MukashiNoRetsu");
    }

    [Fact]
    public void 突き合わせても_元のレイアウトは書き換わらない()
    {
        var saved = ReportCatalog.DefaultLayout(ReportCatalog.TrialBalance);
        saved.Columns.RemoveAll(c => c.ColumnKey == "BalanceDebit");
        var before = saved.Columns.Count;

        LayoutService.MergeWithCatalog(saved);

        Assert.Equal(before, saved.Columns.Count);
    }

    [Fact]
    public void 出す列は_並び順で返る()
    {
        var layout = ReportCatalog.DefaultLayout(ReportCatalog.Ledger);
        layout.Columns.First(c => c.ColumnKey == "Balance").DisplayOrder = 1;

        Assert.Equal("Balance", layout.VisibleColumns[0].ColumnKey);
    }
}

/// <summary>合計行と書式の検証。</summary>
public sealed class ReportTableTests
{
    private static ReportTable Sample()
    {
        var layout = ReportCatalog.DefaultLayout(ReportCatalog.DueSchedule);
        var table = new ReportTable { Title = "期日管理", Columns = layout.VisibleColumns };

        table.Rows.Add(new object?[] { "2026/04", 3, 1_000_000m, 2, 400_000m, 600_000m, 600_000m });
        table.Rows.Add(new object?[] { "2026/05", 1, 250_000m, 4, 900_000m, -650_000m, -50_000m });
        return table;
    }

    [Fact]
    public void 合計行は_合計する列だけ埋まる()
    {
        var table = Sample();
        var total = table.BuildTotalRow();

        Assert.NotNull(total);
        Assert.Null(total![0]);                      // 期 (文字)
        Assert.Equal(1_250_000m, total[2]);          // 入金
        Assert.Equal(1_300_000m, total[4]);          // 支払
        Assert.Equal(-50_000m, total[5]);            // 差引
        Assert.Null(total[6]);                       // 残高の見込みは足さない
    }

    [Fact]
    public void 件数の列も_合計する()
    {
        var table = Sample();
        var total = table.BuildTotalRow();

        Assert.Equal(4m, total![1]);
        Assert.Equal(6m, total[3]);
    }

    [Fact]
    public void 合計する列が無ければ_合計行は作らない()
    {
        var table = new ReportTable
        {
            Columns = new List<ReportLayoutColumn>
            {
                new() { ColumnKey = "A", ValueFormat = ValueFormats.Text },
            },
        };
        table.Rows.Add(new object?[] { "あ" });

        Assert.Null(table.BuildTotalRow());
    }

    [Fact]
    public void 画面から来た文字列の金額も_数として足せる()
    {
        /* 画面の表が書式済みの文字列を持っている場合がある。
           「1,234」「△500」も数として拾う */
        Assert.True(ReportTable.TryDecimal("1,234", out var a));
        Assert.Equal(1234m, a);

        Assert.True(ReportTable.TryDecimal("△500", out var b));
        Assert.Equal(-500m, b);

        Assert.False(ReportTable.TryDecimal("—", out _));
        Assert.False(ReportTable.TryDecimal(null, out _));
    }

    [Fact]
    public void 金額は_マイナスを三角で書く()
    {
        Assert.Equal("1,234,567", ReportFormatter.Text(1_234_567m, ValueFormats.Money));
        Assert.Equal("△1,000", ReportFormatter.Text(-1_000m, ValueFormats.Money));
        Assert.Equal("0", ReportFormatter.Text(0m, ValueFormats.Money));
    }

    [Fact]
    public void 率と日付と数値も_決まった形にする()
    {
        Assert.Equal("12.5%", ReportFormatter.Text(12.5m, ValueFormats.Percent));
        Assert.Equal("1,200", ReportFormatter.Text(1200m, ValueFormats.Number));
        Assert.Equal("2026/09/20", ReportFormatter.Text(new DateTime(2026, 9, 20), ValueFormats.Date));
    }

    [Fact]
    public void 空の値は_空のまま()
    {
        Assert.Equal("", ReportFormatter.Text(null, ValueFormats.Money));
        Assert.Equal("", ReportFormatter.Text(null, ValueFormats.Text));
    }
}

/// <summary>Excel ファイルの組み立ての検証。</summary>
public sealed class XlsxWriterTests
{
    private static (ReportTable Table, ReportLayout Layout) Sample()
    {
        var layout = ReportCatalog.DefaultLayout(ReportCatalog.InvoiceList);
        var table = new ReportTable
        {
            Title = "請求一覧",
            Subtitle = "2026/04/01 〜 2026/04/30",
            Columns = layout.VisibleColumns,
        };

        var row = new object?[table.Columns.Count];
        for (var i = 0; i < table.Columns.Count; i++)
        {
            row[i] = table.Columns[i].ValueFormat switch
            {
                ValueFormats.Money => 123_456m,
                ValueFormats.Date => new DateTime(2026, 4, 1),
                _ => "あ&い<う>",
            };
        }
        table.Rows.Add(row);
        return (table, layout);
    }

    private static Dictionary<string, string> Unzip(byte[] bytes)
    {
        using var ms = new MemoryStream(bytes);
        using var zip = new System.IO.Compression.ZipArchive(ms);

        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var entry in zip.Entries)
        {
            using var reader = new StreamReader(entry.Open());
            result[entry.FullName] = reader.ReadToEnd();
        }
        return result;
    }

    [Fact]
    public void 決まった部品が_すべて入っている()
    {
        var (table, layout) = Sample();
        var files = Unzip(XlsxWriter.ToBytes(table, layout));

        foreach (var name in new[]
        {
            "[Content_Types].xml", "_rels/.rels", "xl/workbook.xml",
            "xl/_rels/workbook.xml.rels", "xl/styles.xml", "xl/worksheets/sheet1.xml",
        })
        {
            Assert.True(files.ContainsKey(name), $"{name} が入っていない");
        }
    }

    [Fact]
    public void 金額は_文字ではなく数で書かれる()
    {
        /* ここが CSV との一番の違い。文字で入れると、
           受け取った側で並べ替えも合計もできない */
        var (table, layout) = Sample();
        var sheet = Unzip(XlsxWriter.ToBytes(table, layout))["xl/worksheets/sheet1.xml"];

        Assert.Contains("<v>123456</v>", sheet);
        Assert.DoesNotContain("<t xml:space=\"preserve\">123,456</t>", sheet);
    }

    [Fact]
    public void 日付は_Excelの通し番号で書かれる()
    {
        var (table, layout) = Sample();
        var sheet = Unzip(XlsxWriter.ToBytes(table, layout))["xl/worksheets/sheet1.xml"];

        var serial = new DateTime(2026, 4, 1).ToOADate().ToString("0.####",
            System.Globalization.CultureInfo.InvariantCulture);

        Assert.Contains($"<v>{serial}</v>", sheet);
    }

    [Fact]
    public void 記号は_XMLとして書けるように逃がす()
    {
        var (table, layout) = Sample();
        var sheet = Unzip(XlsxWriter.ToBytes(table, layout))["xl/worksheets/sheet1.xml"];

        Assert.Contains("あ&amp;い&lt;う&gt;", sheet);
    }

    [Fact]
    public void 用紙と向きが_印刷の設定に入る()
    {
        var (table, layout) = Sample();
        layout.PaperSize = "A3";
        layout.Orientation = "LANDSCAPE";

        var sheet = Unzip(XlsxWriter.ToBytes(table, layout))["xl/worksheets/sheet1.xml"];

        Assert.Contains("paperSize=\"8\"", sheet);
        Assert.Contains("orientation=\"landscape\"", sheet);
    }

    [Fact]
    public void 合計を出さない設定なら_合計行を書かない()
    {
        var (table, layout) = Sample();
        layout.ShowTotalRow = false;

        var sheet = Unzip(XlsxWriter.ToBytes(table, layout))["xl/worksheets/sheet1.xml"];

        Assert.DoesNotContain("合計", sheet);
    }

    [Fact]
    public void 列の名前は_26列を越えても続く()
    {
        Assert.Equal("A", XlsxWriter.ColName(1));
        Assert.Equal("Z", XlsxWriter.ColName(26));
        Assert.Equal("AA", XlsxWriter.ColName(27));
        Assert.Equal("AZ", XlsxWriter.ColName(52));
        Assert.Equal("BA", XlsxWriter.ColName(53));
    }

    [Fact]
    public void シート名は_使えない文字を落として31文字までにする()
    {
        Assert.Equal("請求一覧", XlsxWriter.SheetName("請求/一覧[]"));
        Assert.Equal(31, XlsxWriter.SheetName(new string('あ', 40)).Length);
        Assert.Equal("帳票", XlsxWriter.SheetName("   "));
    }

    [Fact]
    public void 制御文字は_落とす()
    {
        // 貼り付けで紛れ込むと、そのままでは開けないファイルになる
        Assert.Equal("ab", XlsxWriter.Escape("ab"));
    }

    [Fact]
    public void 知らない用紙は_A4の番号にする()
    {
        Assert.Equal(9, XlsxWriter.ExcelPaperCode("A4"));
        Assert.Equal(9, XlsxWriter.ExcelPaperCode("KAMI"));
        Assert.Equal(1, XlsxWriter.ExcelPaperCode("LETTER"));
    }

    [Fact]
    public void 明細が0件でも_ファイルは作れる()
    {
        // 絞り込みの結果が空でも、様式だけ欲しいことがある
        var (_, layout) = Sample();
        var empty = new ReportTable { Title = "請求一覧", Columns = layout.VisibleColumns };

        var files = Unzip(XlsxWriter.ToBytes(empty, layout));

        Assert.Contains("xl/worksheets/sheet1.xml", files.Keys);
        Assert.DoesNotContain("<autoFilter", files["xl/worksheets/sheet1.xml"]);
    }
}
