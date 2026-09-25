using System.IO.Compression;
using System.Reflection;
using System.Text.RegularExpressions;
using ExpenseAccounting.Core.Models;
using ExpenseAccounting.Core.Services;
using ExpenseAccounting.Web.Infrastructure;

namespace ExpenseAccounting.Web.Tests;

/// <summary>画面の共通部品の検証 (データベースを使わない)。</summary>
public class InfrastructureTests
{
    private static string RepoRoot
    {
        get
        {
            var dir = new DirectoryInfo(AppContext.BaseDirectory);
            while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "ExpenseAccounting.slnx"))) dir = dir.Parent;
            return dir?.FullName ?? throw new InvalidOperationException("リポジトリのルートが見つかりません。");
        }
    }

    /*================================================================
     * 表示の書式
     *==============================================================*/

    [Fact]
    public void 金額列は負数を三角で出す_WinForms版と同じ()
    {
        var col = new GridColumn { Name = "A", Kind = GridKind.Money };
        Assert.Equal("1,234,567", GridModel.Format(col, 1234567m));
        Assert.Equal("△1,200", GridModel.Format(col, -1200m));
        Assert.Equal("0", GridModel.Format(col, 0m));
        Assert.Equal("", GridModel.Format(col, null));
    }

    [Fact]
    public void 日付列は年月日で出す()
    {
        var col = new GridColumn { Name = "D", Kind = GridKind.Date };
        Assert.Equal("2026/09/05", GridModel.Format(col, new DateTime(2026, 9, 5, 13, 30, 0)));
    }

    [Fact]
    public void 文字列列の日時は時刻があるときだけ時刻を出す()
    {
        var col = new GridColumn { Name = "T" };
        Assert.Equal("2026/09/05", GridModel.Format(col, new DateTime(2026, 9, 5)));
        Assert.Equal("2026/09/05 13:30", GridModel.Format(col, new DateTime(2026, 9, 5, 13, 30, 0)));
    }

    [Fact]
    public void 数値列は指定した書式で出す()
    {
        var col = new GridColumn { Name = "Q", Kind = GridKind.Number, Format = "#,##0.0" };
        Assert.Equal("1,234.5", GridModel.Format(col, 1234.5m));
    }

    [Fact]
    public void Yenは画面と帳票で同じ規則()
    {
        Assert.Equal("△5", GridModel.Yen(-5m));
        Assert.Equal(ReportFormatter.Text(-1234m, ValueFormats.Money), GridModel.Yen(-1234m));
        Assert.Equal(ReportFormatter.Text(987654m, ValueFormats.Money), GridModel.Yen(987654m));
    }

    /*================================================================
     * 帳票 : 画面の表 → レイアウトどおりの表
     *==============================================================*/

    private static GridModel SampleGrid()
    {
        var g = new GridModel();
        g.Col("RequestNo", "申請番号", 100).Date("RequestDate", "申請日").Col("Title", "件名", 200)
         .Money("TotalAmount", "税込金額").Col("OnlyOnScreen", "画面だけ", 50);
        g.Add(1, "EXP-1", new DateTime(2026, 9, 1), "交通費", 1320m, "x");
        g.Add(2, "EXP-2", new DateTime(2026, 9, 2), "宿泊費", -500m, "y");
        return g;
    }

    [Fact]
    public void 帳票はレイアウトの並びで列を拾い_画面に無い列は飛ばす()
    {
        var layout = new ReportLayout
        {
            ReportKey = "test",
            Columns =
            {
                new ReportLayoutColumn { ColumnKey = "TotalAmount", DisplayOrder = 1, IsVisible = true, IsTotal = true, ValueFormat = ValueFormats.Money },
                new ReportLayoutColumn { ColumnKey = "RequestNo", DisplayOrder = 2, IsVisible = true },
                new ReportLayoutColumn { ColumnKey = "Title", DisplayOrder = 3, IsVisible = false },
                new ReportLayoutColumn { ColumnKey = "NotOnScreen", DisplayOrder = 4, IsVisible = true },
            },
        };

        var t = ReportExport.BuildTable(SampleGrid(), layout, "経費申請一覧", "副題");

        Assert.Equal(new[] { "TotalAmount", "RequestNo" }, t.Columns.Select(c => c.ColumnKey));
        Assert.Equal(2, t.Rows.Count);
        Assert.Equal(1320m, t.Rows[0][0]);
        Assert.Equal("EXP-2", t.Rows[1][1]);
        Assert.Equal("経費申請一覧", t.Title);
        Assert.Equal(820m, t.BuildTotalRow()![0]);
    }

    [Fact]
    public void レイアウトに表題があればそちらを使う()
    {
        var layout = ReportCatalog.DefaultLayout(ReportCatalog.ExpenseList);
        layout.Title = "独自の表題";
        var t = ReportExport.BuildTable(SampleGrid(), layout, "経費申請一覧", null);
        Assert.Equal("独自の表題", t.Title);
    }

    [Fact]
    public void 経費申請一覧の既定レイアウトは画面の列から値を拾える()
    {
        var layout = ReportCatalog.DefaultLayout(ReportCatalog.ExpenseList);
        var t = ReportExport.BuildTable(SampleGrid(), layout, "経費申請一覧", null);
        Assert.Contains(t.Columns, c => c.ColumnKey == "RequestNo");
        Assert.Contains(t.Columns, c => c.ColumnKey == "TotalAmount");
    }

    [Fact]
    public void Excelは数値を数値のまま書いた正しいxlsxになる()
    {
        var layout = ReportCatalog.DefaultLayout(ReportCatalog.ExpenseList);
        var t = ReportExport.BuildTable(SampleGrid(), layout, "経費申請一覧", null);
        var bytes = XlsxWriter.ToBytes(t, layout);

        using var zip = new ZipArchive(new MemoryStream(bytes));
        Assert.NotNull(zip.GetEntry("[Content_Types].xml"));
        var sheet = zip.Entries.First(e => e.FullName.StartsWith("xl/worksheets/sheet"));
        using var r = new StreamReader(sheet.Open());
        var xml = r.ReadToEnd();
        Assert.Contains("<v>1320</v>", xml);
        Assert.Contains("<v>-500</v>", xml);
    }

    [Fact]
    public void 列が用紙に収まらないときは全体を同じ割合で縮める()
    {
        var layout = new ReportLayout { PaperSize = "A4", Orientation = "PORTRAIT", MarginLeftMm = 10, MarginRightMm = 10 };
        var table = new ReportTable
        {
            Columns =
            {
                new ReportLayoutColumn { ColumnKey = "a", WidthMm = 190m },
                new ReportLayoutColumn { ColumnKey = "b", WidthMm = 190m },
            },
        };
        var m = new PrintModel(table, layout, "会社");
        Assert.True(m.Shrunk);
        Assert.Equal(0.5, m.Scale, 3);   // 本文の幅 190mm ÷ 列の合計 380mm

        table.Columns[1].WidthMm = 0m;
        Assert.False(new PrintModel(table, layout, "会社").Shrunk);
    }

    /*================================================================
     * グラフ
     *==============================================================*/

    [Fact]
    public void グラフはデータが無いと文言を出す()
    {
        var svg = new ChartSvg { Title = "月次推移" }.SetData(Array.Empty<string>()).Render().ToString()!;
        Assert.Contains("表示するデータがありません。", svg);
        Assert.StartsWith("<svg", svg);
    }

    [Fact]
    public void グラフの縦軸の単位は桁から選ぶ()
    {
        Assert.Equal("億", ChartSvg.UnitOf(250_000_000m).Name);
        Assert.Equal("百万", ChartSvg.UnitOf(3_800_000m).Name);
        Assert.Equal("千", ChartSvg.UnitOf(12_000m).Name);
        Assert.Equal("", ChartSvg.UnitOf(900m).Name);
    }

    [Fact]
    public void 横棒のマイナスは赤で描く()
    {
        var svg = new ChartSvg { Kind = ChartKind.HorizontalBar }
            .SetData(new[] { "黒字", "赤字" }, new ChartSeries("損益", "#174e80", new[] { 100m, -50m }))
            .Render().ToString()!;
        Assert.Contains("fill=\"#b22828\"", svg);
        Assert.Contains("fill=\"#174e80\"", svg);
    }

    [Fact]
    public void 円グラフは構成比を書く()
    {
        var svg = new ChartSvg { Kind = ChartKind.Pie }
            .SetData(new[] { "A", "B" }, new ChartSeries("構成", "#000", new[] { 75m, 25m }))
            .Render().ToString()!;
        Assert.Contains("75.0%", svg);
        Assert.Contains("25.0%", svg);
    }

    [Fact]
    public void グラフの文字はHTMLとしてエスケープする()
    {
        var svg = new ChartSvg().SetData(new[] { "<script>" }, new ChartSeries("a&b", "#000", new[] { 1m })).Render().ToString()!;
        Assert.DoesNotContain("<script>", svg);
        Assert.Contains("&lt;script&gt;", svg);
    }

    /*================================================================
     * 機能と画面の対応
     *==============================================================*/

    /// <summary>
    /// WinForms 版のメニュー (MainForm.CreateView と新規作成の 3 つ) にある機能は、
    /// すべて Web 版にも画面がある。どちらかだけに機能を足すと、ここで落ちる。
    /// </summary>
    [Fact]
    public void WinForms版の全機能にWeb版の画面がある()
    {
        var mainForm = File.ReadAllText(Path.Combine(RepoRoot, "src", "ExpenseAccounting.App", "Forms", "MainForm.cs"));
        var names = Regex.Matches(mainForm, @"case Codes\.Features\.(\w+):|Codes\.Features\.(\w+)\s*=>")
            .Select(m => m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value)
            .Distinct()
            .ToList();

        Assert.True(names.Count >= 60, $"MainForm から読めた機能が少なすぎます ({names.Count})");

        var fields = typeof(Codes.Features).GetFields(BindingFlags.Public | BindingFlags.Static);
        var missing = new List<string>();
        foreach (var n in names)
        {
            var key = (string)fields.Single(f => f.Name == n).GetValue(null)!;
            if (FeatureRoutes.PathOf(key) is null) missing.Add($"{n} ({key})");
        }

        Assert.True(missing.Count == 0, "Web 版に画面が無い機能: " + string.Join(", ", missing));
    }

    /// <summary>Codes.Features の機能キーはすべて URL を持つ。</summary>
    [Fact]
    public void 機能キーの定数はすべてURLを持つ()
    {
        var keys = typeof(Codes.Features).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (string)f.GetValue(null)!).ToList();
        var missing = keys.Where(k => FeatureRoutes.PathOf(k) is null).ToList();
        Assert.True(missing.Count == 0, "URL が無い機能: " + string.Join(", ", missing));
    }

    /// <summary>URL ごとに Razor ページのファイルがある (メニューに押しても 404 の項目を作らない)。</summary>
    [Fact]
    public void メニューのURLにはページのファイルがある()
    {
        var pages = Path.Combine(RepoRoot, "src", "ExpenseAccounting.Web", "Pages");
        var missing = new List<string>();
        foreach (var (key, path) in FeatureRoutes.Paths)
        {
            var rel = path.TrimStart('/').Replace('/', Path.DirectorySeparatorChar);
            var asFile = Path.Combine(pages, rel + ".cshtml");
            var asIndex = Path.Combine(pages, rel, "Index.cshtml");
            if (!File.Exists(asFile) && !File.Exists(asIndex)) missing.Add($"{key} → {path}");
        }
        Assert.True(missing.Count == 0, "ページが無い URL: " + string.Join(", ", missing));
    }

    /// <summary>画面の [Feature] に書いた機能キーは、すべて実在する定数。</summary>
    [Fact]
    public void Feature属性の機能キーは実在する()
    {
        var keys = typeof(Codes.Features).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Select(f => (string)f.GetValue(null)!).ToHashSet();

        var bad = typeof(Program).Assembly.GetTypes()
            .Select(t => (Type: t, Attr: t.GetCustomAttribute<FeatureAttribute>()))
            .Where(x => x.Attr is not null)
            .SelectMany(x => x.Attr!.Keys.Where(k => !keys.Contains(k)).Select(k => $"{x.Type.Name}: {k}"))
            .ToList();

        Assert.True(bad.Count == 0, string.Join(", ", bad));
    }

    /// <summary>
    /// ログインしていなくても開ける画面は、ログイン・Entra ID の紐づけ・エラー・拒否の 4 つだけ。
    /// ほかの画面に [AnonymousPage] を付けると、Cookie 無しで業務データが見えてしまう。
    /// </summary>
    [Fact]
    public void 匿名で開ける画面は決まった4つだけ()
    {
        var anon = typeof(Program).Assembly.GetTypes()
            .Where(t => t.GetCustomAttribute<AnonymousPageAttribute>() is not null)
            .Select(t => t.Name)
            .OrderBy(n => n)
            .ToList();
        Assert.Equal(new[] { "DeniedModel", "EntraLinkModel", "ErrorModel", "LoginModel" }, anon);
    }
}
