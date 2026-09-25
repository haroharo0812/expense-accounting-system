using System.Text.Json;
using System.Text.Json.Serialization;

namespace ExpenseAccounting.Core.Data;

/// <summary>
/// appsettings.json の内容。実行ファイルと同じフォルダに置く。
/// </summary>
public sealed class AppSettings
{
    [JsonPropertyName("connectionString")]
    public string ConnectionString { get; set; } =
        @"Server=.\SQLEXPRESS;Database=ExpenseAccountingDb;Integrated Security=True;TrustServerCertificate=True;Encrypt=False;";

    /// <summary>
    /// グループ会社の一覧を持つ統制データベースの名前。
    /// 業務データは 1 行も入らず、「どの会社がどのデータベースを使うか」だけを持つ。
    /// </summary>
    [JsonPropertyName("controlDatabase")]
    public string ControlDatabase { get; set; } = "ExpenseAccountingCtlDb";

    /// <summary>
    /// 起動時に最初に選ぶ会社コード。空ならログイン画面の先頭の会社。
    /// </summary>
    [JsonPropertyName("defaultCompanyCode")]
    public string DefaultCompanyCode { get; set; } = "";

    /// <summary>
    /// 分散処理で、この PC が同時に処理するシャードの数。
    /// 0 なら CPU の論理コア数から決める。
    /// </summary>
    [JsonPropertyName("clusterMaxParallel")]
    public int ClusterMaxParallel { get; set; }

    /// <summary>統制データベースへの接続文字列。接続文字列のデータベース名だけを差し替える。</summary>
    [JsonIgnore]
    public string ControlConnectionString =>
        ConnectionStrings.WithDatabase(ConnectionString, ControlDatabase);

    /// <summary>領収書画像の保存先フォルダ。空なら実行フォルダ配下の receipts。</summary>
    [JsonPropertyName("receiptFolder")]
    public string ReceiptFolder { get; set; } = "";

    /// <summary>帳票 CSV / 全銀データの出力先フォルダ。空なら実行フォルダ配下の export。</summary>
    [JsonPropertyName("exportFolder")]
    public string ExportFolder { get; set; } = "";

    /// <summary>Microsoft Entra ID (旧 Azure AD) によるサインインの設定。</summary>
    [JsonPropertyName("entraId")]
    public EntraSettings EntraId { get; set; } = new();

    /// <summary>EDI 連携の失敗通知に使うメール送信の設定。</summary>
    [JsonPropertyName("smtp")]
    public SmtpSettings Smtp { get; set; } = new();

    private const string FileName = "appsettings.json";

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static string SettingsPath =>
        Path.Combine(AppContext.BaseDirectory, FileName);

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var s = JsonSerializer.Deserialize<AppSettings>(json, Options);
                if (s != null)
                {
                    s.Normalize();

                    // 旧い設定ファイルには新しいセクションがないため、キーが見えるように一度だけ書き戻す
                    if (!json.Contains("\"entraId\"", StringComparison.OrdinalIgnoreCase)
                        || !json.Contains("\"smtp\"", StringComparison.OrdinalIgnoreCase))
                    {
                        try { s.Save(); } catch (IOException) { /* 書き込めなくても動作に影響しない */ }
                    }

                    return s;
                }
            }
        }
        catch (Exception ex)
        {
            throw new InvalidOperationException($"設定ファイルの読み込みに失敗しました: {SettingsPath}\n{ex.Message}", ex);
        }

        var created = new AppSettings();
        created.Normalize();
        created.Save();
        return created;
    }

    public void Save()
    {
        File.WriteAllText(SettingsPath, JsonSerializer.Serialize(this, Options));
    }

    private void Normalize()
    {
        EntraId ??= new EntraSettings();
        Smtp ??= new SmtpSettings();

        if (string.IsNullOrWhiteSpace(ControlDatabase))
            ControlDatabase = "ExpenseAccountingCtlDb";
        if (ClusterMaxParallel < 0) ClusterMaxParallel = 0;

        if (string.IsNullOrWhiteSpace(ReceiptFolder))
            ReceiptFolder = Path.Combine(AppContext.BaseDirectory, "receipts");
        if (string.IsNullOrWhiteSpace(ExportFolder))
            ExportFolder = Path.Combine(AppContext.BaseDirectory, "export");

        Directory.CreateDirectory(ReceiptFolder);
        Directory.CreateDirectory(ExportFolder);
    }
}

/// <summary>
/// Microsoft Entra ID によるサインインの設定。
///
/// 利用するには Entra ID にアプリケーションを登録し、
/// 「パブリック クライアント/ネイティブ」のリダイレクト URI を有効にしておく必要がある。
/// 未設定の場合、ログイン画面には従来のパスワード認証だけが表示される。
/// </summary>
public sealed class EntraSettings
{
    /// <summary>Entra ID サインインを使うか。</summary>
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    /// <summary>テナント ID (GUID) または独自ドメイン。</summary>
    [JsonPropertyName("tenantId")]
    public string TenantId { get; set; } = "";

