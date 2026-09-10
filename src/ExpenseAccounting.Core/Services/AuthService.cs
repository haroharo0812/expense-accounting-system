using ExpenseAccounting.Core.Data;
using ExpenseAccounting.Core.Models;

namespace ExpenseAccounting.Core.Services;

public sealed class LoginResult
{
    public bool Success { get; init; }
    public User? User { get; init; }
    public string? ErrorMessage { get; init; }

    /// <summary>
    /// Entra ID のサインインには成功したが、対応する利用者が登録されていない状態。
    /// 画面はこの場合だけ「既存の利用者に紐づける」案内を出す。
    /// </summary>
    public bool NeedsLink { get; init; }

    public static LoginResult Ok(User u) => new() { Success = true, User = u };
    public static LoginResult Fail(string message) => new() { Success = false, ErrorMessage = message };

    public static LoginResult LinkRequired(string message) =>
        new() { Success = false, ErrorMessage = message, NeedsLink = true };
}

/// <summary>認証。連続失敗によるロックを含む。</summary>
public sealed class AuthService
{
    private const int MaxFailedAttempts = 5;
    private static readonly TimeSpan LockDuration = TimeSpan.FromMinutes(15);

    private readonly Database _db;
    private readonly AuditService _audit;

    public AuthService(Database db, AuditService audit)
    {
        _db = db;
        _audit = audit;
    }

    public LoginResult Login(string loginId, string password)
    {
        if (string.IsNullOrWhiteSpace(loginId))
            return LoginResult.Fail("ログインIDを入力してください。");

        const string sql = @"
SELECT u.UserId, u.LoginId, u.UserName, u.PasswordHash, u.PasswordSalt, u.RoleCode,
       u.DeptCode, d.DeptName, u.Email, u.BankCode, u.BranchCode, u.BankAccountType,
       u.BankAccountNo, u.BankAccountKana, u.IsActive, u.FailedLoginCount, u.LockedUntil
FROM dbo.m_user u
INNER JOIN dbo.m_department d ON d.DeptCode = u.DeptCode
WHERE u.LoginId = @LoginId;";

        var row = _db.QueryFirst(sql, r => new
        {
            User = new User
            {
                UserId = Database.GetInt(r, "UserId"),
                LoginId = Database.GetString(r, "LoginId"),
                UserName = Database.GetString(r, "UserName"),
                RoleCode = Database.GetString(r, "RoleCode"),
                DeptCode = Database.GetString(r, "DeptCode"),
                DeptName = Database.GetStringOrNull(r, "DeptName"),
                Email = Database.GetStringOrNull(r, "Email"),
                BankCode = Database.GetStringOrNull(r, "BankCode"),
                BranchCode = Database.GetStringOrNull(r, "BranchCode"),
                BankAccountType = Database.GetStringOrNull(r, "BankAccountType"),
                BankAccountNo = Database.GetStringOrNull(r, "BankAccountNo"),
                BankAccountKana = Database.GetStringOrNull(r, "BankAccountKana"),
                IsActive = Database.GetBool(r, "IsActive"),
            },
            Hash = Database.GetBytes(r, "PasswordHash"),
            Salt = Database.GetBytes(r, "PasswordSalt"),
            Failed = Database.GetInt(r, "FailedLoginCount"),
            LockedUntil = Database.GetDateOrNull(r, "LockedUntil"),
        }, ("@LoginId", loginId.Trim()));

        // 利用者が存在しない場合も、存在する場合と同じ所要時間・同じ文言にする
        if (row is null)
        {
            PasswordHasher.Derive(password ?? "", new byte[PasswordHasher.SaltSize]);
            _audit.LogAnonymous(loginId, "LOGIN_FAILED", "利用者が存在しません");
            return LoginResult.Fail("ログインIDまたはパスワードが正しくありません。");
        }

        if (!row.User.IsActive)
        {
            _audit.LogAnonymous(loginId, "LOGIN_FAILED", "無効な利用者");
            return LoginResult.Fail("このアカウントは無効です。システム管理者に連絡してください。");
        }

        if (row.LockedUntil is { } until && until > DateTime.Now)
        {
            _audit.LogAnonymous(loginId, "LOGIN_LOCKED", $"ロック中 (解除 {until:yyyy/MM/dd HH:mm})");
            return LoginResult.Fail($"連続してログインに失敗したため、アカウントがロックされています。\n{until:yyyy/MM/dd HH:mm} 以降に再試行してください。");
        }

        if (!PasswordHasher.Verify(password ?? "", row.Hash, row.Salt))
        {
            var failed = row.Failed + 1;
            DateTime? lockUntil = failed >= MaxFailedAttempts ? DateTime.Now.Add(LockDuration) : null;

            _db.Execute(
                "UPDATE dbo.m_user SET FailedLoginCount = @F, LockedUntil = @L WHERE UserId = @Id;",
                ("@F", failed), ("@L", lockUntil), ("@Id", row.User.UserId));

            _audit.LogAnonymous(loginId, "LOGIN_FAILED", $"パスワード不一致 ({failed}回目)");

            return lockUntil is null
                ? LoginResult.Fail($"ログインIDまたはパスワードが正しくありません。\n(あと {MaxFailedAttempts - failed} 回失敗するとロックされます)")
                : LoginResult.Fail($"連続して{MaxFailedAttempts}回失敗したため、アカウントを{LockDuration.TotalMinutes:0}分間ロックしました。");
        }

        _db.Execute(
            "UPDATE dbo.m_user SET FailedLoginCount = 0, LockedUntil = NULL WHERE UserId = @Id;",
            ("@Id", row.User.UserId));

        _audit.Log(row.User, "LOGIN", "USER", row.User.UserId.ToString());
        return LoginResult.Ok(row.User);
    }

