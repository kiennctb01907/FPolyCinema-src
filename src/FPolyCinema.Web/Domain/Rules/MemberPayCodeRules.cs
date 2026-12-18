using System.Security.Cryptography;
using System.Text;

namespace FPolyCinema.Web.Domain.Rules;

/// <summary>
/// Mã xác nhận 6 số của khách khi trả bằng ví hoặc đổi điểm tại quầy (BUG-087, SPEC 3.6-12): trang Tài khoản của khách hiện mã đổi mỗi StepSeconds giây,
/// thu ngân nhập mã khách đọc. Mã = HMAC-SHA256(khóa riêng của khách, "{userId}:{bước thời gian}") rút gọn về 6 chữ số (kiểu TOTP).
/// Nhận mã của bước hiện tại và bước liền trước (mã dùng được từ 60 đến 120 giây). Sai MaxAttempts lần liên tiếp thì khóa LockMinutes phút.
/// </summary>
public static class MemberPayCodeRules
{
    public const int Length = 6;
    public const int StepSeconds = 60;
    public const int MaxAttempts = 5;
    public const int LockMinutes = 5;
    private static readonly DateTime Epoch = new(2000, 1, 1);

    /// <summary>Số thứ tự bước thời gian chứa thời điểm now.</summary>
    public static long Step(DateTime now) => (long)Math.Floor((now - Epoch).TotalSeconds / StepSeconds);

    /// <summary>Số giây còn lại tới lúc mã đổi (1..StepSeconds).</summary>
    public static int SecondsLeft(DateTime now) => (int)Math.Ceiling((Epoch.AddSeconds((Step(now) + 1) * StepSeconds) - now).TotalSeconds);

    /// <summary>Mã 6 chữ số của khách ở một bước thời gian.</summary>
    public static string Compute(byte[] key, int userId, long step)
    {
        var mac = HMACSHA256.HashData(key, Encoding.UTF8.GetBytes($"{userId}:{step}"));
        int offset = mac[^1] & 0x0F;
        int bin = ((mac[offset] & 0x7F) << 24) | (mac[offset + 1] << 16) | (mac[offset + 2] << 8) | mac[offset + 3];
        return (bin % 1_000_000).ToString("D6");
    }

    /// <summary>Mã khách đang thấy ở thời điểm now.</summary>
    public static string Current(byte[] key, int userId, DateTime now) => Compute(key, userId, Step(now));

    /// <summary>Mã đúng định dạng: 6 chữ số (bỏ khoảng trắng thu ngân gõ thêm).</summary>
    public static string? Normalize(string? code)
    {
        var c = (code ?? string.Empty).Replace(" ", string.Empty).Trim();
        return c.Length == Length && c.All(char.IsAsciiDigit) ? c : null;
    }

    /// <summary>Mã khớp bước hiện tại hoặc bước liền trước (so sánh thời gian hằng).</summary>
    public static bool Verify(byte[] key, int userId, string? code, DateTime now)
    {
        var c = Normalize(code);
        if (c == null) return false;
        long step = Step(now);
        bool ok = false;
        foreach (var s in new[] { step, step - 1 })
            ok |= CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Compute(key, userId, s)), Encoding.ASCII.GetBytes(c));
        return ok;
    }

    /// <summary>Khóa riêng của khách suy từ chuỗi băm mật khẩu (chỉ máy chủ biết; đổi mật khẩu thì mã cũng đổi).</summary>
    public static byte[] KeyOf(string passwordHash) => SHA256.HashData(Encoding.UTF8.GetBytes("FPolyCinema.MemberPayCode|" + passwordHash));
}
