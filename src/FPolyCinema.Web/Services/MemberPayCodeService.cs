using FPolyCinema.Web.Domain;
using FPolyCinema.Web.Domain.Constants;
using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Entities;
using Microsoft.Extensions.Caching.Memory;

namespace FPolyCinema.Web.Services;

/// <summary>
/// Mã xác nhận 6 số của khách khi trả bằng ví hoặc đổi điểm tại quầy (BUG-087; quy tắc ở MemberPayCodeRules). Trước đây thu ngân chỉ cần tra số điện thoại
/// là tiêu được ví và điểm của khách. Đếm lần nhập sai theo khách trong bộ nhớ máy chủ (dùng lại LoginThrottleRules): sai MaxAttempts lần thì khóa LockMinutes phút.
/// </summary>
public static class MemberPayCodeService
{
    private static readonly MemoryCache Attempts = new(new MemoryCacheOptions());
    private static readonly object Gate = new();

    /// <summary>Mã khách đang thấy và số giây còn lại tới lúc đổi mã (trang Tài khoản, GET /account/pay-code).</summary>
    public static (string Code, int SecondsLeft) CurrentFor(User customer, DateTime now) =>
        (MemberPayCodeRules.Current(MemberPayCodeRules.KeyOf(customer.PasswordHash), customer.Id, now), MemberPayCodeRules.SecondsLeft(now));

    /// <summary>Kiểm mã thu ngân nhập cho khách; thiếu, sai, hết hạn hoặc đang khóa thì MEMBER_CODE_INVALID (details.memberCode là câu báo cho ô nhập).</summary>
    public static void Require(User customer, string? code, DateTime now)
    {
        string key = "member-pay-code:" + customer.Id;
        lock (Gate)
        {
            var state = Attempts.Get<LoginAttempts>(key);
            if (LoginThrottleRules.IsLocked(state, now))
                throw Error($"Đã nhập sai mã của khách {MemberPayCodeRules.MaxAttempts} lần. Bạn thử lại sau {LoginThrottleRules.MinutesLeft(state!.LockedUntil!.Value, now)} phút.");
            if (MemberPayCodeRules.Normalize(code) == null)
                throw Error("Bạn nhập mã 6 số đang hiện ở trang Tài khoản của khách để dùng ví hoặc đổi điểm.");
            if (MemberPayCodeRules.Verify(MemberPayCodeRules.KeyOf(customer.PasswordHash), customer.Id, code, now))
            {
                Attempts.Remove(key);
                return;
            }
            var next = LoginThrottleRules.AfterFailure(state, now, MemberPayCodeRules.MaxAttempts, MemberPayCodeRules.LockMinutes);
            Attempts.Set(key, next, TimeSpan.FromMinutes(MemberPayCodeRules.LockMinutes * 2 + 10));
            throw Error(next.LockedUntil != null
                ? $"Đã nhập sai mã của khách {MemberPayCodeRules.MaxAttempts} lần. Bạn thử lại sau {MemberPayCodeRules.LockMinutes} phút."
                : "Mã xác nhận của khách chưa đúng hoặc đã hết hạn. Bạn nhờ khách mở lại trang Tài khoản và đọc mã đang hiện.");
        }
    }

    private static BusinessRuleException Error(string message) =>
        new(ErrorCodes.MemberCodeInvalid, message, new Dictionary<string, string> { ["memberCode"] = message });
}