    /*================================================================
     * Microsoft Entra ID によるサインイン
     *==============================================================*/

    /// <summary>
    /// Entra ID でサインインした利用者を、本システムの利用者に突き合わせる。
    ///
    /// 1. m_user.EntraObjectId が一致する利用者を探す
    /// 2. 見つからない場合、<paramref name="autoLinkByEmail"/> が true なら
    ///    Email が UPN と一致する利用者に初回のみ紐づける
    ///
    /// パスワードは検証しないため、連続失敗によるロックの対象外とする
    /// (認証そのものは Entra ID 側で完了している)。
    /// </summary>
    public LoginResult LoginWithEntra(EntraSignIn signIn, bool autoLinkByEmail = true)
    {
        if (string.IsNullOrWhiteSpace(signIn.ObjectId))
            return LoginResult.Fail("Entra ID から利用者を識別できませんでした。");

        var upn = signIn.UserPrincipalName?.Trim() ?? "";

        var found = FindUser("SELECT " + UserColumns + " FROM dbo.m_user u"
            + " INNER JOIN dbo.m_department d ON d.DeptCode = u.DeptCode"
            + " WHERE u.EntraObjectId = @Key;", ("@Key", signIn.ObjectId));

        var linked = false;
        if (found is null && autoLinkByEmail && !string.IsNullOrEmpty(upn))
        {
            found = FindUser("SELECT " + UserColumns + " FROM dbo.m_user u"
                + " INNER JOIN dbo.m_department d ON d.DeptCode = u.DeptCode"
                + " WHERE u.Email = @Key AND u.EntraObjectId IS NULL;", ("@Key", upn));
            linked = found is not null;
        }

        if (found is null)
        {
            _audit.LogAnonymous(upn, "LOGIN_FAILED", "Entra ID : 対応する利用者が登録されていません");
            return LoginResult.LinkRequired(
                $"サインインした {upn} に対応する利用者が登録されていません。\n"
                + "この画面から、ログインIDとパスワードで既存の利用者に紐づけられます。");
        }

        if (!found.IsActive)
        {
            _audit.LogAnonymous(upn, "LOGIN_FAILED", "Entra ID : 無効な利用者");
            return LoginResult.Fail("このアカウントは無効です。システム管理者に連絡してください。");
        }

        if (linked)
        {
            _db.Execute("UPDATE dbo.m_user SET EntraObjectId = @Oid WHERE UserId = @Id;",
                ("@Oid", signIn.ObjectId), ("@Id", found.UserId));
            _audit.Log(found, "ENTRA_LINKED", "USER", found.UserId.ToString(), $"UPN {upn} を紐づけ");
        }

        _db.Execute("UPDATE dbo.m_user SET FailedLoginCount = 0, LockedUntil = NULL WHERE UserId = @Id;",
            ("@Id", found.UserId));

        _audit.Log(found, "LOGIN_ENTRA", "USER", found.UserId.ToString(), upn);
        return LoginResult.Ok(found);
    }

