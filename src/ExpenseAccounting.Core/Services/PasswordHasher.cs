using System.Security.Cryptography;
using System.Text;

namespace ExpenseAccounting.Core.Services;

/// <summary>
/// PBKDF2-HMAC-SHA256 によるパスワードハッシュ。
/// ソルト 16 バイト / 鍵長 32 バイト / 反復 100,000 回。
/// </summary>
public static class PasswordHasher
{
    public const int Iterations = 100_000;
    public const int SaltSize = 16;
    public const int KeySize = 32;

    public static (byte[] Hash, byte[] Salt) Create(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        return (Derive(password, salt), salt);
    }

    public static byte[] Derive(string password, byte[] salt)
    {
        return Rfc2898DeriveBytes.Pbkdf2(
            Encoding.UTF8.GetBytes(password ?? ""),
            salt,
            Iterations,
            HashAlgorithmName.SHA256,
            KeySize);
    }

    public static bool Verify(string password, byte[] expectedHash, byte[] salt)
    {
        if (expectedHash is null || salt is null) return false;
        var actual = Derive(password, salt);
        return CryptographicOperations.FixedTimeEquals(actual, expectedHash);
    }

    /// <summary>パスワードの強度チェック。問題がなければ null。</summary>
    public static string? ValidateStrength(string password)
    {
        if (string.IsNullOrEmpty(password)) return "パスワードを入力してください。";
        if (password.Length < 8) return "パスワードは8文字以上にしてください。";
        if (password.Length > 128) return "パスワードは128文字以内にしてください。";

        var hasUpper = password.Any(char.IsUpper);
        var hasLower = password.Any(char.IsLower);
        var hasDigit = password.Any(char.IsDigit);
        var hasSymbol = password.Any(c => !char.IsLetterOrDigit(c));

        var kinds = (hasUpper ? 1 : 0) + (hasLower ? 1 : 0) + (hasDigit ? 1 : 0) + (hasSymbol ? 1 : 0);
        return kinds < 3
            ? "英大文字・英小文字・数字・記号のうち3種類以上を含めてください。"
            : null;
    }
}
