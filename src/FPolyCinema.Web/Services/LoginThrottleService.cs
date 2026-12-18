using FPolyCinema.Web.Domain.Rules;
using FPolyCinema.Web.Infrastructure;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Options;

namespace FPolyCinema.Web.Services;

/// <summary>
/// Đếm lần đăng nhập sai theo email và khóa tạm (BUG-086, quy tắc ở LoginThrottleRules). Trạng thái giữ trong bộ nhớ máy chủ (IMemoryCache),
/// không thêm bảng: khởi động lại ứng dụng thì đếm lại từ đầu. Đăng ký singleton để mọi request dùng chung.
/// </summary>
public class LoginThrottleService
{
    private static readonly object Gate = new();
    private readonly IMemoryCache _cache;
    private readonly IClock _clock;
    private readonly AuthOptions _options;

    public LoginThrottleService(IMemoryCache cache, IClock clock, IOptions<AuthOptions> options)
    {
        _cache = cache;
        _clock = clock;
        _options = options.Value;
    }

    public int MaxAttempts => _options.LoginMaxAttempts;
    public int LockMinutes => _options.LoginLockMinutes;

    private static string CacheKey(string? email) => "login-fail:" + LoginThrottleRules.Key(email);

    /// <summary>Email đang bị khóa đăng nhập; minutesLeft là số phút còn lại.</summary>
    public bool IsLocked(string? email, out int minutesLeft)
    {
        var now = _clock.Now;
        var state = _cache.Get<LoginAttempts>(CacheKey(email));
        minutesLeft = LoginThrottleRules.IsLocked(state, now) ? LoginThrottleRules.MinutesLeft(state!.LockedUntil!.Value, now) : 0;
        return minutesLeft > 0;
    }

    /// <summary>Ghi một lần sai; trả trạng thái mới (LockedUntil khác null nghĩa là vừa bị khóa).</summary>
    public LoginAttempts RecordFailure(string? email)
    {
        lock (Gate)
        {
            var now = _clock.Now;
            var next = LoginThrottleRules.AfterFailure(_cache.Get<LoginAttempts>(CacheKey(email)), now, MaxAttempts, LockMinutes);
            // Bộ nhớ đệm chỉ để dọn rác; quy tắc khóa tính theo IClock
            _cache.Set(CacheKey(email), next, TimeSpan.FromMinutes(LockMinutes * 2 + 60));
            return next;
        }
    }

    /// <summary>Đăng nhập đúng: xóa đếm sai của email.</summary>
    public void Reset(string? email) => _cache.Remove(CacheKey(email));

    /// <summary>Số lần còn được nhập sai của trạng thái vừa ghi.</summary>
    public int Remaining(LoginAttempts state) => LoginThrottleRules.RemainingAttempts(state, MaxAttempts);
}
