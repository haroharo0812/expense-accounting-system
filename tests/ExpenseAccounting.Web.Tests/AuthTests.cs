using System.Net;

namespace ExpenseAccounting.Web.Tests;

/// <summary>ログイン・ログアウト・機能の出し分け (実データベースを使う)。</summary>
[Collection("web")]
public class AuthTests
{
    private readonly WebFixture _web;

    public AuthTests(WebFixture web) { _web = web; }

    [SkippableFact]
    public async Task ログインしていなければログイン画面へ回す()
    {
        Skip.IfNot(WebFixture.DbAvailable, "SQL Server に接続できないためスキップします。");
        var client = _web.NewClient();

        var res = await client.GetAsync("/Expense");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Contains("/Login", res.Headers.Location!.OriginalString);
    }

    [SkippableFact]
    public async Task ログイン画面に会社の一覧が出る()
    {
        Skip.IfNot(WebFixture.DbAvailable, "SQL Server に接続できないためスキップします。");
        var html = await _web.NewClient().GetStringAsync("/Login");
        Assert.Contains("value=\"C001\"", html);
        Assert.Contains("(親会社)", html);
    }

    [SkippableFact]
    public async Task 正しいIDとパスワードでダッシュボードへ入れる()
    {
        Skip.IfNot(WebFixture.DbAvailable, "SQL Server に接続できないためスキップします。");
        var client = await _web.LoginAsync();

        var html = await client.GetStringAsync("/Dashboard");
        Assert.Contains("ダッシュボード", html);
        Assert.Contains("ログアウト", html);
        Assert.Contains("管理 太郎", html);
    }

    [SkippableFact]
    public async Task 実在しないIDは同じ文言で断る()
    {
        Skip.IfNot(WebFixture.DbAvailable, "SQL Server に接続できないためスキップします。");
        var client = _web.NewClient();

        var (ok, body) = await WebFixture.TryLoginAsync(client, "no-such-user-web-test", "x");
        Assert.False(ok);
        Assert.Contains("ログインIDまたはパスワードが正しくありません。", body);
    }

    [SkippableFact]
    public async Task 一般社員には管理メニューが出ず_URLを直接開いても入れない()
    {
        Skip.IfNot(WebFixture.DbAvailable, "SQL Server に接続できないためスキップします。");
        var client = await _web.LoginAsync("yamada", "Pass#2026");

        var dash = await client.GetStringAsync("/Dashboard");
        Assert.DoesNotContain("href=\"/Admin/Master\"", dash);
        Assert.Contains("href=\"/Expense\"", dash);

        var res = await client.GetAsync("/Admin/Master");
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);
        Assert.Contains("/Denied", res.Headers.Location!.OriginalString);
    }

    [SkippableFact]
    public async Task 会社を選ぶとその会社のデータベースで動く()
    {
        Skip.IfNot(WebFixture.DbAvailable, "SQL Server に接続できないためスキップします。");
        var client = await _web.LoginAsync(company: "C002");

        var html = await client.GetStringAsync("/Dashboard");
        Assert.Contains("ExpenseAccountingDb_C002", html);   // 下端の状態欄に接続先が出る
    }

    [SkippableFact]
    public async Task ログアウトするとログイン画面に戻る()
    {
        Skip.IfNot(WebFixture.DbAvailable, "SQL Server に接続できないためスキップします。");
        var client = await _web.LoginAsync();

        var page = await client.GetStringAsync("/Dashboard");
        var res = await client.PostAsync("/Logout", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["__RequestVerificationToken"] = WebFixture.Token(page),
        }));
        Assert.Equal(HttpStatusCode.Redirect, res.StatusCode);

        var after = await client.GetAsync("/Dashboard");
        Assert.Equal(HttpStatusCode.Redirect, after.StatusCode);
        Assert.Contains("/Login", after.Headers.Location!.OriginalString);
    }

    [SkippableFact]
    public async Task 画面の操作は偽造防止トークンが無いと受け付けない()
    {
        Skip.IfNot(WebFixture.DbAvailable, "SQL Server に接続できないためスキップします。");
        var client = await _web.LoginAsync();

        var res = await client.PostAsync("/Expense?handler=Delete", new FormUrlEncodedContent(new Dictionary<string, string> { ["id"] = "1" }));
        Assert.Equal(HttpStatusCode.BadRequest, res.StatusCode);
    }
}
