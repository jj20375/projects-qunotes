using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Microsoft.IdentityModel.Tokens;

namespace QuotePlatform.Api.Modules.Quotes;

/// <summary>
/// 報價單客戶免登入分享連結的密碼學與格式驗證規則（供服務與 <c>--self-test</c> 共用）。
/// </summary>
public static partial class QuoteShareRules
{
    /// <summary>分享連結預設有效天數。</summary>
    public const int DefaultExpireDays = 14;

    /// <summary>分享連結最長允許有效天數。</summary>
    public const int MaxExpireDays = 90;

    /// <summary>手寫簽名 Data URL 長度上限（約 120KB PNG）。</summary>
    public const int MaxSignatureDataUrlLength = 160_000;

    private const string PngDataUrlPrefix = "data:image/png;base64,";
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    [GeneratedRegex(@"^[A-Za-z0-9]{4,12}$")]
    private static partial Regex PinPattern();

    /// <summary>
    /// 產生高強度隨機分享權杖（32 bytes Base64Url）、對應 SHA-256 雜湊與識別前綴。
    /// </summary>
    /// <returns>一次性明文權杖、資料庫儲存用雜湊值與前 8 碼識別前綴。</returns>
    public static (string Token, string TokenHash, string TokenPrefix) CreateToken()
    {
        var token = Base64UrlEncoder.Encode(RandomNumberGenerator.GetBytes(32));
        return (token, HashToken(token), token.Length >= 8 ? token[..8] : token);
    }

    /// <summary>
    /// 計算分享權杖之 SHA-256 小寫十六進位雜湊。
    /// </summary>
    /// <param name="token">原始分享權杖明文。</param>
    /// <returns>64 字元小寫十六進位雜湊字串。</returns>
    public static string HashToken(string token) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(token)));

    /// <summary>
    /// 驗證選填存取驗證碼（PIN）格式；允許 4–12 碼英數字。
    /// </summary>
    /// <param name="pin">驗證碼輸入。</param>
    /// <returns>若格式不合法傳回錯誤訊息；空值或合法則傳回 null。</returns>
    public static string? ValidatePin(string? pin)
    {
        if (string.IsNullOrWhiteSpace(pin)) return null;
        return PinPattern().IsMatch(pin.Trim()) ? null : "驗證碼必須為 4 至 12 碼英數字。";
    }

    /// <summary>
    /// 以隨機 16 bytes 鹽值與 PBKDF2-SHA256 雜湊存取驗證碼。
    /// </summary>
    /// <param name="pin">驗證碼明文。</param>
    /// <returns>格式為 <c>saltBase64:hashBase64</c> 的雜湊字串。</returns>
    public static string HashPin(string pin)
    {
        var salt = RandomNumberGenerator.GetBytes(16);
        var hash = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin.Trim()), salt, 100_000, HashAlgorithmName.SHA256, 32);
        return $"{Convert.ToBase64String(salt)}:{Convert.ToBase64String(hash)}";
    }

    /// <summary>
    /// 使用固定時間比對驗證使用者輸入之驗證碼是否相符。
    /// </summary>
    /// <param name="pin">待驗證之明文驗證碼。</param>
    /// <param name="storedHash">資料庫保存之加鹽雜湊字串。</param>
    /// <returns>相符回傳 true；否則回傳 false。</returns>
    public static bool VerifyPin(string? pin, string storedHash)
    {
        if (string.IsNullOrWhiteSpace(pin)) return false;
        var parts = storedHash.Split(':', 2);
        if (parts.Length != 2) return false;
        try
        {
            var salt = Convert.FromBase64String(parts[0]);
            var expected = Convert.FromBase64String(parts[1]);
            var actual = Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(pin.Trim()), salt, 100_000, HashAlgorithmName.SHA256, expected.Length);
            return CryptographicOperations.FixedTimeEquals(actual, expected);
        }
        catch (FormatException)
        {
            return false;
        }
    }

    /// <summary>
    /// 檢核客戶手寫簽名是否為合法 PNG Data URL（檢查前綴、大小上限與 PNG 檔案魔術位元組）。
    /// </summary>
    /// <param name="dataUrl">手寫簽名 Data URL。</param>
    /// <returns>若不合法傳回錯誤訊息；空值或合法傳回 null。</returns>
    public static string? ValidateSignatureDataUrl(string? dataUrl)
    {
        if (string.IsNullOrWhiteSpace(dataUrl)) return null;
        if (dataUrl.Length > MaxSignatureDataUrlLength) return "簽名圖片過大，請重新簽名。";
        if (!dataUrl.StartsWith(PngDataUrlPrefix, StringComparison.Ordinal)) return "簽名圖片格式不正確，必須為 PNG。";
        try
        {
            var bytes = Convert.FromBase64String(dataUrl[PngDataUrlPrefix.Length..]);
            if (bytes.Length < PngSignature.Length || !bytes.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature))
                return "簽名圖片內容無效。";
            return null;
        }
        catch (FormatException)
        {
            return "簽名圖片編碼無效。";
        }
    }

    /// <summary>
    /// 供 <c>--self-test</c> 驗證權杖雜湊、PIN 加鹽比對與 PNG 簽名檢核邏輯。
    /// </summary>
    public static void AssertExamples()
    {
        var (token, hash, prefix) = CreateToken();
        if (token.Length < 32 || hash.Length != 64 || prefix.Length != 8 || HashToken(token) != hash)
            throw new InvalidOperationException("報價分享權杖產生規則失敗。");

        if (ValidatePin("123") is null || ValidatePin("ab1234") is not null)
            throw new InvalidOperationException("報價分享驗證碼格式檢核失敗。");

        var pinHash = HashPin("8866");
        if (!VerifyPin("8866", pinHash) || VerifyPin("8867", pinHash))
            throw new InvalidOperationException("報價分享驗證碼雜湊比對失敗。");

        var validPng = PngDataUrlPrefix + Convert.ToBase64String(PngSignature);
        if (ValidateSignatureDataUrl(validPng) is not null)
            throw new InvalidOperationException("合法 PNG 簽名檢核不應失敗。");
        if (ValidateSignatureDataUrl("data:image/svg+xml;base64,PHN2Zz4=") is null)
            throw new InvalidOperationException("非 PNG 簽名格式應被拒絕。");
    }
}
