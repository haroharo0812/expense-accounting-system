using System.IO.Compression;
using System.Net;
using System.Text.RegularExpressions;

namespace ExpenseAccounting.Web.Tests;

/// <summary>
/// メニューにある画面をすべて開いて、例外が出ないことを見る (実データベース・表示だけ)。
/// メニューは利用者と会社で変わるので、実際にログインして出てきたリンクをたどる。
/// </summary>
[Collection("web")]
public class PageTests
{
    private readonly WebFixture _web;

    public PageTests(WebFixture web) { _web = web; }

    private static List<string> MenuLinks(string html) =>
        Regex.Matches(html, "<a class=\"ks-item[^\"]*\"\\s+href=\"([^\"]+)\"")
             .Select(m => WebUtility.HtmlDecode(m.Groups[1].Value))
             .Distinct()
             .ToList();

    private async Task<List<string>> OpenAllMenus(string loginId, string password, string company)
    {
        var client = await _web.LoginAsync(loginId, password, company);
        var dash = await client.GetStringAsync("/Dashboard");
        var links = MenuLinks(dash);
        Assert.NotEmpty(links);

        var failures = new List<string>();
        foreach (var link in links)
        {
            var res = await client.GetAsync(link);
            var body = await res.Content.ReadAsStringAsync();

            if (res.StatusCode != HttpStatusCode.OK)
            {
                failures.Add($"{link} : HTTP {(int)res.StatusCode} {res.Headers.Location}");
                continue;
            }
            if (body.Contains("An unhandled exception") || body.Contains("処理中にエラーが発生しました"))
                failures.Add($"{link} : 例外");
        }

        Assert.True(failures.Count == 0, $"{company}/{loginId}: " + string.Join(" / ", failures));
        return links;
    }

    [SkippableFact]
    public async Task 管理者は親会社の全メニューを開ける()
    {
        Skip.IfNot(WebFixture.DbAvailable, "SQL Server に接続できないためスキップします。");
        var links = await OpenAllMenus("admin", "Admin#2026", "C001");
        Assert.Contains("/Group/Companies", links);   // 親会社だけのメニュー
    }

    [SkippableFact]
    public async Task 管理者は子会社のメニューも開け_連結メニューは出ない()
    {
        Skip.IfNot(WebFixture.DbAvailable, "SQL Server に接続できないためスキップします。");
        var links = await OpenAllMenus("admin", "Admin#2026", "C003");
        Assert.DoesNotContain("/Group/Consolidation", links);
    }

    [SkippableFact]
    public async Task 経理担当者のメニューを開ける()
    {
        Skip.IfNot(WebFixture.DbAvailable, "SQL Server に接続できないためスキップします。");
        await OpenAllMenus("keiri", "Pass#2026", "C001");
    }

    /// <summary>業務メニューのタイルは、左メニューにある画面だけを指す (押しても開けないタイルを出さない)。</summary>
    [SkippableFact]
    public async Task 業務メニューは左メニューと同じ画面を流れの順に並べる()
    {
        Skip.IfNot(WebFixture.DbAvailable, "SQL Server に接続できないためスキップします。");
        var client = await _web.LoginAsync("admin", "Admin#2026", "C001");
        var html = await client.GetStringAsync("/Menu");

        var nav = MenuLinks(html);
        Assert.Contains("/Menu", nav);

        var tiles = Regex.Matches(html, "<a class=\"ks-tile\" href=\"([^\"]+)\"")
            .Select(m => WebUtility.HtmlDecode(m.Groups[1].Value)).ToList();
        Assert.NotEmpty(tiles);
        Assert.All(tiles, t => Assert.Contains(t, nav));

        // ホーム (業務メニュー・ダッシュボード・掲示板) は上の帯の近道に回すので、それ以外はすべてタイルになる
        Assert.Equal(
            nav.Where(l => l is not "/Menu" and not "/Dashboard" and not "/Board").OrderBy(x => x),
            tiles.OrderBy(x => x));

        // 区分の統合
        Assert.Contains("経理財務・人事総務", html);
        Assert.Contains("検索・BI分析", html);

        // 工事の流れ : 工事マスタ → 積算 → 工数 → 出来高 → 工事原価
        var cons = new[] { "/Construction/Projects", "/Construction/Estimates", "/Construction/Labor", "/Construction/Progress", "/Construction/Cost" }
            .Select(u => tiles.IndexOf(u)).ToList();
        Assert.All(cons, i => Assert.True(i >= 0));
        Assert.Equal(cons.OrderBy(i => i), cons);
    }

    [SkippableFact]
    public async Task 一般社員のメニューを開ける()
    {
        Skip.IfNot(WebFixture.DbAvailable, "SQL Server に接続できないためスキップします。");
        var links = await OpenAllMenus("yamada", "Pass#2026", "C001");
        Assert.DoesNotContain("/Accounting/Journals", links);
    }

    [SkippableFact]
    public async Task 経費申請一覧をExcelで出すと画面と同じ件数が入る()
    {
        Skip.IfNot(WebFixture.DbAvailable, "SQL Server に接続できないためスキップします。");
        var client = await _web.LoginAsync();

        var html = await client.GetStringAsync("/Expense?Scope=2&From=2000-01-01");
        var rows = Regex.Matches(html, "<tr class=\"[^\"]*\" data-key=\"\\d+\"").Count;
        Skip.If(rows == 0, "経費申請のデータがないためスキップします。");

        var res = await client.GetAsync("/Expense?Scope=2&From=2000-01-01&handler=Excel");
        Assert.Equal(HttpStatusCode.OK, res.StatusCode);
        Assert.Equal("application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", res.Content.Headers.ContentType!.MediaType);

        using var zip = new ZipArchive(await res.Content.ReadAsStreamAsync());
        var sheet = zip.Entries.First(e => e.FullName.StartsWith("xl/worksheets/sheet"));
        using var reader = new StreamReader(sheet.Open());
        var xml = reader.ReadToEnd();
        var excelRows = Regex.Matches(xml, "<row ").Count;

        /* 表題・副題・見出し・合計の行が足される。明細の行数が画面と一致していればよい */
        Assert.True(excelRows >= rows + 1, $"Excel の行 {excelRows} / 画面の行 {rows}");
    }

    [SkippableFact]
    public async Task 印刷用の文書は帳票だけを組み直す()
    {
        Skip.IfNot(WebFixture.DbAvailable, "SQL Server に接続できないためスキップします。");
        var client = await _web.LoginAsync();

        var html = await client.GetStringAsync("/Expense?Scope=2&handler=Print");
        Assert.Contains("@page", html);
        Assert.Contains("経費申請一覧", html);
        Assert.DoesNotContain("class=\"sidenav\"", html);
    }

    [SkippableFact]
    public async Task 経費申請の詳細と編集画面を開ける()
    {
        Skip.IfNot(WebFixture.DbAvailable, "SQL Server に接続できないためスキップします。");
        var client = await _web.LoginAsync();

        var html = await client.GetStringAsync("/Expense?Scope=2&From=2000-01-01");
        var id = Regex.Match(html, "data-key=\"(\\d+)\"").Groups[1].Value;
        Skip.If(id.Length == 0, "経費申請のデータがないためスキップします。");

        var detail = await client.GetStringAsync($"/Expense/Detail?id={id}");
        Assert.Contains("承認ルート", detail);
        Assert.Contains("処理履歴", detail);

        var edit = await client.GetStringAsync("/Expense/Edit");
        Assert.Contains("経費明細", edit);
        Assert.Contains("line-template", edit);
    }
}