    /// <summary>アプリケーション (クライアント) ID。</summary>
    [JsonPropertyName("clientId")]
    public string ClientId { get; set; } = "";

    /// <summary>要求するスコープ。既定は Graph の User.Read (サインイン情報の取得のみ)。</summary>
    [JsonPropertyName("scopes")]
    public string[] Scopes { get; set; } = new[] { "User.Read" };

    /// <summary>従来のログインID・パスワードによるサインインも許可するか。</summary>
    [JsonPropertyName("allowPasswordLogin")]
    public bool AllowPasswordLogin { get; set; } = true;

    /// <summary>
    /// 初回サインイン時に、UPN と一致するメールアドレスの利用者へ自動で紐づけるか。
    /// false の場合は、あらかじめ m_user.EntraObjectId を登録しておく必要がある。
    /// </summary>
    [JsonPropertyName("autoLinkByEmail")]
    public bool AutoLinkByEmail { get; set; } = true;

    /// <summary>
    /// データベースを作り直したときに、Entra ID の紐づけを復元する相手のログインID。
    /// 空なら復元しない。
    /// </summary>
    [JsonPropertyName("linkLoginId")]
    public string LinkLoginId { get; set; } = "";

    /// <summary>復元する紐づけの UPN (利用者のメールアドレスにも設定する)。</summary>
    [JsonPropertyName("linkUserPrincipalName")]
    public string LinkUserPrincipalName { get; set; } = "";

    /// <summary>復元する紐づけのオブジェクト ID。空なら UPN だけを設定する。</summary>
    [JsonPropertyName("linkObjectId")]
    public string LinkObjectId { get; set; } = "";

    /// <summary>データベース作成時に紐づけを復元できる設定になっているか。</summary>
    [JsonIgnore]
    public bool HasLinkTarget =>
        !string.IsNullOrWhiteSpace(LinkLoginId) &&
        (!string.IsNullOrWhiteSpace(LinkUserPrincipalName) || !string.IsNullOrWhiteSpace(LinkObjectId));

    /// <summary>サインインに使える状態か。(計算値なので設定ファイルには書き出さない)</summary>
    [JsonIgnore]
    public bool IsConfigured =>
        Enabled && !string.IsNullOrWhiteSpace(TenantId) && !string.IsNullOrWhiteSpace(ClientId);

    /// <summary>設定の不備を説明する文言。問題がなければ null。</summary>
    public string? Describe()
    {
        if (!Enabled) return "Entra ID サインインは無効です。";
        if (string.IsNullOrWhiteSpace(TenantId)) return "テナント ID が設定されていません。";
        if (string.IsNullOrWhiteSpace(ClientId)) return "クライアント ID が設定されていません。";
        return null;
    }
}

/// <summary>
/// メール送信 (SMTP) の設定。EDI 連携の失敗通知に使う。
///
/// 未設定の場合、通知は送信せずに「未送信」として実行ログに残す。
/// 通知の内容自体はデータベースに保存されるため、送信できなくても失敗の記録は追える。
/// </summary>
public sealed class SmtpSettings
{
    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("host")]
    public string Host { get; set; } = "";

    [JsonPropertyName("port")]
    public int Port { get; set; } = 25;

    /// <summary>STARTTLS / SMTPS を使うか。</summary>
    [JsonPropertyName("useSsl")]
    public bool UseSsl { get; set; }

    /// <summary>差出人アドレス。</summary>
    [JsonPropertyName("fromAddress")]
    public string FromAddress { get; set; } = "";

    [JsonPropertyName("fromName")]
    public string FromName { get; set; } = "ワークフロー型基幹システム";

    /// <summary>SMTP 認証のユーザー名。空なら匿名で送信する。</summary>
    [JsonPropertyName("userName")]
    public string UserName { get; set; } = "";

    /// <summary>SMTP 認証のパスワード。設定ファイルに平文で保存されるため、可能なら匿名リレーを使う。</summary>
    [JsonPropertyName("password")]
    public string Password { get; set; } = "";

    /// <summary>個別の通知先が設定されていない場合の既定の宛先 (カンマ区切り)。</summary>
    [JsonPropertyName("defaultNotifyTo")]
    public string DefaultNotifyTo { get; set; } = "";

    [JsonPropertyName("timeoutSeconds")]
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>計算値なので設定ファイルには書き出さない。</summary>
    [JsonIgnore]
    public bool IsConfigured =>
        Enabled && !string.IsNullOrWhiteSpace(Host) && !string.IsNullOrWhiteSpace(FromAddress);

    /// <summary>設定の不備を説明する文言。問題がなければ null。</summary>
    public string? Describe()
    {
        if (!Enabled) return "メール通知は無効です (通知内容は実行ログに残ります)。";
        if (string.IsNullOrWhiteSpace(Host)) return "SMTP サーバー (host) が設定されていません。";
        if (string.IsNullOrWhiteSpace(FromAddress)) return "差出人アドレス (fromAddress) が設定されていません。";
        return null;
    }
}
