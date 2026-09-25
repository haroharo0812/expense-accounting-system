using System.Net;
using System.Text.RegularExpressions;
using ExpenseAccounting.Core.Data;
using Microsoft.AspNetCore.Mvc.Testing;

namespace ExpenseAccounting.Web.Tests;

/// <summary>
/// Web 版をテスト用のサーバー (TestServer) で起動する。データベースは実物 (デモデータ) を使う。
/// SQL Server に接続できない環境では、DB を使うテストをスキップする。
///
/// テストは画面を開く (GET) だけで、データを変えない。
/// ログインの失敗回数だけは実在しない ID で試すので、実在する利用者のロックには影響しない。
/// </summary>
public sealed class WebFixture : IDisposable
{
    public WebApplicationFactory<Program> Factory { get; }

    public WebFixture()
    {
        /* EDI のスケジュール実行はテストでは止める (Program が起動時に環境変数を読む) */
        Environment.SetEnvironmentVariable("web__ediScheduler", "false");
        Environment.SetEnvironmentVariable("web__urls", "");   // 試験用サーバーは実ポートを取らない
        Environment.SetEnvironmentVariable("ASPNETCORE_ENVIRONMENT", "Development");
        Factory = new WebApplicationFactory<Program>();
    }

    private static readonly Lazy<bool> _available = new(() =>
    {
        var db = new Database(ConnectionString);
        return db.TestConnection() is null;
    });

    public const string ConnectionString =
        @"Server=.\SQLEXPRESS;Database=ExpenseAccountingDb;Integrated Security=True;TrustServerCertificate=True;Encrypt=False;Connect Timeout=5;";

    public static bool DbAvailable => _available.Value;

    /// <summary>リダイレクトを追わないクライアント (Cookie は保持する)。</summary>
    public HttpClient NewClient(bool followRedirects = false) =>
        Factory.CreateClient(new WebApplicationFactoryClientOptions
        {
            AllowAutoRedirect = followRedirects,
            HandleCookies = true,
        });

    /// <summary>ログイン済みのクライアントを返す。</summary>
    public async Task<HttpClient> LoginAsync(string loginId = "admin", string password = "Admin#2026", string company = "C001")
    {
        var client = NewClient();
        var (ok, _) = await TryLoginAsync(client, loginId, password, company);
        if (!ok) throw new InvalidOperationException($"{loginId} でログインできませんでした。");
        return client;
    }

    public static async Task<(bool Ok, string Body)> TryLoginAsync(HttpClient client, string loginId, string password, string company = "C001")
    {
        var page = await client.GetStringAsync("/Login");
        var token = Token(page);

        var res = await client.PostAsync("/Login", new FormUrlEncodedContent(new Dictionary<string, string>
        {
            ["Company"] = company,
            ["LoginId"] = loginId,
            ["Password"] = password,
            ["__RequestVerificationToken"] = token,
        }));

        var body = await res.Content.ReadAsStringAsync();
        return (res.StatusCode == HttpStatusCode.Redirect && res.Headers.Location?.OriginalString == "/Dashboard", body);
    }

    public static string Token(string html) =>
        Regex.Match(html, "name=\"__RequestVerificationToken\" type=\"hidden\" value=\"([^\"]+)\"").Groups[1].Value;

    public void Dispose() => Factory.Dispose();
}

[CollectionDefinition("web")]
public sealed class WebCollection : ICollectionFixture<WebFixture> { }