    /// <summary>
    /// Entra ID でサインインした本人が、ログインID とパスワードを示して
    /// 既存の利用者に自分のアカウントを紐づける。
    ///
    /// 管理者を待たずに復旧できるようにするための入口で、
    /// パスワードを検証してから紐づけるため、他人のアカウントには紐づけられない。
    /// </summary>
    public LoginResult LinkAndLogin(string loginId, string password, EntraSignIn signIn)
    {
        if (string.IsNullOrWhiteSpace(signIn.ObjectId))
            return LoginResult.Fail("Entra ID から利用者を識別できませんでした。");

        // パスワード認証をそのまま使う (ロック・無効・失敗回数の扱いを共通にする)
        var result = Login(loginId, password);
        if (!result.Success || result.User is null) return result;

        var user = result.User;
        var upn = signIn.UserPrincipalName?.Trim() ?? "";

        var owner = _db.QueryFirst(
            "SELECT LoginId FROM dbo.m_user WHERE EntraObjectId = @Oid AND UserId <> @Id;",
            r => r.GetString(0), ("@Oid", signIn.ObjectId), ("@Id", user.UserId));

        if (owner is not null)
        {
            _audit.LogAnonymous(upn, "ENTRA_LINK_FAILED", $"既に {owner} に紐づいています");
            return LoginResult.Fail(
                $"このアカウントは既に利用者 {owner} に紐づいています。\n"
                + "システム管理者に確認してください。");
        }

        _db.Execute(@"
UPDATE dbo.m_user
SET EntraObjectId = @Oid,
    Email = CASE WHEN @Upn = N'' THEN Email ELSE @Upn END
WHERE UserId = @Id;",
            ("@Oid", signIn.ObjectId), ("@Upn", upn), ("@Id", user.UserId));

        _audit.Log(user, "ENTRA_LINKED", "USER", user.UserId.ToString(),
            $"本人操作で {upn} を紐づけ");

        return LoginResult.Ok(user);
    }

    /// <summary>管理者による Entra ID の紐づけ / 解除。</summary>
    public void SetEntraObjectId(User admin, int targetUserId, string? objectId)
    {
        if (!admin.IsAdmin)
            throw new BusinessException("Entra ID の紐づけを変更する権限がありません。");

        var value = string.IsNullOrWhiteSpace(objectId) ? null : objectId.Trim();

        if (value is not null)
        {
            var dup = _db.QueryFirst(
                "SELECT UserName FROM dbo.m_user WHERE EntraObjectId = @Oid AND UserId <> @Id;",
                r => r.GetString(0), ("@Oid", value), ("@Id", targetUserId));
            if (dup is not null)
                throw new BusinessException($"このオブジェクト ID は既に {dup} に紐づいています。");
        }

        _db.Execute("UPDATE dbo.m_user SET EntraObjectId = @Oid WHERE UserId = @Id;",
            ("@Oid", value), ("@Id", targetUserId));

        _audit.Log(admin, value is null ? "ENTRA_UNLINKED" : "ENTRA_LINKED",
            "USER", targetUserId.ToString(), value ?? "");
    }

    private const string UserColumns = @"
u.UserId, u.LoginId, u.UserName, u.RoleCode, u.DeptCode, d.DeptName, u.Email,
u.EntraObjectId, u.BankCode, u.BranchCode, u.BankAccountType, u.BankAccountNo,
u.BankAccountKana, u.IsActive";

