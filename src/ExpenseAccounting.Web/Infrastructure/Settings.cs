using ExpenseAccounting.Core.Data;

namespace ExpenseAccounting.Web.Infrastructure;

/// <summary>
/// Web 版だけの設定 (appsettings.json の "web" セクション)。
/// 業務の設定 (接続先など) は WinForms 版と同じ形で "kikan" セクションに置く。
/// </summary>
public sealed class WebSettings
{
    /// <summary>待ち受ける URL。空なら ASP.NET Core の既定 (launchSettings / ASPNETCORE_URLS)。</summary>
    public string Urls { get; set; } = "";

    /// <summary>操作が無いまま、この分数が過ぎたらログアウトする。</summary>
    public int SessionMinutes { get; set; } = 480;

    /// <summary>
    /// EDI 連携のスケジュール実行をこのサーバーで回すか。
    /// WinForms 版は「経理か管理者がログインしている間だけ」アプリ内で回していたが、
    /// Web 版はサーバーが常に動いているので、全社ぶんを 1 分ごとに見る。
    /// 実行対象は DB 側で 1 件ずつ確保するので、WinForms 版や EdiRunner と同時に動いても二重にならない。
    /// </summary>
    public bool EdiScheduler { get; set; } = true;

    /// <summary>
    /// Entra ID の「Web」プラットフォーム用のクライアントシークレット。
    /// WinForms 版はパブリッククライアント (MSAL) なので不要だったが、
    /// Web 版はサーバーでトークンを受け取るため、機密クライアントとして要る。
    /// </summary>
    public string EntraClientSecret { get; set; } = "";

    /// <summary>
    /// Entra ID から戻ってくる先。アプリ登録の「Web」のリダイレクト URI に
    /// http://localhost:5190/signin-oidc のように登録しておく。
    /// </summary>
    public string EntraCallbackPath { get; set; } = "/signin-oidc";
}

public static class KikanSettings
{
    /// <summary>
    /// "kikan" セクションを WinForms 版と同じ <see cref="AppSettings"/> に読む。
    /// 証憑と出力のフォルダは、空ならこのアプリのフォルダの下に作る。
    /// </summary>
    public static AppSettings Load(IConfiguration configuration, string contentRoot)
    {
        var s = configuration.GetSection("kikan").Get<AppSettings>() ?? new AppSettings();

        s.EntraId ??= new EntraSettings();
        s.Smtp ??= new SmtpSettings();

        if (string.IsNullOrWhiteSpace(s.ControlDatabase)) s.ControlDatabase = "ExpenseAccountingCtlDb";
        if (s.ClusterMaxParallel < 0) s.ClusterMaxParallel = 0;
        if (string.IsNullOrWhiteSpace(s.ReceiptFolder)) s.ReceiptFolder = Path.Combine(contentRoot, "receipts");
        if (string.IsNullOrWhiteSpace(s.ExportFolder)) s.ExportFolder = Path.Combine(contentRoot, "export");

        Directory.CreateDirectory(s.ReceiptFolder);
        Directory.CreateDirectory(s.ExportFolder);
        return s;
    }
}
