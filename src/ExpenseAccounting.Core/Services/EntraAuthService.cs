using Microsoft.Identity.Client;
using ExpenseAccounting.Core.Data;

namespace ExpenseAccounting.Core.Services;

/// <summary>Entra ID からのサインイン結果 (アプリ内の利用者への突き合わせ前)。</summary>
public sealed class EntraSignIn
{
    /// <summary>Entra ID のオブジェクト ID (不変。利用者の識別に使う)。</summary>
    public string ObjectId { get; init; } = "";

    /// <summary>ユーザー プリンシパル名 (通常はメールアドレス形式)。</summary>
    public string UserPrincipalName { get; init; } = "";

    public string? DisplayName { get; init; }
    public string? TenantId { get; init; }
}

/// <summary>
/// Microsoft Entra ID (旧 Azure AD) によるサインイン。
///
/// MSAL のパブリック クライアントとして、既定のブラウザーで対話サインインを行う。
/// 取得するのはサインインした本人の識別情報だけで、業務データの参照には使わない。
/// 実際の利用者の判定は <see cref="AuthService.LoginWithEntra"/> が
/// m_user.EntraObjectId / Email との突き合わせで行う。
///
/// 設定が未完了の場合は <see cref="IsConfigured"/> が false になり、
/// ログイン画面には Entra ID のボタンを表示しない。
/// </summary>
public sealed class EntraAuthService
{
    private readonly EntraSettings _settings;
    private IPublicClientApplication? _app;

    public EntraAuthService(AppSettings settings)
    {
        _settings = settings.EntraId ?? new EntraSettings();
    }

    public bool IsConfigured => _settings.IsConfigured;

    public bool AllowPasswordLogin => !_settings.IsConfigured || _settings.AllowPasswordLogin;

    public bool AutoLinkByEmail => _settings.AutoLinkByEmail;

    public string? ConfigurationProblem => _settings.Describe();

    /// <summary>有効にしてあるのに、テナント ID / クライアント ID が足りない状態か。</summary>
    public bool IsEnabledButIncomplete => _settings.Enabled && !_settings.IsConfigured;

    private IPublicClientApplication App => _app ??= PublicClientApplicationBuilder
        .Create(_settings.ClientId)
        .WithAuthority(AzureCloudInstance.AzurePublic, _settings.TenantId)
        .WithDefaultRedirectUri()
        .Build();

    /// <summary>
    /// サインインする。すでにキャッシュされたアカウントがあれば無人で更新し、
    /// なければ既定のブラウザーを開いて対話サインインを行う。
    /// </summary>
    public async Task<EntraSignIn> SignInAsync(CancellationToken cancel = default)
    {
        if (!IsConfigured)
            throw new BusinessException(ConfigurationProblem ?? "Entra ID サインインの設定が未完了です。");

        AuthenticationResult result;
        var scopes = _settings.Scopes is { Length: > 0 } s ? s : new[] { "User.Read" };

        try
        {
            var accounts = await App.GetAccountsAsync().ConfigureAwait(false);
            var account = accounts.FirstOrDefault();

            if (account is not null)
            {
                try
                {
                    result = await App.AcquireTokenSilent(scopes, account)
                        .ExecuteAsync(cancel).ConfigureAwait(false);
                    return ToSignIn(result);
                }
                catch (MsalUiRequiredException)
                {
                    // 再サインインが必要 : 対話サインインへ進む
                }
            }

            result = await App.AcquireTokenInteractive(scopes)
                .WithUseEmbeddedWebView(false)
                .WithPrompt(Prompt.SelectAccount)
                .ExecuteAsync(cancel).ConfigureAwait(false);
        }
        catch (MsalClientException ex) when (ex.ErrorCode == MsalError.AuthenticationCanceledError)
        {
            throw new BusinessException("サインインがキャンセルされました。");
        }
        catch (MsalServiceException ex)
        {
            throw new BusinessException(
                $"Entra ID のサインインに失敗しました。\n{ex.Message}\n\n"
                + "アプリケーション登録 (テナント ID・クライアント ID・リダイレクト URI) を確認してください。");
        }
        catch (MsalException ex)
        {
            throw new BusinessException($"Entra ID のサインインに失敗しました。\n{ex.Message}");
        }

        return ToSignIn(result);
    }

    /// <summary>キャッシュされているアカウントを消し、次回に再サインインを求める。</summary>
    public async Task SignOutAsync()
    {
        if (_app is null) return;

        foreach (var account in await _app.GetAccountsAsync().ConfigureAwait(false))
        {
            try { await _app.RemoveAsync(account).ConfigureAwait(false); }
            catch (MsalException) { /* キャッシュ削除の失敗は業務に影響しない */ }
        }
    }

    private static EntraSignIn ToSignIn(AuthenticationResult r) => new()
    {
        ObjectId = r.UniqueId ?? "",
        UserPrincipalName = r.Account?.Username ?? "",
        DisplayName = r.ClaimsPrincipal?.FindFirst("name")?.Value,
        TenantId = r.TenantId,
    };
}