    private User? FindUser(string sql, params (string, object?)[] parameters) =>
        _db.QueryFirst(sql, r => new User
        {
            UserId = Database.GetInt(r, "UserId"),
            LoginId = Database.GetString(r, "LoginId"),
            UserName = Database.GetString(r, "UserName"),
            RoleCode = Database.GetString(r, "RoleCode"),
            DeptCode = Database.GetString(r, "DeptCode"),
            DeptName = Database.GetStringOrNull(r, "DeptName"),
            Email = Database.GetStringOrNull(r, "Email"),
            EntraObjectId = Database.GetStringOrNull(r, "EntraObjectId"),
            BankCode = Database.GetStringOrNull(r, "BankCode"),
            BranchCode = Database.GetStringOrNull(r, "BranchCode"),
            BankAccountType = Database.GetStringOrNull(r, "BankAccountType"),
            BankAccountNo = Database.GetStringOrNull(r, "BankAccountNo"),
            BankAccountKana = Database.GetStringOrNull(r, "BankAccountKana"),
            IsActive = Database.GetBool(r, "IsActive"),
        }, parameters);

    public void Logout(User user) => _audit.Log(user, "LOGOUT", "USER", user.UserId.ToString());

    /// <summary>パスワード変更。成功時は null、失敗時はエラーメッセージを返す。</summary>
    public string? ChangePassword(User user, string currentPassword, string newPassword)
    {
        var strength = PasswordHasher.ValidateStrength(newPassword);
        if (strength is not null) return strength;

        if (currentPassword == newPassword)
            return "現在のパスワードと異なるものを設定してください。";

        var row = _db.QueryFirst(
            "SELECT PasswordHash, PasswordSalt FROM dbo.m_user WHERE UserId = @Id;",
            r => (Hash: Database.GetBytes(r, "PasswordHash"), Salt: Database.GetBytes(r, "PasswordSalt")),
            ("@Id", user.UserId));

        if (row.Hash is null) return "利用者が見つかりません。";
        if (!PasswordHasher.Verify(currentPassword, row.Hash, row.Salt))
        {
            _audit.Log(user, "PASSWORD_CHANGE_FAILED", "USER", user.UserId.ToString());
            return "現在のパスワードが正しくありません。";
        }

        var (hash, salt) = PasswordHasher.Create(newPassword);
        _db.Execute(
            "UPDATE dbo.m_user SET PasswordHash = @H, PasswordSalt = @S WHERE UserId = @Id;",
            ("@H", hash), ("@S", salt), ("@Id", user.UserId));

        _audit.Log(user, "PASSWORD_CHANGED", "USER", user.UserId.ToString());
        return null;
    }

    /// <summary>管理者によるパスワード初期化。</summary>
    public string? ResetPassword(User admin, int targetUserId, string newPassword)
    {
        if (!admin.IsAdmin) return "権限がありません。";

        var strength = PasswordHasher.ValidateStrength(newPassword);
        if (strength is not null) return strength;

        var (hash, salt) = PasswordHasher.Create(newPassword);
        var n = _db.Execute(
            "UPDATE dbo.m_user SET PasswordHash = @H, PasswordSalt = @S, FailedLoginCount = 0, LockedUntil = NULL WHERE UserId = @Id;",
            ("@H", hash), ("@S", salt), ("@Id", targetUserId));

        if (n == 0) return "対象の利用者が見つかりません。";

        _audit.Log(admin, "PASSWORD_RESET", "USER", targetUserId.ToString());
        return null;
    }

    /// <summary>アカウントロックの解除。</summary>
    public void Unlock(User admin, int targetUserId)
    {
        _db.Execute(
            "UPDATE dbo.m_user SET FailedLoginCount = 0, LockedUntil = NULL WHERE UserId = @Id;",
            ("@Id", targetUserId));
        _audit.Log(admin, "ACCOUNT_UNLOCKED", "USER", targetUserId.ToString());
    }
}
